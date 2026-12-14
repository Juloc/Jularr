using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Account
{
    internal static class AccountProfileLogic
    {
        public static async Task AddAccountProfileAsync(this LogicContext ctx, AccountProfileData data, CancellationToken ct)
        {
            // Link existing canonical entities.
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AccountProfiles" ("AccountId", "ProfileId")
                SELECT
                    account."Id",
                    profile."Id"
                FROM
                    "Accounts" AS account
                CROSS JOIN
                    "Profiles" AS profile
                WHERE
                    account."Id" = @AccountId
                    AND profile."Id" = @ProfileId
                ON CONFLICT ("AccountId", "ProfileId") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.ProfileId), "unknown_or_duplicate_id");
            }
        }
    }
}
