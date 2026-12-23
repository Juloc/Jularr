using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;

namespace Jularr.Backend.Logic.Library
{
    // The edition an album follows and what keeps its songs.
    internal static class MusicEditionLogic
    {
        // A song is kept for its files, likes, playlist entries, queue places, plays and listening state; the alias names a WorkUnits row.
        public static string HoldsSomething(string unit) =>
            "(" + string.Join(" OR ", new[] { "MediaAssetUnitCoverage", "MusicLikes", "MusicPlaylistSongs", "PlayQueueItems", "MusicPlays", "MediaProgress" }
                .Select(table => $"""EXISTS (SELECT 1 FROM "{table}" AS held WHERE held."WorkUnitId" = {unit}."Id")""")) + ")";

        // Songs beyond the edition, kept for what hangs on them, are numbered from here so that a later read of the edition never takes their number.
        public const int LeftOverNumber = 1000;

        public static Task<MusicAlbumHeadData?> ReadMusicAlbumHeadAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    work."CanonicalTitle" AS "Title",
                    work."ReleaseYear"::integer AS "Year",
                    {MusicQueueLogic.Artists("work.\"Id\"")} AS "Artists",
                    identity."Value" AS "ReleaseGroupId",
                    music."ReleaseId"
                FROM
                    "Works" AS work
                    LEFT JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id" AND identity."Namespace" = 'musicbrainz'
                    LEFT JOIN "MusicAlbums" AS music ON music."WorkId" = work."Id"
                WHERE
                    work."Id" = @Id
                    AND work."MediaTypeId" = 6
                LIMIT 1;
                """;
            sql.Parameters.Add(work);
            return ctx.ReadSql.ReadOptionalAsync<MusicAlbumHeadData>(sql, ct);
        }

        public static Task<IReadOnlyList<MusicUnitData>> ReadMusicUnitsAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    unit."Id",
                    unit."Number"::integer AS "Number",
                    unit."DiscNumber"::integer AS "Disc",
                    unit."Title",
                    unit."RecordingId",
                    unit."DurationMs",
                    {HoldsSomething("unit")} AS "IsHeld"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."WorkId" = @Id
                    AND unit."WorkUnitTypeId" = 5
                    AND unit."Number" = trunc(unit."Number")
                ORDER BY
                    unit."Number";
                """;
            sql.Parameters.Add(work);
            return ctx.ReadSql.ReadListAsync<MusicUnitData>(sql, ct);
        }

        // The audio files of the album that are here.
        public static Task<IReadOnlyList<MusicAlbumFileData>> ReadMusicAlbumFilesAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."LibraryRootId",
                    file."RelativePath",
                    file."SizeBytes",
                    file."DurationMs",
                    file."QualityKey",
                    file."BitRate",
                    asset."WorkUnitId",
                    NOT asset."IsProtected" AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "ActivityEvents" AS event
                        WHERE
                            event."StoredFileId" = file."Id"
                            AND event."ActivityEventTypeId" = 7
                    ) AS "IsFree"
                FROM
                    "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                WHERE
                    asset."WorkId" = @Id
                    AND asset."MediaAssetTypeId" = 2
                    AND NOT file."IsSubtitle"
                    AND file."MissingSince" IS NULL
                ORDER BY
                    file."RelativePath",
                    file."Id";
                """;
            sql.Parameters.Add(work);
            return ctx.ReadSql.ReadListAsync<MusicAlbumFileData>(sql, ct);
        }

        // Which song of the other edition each song is: by its recording, else by its title and a length within three seconds; the nearest place wins.
        public static IReadOnlyDictionary<long, int> MapEdition(IReadOnlyList<MusicUnitData> units, IReadOnlyList<MusicSongData> tracks)
        {
            var mapped = new Dictionary<long, int>();
            var taken = new HashSet<int>();
            Map((unit, track) => unit.RecordingId is not null && unit.RecordingId == track.RecordingId);
            Map((unit, track) => TitleMatcher.Key(unit.Title ?? "") is { Length: > 0 } key && key == TitleMatcher.Key(track.Title ?? "")
                && (unit.DurationMs is null || track.DurationMs is null || Math.Abs(unit.DurationMs.Value - track.DurationMs.Value) <= 3000));
            return mapped;

            void Map(Func<MusicUnitData, MusicSongData, bool> isSame)
            {
                foreach (var track in tracks.Where(track => !taken.Contains(track.Number)))
                {
                    if (units.Where(unit => !mapped.ContainsKey(unit.Id) && isSame(unit, track)).OrderBy(unit => Math.Abs(unit.Number - track.Number)).FirstOrDefault() is { } unit)
                    {
                        mapped[unit.Id] = track.Number;
                        taken.Add(track.Number);
                    }
                }
            }
        }

        // One change of an album's songs and files at a time.
        private static async Task LockAlbumAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id"
                FROM
                    "Works" AS work
                WHERE
                    work."Id" = @Id
                FOR UPDATE;
                """;
            sql.Parameters.Add(work);
            await ctx.ReadRequiredAsync<WorkIdData>(sql, ct);
        }

        // Moves an album's songs to the places of another edition before its tracklist is saved: songs in both keep their unit, those only here are removed when
        // nothing hangs on them and else numbered behind the edition. Returns the removed count and the kept songs.
        public static async Task<(int Removed, IReadOnlyList<MusicUnitData> Kept)> MoveToEditionAsync(this LogicContext ctx, WorkIdData work, IReadOnlyList<MusicSongData> tracks,
            CancellationToken ct)
        {
            await ctx.LockAlbumAsync(work, ct);

            var units = await ctx.ReadMusicUnitsAsync(work, ct);
            var mapped = MapEdition(units, tracks);
            var only = units.Where(unit => !mapped.ContainsKey(unit.Id)).ToArray();
            var kept = only.Where(unit => unit.IsHeld).ToArray();
            var removed = only.Where(unit => !unit.IsHeld).ToArray();
            var lastDisc = tracks.Max(track => track.Disc ?? 1);
            var places = units.Where(unit => mapped.ContainsKey(unit.Id))
                .Select(unit => new { unit.Id, Number = mapped[unit.Id], Disc = tracks.First(track => track.Number == mapped[unit.Id]).Disc ?? 1 })
                .Concat(kept.Select((unit, index) => new { unit.Id, Number = LeftOverNumber + 1 + index, Disc = lastDisc }));

            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."WorkId" = @Id
                    AND unit."Id" IN (SELECT item."Id" FROM jsonb_to_recordset(@Units::jsonb) AS item ("Id" bigint));
                """;
            sql.Parameters.Add(new MusicUnitRowsData(work.Id, JsonSerializer.Serialize(removed.Select(unit => new { unit.Id }))));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Numbers are unique per album: all move aside first.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkUnits"
                SET
                    "Number" = "Number" + 100000
                WHERE
                    "WorkId" = @Id
                    AND "WorkUnitTypeId" = 5
                    AND "Number" = trunc("Number");

                UPDATE
                    "WorkUnits" AS unit
                SET
                    "Number" = item."Number",
                    "DiscNumber" = item."Disc"
                FROM
                    jsonb_to_recordset(@Units::jsonb) AS item ("Id" bigint, "Number" integer, "Disc" integer)
                WHERE
                    unit."WorkId" = @Id
                    AND unit."Id" = item."Id";
                """;
            sql.Parameters.Add(new MusicUnitRowsData(work.Id, JsonSerializer.Serialize(places)));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return (removed.Length, kept);
        }

        // Puts a file of the album on a song, or takes the song's file off with no file. What was there stays with the album as a loose file; a person's
        // choice is kept from the matching of scans and imports.
        public static async Task SetSongFileAsync(this LogicContext ctx, WorkIdData work, long workUnitId, long? storedFileId, long? accountId, CancellationToken ct)
        {
            await ctx.LockAlbumAsync(work, ct);
            var unit = (await ctx.ReadMusicUnitsAsync(work, ct)).FirstOrDefault(entry => entry.Id == workUnitId)
                ?? throw new KeyNotFoundException("This album has no such song.");
            var files = await ctx.ReadMusicAlbumFilesAsync(work, ct);
            var chosen = storedFileId is null ? null : files.FirstOrDefault(file => file.Id == storedFileId)
                ?? throw new DataValidationException(nameof(StoredFileParameters.StoredFileId), "unknown_reference");
            foreach (var file in files.Where(file => file.WorkUnitId == unit.Id && file.Id != chosen?.Id))
            {
                await MoveAsync(file.Id, null);
            }

            if (chosen is not null && chosen.WorkUnitId != unit.Id)
            {
                await MoveAsync(chosen.Id, unit.Number);
            }

            await ctx.RequestLibraryRenamePlanAsync(ct);

            async Task MoveAsync(long fileId, int? number)
            {
                await ctx.UnassignStoredFileAsync(new StoredFileParameters(fileId), ct);
                await ctx.AssignStoredFileAsync(new StoredFileAssignmentData(fileId, work.Id, null, number is null ? null : WorkUnitType.Track, number, null, null, true), ct);
                await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.ManualImport, storedFileId: fileId, accountId: accountId), ct);
            }
        }

        // The stored edition of the album MusicBrainz names; none for an album not here yet or read before editions were kept.
        public static Task<MusicReleaseData?> ReadMusicReleaseAsync(this LogicContext ctx, MusicAlbumLookupData lookup, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    music."ReleaseId",
                    music."WorkId"
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "MusicAlbums" AS music ON music."WorkId" = identity."WorkId"
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = ANY(@ExternalIds)
                    AND music."ReleaseId" IS NOT NULL
                LIMIT 1;
                """;
            sql.Parameters.Add(lookup);
            return ctx.ReadSql.ReadOptionalAsync<MusicReleaseData>(sql, ct);
        }
    }
}
