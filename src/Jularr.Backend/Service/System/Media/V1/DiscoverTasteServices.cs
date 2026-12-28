using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Discover.V1;

namespace Jularr.Backend.Service.System.Media.V1
{
    // The job behind "For you" and "Because you watched X": each pass computes the rows of the few profiles that are due (see ReadTasteDueProfilesAsync) and stores them. A catalog kept whole ranks
    // only its most popular candidates of the liked genres; any other scope scores the Discover lists Jularr keeps, titles outside the library too. Never part of a request.
    public sealed class RefreshDiscoverTasteV1 : SystemService<RefreshDiscoverTasteParametersV1, NoData>
    {
        private const int TasteGenres = 3;
        private const int GenreRows = 2;
        // Genres of one type for its own page: more than it shows, a genre with few titles is left out there.
        private const int GenresOfType = 6;
        private const int ProfilesPerPass = 3;
        // Finished titles of one medium that get a row, and the fewest titles such a row has.
        private const int SeedsPerScope = 2;
        private const int FewestPerSeed = 4;
        private readonly TimeProvider _time;

        internal RefreshDiscoverTasteV1(TimeProvider time)
        {
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(RefreshDiscoverTasteParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(RefreshDiscoverTasteParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var due = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadTasteDueProfilesAsync(ProfilesPerPass, ct), CancellationToken, mode: SqlAccessMode.ReadOnly);
            foreach (var profile in due)
            {
                CancellationToken.ThrowIfCancellationRequested();
                var computed = await Context.ExecuteBatchAsync((ctx, ct) => ComputeAsync(ctx, profile.ProfileId, ct), CancellationToken, mode: SqlAccessMode.ReadOnly);
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.StoreTasteAsync(new ExternalWorkTasteStoreData(profile.ProfileId, computed.Shelves), ct);
                    await ctx.StoreTasteSeedsAsync(new TasteSeedStoreData(profile.ProfileId, computed.Seeds), ct);
                    return true;
                }, CancellationToken);
            }
            return new UpdateResult(due.Count > 0);
        }

        private async Task<(IReadOnlyList<(string Scope, int Rank, int Genre, IReadOnlyList<long> Works)> Shelves, IReadOnlyList<(string Scope, long Seed, IReadOnlyList<long> Works)> Seeds)> ComputeAsync(
            LogicContext ctx, long profileId, CancellationToken ct)
        {
            var whole = await ctx.ReadWholeExternalWorkCatalogsAsync(ct);
            var scopes = (await DiscoverQueries.ReadScopesAsync(ctx, profileId, ct)).Where(scope => scope.Feeds.Length > 0 || whole.Contains(DiscoverScopes.Namespace(scope))).ToList();
            if (scopes.Count == 0) return ([], []);

            // Anime's films and series are one kind.
            static (int, int) Kind(DiscoverScopeV1 scope) => (scope.MediaSubtypeId == MediaSubtype.Anime ? 0 : (int)scope.MediaTypeId, (int)(scope.MediaSubtypeId ?? 0));
            var genres = await ctx.ReadTasteGenresAsync(new ExternalWorkTasteData(profileId, [.. scopes.Select(Kind)], TasteGenres), ct);

            // The titles finished last, and what the provider recommends for them.
            var finished = (await ctx.ReadTasteSeedsAsync(profileId, SeedsPerScope, ct))
                .Select(seed => (Seed: seed, Scope: scopes.FirstOrDefault(scope => scope.MediaSubtypeId == seed.MediaSubtypeId && (seed.MediaSubtypeId is not null || scope.MediaTypeId == seed.MediaTypeId))))
                .Where(row => row.Scope is not null).GroupBy(row => row.Scope!.Slug).SelectMany(group => group.Take(SeedsPerScope)).ToList();
            var recommended = (await ctx.ReadSeedRecommendationsAsync(profileId, [.. finished.Select(row => row.Seed.WorkId)], ct)).ToLookup(row => row.SeedWorkId, row => row.WorkId);

            ExternalWorkShelfData Shelf(int number, DiscoverScopeV1 scope, Genre? genre, IReadOnlyList<Genre>? any = null) => new(number, DiscoverScopes.Namespace(scope), scope.MediaTypeId, scope.MediaSubtypeId, sort: DiscoverSort.Popularity)
            {
                MediaTypeId = scope.MediaSubtypeId == MediaSubtype.Anime ? (short)0 : (short)scope.MediaTypeId,
                AnyGenres = genre is null ? [.. (any ?? genres).Select(genre => (short)genre)] : null,
                Genres = genre is { } one ? [(short)one] : null,
                Unseen = true,
                Sharing = any is not null,
                FromFeeds = !whole.Contains(DiscoverScopes.Namespace(scope))
            };

            var rows = new List<(DiscoverScopeV1 Scope, int Rank, Genre? Genre, ExternalWorkShelfData Shelf)>();
            foreach (var scope in genres.Count > 0 ? scopes : [])
            {
                rows.Add((scope, 0, null, Shelf(rows.Count, scope, null)));
            }
            foreach (var (genre, index) in genres.Take(GenreRows).Select((genre, index) => (genre, index)))
            {
                foreach (var scope in scopes)
                {
                    rows.Add((scope, index + 1, genre, Shelf(rows.Count, scope, genre)));
                }
            }

            // The page of one type: the genres the profile likes in it, then those it likes at all, then the most common ones of its lists. As "any of one genre" a row
            // reads only the most popular candidates of a whole catalog.
            var common = (await ctx.ReadCommonGenresAsync(scopes, ct)).ToLookup(row => row.ScopeSlug, row => row.Genre);
            foreach (var scope in scopes)
            {
                var liked = await ctx.ReadTasteGenresAsync(new ExternalWorkTasteData(profileId, [Kind(scope)], GenresOfType), ct);
                var own = liked.Concat(genres.Where(common[scope.Slug].Contains)).Concat(common[scope.Slug]).Where(genre => genre != Genre.Hentai).Distinct().Take(GenresOfType).ToList();
                foreach (var (genre, index) in own.Select((genre, index) => (genre, index)))
                {
                    rows.Add((scope, ExternalWorkLogic.TypeGenreRank + index, genre, Shelf(rows.Count, scope, null, [genre])));
                }
            }

            // A title without enough recommendations is filled up with those that share the most genres with it.
            var alike = finished.Where(row => row.Seed.GenreIds.Length > 0 && recommended[row.Seed.WorkId].Take(FewestPerSeed).Count() < FewestPerSeed)
                .Select((row, index) => (row.Seed.WorkId, Shelf: Shelf(rows.Count + index, row.Scope!, null, row.Seed.GenreIds))).ToList();

            var read = await ctx.ReadExternalWorkShelvesAsync(new ExternalWorkShelfQueryData([.. rows.Select(row => row.Shelf), .. alike.Select(row => row.Shelf)], profileId,
                DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime)), ct);
            var found = read.ToLookup(item => item.Shelf);

            var seeds = new List<(string Scope, long Seed, IReadOnlyList<long> Works)>();
            foreach (var (seed, scope) in finished)
            {
                // Two rows of one medium never show the same title.
                var shown = seeds.Where(row => row.Scope == scope!.Slug).SelectMany(row => row.Works).ToHashSet();
                var like = alike.Where(row => row.WorkId == seed.WorkId).SelectMany(row => found[row.Shelf.Shelf]).Select(item => item.WorkId);
                long[] works = [.. recommended[seed.WorkId].Concat(like).Where(work => work != seed.WorkId && !shown.Contains(work)).Distinct().Take(ExternalWorkLogic.ShelfSize)];
                if (works.Length >= FewestPerSeed) seeds.Add((scope!.Slug, seed.WorkId, works));
            }

            return ([.. rows.Select((row, index) => (row.Scope.Slug, row.Rank, row.Genre is { } genre ? (int)genre : 0, (IReadOnlyList<long>)[.. found[index].Select(item => item.WorkId)]))], seeds);
        }
    }
}
