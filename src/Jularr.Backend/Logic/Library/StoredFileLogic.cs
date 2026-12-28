using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;

namespace Jularr.Backend.Logic.Library
{
    internal static class StoredFileLogic
    {
        // PostgreSQL keeps microseconds; compared times must match what was stored.
        public static DateTime StoredTime(DateTime value) => DateTime.UnixEpoch.AddTicks((value.Ticks - DateTime.UnixEpoch.Ticks) / 10 * 10);

        public static Task<int> UpsertStoredFilesAsync(this LogicContext ctx, StoredFileBatchData data, CancellationToken ct)
        {
            // Changed files lose their analysis and take the new release facts; unchanged ones keep theirs, also after a rename.
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "ReleaseName", "ReleaseGroup", "QualityKey", "Edition", "Revision", "ChosenAudioLanguages",
                        "ChosenSubtitleLanguages", "IsQualityChosen")
                SELECT
                    @LibraryRootId,
                    item."RelativePath",
                    item."SizeBytes",
                    item."ModifiedAt",
                    @SeenAt,
                    item."ReleaseName",
                    item."ReleaseGroup",
                    item."QualityKey",
                    item."Edition",
                    item."Revision",
                    item."ChosenAudioLanguages",
                    item."ChosenSubtitleLanguages",
                    coalesce(item."IsQualityChosen", FALSE)
                FROM
                    jsonb_to_recordset(@Files::jsonb) AS item("RelativePath" text, "SizeBytes" bigint, "ModifiedAt" timestamptz, "ReleaseName" text, "ReleaseGroup" text, "QualityKey" text,
                        "Edition" text, "Revision" smallint, "ChosenAudioLanguages" varchar(3)[], "ChosenSubtitleLanguages" varchar(3)[], "IsQualityChosen" boolean)
                ON CONFLICT ("LibraryRootId", "RelativePath") DO UPDATE
                SET
                    "SizeBytes" = EXCLUDED."SizeBytes",
                    "ModifiedAt" = EXCLUDED."ModifiedAt",
                    "LastSeenAt" = EXCLUDED."LastSeenAt",
                    "MissingSince" = NULL,
                    "ReleaseName" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" AND "StoredFiles"."ReleaseName" IS NOT NULL THEN "StoredFiles"."ReleaseName"
                        ELSE EXCLUDED."ReleaseName"
                    END,
                    "ReleaseGroup" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" AND "StoredFiles"."ReleaseName" IS NOT NULL THEN "StoredFiles"."ReleaseGroup"
                        ELSE EXCLUDED."ReleaseGroup"
                    END,
                    "QualityKey" = CASE
                        WHEN EXCLUDED."IsQualityChosen" THEN EXCLUDED."QualityKey"
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt"
                            AND ("StoredFiles"."ReleaseName" IS NOT NULL OR "StoredFiles"."IsQualityChosen" OR "StoredFiles"."AudioCheckedAt" IS NOT NULL) THEN "StoredFiles"."QualityKey"
                        ELSE EXCLUDED."QualityKey"
                    END,
                    "IsQualityChosen" = EXCLUDED."IsQualityChosen"
                        OR "StoredFiles"."IsQualityChosen" AND "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt",
                    "AudioCodec" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."AudioCodec"
                    END,
                    "AudioBitDepth" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."AudioBitDepth"
                    END,
                    "AudioSampleRate" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."AudioSampleRate"
                    END,
                    "AudioBitRate" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."AudioBitRate"
                    END,
                    "AudioCheckedAt" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."AudioCheckedAt"
                    END,
                    "Edition" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" AND "StoredFiles"."ReleaseName" IS NOT NULL THEN "StoredFiles"."Edition"
                        ELSE EXCLUDED."Edition"
                    END,
                    "Revision" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" AND "StoredFiles"."ReleaseName" IS NOT NULL THEN "StoredFiles"."Revision"
                        ELSE EXCLUDED."Revision"
                    END,
                    "ChosenAudioLanguages" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN COALESCE(EXCLUDED."ChosenAudioLanguages", "StoredFiles"."ChosenAudioLanguages")
                        ELSE EXCLUDED."ChosenAudioLanguages"
                    END,
                    "ChosenSubtitleLanguages" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN COALESCE(EXCLUDED."ChosenSubtitleLanguages", "StoredFiles"."ChosenSubtitleLanguages")
                        ELSE EXCLUDED."ChosenSubtitleLanguages"
                    END,
                    "ProbedAt" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."ProbedAt"
                    END,
                    "TagsCheckedAt" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."TagsCheckedAt"
                    END,
                    "PageCount" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."PageCount"
                    END,
                    "PagesCheckedAt" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."PagesCheckedAt"
                    END,
                    "Sha1" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."Sha1"
                    END,
                    "TrickplayFrames" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."TrickplayFrames"
                    END,
                    "TrickplayCheckedAt" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."TrickplayCheckedAt"
                    END,
                    "SubtitlesCheckedAt" = CASE
                        WHEN "StoredFiles"."SizeBytes" = EXCLUDED."SizeBytes" AND "StoredFiles"."ModifiedAt" = EXCLUDED."ModifiedAt" THEN "StoredFiles"."SubtitlesCheckedAt"
                    END;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<bool> HoldsPresentFilesAsync(this LogicContext ctx, long libraryRootId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."LibraryRootId" = @Id
                    AND file."MediaAssetId" IS NOT NULL
                    AND file."MissingSince" IS NULL
                LIMIT 1;
                """;
            sql.Parameters.Add(new LibraryRootIdData(libraryRootId));
            return await ctx.ReadSql.ReadOptionalAsync<StoredFileIdData>(sql, ct) is not null;
        }

        public static async Task CompleteStoredFileScanAsync(this LogicContext ctx, StoredFileBatchData data, CancellationToken ct)
        {
            // Unassigned files that vanished have no value.
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "StoredFiles" AS file
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."LastSeenAt" < @SeenAt
                    AND file."MediaAssetId" IS NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Assigned files stay visible as missing.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "MissingSince" = @SeenAt
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."LastSeenAt" < @SeenAt
                    AND file."MissingSince" IS NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<bool> RenameStoredFileAsync(this LogicContext ctx, LibraryRenameData data, CancellationToken ct)
        {
            // The file keeps its identity, analysis and progress under the new name; a running scan keeps the old one.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "RelativePath" = @TargetPath
                WHERE
                    file."Id" = @StoredFileId
                    AND file."RelativePath" = @RelativePath
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "StoredFiles" AS other
                        WHERE
                            other."LibraryRootId" = file."LibraryRootId"
                            AND other."RelativePath" = @TargetPath
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "Operations" AS scan
                        WHERE
                            scan."LibraryRootId" = file."LibraryRootId"
                            AND scan."OperationTypeId" = 1
                            AND scan."OperationStatusTypeId" IN (1, 2)
                    );
                """;
            sql.Parameters.Add(data);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 1;
        }

        public static async Task SaveTrickplayAsync(this LogicContext ctx, TrickplaySaveData data, CancellationToken ct)
        {
            // Frames of a file changed meanwhile are not kept; a failed attempt waits for a changed file.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "TrickplayFrames" = @TrickplayFrames,
                    "TrickplayCheckedAt" = now()
                WHERE
                    file."Id" = @Id
                    AND file."SizeBytes" = @SizeBytes
                    AND file."ModifiedAt" = @ModifiedAt;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Files with sheets that nobody played within the days, a pass at a time.
        public static async Task<IReadOnlyList<long>> ReadUnusedTrickplayAsync(this LogicContext ctx, TrickplayKeepData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."TrickplayFrames" IS NOT NULL
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "PlaybackSessions" AS session
                        WHERE
                            session."StoredFileId" = file."Id"
                            AND session."StartedAt" >= now() - make_interval(days => @KeepDays)
                    )
                ORDER BY
                    file."Id"
                LIMIT 100;
                """;
            sql.Parameters.Add(data);
            return [.. (await ctx.ReadSql.ReadListAsync<TrickplayUnusedData>(sql, ct)).Select(file => file.Id)];
        }

        // The sheets are gone: the files forget their frames and are looked at again when played.
        public static async Task ForgetTrickplayAsync(this LogicContext ctx, TrickplayForgetData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "TrickplayFrames" = NULL,
                    "TrickplayCheckedAt" = NULL
                WHERE
                    file."Id" = ANY(@Ids);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Looked at now; a file changed meanwhile is looked at again.
        public static async Task SaveSubtitlesCheckedAsync(this LogicContext ctx, SubtitleCheckData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "SubtitlesCheckedAt" = now()
                WHERE
                    file."Id" = @Id
                    AND file."SizeBytes" = @SizeBytes
                    AND file."ModifiedAt" = @ModifiedAt;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A fetched subtitle belongs to its video's asset at once.
        public static async Task SaveSubtitleFileAsync(this LogicContext ctx, SubtitleFileData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                VALUES
                    (@LibraryRootId, @RelativePath, @SizeBytes, @ModifiedAt, now(), @MediaAssetId)
                ON CONFLICT ("LibraryRootId", "RelativePath") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The pages of a comic archive; a file changed meanwhile is counted again by the next scan.
        public static async Task SaveStoredFilePagesAsync(this LogicContext ctx, StoredFilePagesData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "PageCount" = @PageCount,
                    "PagesCheckedAt" = now()
                WHERE
                    file."Id" = @Id
                    AND file."SizeBytes" = @SizeBytes
                    AND file."ModifiedAt" = @ModifiedAt;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SaveStoredFileProbeAsync(this LogicContext ctx, StoredFileProbeData data, CancellationToken ct)
        {
            // Ignore analyses of files changed meanwhile.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "ProbedAt" = @ProbedAt,
                    "Container" = @Container,
                    "DurationMs" = @DurationMs,
                    "BitRate" = @BitRate
                WHERE
                    file."Id" = @Id
                    AND file."SizeBytes" = @SizeBytes
                    AND file."ModifiedAt" = @ModifiedAt
                RETURNING
                    COALESCE(file."ChosenAudioLanguages", '{}')::text[] AS "ChosenAudioLanguages",
                    COALESCE(file."ChosenSubtitleLanguages", '{}')::text[] AS "ChosenSubtitleLanguages";
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<StoredFileChosenLanguagesData>(sql, ct) is not { } chosen)
            {
                return;
            }

            // What a person chose for the file outranks the languages its streams state.
            if (FileLanguageChoice.Read(nameof(StoredFileProbeData.Tracks), chosen.ChosenAudioLanguages, chosen.ChosenSubtitleLanguages) is { } choice)
            {
                data = data.WithTracks(FileLanguageChoice.ApplyToTracks(data.Tracks, choice));
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MediaTracks" AS track
                WHERE
                    track."StoredFileId" = @Id;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "Title", "Width", "Height", "Channels", "BitDepth", "DynamicRange", "Is3D", "IsDefault", "IsForced")
                SELECT
                    @Id,
                    track."StreamIndex",
                    track."MediaTrackTypeId",
                    track."Codec",
                    track."Language",
                    track."Title",
                    track."Width",
                    track."Height",
                    track."Channels",
                    track."BitDepth",
                    track."DynamicRange",
                    coalesce(track."Is3D", FALSE),
                    track."IsDefault",
                    track."IsForced"
                FROM
                    jsonb_to_recordset(@Tracks::jsonb) AS track("StreamIndex" integer, "MediaTrackTypeId" smallint, "Codec" text, "Language" text, "Title" text,
                        "Width" integer, "Height" integer, "Channels" integer, "BitDepth" integer, "DynamicRange" text, "Is3D" boolean, "IsDefault" boolean, "IsForced" boolean);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Chapters and the markers they and a sidecar file give.
            await ctx.SaveMediaFileMarkersAsync(data, ct);
        }

        // Their title was looked up once (audio: with its tags); a changed file starts over.
        public static Task<int> MarkTagsCheckedAsync(this LogicContext ctx, AudiobookIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles"
                SET
                    "TagsCheckedAt" = now()
                WHERE
                    "Id" = ANY(@Ids)
                    AND "TagsCheckedAt" IS NULL;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
