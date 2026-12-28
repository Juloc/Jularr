using System.Globalization;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Tmdb;
using UserMedia = Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Backend.Service.User.Discover.V1
{
    [ServiceEndpoint("POST", "/api/v1/discover/feed")]
    public sealed class ReadDiscoverFeedV1 : UserService<DiscoverParametersV1, ReadDiscoverFeedDataV1>
    {
        private readonly WorkMetadata _metadata;
        private readonly TimeProvider _time;
        private readonly ExternalFeedCache _feeds;

        internal ReadDiscoverFeedV1(WorkMetadata metadata, TimeProvider time, ExternalFeedCache feeds)
        {
            _metadata = metadata;
            _time = time;
            _feeds = feeds;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // Series have no truthful upcoming list.
            var scope = DiscoverScopes.All.FirstOrDefault(scope => !scope.IsCatalog && scope.MediaTypeId == Data.MediaTypeId);
            if (scope is null || !scope.Feeds.Contains(Data.DiscoverFeedTypeId))
            {
                throw new DataValidationException(nameof(ReadDiscoverFeedDataV1.DiscoverFeedTypeId), "unknown_catalog_value");
            }

            // Another order than the list's own is only Jularr's, of a whole catalog.
            var sort = Data.DiscoverSortId == DiscoverScopes.OwnSort(Data.DiscoverFeedTypeId) ? null : Data.DiscoverSortId;
            if (sort is { } chosen && !DiscoverScopes.LocalSorts.Contains(chosen))
            {
                throw new DataValidationException(nameof(ReadDiscoverFeedDataV1.DiscoverSortId), "unknown_catalog_value");
            }

            var list = new ExternalWorkListData(WorkMetadata.Namespace(Data.MediaTypeId), Data.MediaTypeId, null);
            var feed = new ExternalFeedData(list.Namespace, Data.MediaTypeId, null, Data.DiscoverFeedTypeId, Data.Page, null, null);
            var local = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                if (!(await DiscoverQueries.ReadTypesInBatchAsync(ctx, Auth.ProfileId!.Value, ct)).Listed.Contains(Data.MediaTypeId))
                {
                    return (Keeps: false, Cached: (BaseDataList<DiscoverItemV1>?)new([]));
                }
                if ((await ctx.ReadWholeExternalWorkCatalogsAsync(ct)).Contains(list.Namespace))
                {
                    var shelf = new ExternalWorkShelfData(0, list.Namespace, Data.MediaTypeId, null, Data.DiscoverFeedTypeId, sort);
                    var rows = await ctx.ReadExternalWorkShelvesAsync(new ExternalWorkShelfQueryData([shelf], Auth.ProfileId!.Value,
                        DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime), (Data.Page - 1) * ExternalWorkLogic.ShelfSize), ct);
                    return (Keeps: true, Cached: (BaseDataList<DiscoverItemV1>?)new(rows.Select(row => DiscoverQueries.ToItem(Data.MediaTypeId, row)).ToArray()));
                }
                if (sort is not null)
                {
                    throw new DataValidationException(nameof(ReadDiscoverFeedDataV1.DiscoverSortId), "unknown_catalog_value");
                }
                var keeps = await ctx.KeepsDiscoverListsAsync(ct);
                if (keeps)
                {
                    var snapshot = await ExternalFeedCache.ReadAsync(ctx, feed, ct);
                    if (snapshot.Items is { } cached)
                    {
                        return (Keeps: true, Cached: (BaseDataList<DiscoverItemV1>?)await DiscoverQueries.ItemsInBatchAsync(ctx, Data.MediaTypeId, cached, Auth.ProfileId!.Value, ct));
                    }
                }
                return (Keeps: keeps, Cached: (BaseDataList<DiscoverItemV1>?)null);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
            if (local.Cached is not null)
            {
                return local.Cached;
            }

            IReadOnlyList<ExternalWorkData> works;
            if (local.Keeps)
            {
                works = await _feeds.LoadAsync(Context, feed, (entry, ct) => _metadata.FetchExternalFeedAsync(Context, entry, ct), CancellationToken);
            }
            else
            {
                // Without kept lists the titles shown still become Works, so each card opens one; a series is TheTVDB's.
                var connection = await _metadata.ConnectAsync(Context, CancellationToken);
                var results = await _metadata.ReadFeedAsync(connection, Data.MediaTypeId, Data.DiscoverFeedTypeId, Data.Page, CancellationToken);
                works = await MetadataCatalog.KeepWorksAsync(Context, new ExternalWorkListData(ExternalFeedLogic.CatalogOf(list.Namespace), Data.MediaTypeId, null),
                    await _metadata.ExternalWorksAsync(Context, connection, Data.MediaTypeId, results, CancellationToken), CancellationToken);
            }

            return await DiscoverQueries.ItemsAsync(Context, Data.MediaTypeId, works, Auth.ProfileId!.Value, CancellationToken);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/discover/search")]
    public sealed class SearchDiscoverV1 : UserService<DiscoverParametersV1, SearchDiscoverDataV1>
    {
        private const int LocalLimit = 20;
        private readonly WorkMetadata _metadata;

        internal SearchDiscoverV1(WorkMetadata metadata)
        {
            _metadata = metadata;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // Local titles first; they never need the provider. A catalog title nobody opened is no local title.
            var (local, types) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        work."MediaTypeId",
                        tmdb."Value"::integer AS "TmdbId",
                        work."Id" AS "WorkId",
                        visible."Title" AS "Title",
                        work."ReleaseYear"::integer AS "ReleaseYear",
                        visible."Overview" AS "Overview",
                        poster."Value" AS "PosterUrl",
                        backdrop."Value" AS "BackdropUrl",
                        state."MediaStateTypeId",
                        (
                            SELECT
                                'https://app.plex.tv/desktop/#!/server/' || provider."ExternalId" || '/details?key=%2Flibrary%2Fmetadata%2F' || plex."Value"
                            FROM
                                "WorkExternalIdentities" AS plex
                                JOIN "Providers" AS provider ON provider."Key" = 'plex' AND provider."IsEnabled" AND provider."ExternalId" IS NOT NULL
                            WHERE
                                plex."WorkId" = work."Id"
                                AND plex."Namespace" = 'plex'
                        ) AS "PlexUrl",
                        work."Rating"
                    FROM
                        "ProfileWorks" AS visible
                        JOIN "Works" AS work ON work."Id" = visible."WorkId"
                        JOIN "ProfileWorkStates" AS state ON state."ProfileId" = visible."ProfileId" AND state."WorkId" = work."Id"
                        LEFT JOIN "WorkExternalIdentities" AS tmdb ON tmdb."WorkId" = work."Id" AND tmdb."Namespace" IN ('tmdb_movie', 'tmdb_tv')
                        LEFT JOIN LATERAL (
                            SELECT
                                fact."Value"
                            FROM
                                "WorkMetadataFacts" AS fact
                            WHERE
                                fact."WorkId" = work."Id"
                                AND fact."FactKey" = 'Poster'
                            ORDER BY
                                fact."IsManual" DESC
                            LIMIT 1
                        ) AS poster ON TRUE
                        LEFT JOIN LATERAL (
                            SELECT
                                fact."Value"
                            FROM
                                "WorkMetadataFacts" AS fact
                            WHERE
                                fact."WorkId" = work."Id"
                                AND fact."FactKey" = 'Backdrop'
                            ORDER BY
                                fact."IsManual" DESC
                            LIMIT 1
                        ) AS backdrop ON TRUE
                    WHERE
                        visible."ProfileId" = @ProfileId
                        AND NOT visible."IsHidden"
                        AND (@MediaTypeId::smallint IS NULL OR visible."MediaTypeId" = @MediaTypeId AND visible."MediaSubtypeId" IS NULL)
                        AND (work."DetailedAt" IS NOT NULL OR EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = work."Id"))
                        -- The few titles that match come first, and on the view itself: matching each work of a catalog of a million takes twenty seconds.
                        AND visible."WorkId" = ANY(ARRAY(
                            SELECT
                                title."WorkId"
                            FROM
                                "WorkTitles" AS title
                            WHERE
                                title."Title" ILIKE '%' || replace(replace(replace(@Query, '\', '\\'), '%', '\%'), '_', '\_') || '%'
                        ))
                    ORDER BY
                        visible."Title",
                        work."Id"
                    LIMIT @PageSize
                    OFFSET @Offset;
                    """;
                sql.Parameters.Add(new LibraryFilterData(Data.MediaTypeId, null, Data.Query));
                sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
                sql.Page = new PageRequest(Data.Page, LocalLimit);
                return (await ctx.ReadSql.ReadListAsync<DiscoverItemV1>(sql, ct), await DiscoverQueries.ReadTypesInBatchAsync(ctx, Auth.ProfileId!.Value, ct));
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);

            // Provider results add what is not local yet: films from TMDB, series from TheTVDB. An unavailable provider leaves the other type and the local results;
            // a search of series alone says when TheTVDB has no key.
            var items = local.Take(LocalLimit).ToList();
            var listed = types.Listed;
            var searched = (Data.MediaTypeId is { } selected ? [selected] : new[] { MediaType.Movie, MediaType.Series })
                .Where(mediaType => mediaType is MediaType.Movie or MediaType.Series && listed.Contains(mediaType)).ToList();

            // Both providers are asked at once: TMDB's request needs the database only for its key, read first, and TheTVDB's search then runs beside it.
            // The answers are kept one after the other, since a context runs one batch at a time.
            var searches = new List<(MediaType MediaType, Task<IReadOnlyList<ExternalWorkData>> Search)>();
            foreach (var mediaType in searched)
            {
                if (mediaType == MediaType.Series)
                {
                    searches.Add((mediaType, _metadata.SearchSeriesAsync(Context, Data.Query, null, CancellationToken, Data.Page)));
                    continue;
                }

                try
                {
                    searches.Add((mediaType, SearchFilmsAsync(await _metadata.ConnectAsync(Context, CancellationToken))));
                }
                catch (ServiceUnavailableException exception)
                {
                    searches.Add((mediaType, Task.FromException<IReadOnlyList<ExternalWorkData>>(exception)));
                }
            }

            // Each failure shows below, for its own type.
            try
            {
                await Task.WhenAll(searches.Select(search => search.Search));
            }
            catch (Exception)
            {
            }

            foreach (var (mediaType, search) in searches)
            {
                try
                {
                    // Every result is kept as the Work it is; one the local results already hold is not repeated.
                    var results = await search;
                    var list = new ExternalWorkListData(mediaType == MediaType.Series ? "tvdb" : WorkMetadata.Namespace(mediaType), mediaType, null);
                    var works = await MetadataCatalog.KeepWorksAsync(Context, list, results, CancellationToken);
                    var localIds = items.Select(item => item.WorkId).ToHashSet();
                    items.AddRange((await DiscoverQueries.ItemsAsync(Context, mediaType, works, Auth.ProfileId!.Value, CancellationToken)).Where(item => !localIds.Contains(item.WorkId)));
                }
                catch (ServiceUnavailableException exception) when (!Data.NeedsProvider && (exception.Code != "tvdb_key_missing" || Data.MediaTypeId is null))
                {
                }
            }

            return new BaseDataList<DiscoverItemV1>(items.ToArray());
        }

        private async Task<IReadOnlyList<ExternalWorkData>> SearchFilmsAsync(TmdbConnection connection) =>
            [.. (await _metadata.SearchAsync(connection, MediaType.Movie, Data.Query, null, CancellationToken, Data.Page))
                .Select(result => WorkMetadata.ExternalWork(WorkMetadata.Namespace(MediaType.Movie), result))];
    }

    [ServiceEndpoint("POST", "/api/v1/works/{workId:long}/recommendations")]
    public sealed class ReadWorkRecommendationsV1 : UserService<UserMedia.WorkParametersV1, NoData>
    {
        private readonly WorkMetadata _metadata;
        private readonly ExternalFeedCache _feeds;

        internal ReadWorkRecommendationsV1(WorkMetadata metadata, ExternalFeedCache feeds)
        {
            _metadata = metadata;
            _feeds = feeds;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(UserMedia.WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(UserMedia.WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // TMDB's recommendations for a film or series the profile sees, in the profile's types; other Works have none.
            var local = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        identity."Namespace",
                        identity."Value",
                        identity."WorkId"
                    FROM
                        "WorkExternalIdentities" AS identity
                        JOIN "ProfileWorks" AS visible ON visible."WorkId" = identity."WorkId" AND visible."ProfileId" = @ProfileId
                    WHERE
                        identity."WorkId" = @WorkId
                        AND identity."Namespace" IN ('tmdb_movie', 'tmdb_tv')
                    LIMIT 1;
                    """;
                sql.Parameters.Add(Parameters);
                sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
                var identity = await ctx.ReadSql.ReadOptionalAsync<WorkIdentityData>(sql, ct);
                var type = identity?.Namespace == WorkMetadata.Namespace(MediaType.Movie) ? MediaType.Movie : MediaType.Series;
                if (identity is null || !int.TryParse(identity.Value, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                    || !(await DiscoverQueries.ReadTypesInBatchAsync(ctx, Auth.ProfileId!.Value, ct)).Listed.Contains(type))
                {
                    return (Identity: (WorkIdentityData?)null, Keeps: false, Cached: (BaseDataList<DiscoverItemV1>?)new([]));
                }
                var keeps = await ctx.KeepsDiscoverListsAsync(ct);
                if (keeps)
                {
                    var feed = new ExternalFeedData(identity.Namespace, type, null, null, 1, identity.Value, null);
                    var snapshot = await ExternalFeedCache.ReadAsync(ctx, feed, ct);
                    if (snapshot.Items is { } works)
                    {
                        return (Identity: identity, Keeps: true, Cached: (BaseDataList<DiscoverItemV1>?)await DiscoverQueries.ItemsInBatchAsync(ctx, type, works, Auth.ProfileId!.Value, ct));
                    }
                }
                return (Identity: identity, Keeps: keeps, Cached: (BaseDataList<DiscoverItemV1>?)null);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
            if (local.Cached is not null)
            {
                return local.Cached;
            }
            var source = local.Identity!;
            var mediaType = source.Namespace == WorkMetadata.Namespace(MediaType.Movie) ? MediaType.Movie : MediaType.Series;
            var tmdbId = int.Parse(source.Value, CultureInfo.InvariantCulture);
            if (local.Keeps)
            {
                var feed = new ExternalFeedData(source.Namespace, mediaType, null, null, 1, source.Value, null);
                var works = await _feeds.LoadAsync(Context, feed, (entry, ct) => _metadata.FetchExternalFeedAsync(Context, entry, ct), CancellationToken);
                return await DiscoverQueries.ItemsAsync(Context, mediaType, works, Auth.ProfileId!.Value, CancellationToken);
            }

            var connection = await _metadata.ConnectAsync(Context, CancellationToken);
            IReadOnlyList<TmdbSearchResult> results;
            try
            {
                results = await _metadata.ReadRecommendationsAsync(connection, mediaType, tmdbId, CancellationToken);
            }
            catch (KeyNotFoundException)
            {
                // A title TMDB no longer knows has no suggestions.
                results = [];
            }

            // Without kept lists the suggestions still become Works, so each card opens one; a series is TheTVDB's.
            var list = new ExternalWorkListData(ExternalFeedLogic.CatalogOf(source.Namespace), mediaType, null);
            var kept = await MetadataCatalog.KeepWorksAsync(Context, list, await _metadata.ExternalWorksAsync(Context, connection, mediaType, results, CancellationToken), CancellationToken);
            return await DiscoverQueries.ItemsAsync(Context, mediaType, kept, Auth.ProfileId!.Value, CancellationToken);
        }
    }

    // The scopes of the profile's listed media types.
    [ServiceEndpoint("GET", "/api/v1/discover/scopes")]
    public sealed class ReadDiscoverScopesV1 : UserService<DiscoverParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverScopeV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        // A whole catalog other than AniList's sorts by what it holds.
        protected override async Task<IServiceOutput> OnRead()
        {
            var scopes = await DiscoverQueries.ReadScopesAsync(Context, Auth.ProfileId!.Value, CancellationToken);
            var whole = await Context.ReadWholeExternalWorkCatalogsAsync(CancellationToken);
            return new BaseDataList<DiscoverScopeV1>([.. scopes.Select(scope => scope.Sorts.Length > 0 || scope.Feeds.Length == 0 || !whole.Contains(DiscoverScopes.Namespace(scope)) ? scope
                : new DiscoverScopeV1(scope.Slug, scope.MediaTypeId, scope.MediaSubtypeId, scope.IsCatalog, scope.Feeds, scope.FeedSorts, [.. DiscoverScopes.LocalSorts]))]);
        }
    }

    // The start page's shelves of whole catalogs, all in one statement; scopes of other catalogs keep their own feeds.
    [ServiceEndpoint("POST", "/api/v1/discover/shelves")]
    public sealed class ReadDiscoverShelvesV1 : UserService<DiscoverParametersV1, ReadDiscoverShelvesDataV1>
    {
        private readonly TimeProvider _time;

        internal ReadDiscoverShelvesV1(TimeProvider time)
        {
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverShelfV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // One local read batch retains the central access check without repeating it for each part.
            return await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var whole = await ctx.ReadWholeExternalWorkCatalogsAsync(ct);
                if (whole.Count == 0) return new BaseDataList<DiscoverShelfV1>([]);

                var scopes = await DiscoverQueries.ReadScopesAsync(ctx, Auth.ProfileId!.Value, ct);
                var shelves = scopes.Where(scope => (Data.ScopeSlug is null || scope.Slug == Data.ScopeSlug) && whole.Contains(DiscoverScopes.Namespace(scope)))
                    .SelectMany(scope => scope.Feeds.Where(feed => (Data.DiscoverFeedTypeIds is null || Data.DiscoverFeedTypeIds.Contains(feed))
                        && !DiscoverScopes.IsProviderOrdered(scope.MediaSubtypeId, feed, null)).Select(feed => (Scope: scope, Feed: feed))).ToArray();
                if (shelves.Length == 0) return new BaseDataList<DiscoverShelfV1>([]);

                var query = new ExternalWorkShelfQueryData([.. shelves.Select((shelf, index) => new ExternalWorkShelfData(index, DiscoverScopes.Namespace(shelf.Scope), shelf.Scope.MediaTypeId,
                    shelf.Scope.MediaSubtypeId, shelf.Feed))], Auth.ProfileId!.Value, DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime));
                var read = await ctx.ReadExternalWorkShelvesAsync(query, ct);
                var dubbed = await DiscoverQueries.ReadGermanDubsInBatchAsync(ctx, read.Select(row => (row.Namespace, row.WorkId, (int?)null)), ct);
                var rows = read.ToLookup(row => row.Shelf);
                return new BaseDataList<DiscoverShelfV1>([.. shelves.Select((shelf, index) => shelf.Scope.IsCatalog
                    ? new DiscoverShelfV1(shelf.Scope.Slug, shelf.Feed, [], [.. rows[index].Select(row => DiscoverQueries.CatalogItem(row, dubbed))])
                    : new DiscoverShelfV1(shelf.Scope.Slug, shelf.Feed, [.. rows[index].Select(row => DiscoverQueries.ToItem(shelf.Scope.MediaTypeId, row))], []))]);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
        }
    }

    // The profile's own rows, read from what the background job stored (RefreshDiscoverTasteV1): an indexed read, never a search of a catalog or a provider's list.
    // Before the job has run for the profile the answer is empty; titles watched or kept since the job ran are left out.
    [ServiceEndpoint("POST", "/api/v1/discover/taste")]
    public sealed class ReadDiscoverTasteV1 : UserService<DiscoverParametersV1, ReadDiscoverTasteDataV1>
    {
        private readonly TimeProvider _time;

        internal ReadDiscoverTasteV1(TimeProvider time)
        {
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverTasteShelfV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            return await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var profileId = Auth.ProfileId!.Value;
                var stored = (await ctx.ReadStoredTasteShelvesAsync(profileId, ct))
                    .Where(shelf => shelf.GenreRank == 0 || shelf.GenreRank >= ExternalWorkLogic.TypeGenreRank == Data.OfEachType).ToList();
                if (stored.Count == 0) return new BaseDataList<DiscoverTasteShelfV1>([]);
                var scopes = (await DiscoverQueries.ReadScopesAsync(ctx, profileId, ct)).Where(scope => Data.ScopeSlugs.Contains(scope.Slug)).ToList();
                var rows = stored.Select(shelf => (Shelf: shelf, Scope: scopes.FirstOrDefault(scope => scope.Slug == shelf.ScopeSlug)))
                    .Where(row => row.Scope is not null)
                    .OrderBy(row => row.Shelf.GenreRank).ThenBy(row => scopes.IndexOf(row.Scope!)).ToList();
                if (rows.Count == 0) return new BaseDataList<DiscoverTasteShelfV1>([]);

                var read = await ctx.ReadExternalWorkShelvesAsync(new ExternalWorkShelfQueryData([.. rows.Select((row, index) =>
                    new ExternalWorkShelfData(index, DiscoverScopes.Namespace(row.Scope!), row.Scope!.MediaTypeId, row.Scope.MediaSubtypeId)
                    {
                        Stored = true,
                        TasteScope = row.Shelf.ScopeSlug,
                        TasteRank = (short)row.Shelf.GenreRank
                    })], profileId, DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime)), ct);
                var dubbed = await DiscoverQueries.ReadGermanDubsInBatchAsync(ctx, read.Select(row => (row.Namespace, row.WorkId, (int?)null)), ct);
                var found = read.ToLookup(row => row.Shelf);
                return new BaseDataList<DiscoverTasteShelfV1>([.. rows.Select((row, index) =>
                {
                    Genre? genre = row.Shelf.GenreId == 0 ? null : (Genre)row.Shelf.GenreId;
                    return row.Scope!.IsCatalog
                        ? new DiscoverTasteShelfV1(genre, row.Scope.Slug, [], [.. found[index].Select(item => DiscoverQueries.CatalogItem(item, dubbed))])
                        : new DiscoverTasteShelfV1(genre, row.Scope.Slug, [.. found[index].Select(item => DiscoverQueries.ToItem(row.Scope.MediaTypeId, item))], []);
                })]);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
        }
    }

    // "Because you watched X" of the profile, the newest title first, read from what the background job stored (RefreshDiscoverTasteV1).
    [ServiceEndpoint("POST", "/api/v1/discover/seeds")]
    public sealed class ReadDiscoverSeedsV1 : UserService<DiscoverParametersV1, ReadDiscoverTasteDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverSeedV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            return await Context.ExecuteBatchAsync(async (ctx, ct) => new BaseDataList<DiscoverSeedV1>([.. await ctx.ReadStoredTasteSeedsAsync(Auth.ProfileId!.Value, Data.ScopeSlugs, ct)]),
                CancellationToken, mode: SqlAccessMode.ReadOnly);
        }
    }

    // Titles while typing, from what Discover keeps; without the Caching module there is nothing to suggest from.
    [ServiceEndpoint("POST", "/api/v1/discover/suggestions")]
    public sealed class SuggestDiscoverV1 : UserService<DiscoverParametersV1, SuggestDiscoverDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverSuggestionV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var text = Data.Query.Trim();
            if (text.Length < 2 || ExternalWorkLogic.SearchTerms(text) is not { } terms
                || !await Context.ExecuteBatchAsync((ctx, ct) => ctx.KeepsDiscoverListsAsync(ct), CancellationToken, mode: SqlAccessMode.ReadOnly))
            {
                return new BaseDataList<DiscoverSuggestionV1>([]);
            }

            var scopes = (await Context.ExecuteBatchAsync((ctx, ct) => DiscoverQueries.ReadScopesAsync(ctx, Auth.ProfileId!.Value, ct), CancellationToken, mode: SqlAccessMode.ReadOnly))
                .Where(scope => Data.ScopeSlug is null || scope.Slug == Data.ScopeSlug).ToArray();
            if (scopes.Length == 0) return new BaseDataList<DiscoverSuggestionV1>([]);

            var query = new ExternalWorkSuggestionQueryData([.. scopes.Select((scope, index) => new ExternalWorkShelfData(index, DiscoverScopes.Namespace(scope), scope.MediaTypeId,
                scope.MediaSubtypeId))], Auth.ProfileId!.Value, terms, text.ToLowerInvariant(), ExternalWorkLogic.TitlePrefix(text), ExternalWorkLogic.SuggestionsPerType);
            var rows = await Context.ExecuteBatchAsync((ctx, ct) => ctx.SuggestExternalWorksAsync(query, ct), CancellationToken, mode: SqlAccessMode.ReadOnly);
            return new BaseDataList<DiscoverSuggestionV1>([.. rows.Select(row => new DiscoverSuggestionV1(scopes[row.Shelf].Slug, row.Namespace, row.Value, row.Title, row.ReleaseYear,
                row.ImageUrl, row.WorkId, row.MediaStateTypeId, row.Genre, row.Rating))]);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/discover/catalog/search")]
    public sealed class SearchDiscoverCatalogV1 : UserService<DiscoverParametersV1, SearchDiscoverCatalogDataV1>
    {
        private readonly MetadataCatalog _catalog;

        internal SearchDiscoverCatalogV1(MetadataCatalog catalog)
        {
            _catalog = catalog;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverCatalogItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // Every result is kept as the Work it is.
            await DiscoverQueries.RequireCatalogTypeAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, Auth.ProfileId!.Value, CancellationToken);
            var language = Data.MediaSubtypeId == MediaSubtype.LightNovel ? await DiscoverQueries.ReadLanguageAsync(Context, Auth.ProfileId!.Value, CancellationToken) : null;
            var works = Data.MediaSubtypeId == MediaSubtype.Anime
                ? await MetadataCatalog.KeepAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, await _catalog.SearchAnimeAsync(Data.Query, CancellationToken), CancellationToken)
                : Data.MediaTypeId == MediaType.Series
                    ? await _catalog.SearchAndKeepSeriesAsync(Context, Data.MediaSubtypeId, Data.Query, CancellationToken)
                    : await MetadataCatalog.KeepAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId,
                        await _catalog.SearchAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, Data.Query, null, CancellationToken, language), CancellationToken);
            return await DiscoverQueries.CatalogItemsAsync(Context, works, Auth.ProfileId!.Value, CancellationToken);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/discover/catalog/feed")]
    public sealed class ReadDiscoverCatalogFeedV1 : UserService<DiscoverParametersV1, ReadDiscoverCatalogFeedDataV1>
    {
        private readonly MetadataCatalog _catalog;
        private readonly TimeProvider _time;

        internal ReadDiscoverCatalogFeedV1(MetadataCatalog catalog, TimeProvider time)
        {
            _catalog = catalog;
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DiscoverCatalogItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // The top 100 ends after its hundredth title.
            if (Data.DiscoverFeedTypeId == DiscoverFeedType.Top100 && Data.Page > DiscoverScopes.Top100Pages)
            {
                return new BaseDataList<DiscoverCatalogItemV1>([]);
            }

            // AniList orders its lists every way; another catalog only when Jularr holds it whole.
            var scope = DiscoverScopes.All.FirstOrDefault(scope => scope.MediaTypeId == Data.MediaTypeId && scope.MediaSubtypeId == Data.MediaSubtypeId);
            var sort = Data.DiscoverSortId == DiscoverScopes.OwnSort(Data.DiscoverFeedTypeId) ? null : Data.DiscoverSortId;
            if (sort is { } chosen && !(DiscoverScopes.IsAniList(Data.MediaSubtypeId) ? DiscoverScopes.AniListSorts : DiscoverScopes.LocalSorts).Contains(chosen))
            {
                throw new DataValidationException(nameof(ReadDiscoverCatalogFeedDataV1.DiscoverSortId), "unknown_catalog_value");
            }

            var cached = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await DiscoverQueries.RequireCatalogTypeInBatchAsync(ctx, Data.MediaTypeId, Data.MediaSubtypeId, Auth.ProfileId!.Value, ct);
                if (scope is not null && scope.Feeds.Contains(Data.DiscoverFeedTypeId) && !DiscoverScopes.IsProviderOrdered(Data.MediaSubtypeId, Data.DiscoverFeedTypeId, sort)
                    && (await ctx.ReadWholeExternalWorkCatalogsAsync(ct)).Contains(DiscoverScopes.Namespace(scope)))
                {
                    var shelf = new ExternalWorkShelfData(0, DiscoverScopes.Namespace(scope), Data.MediaTypeId, Data.MediaSubtypeId, Data.DiscoverFeedTypeId, sort);
                    var rows = await ctx.ReadExternalWorkShelvesAsync(new ExternalWorkShelfQueryData([shelf], Auth.ProfileId!.Value,
                        DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime), (Data.Page - 1) * ExternalWorkLogic.ShelfSize), ct);
                    return new BaseDataList<DiscoverCatalogItemV1>([.. await DiscoverQueries.CatalogItemsInBatchAsync(ctx, rows, ct)]);
                }
                if (sort is not null)
                {
                    return null;
                }
                var items = await _catalog.ReadCachedFeedInBatchAsync(ctx, Data.MediaTypeId, Data.MediaSubtypeId, Data.DiscoverFeedTypeId, Data.Page, ct);
                return items is null ? null : await DiscoverQueries.CatalogItemsInBatchAsync(ctx, items, Auth.ProfileId!.Value, ct);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
            if (cached is not null)
            {
                return cached;
            }

            // Open Library's trends have no other order.
            if (sort is not null && !DiscoverScopes.IsAniList(Data.MediaSubtypeId))
            {
                throw new DataValidationException(nameof(ReadDiscoverCatalogFeedDataV1.DiscoverSortId), "unknown_catalog_value");
            }

            var works = await _catalog.ReadFeedAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, Data.DiscoverFeedTypeId, Data.Page, sort, CancellationToken);
            return await DiscoverQueries.CatalogItemsAsync(Context, works, Auth.ProfileId!.Value, CancellationToken);
        }
    }

    internal static class DiscoverQueries
    {
        // The scopes of the profile's listed media types.
        public static async Task<IReadOnlyList<DiscoverScopeV1>> ReadScopesAsync(LogicContext context, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    category."Key",
                    category."MediaSubtypeId" IS NOT NULL AS "IsSubtype",
                    category."IsHidden"
                FROM
                    "ProfileMediaCategories" AS category
                WHERE
                    category."ProfileId" = @ProfileId
                    AND NOT category."IsHidden";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            var listed = (await context.ReadSql.ReadListAsync<ProfileMediaV1>(sql, ct)).Select(category => category.Key).ToHashSet(StringComparer.Ordinal);
            return [.. DiscoverScopes.All.Where(scope => listed.Contains(scope.MediaTypeId.ToString())
                && (scope.MediaSubtypeId is not { } subtype || listed.Contains(subtype.ToString())))];
        }

        // The language of the profile's interface, which names a linked web novel.
        public static Task<string?> ReadLanguageAsync(LogicContext context, long profileId, CancellationToken ct) =>
            context.ExecuteBatchAsync(async (ctx, token) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        lower(split_part(locale."Locale", '-', 1))
                    FROM
                        "Profiles" AS profile
                        JOIN "UiLocales" AS locale ON locale."Id" = profile."UiLocaleId"
                    WHERE
                        profile."Id" = @ProfileId;
                    """;
                sql.Parameters.Add(new ProfileParameters(profileId));
                return await ctx.ReadSql.ExecuteScalarAsync(sql, token) as string;
            }, ct, mode: SqlAccessMode.ReadOnly);

        public static DiscoverItemV1 ToItem(MediaType mediaType, ExternalWorkShelfItemData work) => new(mediaType, TmdbId(work.Namespace, work.Value), work.WorkId, work.Title,
            work.ReleaseYear, work.Overview, work.ImageUrl, work.BackdropUrl, work.MediaStateTypeId ?? MediaStateType.NotRequested, work.PlexUrl, work.Rating);

        // A card names TMDB's id only for a title of TMDB's catalog.
        private static int? TmdbId(string @namespace, string value) =>
            @namespace is "tmdb_movie" or "tmdb_tv" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

        // The cards of a catalog shelf's rows, each with whether it has a German dub.
        public static async Task<DiscoverCatalogItemV1[]> CatalogItemsInBatchAsync(LogicContext context, IReadOnlyList<ExternalWorkShelfItemData> rows, CancellationToken ct)
        {
            var dubbed = await ReadGermanDubsInBatchAsync(context, rows.Select(row => (row.Namespace, row.WorkId, (int?)null)), ct);
            return [.. rows.Select(row => CatalogItem(row, dubbed))];
        }

        public static DiscoverCatalogItemV1 CatalogItem(ExternalWorkShelfItemData work, IReadOnlySet<(long WorkId, int? SeasonNumber)> dubbed) => new(work.Namespace, work.Value, work.Title,
            work.ReleaseYear, work.Creator, work.WorkId, work.ImageUrl, work.Rating, work.MediaStateTypeId ?? MediaStateType.NotRequested, catalogFormatId: work.CatalogFormatId,
            hasGermanDub: dubbed.Contains((work.WorkId, null)));

        // Films and series are discovered through TMDB's lists, series as TheTVDB's; anime series and the other types through their catalogs.
        public static Task RequireCatalogTypeAsync(LogicContext context, MediaType mediaType, MediaSubtype? subtype, long profileId, CancellationToken ct) =>
            context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await RequireCatalogTypeInBatchAsync(ctx, mediaType, subtype, profileId, token);
                return true;
            }, ct, mode: SqlAccessMode.ReadOnly);

        public static async Task RequireCatalogTypeInBatchAsync(LogicContext context, MediaType mediaType, MediaSubtype? subtype, long profileId, CancellationToken ct)
        {
            var anime = mediaType == MediaType.Series && subtype == MediaSubtype.Anime;
            if (!DiscoverScopes.IsCatalog(mediaType, subtype))
            {
                throw new DataValidationException("MediaTypeId", "unknown_catalog_value");
            }

            if (!(await ReadTypesInBatchAsync(context, profileId, ct)).Usable.Contains(mediaType))
            {
                throw new KeyNotFoundException("The media type is not available.");
            }
            if (anime)
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        category."Key",
                        TRUE AS "IsSubtype",
                        category."IsHidden"
                    FROM
                        "ProfileMediaCategories" AS category
                    WHERE
                        category."ProfileId" = @ProfileId
                        AND category."MediaSubtypeId" = 1;
                    """;
                sql.Parameters.Add(new ProfileParameters(profileId));
                if ((await context.ReadSql.ReadListAsync<ProfileMediaV1>(sql, ct)).Count == 0)
                {
                    throw new KeyNotFoundException("The media type is not available.");
                }
            }
        }

        public static Task<(IReadOnlySet<MediaType> Usable, IReadOnlySet<MediaType> Listed)> ReadTypesAsync(LogicContext context, long profileId, CancellationToken ct) =>
            context.ExecuteBatchAsync((ctx, token) => ReadTypesInBatchAsync(ctx, profileId, token), ct, mode: SqlAccessMode.ReadOnly);

        public static async Task<(IReadOnlySet<MediaType> Usable, IReadOnlySet<MediaType> Listed)> ReadTypesInBatchAsync(LogicContext context, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    category."Key",
                    category."MediaSubtypeId" IS NOT NULL AS "IsSubtype",
                    category."IsHidden"
                FROM
                    "ProfileMediaCategories" AS category
                WHERE
                    category."ProfileId" = @ProfileId
                    AND category."MediaSubtypeId" IS NULL;
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            var categories = await context.ReadSql.ReadListAsync<ProfileMediaV1>(sql, ct);
            return (categories.Select(category => Enum.Parse<MediaType>(category.Key)).ToHashSet(),
                categories.Where(category => !category.IsHidden).Select(category => Enum.Parse<MediaType>(category.Key)).ToHashSet());
        }

        // The cards of the Works a list names, each with the profile's state of it.
        public static Task<BaseDataList<DiscoverItemV1>> ItemsAsync(LogicContext context, MediaType mediaType, IReadOnlyList<ExternalWorkData> works, long profileId, CancellationToken ct) =>
            context.ExecuteBatchAsync((ctx, token) => ItemsInBatchAsync(ctx, mediaType, works, profileId, token), ct, mode: SqlAccessMode.ReadOnly);

        public static async Task<BaseDataList<DiscoverItemV1>> ItemsInBatchAsync(LogicContext context, MediaType mediaType, IReadOnlyList<ExternalWorkData> works, long profileId, CancellationToken ct)
        {
            var ids = WorkIds(works);
            var states = await ReadStatesInBatchAsync(context, ids, profileId, ct);
            return new BaseDataList<DiscoverItemV1>([.. works.Select((work, index) =>
            {
                var state = states.GetValueOrDefault(ids[index]);
                return new DiscoverItemV1(mediaType, TmdbId(work.Namespace, work.Value), ids[index], work.Title, work.ReleaseYear, work.Overview, state?.PosterUrl ?? work.ImageUrl,
                    state?.BackdropUrl ?? work.BackdropUrl, state?.MediaStateTypeId ?? MediaStateType.NotRequested, state?.PlexUrl, work.Rating);
            })]);
        }

        public static Task<BaseDataList<DiscoverCatalogItemV1>> CatalogItemsAsync(LogicContext context, IReadOnlyList<ExternalWorkData> works, long profileId, CancellationToken ct) =>
            context.ExecuteBatchAsync((ctx, token) => CatalogItemsInBatchAsync(ctx, works, profileId, token), ct, mode: SqlAccessMode.ReadOnly);

        public static async Task<BaseDataList<DiscoverCatalogItemV1>> CatalogItemsInBatchAsync(LogicContext context, IReadOnlyList<ExternalWorkData> works, long profileId, CancellationToken ct)
        {
            var ids = WorkIds(works);
            var states = await ReadStatesInBatchAsync(context, ids, profileId, ct);
            var dubbed = await ReadGermanDubsInBatchAsync(context, works.Select((work, index) => (work.Namespace, ids[index], work.SeasonNumber)), ct);
            return new BaseDataList<DiscoverCatalogItemV1>([.. works.Select((work, index) =>
            {
                var state = states.GetValueOrDefault(ids[index]);
                return new DiscoverCatalogItemV1(work.Namespace, work.Value, work.Title, work.ReleaseYear, work.Creator, ids[index], state?.PosterUrl ?? work.ImageUrl, work.Rating,
                    state?.MediaStateTypeId ?? MediaStateType.NotRequested, work.SeasonNumber, state?.CatalogFormatId ?? work.CatalogFormatId, dubbed.Contains((ids[index], work.SeasonNumber)));
            })]);
        }

        // Which anime of a list (at their season) have a German dub; other catalogs are not looked up.
        public static async Task<HashSet<(long WorkId, int? SeasonNumber)>> ReadGermanDubsInBatchAsync(LogicContext context, IEnumerable<(string Namespace, long WorkId, int? SeasonNumber)> works,
            CancellationToken ct)
        {
            var anime = works.Where(work => work.Namespace is "anilist" or "tvdb").Select(work => new { work.WorkId, work.SeasonNumber }).Distinct().ToArray();
            if (anime.Length == 0)
            {
                return [];
            }

            var found = await context.ReadGermanDubWorksAsync(new AnimeDubLookupData(JsonSerializer.Serialize(anime)), ct);
            return [.. found.Select(work => (work.WorkId, work.SeasonNumber))];
        }

        // Every title of a kept or saved list is a Work.
        private static long[] WorkIds(IReadOnlyList<ExternalWorkData> works) =>
            [.. works.Select(work => work.WorkId ?? throw new InvalidOperationException("A Discover title is no Work."))];

        // The profile's state of the Works it may see, with the images Jularr keeps for them; the provider's own stay in use until then.
        // A kept list can hold more Works than one read takes (WorkFields.Ids): they are read a hundred at a time.
        private static async Task<IReadOnlyDictionary<long, DiscoverCardStateData>> ReadStatesInBatchAsync(LogicContext context, long[] workIds, long profileId, CancellationToken ct)
        {
            var states = new Dictionary<long, DiscoverCardStateData>();
            foreach (var page in workIds.Distinct().Chunk(StatesPerRead))
            {
                foreach (var (id, state) in await ReadStatePageInBatchAsync(context, page, profileId, ct)) states[id] = state;
            }

            return states;
        }

        private const int StatesPerRead = 100;

        private static async Task<IReadOnlyDictionary<long, DiscoverCardStateData>> ReadStatePageInBatchAsync(LogicContext context, long[] workIds, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    visible."WorkId",
                    state."MediaStateTypeId",
                    (
                        SELECT
                            'https://app.plex.tv/desktop/#!/server/' || provider."ExternalId" || '/details?key=%2Flibrary%2Fmetadata%2F' || plex."Value"
                        FROM
                            "WorkExternalIdentities" AS plex
                            JOIN "Providers" AS provider ON provider."Key" = 'plex' AND provider."IsEnabled" AND provider."ExternalId" IS NOT NULL
                        WHERE
                            plex."WorkId" = visible."WorkId"
                            AND plex."Namespace" = 'plex'
                        LIMIT 1
                    ) AS "PlexUrl",
                    (
                        SELECT
                            fact."Value"
                        FROM
                            "WorkMetadataFacts" AS fact
                        WHERE
                            fact."WorkId" = visible."WorkId"
                            AND fact."FactKey" = 'Poster'
                            AND fact."Value" LIKE '/api/v1/covers/%'
                        ORDER BY
                            fact."IsManual" DESC
                        LIMIT 1
                    ) AS "PosterUrl",
                    (
                        SELECT
                            fact."Value"
                        FROM
                            "WorkMetadataFacts" AS fact
                        WHERE
                            fact."WorkId" = visible."WorkId"
                            AND fact."FactKey" = 'Backdrop'
                            AND fact."Value" LIKE '/api/v1/covers/%'
                        ORDER BY
                            fact."IsManual" DESC
                        LIMIT 1
                    ) AS "BackdropUrl",
                    (SELECT work."CatalogFormatId" FROM "Works" AS work WHERE work."Id" = visible."WorkId") AS "CatalogFormatId"
                FROM
                    (
                        SELECT
                            scoped."WorkId"
                        FROM
                            "ProfileWorks" AS scoped
                        WHERE
                            scoped."ProfileId" = @ProfileId
                            AND scoped."WorkId" = ANY(@WorkIds)
                        OFFSET 0
                    ) AS visible
                    -- The state view lists every Work for every profile; it is read for the cards' Works only.
                    JOIN LATERAL (
                        SELECT
                            scoped."MediaStateTypeId"
                        FROM
                            "ProfileWorkStates" AS scoped
                        WHERE
                            scoped."ProfileId" = @ProfileId
                            AND scoped."WorkId" = visible."WorkId"
                        OFFSET 0
                    ) AS state ON TRUE;
                """;
            sql.Parameters.Add(new DiscoverWorksData([.. workIds.Distinct()]));
            sql.Parameters.Add(new ProfileParameters(profileId));
            return (await context.ReadSql.ReadListAsync<DiscoverCardStateData>(sql, ct)).ToDictionary(row => row.WorkId);
        }
    }
}
