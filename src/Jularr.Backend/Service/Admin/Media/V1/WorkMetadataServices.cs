using System.Globalization;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Common;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    [ServiceEndpoint("POST", "/api/v1/admin/metadata/search")]
    public sealed class SearchMetadataV1 : AdminService<SearchMetadataParametersV1, SearchMetadataDataV1>
    {
        private readonly MetadataCatalog _catalog;

        internal SearchMetadataV1(MetadataCatalog catalog)
        {
            _catalog = catalog;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<MetadataSearchResultV1>>()];
        protected override ModuleRequirement GetInstanceModules(SearchMetadataParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SearchMetadataParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            return new BaseDataList<MetadataSearchResultV1>(await _catalog.SearchAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, Data.Query, Data.ReleaseYear, CancellationToken));
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/works/metadata")]
    public sealed class ImportMetadataWorkV1 : AdminService<CreateWorkParametersV1, ImportMetadataWorkDataV1>
    {
        private readonly MetadataCatalog _catalog;
        private readonly AcquisitionSearchSignal _searchSignal;
        private bool _searchNow;

        internal ImportMetadataWorkV1(MetadataCatalog catalog, AcquisitionSearchSignal searchSignal)
        {
            _catalog = catalog;
            _searchSignal = searchSignal;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkDetailsV1>()];
        protected override ModuleRequirement GetInstanceModules(CreateWorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(CreateWorkParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var workId = await _catalog.ImportAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, Data.Namespace, Data.ExternalId, CancellationToken);
            if (Data.Monitor && Data.MediaTypeId != MediaType.Game)
            {
                // A new target is searched at once or waits a day for the feed and the scheduled searches; a title that is already monitored keeps its schedule.
                _searchNow = await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    var added = await ctx.EnsureWantedItemAsync(new WantedTakeoverData(workId, null, null, false), ct);
                    if (added && !Data.SearchNow) await ctx.DeferFirstWantedSearchAsync(workId, ct);
                    return added && Data.SearchNow;
                }, CancellationToken);
            }

            return await Context.ExecuteBatchAsync((ctx, ct) => WorkMetadataQueries.ReadWorkAsync(ctx, workId, ct), CancellationToken);
        }

        protected override void OnCommitted()
        {
            if (_searchNow) _searchSignal.RequestSearch();
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/works/{workId:long}/metadata")]
    public sealed class RefreshWorkMetadataV1 : AdminService<WorkParametersV1, NoData>
    {
        private readonly WorkMetadata _metadata;
        private readonly BookMetadata _books;
        private readonly AniListMetadata _aniList;
        private readonly MusicMetadata _music;
        private readonly GameMetadata _games;
        private readonly NarouMetadata _narou;

        internal RefreshWorkMetadataV1(WorkMetadata metadata, BookMetadata books, AniListMetadata aniList, MusicMetadata music, GameMetadata games, NarouMetadata narou)
        {
            _narou = narou;
            _metadata = metadata;
            _books = books;
            _aniList = aniList;
            _music = music;
            _games = games;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkDetailsV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            await RefreshAsync(Context, _metadata, _books, _aniList, _music, _games, _narou, Parameters.WorkId, CancellationToken);
            return await Context.ExecuteBatchAsync((ctx, ct) => WorkMetadataQueries.ReadWorkAsync(ctx, Parameters.WorkId, ct), CancellationToken);
        }

        // Only Works mapped to TMDB, TheTVDB, Open Library, AniList, MusicBrainz, IGDB or Narō can be refreshed; the mass editor does the same for each chosen title.
        internal static async Task RefreshAsync(LogicContext context, WorkMetadata metadata, BookMetadata books, AniListMetadata aniList, MusicMetadata music, GameMetadata games, NarouMetadata narou, long workId, CancellationToken ct)
        {
            var (work, identity) = await context.ExecuteBatchAsync(async (ctx, token) => (await WorkMetadataQueries.ReadWorkAsync(ctx, workId, token),
                await WorkMetadataQueries.ReadProviderIdentityAsync(ctx, workId, token)), ct);
            if (identity is null)
            {
                throw new DataValidationException(nameof(WorkParametersV1.WorkId), "unknown_reference");
            }

            if (identity.Namespace == BookMetadata.Namespace)
            {
                await books.ImportAsync(context, work.MediaSubtypeId, identity.Value, ct);
            }
            else if (identity.Namespace == NarouMetadata.Namespace)
            {
                // The Owner's provider switch decides here as it does for Discover: a switched-off Narō is not asked.
                if (!await NarouMetadata.IsEnabledAsync(context, ct)) throw new KeyNotFoundException("Narō is switched off.");
                await narou.ImportAsync(context, identity.Value, ct);
            }
            else if (identity.Namespace == AniListMetadata.Namespace)
            {
                await aniList.ImportAsync(context, identity.Value, ct);
            }
            else if (identity.Namespace == MusicMetadata.Namespace)
            {
                await music.ImportAsync(context, identity.Value, ct);
            }
            else if (identity.Namespace == GameMetadata.Namespace)
            {
                await games.ImportAsync(context, await games.ConnectAsync(context, ct), identity.Value, ct);
            }
            else if (work.MediaTypeId == MediaType.Series)
            {
                await metadata.ImportSeriesAsync(context, null, identity.Namespace, identity.Value, ct);
            }
            else
            {
                var connection = await metadata.ConnectAsync(context, ct);
                await metadata.ImportAsync(context, connection, work.MediaTypeId, null, int.Parse(identity.Value, CultureInfo.InvariantCulture), ct);
            }
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/works/{workId:long}/match")]
    public sealed class RematchWorkV1 : AdminService<WorkParametersV1, RematchWorkDataV1>
    {
        private readonly MetadataCatalog _catalog;

        private readonly CoverStore _covers;

        internal RematchWorkV1(MetadataCatalog catalog, CoverStore covers)
        {
            _catalog = catalog;
            _covers = covers;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkDetailsV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // The new entry is read from its catalog first: a catalog that is silent, not set up or does not know it leaves the title as it is.
            var (work, entry) = await ReadEntryAsync(Context, _catalog, Parameters.WorkId, Data, CancellationToken);

            // Then everything changes in one write: the old match goes, the entry is stored, and the units it does not have go unless they hold a file. A failure undoes it all.
            var saved = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var target = new WorkIdData(work.Id);
                // an album's songs move to the places of the new tracklist by their recording, before the old recordings are forgotten
                if (entry.Songs.Count > 0) await ctx.MoveToEditionAsync(target, entry.Songs, ct);
                await ctx.RematchWorkAsync(new WorkRematchData(work.Id, Data.Namespace, Data.ExternalId, Data.Title, Data.ReleaseYear, Data.Version), work.MediaTypeId, ct);
                await ctx.ClearUnitDetailsAsync(work.Id, entry.Units, ct);
                var workId = await entry.SaveAsync(ctx, ct);
                await ctx.DeleteUnitsNotInEntryAsync(workId, entry.Units, ct);
                return workId;
            }, CancellationToken);

            // The covers are kept locally; a cover that cannot be fetched never fails the change.
            await _covers.StoreAsync(Context, saved, CancellationToken);
            return await Context.ExecuteBatchAsync((ctx, ct) => WorkMetadataQueries.ReadWorkAsync(ctx, saved, ct), CancellationToken);
        }

        internal static async Task<(WorkDetailsV1 Work, MetadataEntry Entry)> ReadEntryAsync(LogicContext context, MetadataCatalog catalog, long workId, RematchWorkDataV1 data, CancellationToken ct)
        {
            var work = await context.ExecuteBatchAsync((ctx, token) => WorkMetadataQueries.ReadWorkAsync(ctx, workId, token), ct);
            if (!WorkMetadataLogic.CanRematch(work.MediaTypeId, data.Namespace))
            {
                throw new DataValidationException(nameof(data.Namespace), "unknown_catalog_value");
            }

            return (work, await catalog.ReadEntryAsync(context, work.MediaTypeId, work.MediaSubtypeId, data.Namespace, data.ExternalId, ct));
        }
    }

    // What a new match would delete, asked before it is chosen: the episodes, volumes or songs the entry does not have and that hold nothing. Nothing is changed.
    [ServiceEndpoint("POST", "/api/v1/admin/works/{workId:long}/match/plan")]
    public sealed class PlanRematchWorkV1 : AdminService<WorkParametersV1, RematchWorkDataV1>
    {
        private readonly MetadataCatalog _catalog;

        internal PlanRematchWorkV1(MetadataCatalog catalog)
        {
            _catalog = catalog;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<RematchLossV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // The preview reads no catalog; its made-up entry has the first season or the first volumes.
            var (workId, units, songs) = (Parameters.WorkId, MetadataPreview.Units, (IReadOnlyList<MusicSongData>)[]);
            if (!OutsideCalls.IsClosed)
            {
                var (_, entry) = await RematchWorkV1.ReadEntryAsync(Context, _catalog, Parameters.WorkId, Data, CancellationToken);
                (units, songs) = (entry.Units, entry.Songs);
            }

            return new BaseDataList<RematchLossV1>(await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadRematchLossAsync(workId, units, songs, ct), CancellationToken, mode: SqlAccessMode.ReadOnly));
        }
    }

    internal static class WorkMetadataQueries
    {
        public static Task<WorkDetailsV1> ReadWorkAsync(LogicContext ctx, long workId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id",
                    work."MediaTypeId",
                    work."MediaSubtypeId",
                    work."IsMediaSubtypeManual",
                    work."CanonicalTitle",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    work."Version",
                    (SELECT wanted."Id" FROM "WantedItems" AS wanted WHERE wanted."WorkId" = work."Id" ORDER BY wanted."IsAudiobook", wanted."Id" LIMIT 1) AS "WantedItemId",
                    franchise."Name" AS "FranchiseName",
                    work."FranchisePosition",
                    work."IsFranchiseManual"
                FROM
                    "Works" AS work
                    LEFT JOIN "Franchises" AS franchise ON franchise."Id" = work."FranchiseId"
                WHERE
                    work."Id" = @Id;
                """;
            sql.Parameters.Add(new WorkIdData(workId));
            return ctx.ReadSql.ReadRequiredAsync<WorkDetailsV1>(sql, ct);
        }

        // The catalog entries a Work can take its details from, on "identity" of its "work".
        public const string ProviderIdentityCondition =
            """
            (identity."Namespace" IN ('tmdb_movie', 'openlibrary', 'igdb')
                OR identity."Namespace" = 'musicbrainz' AND work."MediaTypeId" = 6
                OR identity."Namespace" IN ('tvdb', 'tmdb_tv', 'imdb') AND work."MediaTypeId" = 2
                OR identity."Namespace" = 'anilist' AND work."MediaTypeId" = 3
                OR identity."Namespace" = 'syosetu' AND work."MediaTypeId" = 3)
            """;

        // The identity a Work's details come from; a series is TheTVDB's and is found by its TMDB or IMDb id only while it holds no TheTVDB id.
        public static Task<WorkIdentityData?> ReadProviderIdentityAsync(LogicContext ctx, long workId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    identity."Namespace",
                    identity."Value",
                    identity."WorkId"
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "Works" AS work ON work."Id" = identity."WorkId"
                WHERE
                    identity."WorkId" = @Id
                    AND {{ProviderIdentityCondition}}
                ORDER BY
                    identity."Namespace" = 'anilist',
                    identity."Namespace" = 'imdb',
                    identity."Namespace" = 'tmdb_tv'
                LIMIT 1;
                """;
            sql.Parameters.Add(new WorkIdData(workId));
            return ctx.ReadSql.ReadOptionalAsync<WorkIdentityData>(sql, ct);
        }
    }
}
