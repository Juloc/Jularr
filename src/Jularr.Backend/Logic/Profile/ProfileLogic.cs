using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Account;
using Jularr.Backend.Logic.Localization;

namespace Jularr.Backend.Logic.Profile
{
    internal static class ProfileLogic
    {
        public static async Task CreateProfileAsync(this LogicContext ctx, ProfileCreationData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "Profiles" ("OwnerAccountId", "DisplayName", "UiLocaleId")
                SELECT
                    @OwnerAccountId,
                    @DisplayName,
                    locale."Id"
                FROM
                    "UiLocales" AS locale
                WHERE
                    locale."Id" = @UiLocaleId
                    AND locale."IsEnabled" = TRUE
                RETURNING
                    "Id",
                    "DisplayName",
                    "UiLocaleId";
                """;
            sql.Parameters.Add(data);

            var profile = await ctx.ReadOptionalAsync<ProfileUpdateData>(sql, ct)
                ?? throw new DataValidationException(nameof(data.UiLocaleId), "unknown_reference");

            // Establish ownership before commit.
            await ctx.AddAccountProfileAsync(new AccountProfileData(data.OwnerAccountId, profile.Id), ct);

            // The first owned profile becomes this account's main PWA profile; choosing another one is explicit.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE "Accounts"
                SET "PwaMainProfileId" = @ProfileId
                WHERE "Id" = @AccountId AND "PwaMainProfileId" IS NULL;
                """;
            sql.Parameters.Add(new AccountProfileData(data.OwnerAccountId, profile.Id));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static Task<ProfileUpdateData> ReadProfileAsync(this LogicContext ctx, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id",
                    profile."DisplayName",
                    profile."UiLocaleId",
                    profile."FirstContentLanguage",
                    profile."SecondContentLanguage",
                    profile."LanguageUsesOriginal"
                FROM
                    "Profiles" AS profile
                WHERE
                    profile."Id" = @ProfileId
                FOR UPDATE OF
                    profile;
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));

            return ctx.ReadRequiredAsync<ProfileUpdateData>(sql, ct);
        }

        // One change per profile at a time where a limit or a whole list is checked.
        public static async Task LockProfileAsync(this LogicContext ctx, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id" AS "ProfileId"
                FROM
                    "Profiles" AS profile
                WHERE
                    profile."Id" = @ProfileId
                FOR UPDATE OF
                    profile;
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            _ = await ctx.ReadRequiredAsync<ProfileParameters>(sql, ct);
        }

        public static async Task UpdateProfileAsync(this LogicContext ctx, ProfileUpdateData updateData, CancellationToken ct)
        {
            await ctx.RequireEnabledUiLocaleAsync(updateData.UiLocaleId, nameof(updateData.UiLocaleId), ct);

            if (updateData.SecondContentLanguage is not null && (updateData.FirstContentLanguage is null || updateData.FirstContentLanguage == updateData.SecondContentLanguage))
            {
                throw new DataValidationException(nameof(updateData.SecondContentLanguage), "invalid_value");
            }

            // Write the merged profile.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Profiles" AS profile
                SET
                    "DisplayName" = @DisplayName,
                    "UiLocaleId" = @UiLocaleId,
                    "FirstContentLanguage" = @FirstContentLanguage,
                    "SecondContentLanguage" = @SecondContentLanguage,
                    "LanguageUsesOriginal" = @LanguageUsesOriginal,
                    "UpdatedAt" = now()
                WHERE
                    profile."Id" = @Id;
                """;
            sql.Parameters.Add(updateData);

            var affected = await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            if (affected != 1)
            {
                throw new KeyNotFoundException("The authorized profile was not found.");
            }
        }
    }
}
