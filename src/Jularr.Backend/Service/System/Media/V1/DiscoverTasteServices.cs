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
    // The job behind "For you": each pass computes the rows of the few profiles that are due (see ReadTasteDueProfilesAsync) and stores them. A catalog kept whole ranks
    // only its most popular candidates of the liked genres; any other scope scores the Discover lists Jularr keeps, titles outside the library too. Never part of a request.
    public sealed class RefreshDiscoverTasteV1 : SystemService<RefreshDiscoverTasteParametersV1, NoData>
    {
        private const int TasteGenres = 3;
        private const int GenreRows = 2;
        private const int ProfilesPerPass = 3;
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
                    await ctx.StoreTasteAsync(new ExternalWorkTasteStoreData(profile.ProfileId, computed), ct);
                    return true;
                }, CancellationToken);
            }
            return new UpdateResult(due.Count > 0);
        }

        private async Task<IReadOnlyList<(string Scope, int Rank, int Genre, IReadOnlyList<long> Works)>> ComputeAsync(LogicContext ctx, long profileId, CancellationToken ct)
        {
            var whole = await ctx.ReadWholeExternalWorkCatalogsAsync(ct);
            var scopes = (await DiscoverQueries.ReadScopesAsync(ctx, profileId, ct)).Where(scope => scope.Feeds.Length > 0 || whole.Contains(DiscoverScopes.Namespace(scope))).ToList();
            if (scopes.Count == 0) return [];

            // Anime's films and series are one kind.
            var genres = await ctx.ReadTasteGenresAsync(new ExternalWorkTasteData(profileId, [.. scopes.Select(scope =>
                (scope.MediaSubtypeId == MediaSubtype.Anime ? 0 : (int)scope.MediaTypeId, (int)(scope.MediaSubtypeId ?? 0)))], TasteGenres), ct);
            if (genres.Count == 0) return [];

            ExternalWorkShelfData Shelf(int number, DiscoverScopeV1 scope, Genre? genre) => new(number, DiscoverScopes.Namespace(scope), scope.MediaTypeId, scope.MediaSubtypeId, sort: DiscoverSort.Popularity)
            {
                MediaTypeId = scope.MediaSubtypeId == MediaSubtype.Anime ? (short)0 : (short)scope.MediaTypeId,
                AnyGenres = genre is null ? [.. genres.Select(genre => (short)genre)] : null,
                Genres = genre is { } one ? [(short)one] : null,
                Unseen = true,
                FromFeeds = !whole.Contains(DiscoverScopes.Namespace(scope))
            };

            var rows = new List<(DiscoverScopeV1 Scope, int Rank, Genre? Genre, ExternalWorkShelfData Shelf)>();
            foreach (var scope in scopes)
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

            var read = await ctx.ReadExternalWorkShelvesAsync(new ExternalWorkShelfQueryData([.. rows.Select(row => row.Shelf)], profileId,
                DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime)), ct);
            var found = read.ToLookup(item => item.Shelf);
            return [.. rows.Select((row, index) => (row.Scope.Slug, row.Rank, row.Genre is { } genre ? (int)genre : 0, (IReadOnlyList<long>)[.. found[index].Select(item => item.WorkId)]))];
        }
    }
}
