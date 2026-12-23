using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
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

        // An album's songs; a number above 1000 is a song its edition no longer has.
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
                    AND unit."Number" <= 1000
                ORDER BY
                    unit."WorkId",
                    unit."Number";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<UnidentifiedSongData>(sql, ct);
        }

        // Puts all files of a row on the work, as a person's choice. Call inside one transaction: the row is taken whole or not at all.
        public static async Task AcceptUnidentifiedAsync(this LogicContext ctx, UnidentifiedGroup group, long workId, long? accountId, CancellationToken ct)
        {
            var ids = group.Files.Select(file => file.Id).ToArray();
            if (await ctx.LockUnassignedAsync(new AudiobookIdsData(ids), ct) != ids.Length)
            {
                throw new DataValidationException(nameof(UnidentifiedAcceptRowV1.StoredFileIds), "invalid_transition");
            }

            if (group.Kind == UnidentifiedKind.Audiobook)
            {
                await ctx.AcceptAudiobookAsync(group, workId, ct);
                foreach (var id in ids)
                {
                    await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.ManualImport, storedFileId: id, accountId: accountId), ct);
                }

                return;
            }

            // A file that fits no song joins the album alone and stays open for the scan, which reads its tags.
            var songs = await ctx.ReadUnidentifiedSongsAsync(new UnidentifiedWorkIdsData([workId]), ct);
            var bound = UnidentifiedMatching.MatchSongs(group.Files, songs);
            foreach (var file in group.Files)
            {
                int? song = bound.TryGetValue(file.RelativePath, out var number) ? number : null;
                await ctx.AssignStoredFileAsync(new StoredFileAssignmentData(file.Id, workId, null, song is null ? null : WorkUnitType.Track, song, null, null, song is not null), ct);
                if (song is not null)
                {
                    await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.ManualImport, storedFileId: file.Id, accountId: accountId), ct);
                }
            }
        }

        // The recordings are formed as the scan forms them, from the paths alone; the next scan reads their tags for narrators and language.
        private static async Task AcceptAudiobookAsync(this LogicContext ctx, UnidentifiedGroup group, long workId, CancellationToken ct)
        {
            var books = AudiobookFiles.Group([.. group.Files.Select(file => new AudiobookSourceFile(file.Id, file.RelativePath, null, null, null))]);
            foreach (var book in books)
            {
                var assetId = await ctx.SaveAudiobookAsync(AudiobookLogic.DataOf(book, workId, book.VolumeNumber), ct);
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    UPDATE
                        "MediaAssets"
                    SET
                        "IsProtected" = TRUE
                    WHERE
                        "Id" = @Id;

                    UPDATE
                        "StoredFiles"
                    SET
                        "TagsCheckedAt" = NULL
                    WHERE
                        "MediaAssetId" = @Id;
                    """;
                sql.Parameters.Add(new MediaAssetIdData(assetId));
                await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            }
        }

        // How many of the files are still here and without a work; they are held until the change is committed.
        private static async Task<int> LockUnassignedAsync(this LogicContext ctx, AudiobookIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."Id" = ANY(@Ids)
                    AND file."MediaAssetId" IS NULL
                    AND file."MissingSince" IS NULL
                ORDER BY
                    file."Id"
                FOR UPDATE;
                """;
            sql.Parameters.Add(data);
            return (await ctx.Sql.ReadListAsync<MediaAssetIdData>(sql, ct)).Count;
        }
    }
}

