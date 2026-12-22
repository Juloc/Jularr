using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Listening.V1
{
    // Every audiobook the profile's library shows. No read touches the storage.
    [ServiceEndpoint("GET", "/api/v1/audiobooks")]
    public sealed class ReadAudiobookListV1 : UserService<ReadAudiobookListParametersV1>
    {
        // A finished audiobook that got a new part is unfinished again, as in AudiobookTimeline.HasGrown.
        private static readonly string Grown = FormattableString.Invariant($"""coalesce(parts."KnownMs" > place."PositionMs" + {AudiobookTimeline.MarginMs}, FALSE)""");
        private static readonly string Finished = $"""(coalesce(place."IsCompleted", FALSE) AND NOT {Grown})""";
        private static readonly string Started = $"""(coalesce(place."PositionMs" > 0, FALSE) AND NOT {Finished})""";

        private const string Authors =
            """
            SELECT person."Name" FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId"
            WHERE credit."WorkId" = asset."WorkId" AND credit."WorkUnitId" IS NULL AND credit."WorkEditionId" IS NULL AND credit."PersonRoleId" = 7
            """;

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<AudiobookListItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadAudiobookListParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(ReadAudiobookListParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadAudiobookListParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var query = Parameters.Query?.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var sql = AudiobookReadLogic.Statement(new AudiobookQueryData(Auth.ProfileId!.Value),
                $"""
                NOT visible."IsHidden"
                AND (@KindId::smallint IS NULL OR edition."EditionFormatId" = @KindId)
                AND (@LanguageCode::text IS NULL OR edition."LanguageCode" = @LanguageCode)
                AND (@SeriesId::bigint IS NULL OR work."FranchiseId" = @SeriesId)
                AND (@NarratorId::bigint IS NULL OR EXISTS (
                    SELECT 1 FROM "WorkPeople" AS credit WHERE credit."WorkEditionId" = version."WorkEditionId" AND credit."PersonRoleId" = 11 AND credit."PersonId" = @NarratorId))
                AND (@QueryText::text IS NULL
                    OR coalesce(edition."Title", visible."Title") ILIKE '%' || @QueryText || '%'
                    OR EXISTS ({Authors} AND person."Name" ILIKE '%' || @QueryText || '%')
                    OR EXISTS (SELECT 1 FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId"
                        WHERE credit."WorkEditionId" = version."WorkEditionId" AND credit."PersonRoleId" = 11 AND person."Name" ILIKE '%' || @QueryText || '%'))
                AND (@StateId::smallint IS NULL
                    OR @StateId = 1 AND NOT {Started} AND NOT {Finished}
                    OR @StateId = 2 AND {Started}
                    OR @StateId = 3 AND {Finished})
                """,
                $"""
                CASE WHEN @SortId = 1 THEN asset."CreatedAt" END DESC,
                CASE WHEN @SortId = 3 THEN ({Authors} ORDER BY credit."Position" LIMIT 1) END NULLS LAST,
                CASE WHEN @SortId = 4 THEN place."UpdatedAt" END DESC NULLS LAST,
                coalesce(edition."Title", visible."Title"),
                unit."Number" NULLS FIRST,
                asset."Id"
                LIMIT @PageSize
                OFFSET @Offset
                """);
            sql.Parameters.Add(new AudiobookListData(Parameters.Kind, query, Parameters.NarratorId, Parameters.SeriesId, Parameters.Language, Parameters.State, Parameters.Sort));
            sql.Page = Page;
            var rows = (await Context.ReadSql.ReadPageAsync<AudiobookRowData>(sql, CancellationToken)).Items;
            var audiobooks = await Context.ReadAudiobooksAsync(rows, CancellationToken);

            sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    asset."Id" AS "MediaAssetId",
                    ARRAY({Authors} ORDER BY credit."Position")::text[] AS "Authors",
                    work."FranchiseId" AS "SeriesId",
                    franchise."Name" AS "SeriesName",
                    work."FranchisePosition" AS "SeriesPosition",
                    asset."CreatedAt" AS "AddedAt"
                FROM
                    "MediaAssets" AS asset
                    JOIN "Works" AS work ON work."Id" = asset."WorkId"
                    LEFT JOIN "Franchises" AS franchise ON franchise."Id" = work."FranchiseId"
                WHERE
                    asset."Id" = ANY(@Ids);
                """;
            sql.Parameters.Add(new AudiobookIdsData([.. rows.Select(row => row.MediaAssetId)]));
            var facts = (await Context.ReadSql.ReadListAsync<AudiobookFactsRowData>(sql, CancellationToken)).ToDictionary(fact => fact.MediaAssetId);

            // An asset deleted between the reads is left out.
            return new PageResult<AudiobookListItemV1>([.. rows.Zip(audiobooks).Where(pair => facts.ContainsKey(pair.First.MediaAssetId)).Select(pair =>
            {
                var (row, audiobook) = pair;
                var fact = facts[row.MediaAssetId];
                return new AudiobookListItemV1(row.MediaAssetId, row.WorkId, audiobook.Title, audiobook.VolumeNumber, fact.Authors, audiobook.Narrators, audiobook.LanguageCode, audiobook.Format,
                    fact.SeriesId, fact.SeriesName, fact.SeriesPosition, audiobook.TotalDurationMs, audiobook.CoverUrl, fact.AddedAt, audiobook.PositionMs, audiobook.IsCompleted, audiobook.UpdatedAt);
            })], Page);
        }
    }

    // The narrators of the audiobooks the profile's library shows, by name; the cover is that of the latest one.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/narrators")]
    public sealed class ReadAudiobookNarratorsV1 : UserService<ReadAudiobookGroupsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<AudiobookGroupV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadAudiobookGroupsParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(ReadAudiobookGroupsParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadAudiobookGroupsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override Task<IServiceOutput> OnRead() => ReadGroupsAsync(Context, Auth.ProfileId!.Value, Page,
            """
            SELECT DISTINCT
                person."Id",
                person."Name",
                books."MediaAssetId",
                -books."MediaAssetId" AS "Rank"
            FROM
                books
                JOIN "WorkPeople" AS credit ON credit."WorkEditionId" = books."WorkEditionId" AND credit."PersonRoleId" = 11
                JOIN "People" AS person ON person."Id" = credit."PersonId"
            """, CancellationToken);

        // "members" names every audiobook of every group; the cover is that of the member with the lowest rank.
        internal static async Task<IServiceOutput> ReadGroupsAsync(LogicContext context, long profileId, PageRequest page, string members, CancellationToken ct)
        {
            var sql = AudiobookReadLogic.Statement(new AudiobookQueryData(profileId), """NOT visible."IsHidden" """, """asset."Id" """);
            sql.Statement =
                $"""
                WITH books AS MATERIALIZED (
                    {sql.Statement}
                ), members AS MATERIALIZED (
                    {members}
                ), grouped AS (
                    SELECT
                        members."Id",
                        members."Name",
                        count(*)::integer AS "Number",
                        (array_agg(members."MediaAssetId" ORDER BY members."Rank"))[1] AS "CoverAssetId"
                    FROM
                        members
                    GROUP BY
                        members."Id",
                        members."Name"
                    ORDER BY
                        members."Name",
                        members."Id"
                    LIMIT @PageSize
                    OFFSET @Offset
                )
                SELECT
                    grouped.*,
                    books."FirstFileId",
                    books."FirstSizeBytes",
                    books."FirstModifiedAt"
                FROM
                    grouped
                    JOIN books ON books."MediaAssetId" = grouped."CoverAssetId"
                ORDER BY
                    grouped."Name",
                    grouped."Id";
                """;
            sql.Page = page;
            var rows = (await context.ReadSql.ReadPageAsync<AudiobookGroupRowData>(sql, ct)).Items;
            return new PageResult<AudiobookGroupV1>([.. rows.Select(row => new AudiobookGroupV1(row.Id, row.Name, row.Number,
                AudiobookReadLogic.CoverUrl(row.CoverAssetId, row.FirstFileId, row.FirstSizeBytes, row.FirstModifiedAt)))], page);
        }
    }

    // The series with audiobooks, by name; the cover is that of the first place in the series.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/series")]
    public sealed class ReadAudiobookSeriesV1 : UserService<ReadAudiobookGroupsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<AudiobookGroupV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadAudiobookGroupsParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(ReadAudiobookGroupsParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadAudiobookGroupsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override Task<IServiceOutput> OnRead() => ReadAudiobookNarratorsV1.ReadGroupsAsync(Context, Auth.ProfileId!.Value, Page,
            """
            SELECT
                franchise."Id",
                franchise."Name",
                books."MediaAssetId",
                row_number() OVER (ORDER BY work."FranchisePosition" NULLS LAST, books."VolumeNumber" NULLS FIRST, books."MediaAssetId") AS "Rank"
            FROM
                books
                JOIN "Works" AS work ON work."Id" = books."WorkId"
                JOIN "Franchises" AS franchise ON franchise."Id" = work."FranchiseId"
            """, CancellationToken);
    }
}
