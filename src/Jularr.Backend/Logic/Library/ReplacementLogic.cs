using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Storage;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Logic.Library
{
    // An import replaces the earlier file of a film, episode, track or volume, as Sonarr does, unless several releases are kept.
    internal static partial class ReplacementLogic
    {
        public static Task<ReplacementSettingsData> ReadReplacementSettingsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    settings."KeepsReleases",
                    settings."RecycleModeId",
                    settings."RecycleStorageMountId",
                    mount."IsReadOnly",
                    settings."RecyclePath",
                    settings."RecycleDays",
                    settings."UnmonitorsDeletedUnits"
                FROM
                    "InstanceSettings" AS settings
                    LEFT JOIN "StorageMounts" AS mount ON mount."Id" = settings."RecycleStorageMountId"
                WHERE
                    settings."Id" = 1
                FOR SHARE OF
                    settings;
                """;
            return ctx.ReadRequiredAsync<ReplacementSettingsData>(sql, ct);
        }

        public static async Task SaveReplacementSettingsAsync(this LogicContext ctx, ReplacementSettingsSaveData input, CancellationToken ct)
        {
            if (input.RecycleModeId == RecycleMode.OwnFolder && (input.RecycleStorageMountId is null || input.RecyclePath is null))
            {
                throw new DataValidationException(nameof(input.RecyclePath), "required");
            }

            // Only the own folder names a place; the other modes forget it.
            var data = input.RecycleModeId == RecycleMode.OwnFolder ? input
                : new ReplacementSettingsSaveData(input.KeepsReleases, input.RecycleModeId, null, null, input.RecycleDays, input.Version, input.UnmonitorsDeletedUnits);

            // The settings row stays locked, so a pattern edit waits and sees the new choice.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "InstanceSettings" AS settings
                SET
                    "KeepsReleases" = @KeepsReleases,
                    "RecycleModeId" = @RecycleModeId,
                    "RecycleStorageMountId" = @RecycleStorageMountId,
                    "RecyclePath" = @RecyclePath,
                    "RecycleDays" = @RecycleDays,
                    "UnmonitorsDeletedUnits" = @UnmonitorsDeletedUnits,
                    "Version" = settings."Version" + 1
                WHERE
                    settings."Id" = 1
                    AND settings."Version" = @Version;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.Version), "invalid_transition");
            }

            // Several releases of one film or episode need names that tell them apart.
            if (data.KeepsReleases && (await ctx.ReadNamingPatternsAsync(ct)).VideoPatterns.Any(pattern => !NamingPattern.Distinguishes(pattern)))
            {
                throw new DataValidationException(nameof(data.KeepsReleases), "naming_needs_release_token");
            }

            // The folder lies on a writable connection, outside every library, so no scan takes it for media.
            if (data.RecycleStorageMountId is not null)
            {
                var folder = new SqlStatement();
                folder.Statement =
                    """
                    SELECT
                        mount."Id"
                    FROM
                        "StorageMounts" AS mount
                    WHERE
                        mount."Id" = @RecycleStorageMountId
                        AND NOT mount."IsReadOnly"
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "LibraryRoots" AS root
                            WHERE
                                root."StorageMountId" = mount."Id"
                                AND (
                                    root."RelativePath" = @RecyclePath
                                    OR starts_with(@RecyclePath, root."RelativePath" || '/')
                                    OR starts_with(root."RelativePath", @RecyclePath || '/')
                                    OR root."RelativePath" = ''
                                )
                        );
                    """;
                folder.Parameters.Add(data);
                _ = await ctx.ReadOptionalAsync<StorageMountIdData>(folder, ct) ?? throw new DataValidationException(nameof(data.RecyclePath), "invalid_value");
            }
        }

        public static Task<IReadOnlyList<ReplacedFileData>> ReadReplacedFilesAsync(this LogicContext ctx, ReplacingAssetsData data, CancellationToken ct)
        {
            // Files of the other versions on writable libraries; protected versions only go on an administrator's confirmation.
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    replacing."Id" AS "NewMediaAssetId",
                    file."Id" AS "StoredFileId",
                    mount."Id" AS "StorageMountId",
                    root."RelativePath" AS "RootPath",
                    file."RelativePath",
                    earlierMedia."QualityKey" AS "EarlierQualityKey",
                    earlierMedia."Revision" AS "EarlierRevision",
                    replacingMedia."QualityKey" AS "NewQualityKey",
                    replacingMedia."Revision" AS "NewRevision",
                    earlierFacts."LanguageEvidence"::text AS "EarlierEvidence",
                    newFacts."LanguageEvidence"::text AS "NewEvidence",
                    earlierTracks."Files" AS "EarlierTracks",
                    newTracks."Files" AS "NewTracks"
                FROM
                    "MediaAssets" AS replacing
                    JOIN "MediaAssetSiblings" AS sibling ON sibling."MediaAssetId" = replacing."Id"
                    JOIN "MediaAssets" AS earlier ON earlier."Id" = sibling."SiblingMediaAssetId" AND earlier."Id" <> ALL (@MediaAssetIds)
                    JOIN LATERAL (
                        SELECT
                            main."Id",
                            main."QualityKey",
                            main."Revision"
                        FROM
                            "StoredFiles" AS main
                        WHERE
                            main."MediaAssetId" = earlier."Id"
                            AND NOT main."IsSubtitle"
                        ORDER BY
                            main."Id"
                        LIMIT 1
                    ) AS earlierMedia ON TRUE
                    JOIN LATERAL (
                        SELECT
                            main."Id",
                            main."QualityKey",
                            main."Revision"
                        FROM
                            "StoredFiles" AS main
                        WHERE
                            main."MediaAssetId" = replacing."Id"
                            AND NOT main."IsSubtitle"
                        ORDER BY
                            main."Id"
                        LIMIT 1
                    ) AS replacingMedia ON TRUE
                    LEFT JOIN LATERAL (
                        {{TracksSql("earlier")}}
                    ) AS earlierTracks ON TRUE
                    LEFT JOIN LATERAL (
                        {{TracksSql("replacing")}}
                    ) AS newTracks ON TRUE
                    LEFT JOIN "StoredFileFormatEvidence" AS earlierFacts ON earlierFacts."StoredFileId" = earlierMedia."Id"
                    LEFT JOIN "StoredFileFormatEvidence" AS newFacts ON newFacts."StoredFileId" = replacingMedia."Id"
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = earlier."Id"
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                WHERE
                    replacing."Id" = ANY (@MediaAssetIds)
                    AND file."MissingSince" IS NULL
                    AND NOT mount."IsReadOnly"
                    AND (@IsConfirmed OR NOT earlier."IsProtected")
                    -- A file with several episodes never goes for one that holds fewer of them, not even on an administrator's choice.
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssetUnitCoverage" AS held
                        WHERE
                            held."MediaAssetId" = earlier."Id"
                            AND NOT EXISTS (
                                SELECT
                                    1
                                FROM
                                    "MediaAssetUnitCoverage" AS covered
                                WHERE
                                    covered."MediaAssetId" = replacing."Id"
                                    AND covered."WorkUnitId" = held."WorkUnitId"
                            )
                    )
                    -- A later import that still waits for its own comparison is not an earlier version.
                    AND (@IsConfirmed OR earlier."Id" < replacing."Id" OR NOT EXISTS (SELECT 1 FROM "PendingReplacements" AS waiting WHERE waiting."MediaAssetId" = earlier."Id"))
                ORDER BY
                    file."Id";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<ReplacedFileData>(sql, ct);
        }

        // The files of one asset with what was read of their tracks (a track without a language as null), where each lies, what recorded it and the episodes the asset covers.
        // MainAudio leaves out commentary and audio description.
        private static string TracksSql(string asset) =>
            $"""
            SELECT
                jsonb_agg(jsonb_build_object('RelativePath', heard."RelativePath", 'IsSubtitle', heard."IsSubtitle", 'IsProbed', heard."ProbedAt" IS NOT NULL,
                    'Audio', coalesce((SELECT jsonb_agg(track."Language") FROM "MediaTracks" AS track WHERE track."StoredFileId" = heard."Id" AND track."MediaTrackTypeId" = 2), '[]'),
                    'MainAudio', coalesce((SELECT jsonb_agg(track."Language") FROM "MediaTracks" AS track WHERE track."StoredFileId" = heard."Id" AND track."MediaTrackTypeId" = 2
                        AND coalesce(track."Title", '') !~* '(commentary|kommentar|audio[ ._-]?description|descriptive|hörfassung|audiodeskription)'), '[]'),
                    'Pixels', (SELECT max(track."Width"::bigint * track."Height") FROM "MediaTracks" AS track WHERE track."StoredFileId" = heard."Id" AND track."MediaTrackTypeId" = 1),
                    'Subtitles', heard."SubtitleLanguageCodes",
                    'SubtitleTracks', coalesce((SELECT jsonb_agg(track."Language") FROM "MediaTracks" AS track WHERE track."StoredFileId" = heard."Id" AND track."MediaTrackTypeId" = 3 AND NOT track."IsForced"), '[]'),
                    'SizeBytes', heard."SizeBytes", 'DurationMs', heard."DurationMs", 'Release', heard."ReleaseName",
                    'StorageMountId', place."StorageMountId", 'RootPath', place."RelativePath",
                    'Imports', coalesce((SELECT jsonb_agg(jsonb_build_object('At', event."OccurredAt", 'ReleaseId', event."AcquisitionReleaseId"))
                        FROM "ActivityEvents" AS event WHERE event."StoredFileId" = heard."Id" AND event."ActivityEventTypeId" IN (3, 7)), '[]'),
                    'Units', coalesce((SELECT jsonb_agg(jsonb_build_object('Season', season."Number", 'Number', unit."Number"))
                        FROM "MediaAssetUnitCoverage" AS coverage
                            JOIN "WorkUnits" AS unit ON unit."Id" = coverage."WorkUnitId"
                            LEFT JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId"
                        WHERE coverage."MediaAssetId" = heard."MediaAssetId"), '[]')))::text AS "Files"
            FROM
                "StoredFiles" AS heard
                JOIN "LibraryRoots" AS place ON place."Id" = heard."LibraryRootId"
            WHERE
                heard."MediaAssetId" = {asset}."Id"
                AND heard."MissingSince" IS NULL
            """;

        // For a video a pack brought: each of its files beside each present version that shares an episode with it. The pack's file is the earlier one here and the present
        // version the one that would take its place; a version that still waits for its own comparison is no present one.
        public static Task<IReadOnlyList<ReplacedFileData>> ReadPresentBesideAsync(this LogicContext ctx, MediaAssetIdData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    present."Id" AS "NewMediaAssetId",
                    file."Id" AS "StoredFileId",
                    mount."Id" AS "StorageMountId",
                    root."RelativePath" AS "RootPath",
                    file."RelativePath",
                    broughtMedia."QualityKey" AS "EarlierQualityKey",
                    broughtMedia."Revision" AS "EarlierRevision",
                    presentMedia."QualityKey" AS "NewQualityKey",
                    presentMedia."Revision" AS "NewRevision",
                    broughtFacts."LanguageEvidence"::text AS "EarlierEvidence",
                    presentFacts."LanguageEvidence"::text AS "NewEvidence",
                    broughtTracks."Files" AS "EarlierTracks",
                    presentTracks."Files" AS "NewTracks"
                FROM
                    "MediaAssets" AS brought
                    JOIN "WorkVersions" AS broughtVersion ON broughtVersion."Id" = brought."WorkVersionId"
                    JOIN "MediaAssets" AS present ON present."WorkId" = brought."WorkId" AND present."MediaAssetTypeId" = brought."MediaAssetTypeId" AND present."Id" <> brought."Id"
                    JOIN "WorkVersions" AS presentVersion ON presentVersion."Id" = present."WorkVersionId" AND presentVersion."WorkEditionId" = broughtVersion."WorkEditionId"
                    JOIN LATERAL (
                        SELECT main."Id", main."QualityKey", main."Revision"
                        FROM "StoredFiles" AS main
                        WHERE main."MediaAssetId" = brought."Id" AND NOT main."IsSubtitle"
                        ORDER BY main."Id"
                        LIMIT 1
                    ) AS broughtMedia ON TRUE
                    JOIN LATERAL (
                        SELECT main."Id", main."QualityKey", main."Revision"
                        FROM "StoredFiles" AS main
                        WHERE main."MediaAssetId" = present."Id" AND NOT main."IsSubtitle" AND main."MissingSince" IS NULL
                        ORDER BY main."Id"
                        LIMIT 1
                    ) AS presentMedia ON TRUE
                    LEFT JOIN LATERAL (
                        {{TracksSql("brought")}}
                    ) AS broughtTracks ON TRUE
                    LEFT JOIN LATERAL (
                        {{TracksSql("present")}}
                    ) AS presentTracks ON TRUE
                    LEFT JOIN "StoredFileFormatEvidence" AS broughtFacts ON broughtFacts."StoredFileId" = broughtMedia."Id"
                    LEFT JOIN "StoredFileFormatEvidence" AS presentFacts ON presentFacts."StoredFileId" = presentMedia."Id"
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = brought."Id"
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                WHERE
                    brought."Id" = @Id
                    AND NOT brought."IsProtected"
                    AND file."MissingSince" IS NULL
                    AND NOT mount."IsReadOnly"
                    AND NOT EXISTS (SELECT 1 FROM "PendingReplacements" AS waiting WHERE waiting."MediaAssetId" = present."Id")
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssetUnitCoverage" AS mine
                            JOIN "MediaAssetUnitCoverage" AS theirs ON theirs."WorkUnitId" = mine."WorkUnitId"
                        WHERE
                            mine."MediaAssetId" = brought."Id"
                            AND theirs."MediaAssetId" = present."Id"
                    )
                ORDER BY
                    file."Id",
                    present."Id";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<ReplacedFileData>(sql, ct);
        }

        // The episodes each of the versions holds.
        public static Task<IReadOnlyList<MediaAssetCoverageData>> ReadAssetUnitsAsync(this LogicContext ctx, ReplacingAssetsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    coverage."MediaAssetId",
                    coverage."WorkId",
                    coverage."WorkUnitId"
                FROM
                    "MediaAssetUnitCoverage" AS coverage
                WHERE
                    coverage."MediaAssetId" = ANY (@MediaAssetIds)
                    AND coverage."WorkUnitId" IS NOT NULL;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<MediaAssetCoverageData>(sql, ct);
        }

        public static Task<int> AddPendingReplacementsAsync(this LogicContext ctx, ReplacingAssetsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "PendingReplacements" ("MediaAssetId", "IsFromCollection")
                SELECT
                    unnest(@MediaAssetIds),
                    @IsFromCollection
                ON CONFLICT ("MediaAssetId") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The waiting imports of a library whose videos are analysed, oldest first.
        public static Task<IReadOnlyList<PendingReplacementData>> ReadProbedReplacementsAsync(this LogicContext ctx, LibraryRootIdData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    pending."MediaAssetId",
                    wanted."Id" AS "WantedItemId",
                    pending."IsFromCollection"
                FROM
                    "PendingReplacements" AS pending
                    JOIN "MediaAssets" AS asset ON asset."Id" = pending."MediaAssetId"
                    LEFT JOIN "WantedItems" AS wanted ON wanted."WorkId" = asset."WorkId" AND wanted."GamePlatformId" IS NULL AND NOT wanted."IsAudiobook"
                WHERE
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "StoredFiles" AS here
                        WHERE
                            here."MediaAssetId" = asset."Id"
                            AND here."LibraryRootId" = @Id
                            AND here."MissingSince" IS NULL
                            AND NOT here."IsSubtitle"
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "StoredFiles" AS unread
                        WHERE
                            unread."MediaAssetId" = asset."Id"
                            AND unread."ProbedAt" IS NULL
                            AND unread."MissingSince" IS NULL
                            AND NOT unread."IsSubtitle"
                    )
                ORDER BY
                    pending."MediaAssetId";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<PendingReplacementData>(sql, ct);
        }

        // Whether a waiting import of the library has a video the next scan will analyse (the extensions are among those the scan probes).
        public static async Task<bool> HasUnprobedReplacementAsync(this LogicContext ctx, LibraryRootIdData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    pending."MediaAssetId" AS "Id"
                FROM
                    "PendingReplacements" AS pending
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = pending."MediaAssetId"
                WHERE
                    file."LibraryRootId" = @Id
                    AND file."ProbedAt" IS NULL
                    AND file."MissingSince" IS NULL
                    AND file."RelativePath" ~* '\.(mkv|mp4|m4v|avi|mov|wmv|ts|m2ts|webm|mpg|mpeg)$'
                LIMIT 1;
                """;
            sql.Parameters.Add(data);
            return await ctx.ReadOptionalAsync<MediaAssetIdData>(sql, ct) is not null;
        }

        public static Task<int> ForgetPendingReplacementAsync(this LogicContext ctx, MediaAssetIdData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PendingReplacements" AS pending
                WHERE
                    pending."MediaAssetId" = @Id;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task RetireReplacedFilesAsync(this LogicContext ctx, RetiredFilesData data, CancellationToken ct)
        {
            // Playback history and notes follow the new asset; the files and assets left empty go.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH recycled AS (
                    INSERT INTO
                        "RecycledFiles" ("StorageMountId", "FolderPath", "RelativePath")
                    SELECT
                        item."StorageMountId",
                        item."FolderPath",
                        item."RecycledPath"
                    FROM
                        jsonb_to_recordset(@Files::jsonb) AS item("StorageMountId" bigint, "FolderPath" text, "RecycledPath" text)
                    WHERE
                        item."RecycledPath" IS NOT NULL
                    ON CONFLICT ("StorageMountId", "FolderPath", "RelativePath") DO UPDATE
                    SET
                        "RecycledAt" = now()
                ),
                retired AS (
                    SELECT
                        item."StoredFileId",
                        item."NewMediaAssetId",
                        file."MediaAssetId" AS "EarlierMediaAssetId",
                        (
                            SELECT
                                min(media."Id")
                            FROM
                                "StoredFiles" AS media
                            WHERE
                                media."MediaAssetId" = item."NewMediaAssetId"
                                AND NOT media."IsSubtitle"
                        ) AS "NewStoredFileId"
                    FROM
                        jsonb_to_recordset(@Files::jsonb) AS item("StoredFileId" bigint, "NewMediaAssetId" bigint)
                        JOIN "StoredFiles" AS file ON file."Id" = item."StoredFileId"
                ),
                sessions AS (
                    UPDATE
                        "PlaybackSessions" AS session
                    SET
                        "MediaAssetId" = retired."NewMediaAssetId",
                        "StoredFileId" = retired."NewStoredFileId"
                    FROM
                        retired
                    WHERE
                        session."StoredFileId" = retired."StoredFileId"
                        AND retired."NewStoredFileId" IS NOT NULL
                ),
                notes AS (
                    UPDATE
                        "ReadingAnnotations" AS note
                    SET
                        "MediaAssetId" = retired."NewMediaAssetId"
                    FROM
                        retired
                    WHERE
                        note."MediaAssetId" = retired."EarlierMediaAssetId"
                ),
                bookmarks AS (
                    UPDATE
                        "ReadingBookmarks" AS bookmark
                    SET
                        "MediaAssetId" = retired."NewMediaAssetId"
                    FROM
                        retired
                    WHERE
                        bookmark."MediaAssetId" = retired."EarlierMediaAssetId"
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "ReadingBookmarks" AS existing
                            WHERE
                                existing."ProfileId" = bookmark."ProfileId"
                                AND existing."MediaAssetId" = retired."NewMediaAssetId"
                                AND existing."SectionIndex" = bookmark."SectionIndex"
                                AND existing."Block" = bookmark."Block"
                        )
                ),
                removed AS (
                    DELETE FROM
                        "StoredFiles" AS file
                    USING
                        retired
                    WHERE
                        file."Id" = retired."StoredFileId"
                        AND retired."NewStoredFileId" IS NOT NULL
                    RETURNING
                        retired."EarlierMediaAssetId"
                )
                DELETE FROM
                    "MediaAssets" AS asset
                WHERE
                    asset."Id" IN (
                        SELECT
                            removed."EarlierMediaAssetId"
                        FROM
                            removed
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "StoredFiles" AS remaining
                        WHERE
                            remaining."MediaAssetId" = asset."Id"
                            AND remaining."Id" NOT IN (
                                SELECT
                                    retired."StoredFileId"
                                FROM
                                    retired
                            )
                    );
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Whether the earlier file goes for the new one. A book, song or game: when the new one is better. A video only when nothing wanted is lost with it, and then when the new one
        // is better or has more that is wanted: more sound at any quality, as language comes before quality; more subtitles only when the earlier file is not the better one.
        // Wanted are the first and second languages of the title's chains (the profile's languages, each as a first one, for a title without chains) and of the whole household.
        public static bool Replaces(QualityProfile profile, (string First, string? Second, bool UsesOriginal)[] chains, (string First, string? Second)[] household, ReplacedFileData file)
        {
            if (!profile.IsVideo)
            {
                return IsBetter(profile, file);
            }

            // Tracks that were not surely read on either side remove nothing. An earlier sound track of no language could be any, so it counts as not read.
            if (ReadLanguages(file.EarlierTracks, everySoundNamed: true) is not { } earlier || ReadLanguages(file.NewTracks, everySoundNamed: false, stays: true) is not { } replacing)
            {
                return false;
            }

            var wanted = Wanted(profile, chains, household);
            string[] had = [.. earlier.Sound, .. earlier.Subtitles];
            string[] has = [.. replacing.Sound, .. replacing.Subtitles];
            if (Loses(wanted, earlier, replacing))
            {
                return false;
            }

            // Both sides have been read: what the tracks say counts, a release name that promises more does not.
            if (IsBetter(profile, file, earlier.Sound, replacing.Sound))
            {
                return true;
            }

            // A quality the profile does not know is the administrator's to decide.
            if (UpgradePolicy.RankOf(profile, file.EarlierQualityKey) == int.MaxValue || UpgradePolicy.RankOf(profile, file.NewQualityKey) == int.MaxValue)
            {
                return false;
            }

            if (replacing.Sound.Except(earlier.Sound).Any(language => IsWanted(wanted, language, replacing.Sound)))
            {
                return true;
            }

            // Equal in every other way: the earlier one is not better than the new one the other way round either.
            return replacing.Subtitles.Except(had).Any(language => IsWanted(wanted, language, has))
                && !IsBetter(profile, new ReplacedFileData(file.NewMediaAssetId, file.StoredFileId, file.StorageMountId, file.RootPath, file.RelativePath,
                    file.NewQualityKey, file.NewRevision, file.EarlierQualityKey, file.EarlierRevision, file.NewEvidence, file.EarlierEvidence), replacing.Sound, earlier.Sound);
        }

        // Whether the file a pack brought goes because the present version (the "new" side of the data) may stay in its place: it is as good or better and holds every wanted
        // language the pack's file has. Anything unknown on either side keeps both.
        public static bool MakesNeedless(QualityProfile profile, (string First, string? Second, bool UsesOriginal)[] chains, (string First, string? Second)[] household, ReplacedFileData file)
        {
            if (ReadLanguages(file.EarlierTracks, everySoundNamed: true) is not { } brought || ReadLanguages(file.NewTracks, everySoundNamed: true, stays: true) is not { } present
                || UpgradePolicy.RankOf(profile, file.EarlierQualityKey) == int.MaxValue || UpgradePolicy.RankOf(profile, file.NewQualityKey) == int.MaxValue
                || Loses(Wanted(profile, chains, household), brought, present))
            {
                return false;
            }

            return !IsBetter(profile, new ReplacedFileData(file.NewMediaAssetId, file.StoredFileId, file.StorageMountId, file.RootPath, file.RelativePath,
                file.NewQualityKey, file.NewRevision, file.EarlierQualityKey, file.EarlierRevision, file.NewEvidence, file.EarlierEvidence), present.Sound, brought.Sound);
        }

        // Whether the file that would stay (the "new" side of the data) can stand for the one that would go without losing an episode, a length or a subtitle, whatever the
        // quality and languages say. A removed file is gone for good, so anything unknown or odd keeps both. The storage is asked apart, right before something goes.
        public static bool MayTakeItsPlace(ReplacedFileData file)
        {
            var goes = ReadFiles(file.EarlierTracks);
            var stays = ReadFiles(file.NewTracks);
            var gone = goes.Where(item => !item.IsSubtitle).ToArray();
            var kept = stays.Where(item => !item.IsSubtitle).ToArray();
            if (gone.Length == 0 || kept.Length == 0)
            {
                return false;
            }

            // Files of one import are parts, or an extra beside its episode, not versions of each other. The same name and size may be one file reached twice.
            if (gone.Any(one => kept.Any(other => CameTogether(one, other)
                || one.SizeBytes == other.SizeBytes && string.Equals(StoragePath.Name(one.RelativePath), StoragePath.Name(other.RelativePath), StringComparison.OrdinalIgnoreCase))))
            {
                return false;
            }

            // A name can promise more than its picture holds: under a quality of at least the same resolution, a much smaller picture does not take the place of a larger one.
            if (Lines(file.NewQualityKey) >= Lines(file.EarlierQualityKey) && kept.Min(video => video.Pixels) * 3 < gone.Max(video => video.Pixels) * 2)
            {
                return false;
            }

            if (gone.Concat(kept).Any(video => video.DurationMs is null) || kept.Min(video => video.DurationMs!.Value) * 10 < gone.Max(video => video.DurationMs!.Value) * 9)
            {
                return false;
            }

            return !gone.Concat(kept).Any(NamesMoreThanRecorded) && UnknownSubtitles(goes) <= UnknownSubtitles(stays);
        }

        // The resolution a quality's key ends with, as in "WEBDL-1080p"; 0 without one.
        private static int Lines(string? qualityKey) => qualityKey is not null && QualityLines().Match(qualityKey) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

        [GeneratedRegex(@"-(\d{3,4})p$")]
        private static partial Regex QualityLines();

        // The videos of the version that would stay, as the storage must hold them.
        public static IReadOnlyList<(long StorageMountId, string Path, long SizeBytes)> StayingVideos(ReplacedFileData file) =>
            [.. ReadFiles(file.NewTracks).Where(item => !item.IsSubtitle).Select(item => (item.StorageMountId, StoragePath.Combine(item.RootPath, item.RelativePath), item.SizeBytes))];

        private static TrackedFile[] ReadFiles(string? tracks) => tracks is null ? [] : JsonSerializer.Deserialize<TrackedFile[]>(tracks)!;

        private static bool CameTogether(TrackedFile one, TrackedFile other) =>
            one.Release is not null && string.Equals(one.Release, other.Release, StringComparison.OrdinalIgnoreCase)
            // The files of one import by hand carry their own names: they were recorded in one transaction, or for one grabbed release.
            || (one.Imports ?? []).Any(first => (other.Imports ?? []).Any(second => first.At == second.At || first.ReleaseId is not null && first.ReleaseId == second.ReleaseId));

        // A file named for an episode it is not recorded for holds more than the library knows.
        private static bool NamesMoreThanRecorded(TrackedFile video)
        {
            var units = video.Units ?? [];
            var name = Path.GetFileNameWithoutExtension(video.RelativePath);
            if (EpisodeMarks().Matches(name).Any(mark => mark.Groups["episode"].Captures.Any(episode => !units.Any(unit =>
                    unit.Season == int.Parse(mark.Groups["season"].Value, CultureInfo.InvariantCulture) && unit.Number == int.Parse(episode.Value, CultureInfo.InvariantCulture)))))
            {
                return true;
            }

            return units.Length > 0 && ReleaseParser.TryParse(name, out var parsed) && parsed.AbsoluteEpisodeEnd - parsed.AbsoluteEpisodeStart >= units.Length;
        }

        // Every mark of a season and its episodes: S01E01E02, S01E01-E03, S01E01-03, S01E01 + S01E02, 1x01x02.
        [GeneratedRegex(
            @"(?<![A-Za-z0-9])(?:S(?<season>\d{1,3})[ ._]?E(?<episode>\d{1,4})(?:[ ._+&~-]{0,3}E(?<episode>\d{1,4})|[-~](?<episode>\d{2,3})(?![\dA-Za-z]))*|(?<season>\d{1,2})x(?<episode>\d{2,3})(?:x(?<episode>\d{2,3}))*(?![\dA-Za-z]))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex EpisodeMarks();

        // Subtitles that are not forced and name no language, in the video or beside it: each could be a wanted one.
        private static int UnknownSubtitles(TrackedFile[] files) =>
            files.Where(file => !file.IsSubtitle).Sum(video => (video.SubtitleTracks ?? []).Count(code => LanguageCodes.ToTwoLetter(code) is null))
            + files.Where(file => file.IsSubtitle).Select(file => PlaybackTracks.Describe(file.RelativePath)).Count(subtitle => !subtitle.IsForced && subtitle.Language is null);

        // Whether every video was analysed and every sound track of it names a language.
        public static bool IsFullyRead(string? tracks) => ReadLanguages(tracks, everySoundNamed: true) is not null;

        private static (string First, string? Second)[] Wanted(QualityProfile profile, (string First, string? Second, bool UsesOriginal)[] chains, (string First, string? Second)[] household) =>
        [
            .. chains.Length > 0 ? chains.Select(chain => (chain.First, chain.Second)) : profile.LanguageOrder.Select(language => (language, (string?)null)),
            .. household
        ];

        // Wanted sound only counts as sound, wanted subtitles as sound or subtitles.
        private static bool Loses((string First, string? Second)[] wanted, (string[] Sound, string[] Subtitles) from, (string[] Sound, string[] Subtitles) to)
        {
            string[] offered = [.. to.Sound, .. to.Subtitles];
            return from.Sound.Except(to.Sound).Any(language => IsWanted(wanted, language, to.Sound))
                || from.Subtitles.Except(offered).Any(language => IsWanted(wanted, language, offered));
        }

        // A first language always counts; English as a chain's second language only while the offered languages lack that chain's first one.
        private static bool IsWanted((string First, string? Second)[] chains, string language, string[] offered) =>
            chains.Any(chain => LanguageCodes.ToTwoLetter(chain.First) == language
                || LanguageCodes.ToTwoLetter(chain.Second) == language && (language != "en" || !offered.Contains(LanguageCodes.ToTwoLetter(chain.First))));

        // The sound and subtitle languages of a version, by the tracks read from it and the subtitle files beside it; null unless every video of it was analysed and names a real
        // sound language (with everySoundNamed: no other kind of sound language either).
        // For the file that stays, commentary and audio description are no sound of their language.
        private static (string[] Sound, string[] Subtitles)? ReadLanguages(string? tracks, bool everySoundNamed, bool stays = false)
        {
            var files = ReadFiles(tracks);
            var videos = files.Where(file => !file.IsSubtitle).ToArray();
            string?[] SoundOf(TrackedFile video) => stays ? video.MainAudio ?? video.Audio : video.Audio;
            if (videos.Length == 0 || videos.Any(video => !video.IsProbed || !SoundOf(video).Any(code => LanguageCodes.ToTwoLetter(code) is not null)
                || everySoundNamed && video.Audio.Any(code => LanguageCodes.ToTwoLetter(code) is null)))
            {
                return null;
            }

            var beside = files.Where(file => file.IsSubtitle).Select(file => PlaybackTracks.Describe(file.RelativePath)).Where(subtitle => !subtitle.IsForced).Select(subtitle => subtitle.Language);
            return ([.. videos.SelectMany(SoundOf).Select(LanguageCodes.ToTwoLetter).OfType<string>().Distinct()],
                [.. videos.SelectMany(video => video.Subtitles).Concat(beside).Select(LanguageCodes.ToTwoLetter).OfType<string>().Distinct()]);
        }

        private sealed record TrackedFile(string RelativePath, bool IsSubtitle, bool IsProbed, string?[] Audio, string[] Subtitles, string?[]? MainAudio = null,
            string?[]? SubtitleTracks = null, long SizeBytes = 0, long? DurationMs = null, string? Release = null, long StorageMountId = 0, string RootPath = "",
            TrackedImport[]? Imports = null, TrackedUnit[]? Units = null, long? Pixels = null);

        private sealed record TrackedImport(string At, long? ReleaseId);

        private sealed record TrackedUnit(decimal? Season, decimal Number);

        // An import compares the same quality, format and language evidence as selection; later revisions also replace equal versions.
        // When either quality is unknown to the profile, only the administrator decides.
        // The sound of a video is what was read from its tracks where the caller has read them, else what its evidence states.
        public static bool IsBetter(QualityProfile profile, ReplacedFileData file, IReadOnlyList<string>? earlierSound = null, IReadOnlyList<string>? newSound = null)
        {
            var earlier = UpgradePolicy.RankOf(profile, file.EarlierQualityKey);
            var replacing = UpgradePolicy.RankOf(profile, file.NewQualityKey);
            if (replacing == int.MaxValue || earlier == int.MaxValue) return false;

            // A video's language comes before its quality, as in selection: the file that serves the chain better stays.
            static IReadOnlyList<string>? Stated(string? evidence) =>
                evidence is null ? null : StoredFileFormatLogic.AudioLanguages(JsonSerializer.Deserialize<StoredReleaseEvidence>(evidence)!);

            if (profile.IsVideo && (earlierSound ?? Stated(file.EarlierEvidence)) is { Count: > 0 } beforeLanguages
                && (newSound ?? Stated(file.NewEvidence)) is { Count: > 0 } afterLanguages)
            {
                if (UpgradePolicy.IsBetterLanguage(profile, afterLanguages, beforeLanguages)) return true;
                if (UpgradePolicy.IsBetterLanguage(profile, beforeLanguages, afterLanguages)) return false;
            }

            if (replacing != earlier) return replacing < earlier;
            if (file.EarlierEvidence is { } earlierJson && file.NewEvidence is { } newJson)
            {
                var earlierFacts = JsonSerializer.Deserialize<StoredReleaseEvidence>(earlierJson)!;
                var newFacts = JsonSerializer.Deserialize<StoredReleaseEvidence>(newJson)!;
                if (StoredFileFormatLogic.Candidate(earlierFacts) is { } before && StoredFileFormatLogic.Candidate(newFacts) is { } after)
                {
                    var beforeScore = ReleaseScorer.Score(profile, before).FormatScore;
                    var afterScore = ReleaseScorer.Score(profile, after).FormatScore;

                    // A book is wanted once per language: a file in one wanted language never replaces a file in another; only a file in a language nobody wants goes.
                    if (profile.IsBook && profile.WantedLanguages.Length > 0 && before.Languages is { Count: > 0 } earlierLanguages && after.Languages is { Count: > 0 } newLanguages
                        && !earlierLanguages.Intersect(newLanguages, StringComparer.OrdinalIgnoreCase).Any())
                    {
                        return UpgradePolicy.IsWantedLanguage(profile, newLanguages) && !UpgradePolicy.IsWantedLanguage(profile, earlierLanguages);
                    }

                    if (beforeScore != afterScore) return afterScore > beforeScore;
                    if (profile.IsBook && UpgradePolicy.LanguageRank(profile, before.Languages ?? []) != UpgradePolicy.LanguageRank(profile, after.Languages ?? []))
                    {
                        return UpgradePolicy.LanguageRank(profile, after.Languages ?? []) < UpgradePolicy.LanguageRank(profile, before.Languages ?? []);
                    }
                }
            }
            return file.NewRevision > file.EarlierRevision;
        }

        // The content languages of every account that can sign in: what the household wants, whether or not it asked for a title.
        public static Task<IReadOnlyList<HouseholdLanguageData>> ReadHouseholdLanguagesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT DISTINCT
                    chain."FirstLanguage",
                    chain."SecondLanguage"
                FROM
                    "ProfileLanguages" AS chain;
                """;
            return ctx.ReadSql.ReadListAsync<HouseholdLanguageData>(sql, ct);
        }

        public static async Task ProtectStoredFileAsync(this LogicContext ctx, StoredFileProtectionData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MediaAssets" AS asset
                SET
                    "IsProtected" = @IsProtected
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."Id" = @StoredFileId
                    AND asset."Id" = file."MediaAssetId";
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The file has no version to protect.");
            }
        }

        // Recycled files older than the configured days; none while they are kept.
        public static Task<IReadOnlyList<RecycledFileData>> ReadExpiredRecycledFilesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    recycled."Id",
                    mount."Id" AS "StorageMountId",
                    recycled."FolderPath",
                    recycled."RelativePath"
                FROM
                    "RecycledFiles" AS recycled
                    JOIN "StorageMounts" AS mount ON mount."Id" = recycled."StorageMountId"
                    CROSS JOIN "InstanceSettings" AS settings
                WHERE
                    settings."Id" = 1
                    AND settings."RecycleDays" > 0
                    AND recycled."RecycledAt" < now() - make_interval(days => settings."RecycleDays")
                ORDER BY
                    recycled."RecycledAt";
                """;
            return ctx.ReadSql.ReadListAsync<RecycledFileData>(sql, ct);
        }

        public static async Task ForgetRecycledFilesAsync(this LogicContext ctx, RecycledFileIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "RecycledFiles" AS recycled
                WHERE
                    recycled."Id" = ANY (@Ids);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
