using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Playback
{
    // The entries of a save set: the current save memory, its earlier versions and the save states. Every method runs in the caller's
    // transaction, and GamePlayLogic.SaveOfAsset alone says which set the profile's asset has.
    internal static class GameSaveLogic
    {
        public const int KeptVersions = 10;
        public const int ManualStates = 30;

        // Only an overwrite that comes this long after the newest kept version keeps the content it replaces.
        private const string KeepEvery = "interval '10 minutes'";

        // The set a write goes into: the fitting one moves to this asset, else a new one starts. Two writes of one profile wait for each other.
        public static async Task<long> ClaimGameSaveSetAsync(this LogicContext ctx, GameSaveClaimData data, CancellationToken ct)
        {
            await ctx.LockGameSavesAsync(data, ct);

            var named = new SqlStatement();
            named.Statement = GamePlayLogic.SaveOfAsset + GamePlayLogic.NamePlatformByExtension;
            named.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(named, ct);

            // It cannot collide on the asset: a set already linked to it is the one that fits.
            var sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                UPDATE
                    "GameSaves" AS save
                SET
                    "MediaAssetId" = target."MediaAssetId",
                    "WorkId" = target."WorkId",
                    "GamePlatformId" = target."GamePlatformId",
                    "RomSha1" = target."Sha1",
                    "FileName" = target."FileName",
                    "UpdatedAt" = now()
                FROM
                    target,
                    fitting
                WHERE
                    save."Id" = fitting."Id"
                    AND target."IgdbId" = ANY(@EmulatedPlatforms)
                    AND target."FileName" IS NOT NULL;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                sql = new SqlStatement();
                sql.Statement = GamePlayLogic.SaveOfAsset +
                    """
                    INSERT INTO
                        "GameSaves" ("ProfileId", "MediaAssetId", "WorkId", "GamePlatformId", "RomSha1", "FileName")
                    SELECT
                        @ProfileId,
                        target."MediaAssetId",
                        target."WorkId",
                        target."GamePlatformId",
                        target."Sha1",
                        target."FileName"
                    FROM
                        target
                    WHERE
                        target."IgdbId" = ANY(@EmulatedPlatforms)
                        AND target."FileName" IS NOT NULL;
                    """;
                sql.Parameters.Add(data);
                if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
                {
                    throw new KeyNotFoundException("The game was not found.");
                }
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT "Id" AS "GameSaveId" FROM "GameSaves" WHERE "ProfileId" = @ProfileId AND "MediaAssetId" = @MediaAssetId;
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadRequiredAsync<GameSaveSetData>(sql, ct)).GameSaveId;
        }

        public static async Task<GameSaveWrittenData> WriteGameSaveMemoryAsync(this LogicContext ctx, GameSaveMemoryData data, CancellationToken ct)
        {
            var gameSaveId = await ctx.ClaimGameSaveSetAsync(new GameSaveClaimData(data.ProfileId, data.MediaAssetId, data.EmulatedPlatforms), ct);
            var content = new GameSaveContentData(gameSaveId, data.Data);

            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    entry."Id" AS "EntryId",
                    entry."Revision",
                    entry."Data" = @Data AS "IsSame"
                FROM
                    "GameSaveEntries" AS entry
                WHERE
                    entry."GameSaveId" = @GameSaveId
                    AND entry."IsCurrent";
                """;
            sql.Parameters.Add(content);
            var current = await ctx.ReadOptionalAsync<GameSaveCurrentData>(sql, ct);
            if (current is null)
            {
                sql = new SqlStatement();
                sql.Statement =
                    """
                    INSERT INTO
                        "GameSaveEntries" ("GameSaveId", "GameSaveTypeId", "IsCurrent", "Data")
                    VALUES
                        (@GameSaveId, 1, TRUE, @Data)
                    RETURNING
                        "Id" AS "EntryId", "Revision", TRUE AS "IsCurrent";
                    """;
                sql.Parameters.Add(content);
                return await ctx.ReadRequiredAsync<GameSaveWrittenData>(sql, ct);
            }

            if (current.IsSame)
            {
                return new GameSaveWrittenData(current.EntryId, current.Revision, true);
            }

            if (data.BasedOn is { } basedOn && basedOn != current.Revision)
            {
                // Another device went on in between: the current memory stays and the incoming one waits among the earlier versions.
                sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        entry."Id" AS "EntryId"
                    FROM
                        "GameSaveEntries" AS entry
                    WHERE
                        entry."GameSaveId" = @GameSaveId
                        AND entry."GameSaveTypeId" = 1
                        AND NOT entry."IsCurrent"
                        AND entry."Data" = @Data
                    ORDER BY
                        entry."Id" DESC
                    LIMIT 1;
                    """;
                sql.Parameters.Add(content);
                var kept = await ctx.ReadOptionalAsync<GameSaveEntryIdData>(sql, ct);
                if (kept is null)
                {
                    sql = new SqlStatement();
                    sql.Statement =
                        """
                        INSERT INTO
                            "GameSaveEntries" ("GameSaveId", "GameSaveTypeId", "Data", "Revision", "CreatedAt", "UpdatedAt")
                        VALUES
                            (@GameSaveId, 1, @Data, greatest(1, least(@BasedOn, @Revision)), clock_timestamp(), clock_timestamp())
                        RETURNING
                            "Id" AS "EntryId";
                        """;
                    sql.Parameters.Add(content);
                    sql.Parameters.Add(new GameSaveRevisionData(basedOn, current.Revision));
                    kept = await ctx.ReadRequiredAsync<GameSaveEntryIdData>(sql, ct);
                    await ctx.TrimGameSaveVersionsAsync(content, ct);
                }

                return new GameSaveWrittenData(kept.EntryId, current.Revision, false);
            }

            await ctx.KeepCurrentGameSaveAsync(gameSaveId, always: false, ct);
            var written = await ctx.ReplaceCurrentGameSaveAsync(content, ct);
            await ctx.TrimGameSaveVersionsAsync(content, ct);
            return written;
        }

        // The automatic state is replaced; other states are added up to the limit and never removed here.
        public static async Task<GameSaveWrittenData> WriteGameSaveStateAsync(this LogicContext ctx, GameSaveStateData data, CancellationToken ct)
        {
            var gameSaveId = await ctx.ClaimGameSaveSetAsync(new GameSaveClaimData(data.ProfileId, data.MediaAssetId, data.EmulatedPlatforms), ct);
            var state = new GameSaveStateEntryData(gameSaveId, data.Data, data.Name, data.Picture, data.IsAutomatic);
            var sql = new SqlStatement();
            if (data.IsAutomatic)
            {
                sql.Statement =
                    """
                    UPDATE
                        "GameSaveEntries"
                    SET
                        "Name" = @Name,
                        "Picture" = @Picture,
                        "Data" = @Data,
                        "Revision" = "Revision" + 1,
                        "UpdatedAt" = clock_timestamp()
                    WHERE
                        "GameSaveId" = @GameSaveId
                        AND "IsAutomatic";
                    """;
                sql.Parameters.Add(state);
                if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 1)
                {
                    sql = new SqlStatement();
                    sql.Statement =
                        """
                        SELECT "Id" AS "EntryId", "Revision", TRUE AS "IsCurrent" FROM "GameSaveEntries" WHERE "GameSaveId" = @GameSaveId AND "IsAutomatic";
                        """;
                    sql.Parameters.Add(state);
                    return await ctx.ReadRequiredAsync<GameSaveWrittenData>(sql, ct);
                }
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "GameSaveEntries" ("GameSaveId", "GameSaveTypeId", "IsAutomatic", "Name", "Picture", "Data", "CreatedAt", "UpdatedAt")
                SELECT
                    @GameSaveId, 2, @IsAutomatic, @Name, @Picture, @Data, clock_timestamp(), clock_timestamp()
                WHERE
                    @IsAutomatic
                    OR (SELECT count(*) FROM "GameSaveEntries" WHERE "GameSaveId" = @GameSaveId AND "GameSaveTypeId" = 2 AND NOT "IsAutomatic") < @Limit
                RETURNING
                    "Id" AS "EntryId", "Revision", TRUE AS "IsCurrent";
                """;
            sql.Parameters.Add(state);
            sql.Parameters.Add(new GameSaveLimitData(ManualStates));
            return await ctx.ReadOptionalAsync<GameSaveWrittenData>(sql, ct) ?? throw new DataValidationException(nameof(data.IsAutomatic), "save_state_limit");
        }

        public static async Task RenameGameSaveStateAsync(this LogicContext ctx, GameSaveNameData data, CancellationToken ct)
        {
            await ctx.LockGameSavesAsync(data, ct);
            var sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                UPDATE
                    "GameSaveEntries" AS entry
                SET
                    "Name" = @Name
                FROM
                    fitting
                WHERE
                    entry."GameSaveId" = fitting."Id"
                    AND entry."Id" = @EntryId
                    AND entry."GameSaveTypeId" = 2;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The save state was not found.");
            }
        }

        public static async Task DeleteGameSaveStateAsync(this LogicContext ctx, GameSaveEntryLookupData data, CancellationToken ct)
        {
            await ctx.LockGameSavesAsync(data, ct);
            var sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                DELETE FROM
                    "GameSaveEntries" AS entry
                USING
                    fitting
                WHERE
                    entry."GameSaveId" = fitting."Id"
                    AND entry."Id" = @EntryId
                    AND entry."GameSaveTypeId" = 2;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The save state was not found.");
            }
        }

        // The chosen version is copied into the current memory and stays in the list; the replaced content is kept too.
        public static async Task<GameSaveWrittenData> RestoreGameSaveVersionAsync(this LogicContext ctx, GameSaveEntryLookupData data, CancellationToken ct)
        {
            await ctx.LockGameSavesAsync(data, ct);
            var sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                SELECT
                    chosen."GameSaveId",
                    chosen."Data",
                    current."Id" AS "EntryId",
                    current."Revision",
                    current."Data" = chosen."Data" AS "IsSame"
                FROM
                    fitting
                    JOIN "GameSaveEntries" AS chosen ON chosen."GameSaveId" = fitting."Id"
                    JOIN "GameSaveEntries" AS current ON current."GameSaveId" = fitting."Id" AND current."IsCurrent"
                WHERE
                    chosen."Id" = @EntryId
                    AND chosen."GameSaveTypeId" = 1;
                """;
            sql.Parameters.Add(data);
            var chosen = await ctx.ReadRequiredAsync<GameSaveVersionData>(sql, ct);
            if (chosen.IsSame)
            {
                return new GameSaveWrittenData(chosen.EntryId, chosen.Revision, true);
            }

            var content = new GameSaveContentData(chosen.GameSaveId, chosen.Data);
            await ctx.KeepCurrentGameSaveAsync(chosen.GameSaveId, always: true, ct);
            var written = await ctx.ReplaceCurrentGameSaveAsync(content, ct);
            await ctx.TrimGameSaveVersionsAsync(content, ct);
            return written;
        }

        private static async Task LockGameSavesAsync(this LogicContext ctx, BaseData profile, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = "SELECT pg_advisory_xact_lock(hashtextextended('game-saves:' || @ProfileId::text, 0));";
            sql.Parameters.Add(profile);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        private static async Task KeepCurrentGameSaveAsync(this LogicContext ctx, long gameSaveId, bool always, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "GameSaveEntries" ("GameSaveId", "GameSaveTypeId", "Data", "Revision", "CreatedAt", "UpdatedAt")
                SELECT
                    current."GameSaveId", 1, current."Data", current."Revision", clock_timestamp(), current."UpdatedAt"
                FROM
                    "GameSaveEntries" AS current
                WHERE
                    current."GameSaveId" = @GameSaveId
                    AND current."IsCurrent"
                """ +
                (always ? ";" :
                $"""

                    AND NOT EXISTS (
                        SELECT 1 FROM "GameSaveEntries" AS kept
                        WHERE kept."GameSaveId" = @GameSaveId AND kept."GameSaveTypeId" = 1 AND NOT kept."IsCurrent" AND kept."CreatedAt" > clock_timestamp() - {KeepEvery});
                """);
            sql.Parameters.Add(new GameSaveSetData(gameSaveId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        private static Task<GameSaveWrittenData> ReplaceCurrentGameSaveAsync(this LogicContext ctx, GameSaveContentData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "GameSaveEntries"
                SET
                    "Data" = @Data,
                    "Revision" = "Revision" + 1,
                    "UpdatedAt" = clock_timestamp()
                WHERE
                    "GameSaveId" = @GameSaveId
                    AND "IsCurrent"
                RETURNING
                    "Id" AS "EntryId", "Revision", TRUE AS "IsCurrent";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadRequiredAsync<GameSaveWrittenData>(sql, ct);
        }

        private static async Task TrimGameSaveVersionsAsync(this LogicContext ctx, GameSaveContentData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "GameSaveEntries"
                WHERE
                    "Id" IN (
                        SELECT "Id"
                        FROM "GameSaveEntries"
                        WHERE "GameSaveId" = @GameSaveId AND "GameSaveTypeId" = 1 AND NOT "IsCurrent"
                        ORDER BY "CreatedAt" DESC, "Id" DESC
                        OFFSET @Limit
                    );
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new GameSaveLimitData(KeptVersions));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
