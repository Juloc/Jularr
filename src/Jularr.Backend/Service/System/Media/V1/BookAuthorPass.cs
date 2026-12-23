using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Dnb;
using Jularr.Integrations.Logic.Dnb;

namespace Jularr.Backend.Service.System.Media.V1
{
    // Followed book authors: one just followed is read first, each again after a day, a few per run and only while somebody follows them; then their new audiobooks are proposed,
    // told and, where the switch is on, requested.
    internal sealed class BookAuthorPass(DnbClient dnb, FollowedReleaseDelivery delivery)
    {
        private const int PassSize = 3;

        // True while more authors are due.
        public async Task<bool> RunAsync(LogicContext context, CancellationToken ct)
        {
            var due = await context.ExecuteBatchAsync((ctx, token) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        author."GndId"
                    FROM
                        "BookAuthors" AS author
                    WHERE
                        (author."TriedAt" IS NULL OR author."TriedAt" < now() - interval '1 day')
                        AND EXISTS (SELECT 1 FROM "BookAuthorFollows" AS follow WHERE follow."AuthorId" = author."Id")
                    ORDER BY
                        author."ReadAt" IS NOT NULL,
                        author."TriedAt" NULLS FIRST,
                        author."Id"
                    LIMIT 4;
                    """;
                return ctx.ReadSql.ReadListAsync<BookAuthorIdData>(sql, token);
            }, ct, mode: SqlAccessMode.ReadOnly);

            var isAway = false;
            foreach (var author in due.Take(PassSize))
            {
                try
                {
                    var read = await dnb.ReadAuthorAsync(author.GndId, ct);
                    await context.ExecuteBatchAsync(async (ctx, token) =>
                    {
                        await ctx.SaveBookAuthorAsync(read, token);
                        return true;
                    }, ct);
                }
                catch (DnbException exception) when (exception.Failure is DnbFailure.NotFound or DnbFailure.InvalidResponse)
                {
                    // Nothing to read for this one; they rest until tomorrow and keep what they have.
                    await context.ExecuteBatchAsync(async (ctx, token) =>
                    {
                        var sql = new SqlStatement();
                        sql.Statement = """UPDATE "BookAuthors" AS author SET "TriedAt" = now() WHERE author."GndId" = @GndId;""";
                        sql.Parameters.Add(new BookAuthorKeyData(author.GndId));
                        await ctx.ExecuteAsyncForAffectedRows(sql, token);
                        return true;
                    }, ct);
                }
                catch (DnbException)
                {
                    // The DNB is away: what is stored stays, the next pass asks again.
                    isAway = true;
                    break;
                }
            }

            // Also when nothing was read: a title announced for a later month becomes due then.
            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await ctx.ProposeNewAudiobooksAsync(token);
                return true;
            }, ct);
            await delivery.NotifyAudiobooksAsync(context, ct);
            await delivery.LoadAudiobooksAsync(context, ct);
            return !isAway && due.Count > PassSize;
        }
    }
}
