using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Data.Logic.Storage;
using Jularr.Backend.Data;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Security;

namespace Jularr.Backend.Logic.Storage
{
    internal static class StorageMountLogic
    {
        public static Task<StorageMountData> ReadStorageMountAsync(this LogicContext ctx, long storageMountId, CancellationToken ct)
        {
            // Connection facts for external work.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    mount."Id",
                    mount."Name",
                    mount."StorageProtocolTypeId",
                    mount."Host",
                    mount."SharePath",
                    mount."ProtocolVersion",
                    mount."Username",
                    mount."Domain",
                    mount."IsReadOnly",
                    mount."ProtectedPassword",
                    mount."WakeMacAddress",
                    mount."WakeBroadcastAddress",
                    mount."WakeOnDemand",
                    mount."Version",
                    mount."IsVolume",
                    mount."FilesystemIdentity",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "LibraryRoots" AS root
                            JOIN "StoredFiles" AS file ON file."LibraryRootId" = root."Id"
                        WHERE
                            root."StorageMountId" = mount."Id"
                            AND file."MissingSince" IS NULL
                    ) AS "HasStoredFiles"
                FROM
                    "StorageMounts" AS mount
                WHERE
                    mount."Id" = @StorageMountId;
                """;
            sql.Parameters.Add(new StorageMountParameters(storageMountId));
            return ctx.ReadSql.ReadRequiredAsync<StorageMountData>(sql, ct);
        }

        public static async Task<long> CreateStorageMountAsync(this LogicContext ctx, StorageMountSaveData data, CancellationToken ct)
        {
            // Store protected configuration.
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "StorageMounts" ("Name", "StorageProtocolTypeId", "Host", "SharePath", "ProtocolVersion", "Username", "Domain", "ProtectedPassword", "IsReadOnly",
                        "WakeMacAddress", "WakeBroadcastAddress", "WakeOnDemand", "IsVolume")
                VALUES
                    (@Name, @StorageProtocolTypeId, @Host, @SharePath, @ProtocolVersion, @Username, @Domain, @ProtectedPassword, @IsReadOnly,
                        @WakeMacAddress, @WakeBroadcastAddress, @WakeOnDemand, CASE @StorageProtocolTypeId WHEN 1 THEN @IsVolume WHEN 2 THEN TRUE ELSE FALSE END)
                RETURNING
                    "Id";
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadRequiredAsync<StorageMountIdData>(sql, ct)).Id;
        }

        public static async Task UpdateStorageMountAsync(this LogicContext ctx, StorageMountSaveData data, CancellationToken ct)
        {
            // A stored password stays with its host and account.
            if (data.StorageProtocolTypeId == StorageProtocolType.Smb && data.ProtectedPassword is null
                && await ctx.ReadStorageMountAsync(data.Id!.Value, ct) is var stored && stored.ProtectedPassword is not null
                && !StoredSecretRule.SameShareAccount(data.Host, data.Username, data.Domain, stored.Host, stored.Username, stored.Domain))
            {
                throw new DataValidationException("Password", "required");
            }

            // Preserve omitted SMB credentials.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StorageMounts" AS mount
                SET
                    "Name" = @Name,
                    "StorageProtocolTypeId" = @StorageProtocolTypeId,
                    "Host" = @Host,
                    "SharePath" = @SharePath,
                    "ProtocolVersion" = @ProtocolVersion,
                    "Username" = @Username,
                    "Domain" = @Domain,
                    "ProtectedPassword" = CASE WHEN @StorageProtocolTypeId = 1 THEN COALESCE(@ProtectedPassword, mount."ProtectedPassword") END,
                    "IsReadOnly" = @IsReadOnly,
                    "WakeMacAddress" = @WakeMacAddress,
                    "WakeBroadcastAddress" = @WakeBroadcastAddress,
                    "WakeOnDemand" = @WakeOnDemand,
                    "IsVolume" = CASE @StorageProtocolTypeId WHEN 1 THEN @IsVolume WHEN 2 THEN TRUE ELSE FALSE END,
                    "Version" = mount."Version" + 1,
                    "FilesystemIdentity" = NULL,
                    "UpdatedAt" = statement_timestamp()
                WHERE
                    mount."Id" = @Id;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The storage connection was not found.");
            }
        }

        // DSM access is no mount setting: the mount's version stays. A stored password never follows another address or account.
        public static async Task UpdateStorageSynologyAsync(this LogicContext ctx, StorageSynologyData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    mount."Id" AS "StorageMountId",
                    mount."SynologyUrl",
                    mount."SynologyUsername",
                    mount."SynologyProtectedPassword",
                    mount."SynologyCertificateSha256"
                FROM
                    "StorageMounts" AS mount
                WHERE
                    mount."Id" = @StorageMountId
                FOR UPDATE;
                """;
            sql.Parameters.Add(new StorageMountParameters(data.StorageMountId));
            var current = await ctx.ReadRequiredAsync<StorageSynologyData>(sql, ct);
            if (data.SynologyUrl is not null && data.SynologyProtectedPassword is null
                && (current.SynologyProtectedPassword is null || !StoredSecretRule.SameServer(data.SynologyUrl, current.SynologyUrl) || current.SynologyUsername != data.SynologyUsername))
            {
                throw new DataValidationException(nameof(StorageSynologyData.SynologyProtectedPassword), "required");
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StorageMounts" AS mount
                SET
                    "SynologyUrl" = @SynologyUrl,
                    "SynologyUsername" = @SynologyUsername,
                    "SynologyProtectedPassword" = CASE WHEN @SynologyUrl IS NOT NULL THEN coalesce(@SynologyProtectedPassword, mount."SynologyProtectedPassword") END,
                    "SynologyCertificateSha256" = CASE WHEN @SynologyUrl = mount."SynologyUrl" THEN mount."SynologyCertificateSha256" END,
                    "UpdatedAt" = statement_timestamp()
                WHERE
                    mount."Id" = @StorageMountId;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The storage connection was not found.");
            }
        }

        // Trusts the certificate read from the address that is still configured.
        public static async Task TrustStorageSynologyCertificateAsync(this LogicContext ctx, StorageSynologyCertificateData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StorageMounts" AS mount
                SET
                    "SynologyCertificateSha256" = @SynologyCertificateSha256,
                    "UpdatedAt" = statement_timestamp()
                WHERE
                    mount."Id" = @StorageMountId
                    AND mount."SynologyUrl" = @SynologyUrl;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.SynologyUrl), "invalid_transition");
            }
        }

        public static async Task DeleteStorageMountAsync(this LogicContext ctx, StorageMountParameters data, CancellationToken ct)
        {
            // Libraries and completed download mappings keep their connection.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    mount."Version"
                FROM
                    "StorageMounts" AS mount
                WHERE
                    mount."Id" = @StorageMountId
                FOR UPDATE;
                """;
            sql.Parameters.Add(data);
            var current = await ctx.ReadOptionalAsync<StorageMountVersionData>(sql, ct) ?? throw new KeyNotFoundException("The storage connection was not found.");
            if (current.Version != data.Version)
            {
                throw new DataValidationException(nameof(StorageMountParameters.Version), "outdated_version");
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "StorageMounts" AS mount
                WHERE
                    mount."Id" = @StorageMountId
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "LibraryRoots" AS root
                        WHERE
                            root."StorageMountId" = mount."Id"
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "InstanceSettings" AS settings
                        WHERE
                            settings."RecycleStorageMountId" = mount."Id"
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionConnections" AS connection
                        WHERE
                            connection."DownloadStorageMountId" = mount."Id"
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "DownloadStorageSettings" AS settings
                        WHERE
                            settings."IncompleteStorageMountId" = mount."Id"
                            OR settings."CompleteStorageMountId" = mount."Id"
                    );
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(StorageMountParameters.StorageMountId), "in_use");
            }
        }
    }
}
