using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.System.Operation.V1;

namespace Jularr.Backend.Logic.Library
{
    internal static class UnidentifiedLogic
    {
        // Every unassigned group with its suggestion, the sure ones first. All are judged, so that a level can be filtered and sorted.
        public static async Task<IReadOnlyList<(UnidentifiedGroup Group, UnidentifiedRowV1 Row)>> ReadUnidentifiedAsync(this LogicContext ctx, UnidentifiedKind? kind,
            Func<UnidentifiedGroup, bool>? wanted, CancellationToken ct)
        {
            var groups = UnidentifiedMatching.Group(await ctx.ReadUnidentifiedFilesAsync(ct))
                .Where(group => (kind is null || group.Kind == kind) && (wanted is null || wanted(group))).ToArray();
            if (groups.Length == 0)
            {
                return [];
            }

            var byWord = new Dictionary<string, List<UnidentifiedCandidate>>(StringComparer.OrdinalIgnoreCase);
            foreach (var work in (await ctx.ReadUnidentifiedWorksAsync(ct)).GroupBy(title => title.WorkId))
            {
                var candidate = new UnidentifiedCandidate(work.First(), [.. work.Select(title => BookWorkMatching.BookWords(title.Title)).Where(words => words.Count > 0)]);
                foreach (var word in candidate.Titles.SelectMany(words => words).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    (byWord.TryGetValue(word, out var list) ? list : byWord[word] = []).Add(candidate);
                }
            }

            var found = groups.Select(group => (Group: group, Hits: UnidentifiedMatching.Find(group, byWord))).ToArray();
            var albums = found.Where(item => item.Group.Kind == UnidentifiedKind.Music && item.Hits.Count > 0).Select(item => item.Hits[0].Candidate.Work.WorkId).Distinct().ToArray();
            var songs = (albums.Length == 0 ? [] : await ctx.ReadUnidentifiedSongsAsync(new UnidentifiedWorkIdsData(albums), ct)).ToLookup(song => song.WorkId);
            return [.. found.Select(item => (item.Group, Row: UnidentifiedMatching.Row(item.Group, item.Hits, songs)))
                .OrderBy(item => item.Row.Level)
                .ThenBy(item => item.Row.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Row.StoredFileIds[0])];
        }

        private static Task<IReadOnlyList<UnidentifiedFileData>> ReadUnidentifiedFilesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."LibraryRootId",
                    root."MediaTypeId",
                    root."MediaSubtypeId",
                    file."RelativePath",
                    file."DurationMs"
                FROM
                    "StoredFiles" AS file
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                WHERE
                    root."MediaTypeId" IN (3, 6)
                    AND file."MediaAssetId" IS NULL
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                ORDER BY
                    file."Id";
                """;
            return ctx.ReadSql.ReadListAsync<UnidentifiedFileData>(sql, ct);
        }

        // The books and albums of the library with every name they go by.
        private static Task<IReadOnlyList<UnidentifiedWorkData>> ReadUnidentifiedWorksAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                WITH work AS (
                    SELECT
                        work."Id" AS "WorkId",
                        work."MediaTypeId",
                        work."MediaSubtypeId",
                        work."CanonicalTitle",
                        creator."Creator",
                        {MusicQueueLogic.Cover("work.\"Id\"")} AS "CoverUrl"
                    FROM
                        "Works" AS work
                        LEFT JOIN "WorkCreators" AS creator ON creator."WorkId" = work."Id"
                    WHERE
                        work."MediaTypeId" IN (3, 6)
                )
                SELECT
                    work."WorkId",
                    work."MediaTypeId",
                    work."MediaSubtypeId",
                    work."CanonicalTitle" AS "Title",
                    work."CanonicalTitle",
                    work."Creator",
                    work."CoverUrl"
                FROM
                    work
                UNION
                SELECT
                    work."WorkId",
                    work."MediaTypeId",
                    work."MediaSubtypeId",
                    name."Title",
                    work."CanonicalTitle",
                    work."Creator",
                    work."CoverUrl"
                FROM
                    work
                    JOIN "WorkTitles" AS name ON name."WorkId" = work."WorkId";
                """;
            return ctx.ReadSql.ReadListAsync<UnidentifiedWorkData>(sql, ct);
        }

        public static Task<IReadOnlyList<UnidentifiedSongData>> ReadUnidentifiedSongsAsync(this LogicContext ctx, UnidentifiedWorkIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    unit."WorkId",
                    unit."Number"::integer AS "Number",
                    unit."DiscNumber"::integer AS "Disc",
                    unit."Title",
                    unit."DurationMs"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."WorkId" = ANY(@WorkIds)
                    AND unit."WorkUnitTypeId" = 5
                    AND unit."Number" = trunc(unit."Number")
                ORDER BY
                    unit."WorkId",
                    unit."Number";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<UnidentifiedSongData>(sql, ct);
        }
    }
}
