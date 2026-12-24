using Jularr.Backend.Logic.Operation;
using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Data.Logic.Media;
using System.Text.Json;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // What the database knows of file sets: which asset the files of a set belong to and in which order.
    internal static class GameFileSetLogic
    {
        // The file of a game that is taken when one is needed: a present one, of those the first of its set.
        public static string ServedOrder(string file) => $"{file}.\"MissingSince\" IS NOT NULL, {file}.\"PartNumber\" NULLS LAST, {file}.\"Id\"";

        // A file of a games library assigned by hand: the scan gives the rest of its set to the same game.
        public static async Task QueueGameSetScanAsync(this LogicContext ctx, long storedFileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."LibraryRootId" AS "Id"
                FROM
                    "StoredFiles" AS file
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                WHERE
                    file."Id" = @StoredFileId
                    AND root."MediaTypeId" = 7;
                """;
            sql.Parameters.Add(new StoredFileParameters(storedFileId));
            if (await ctx.ReadOptionalAsync<WorkIdData>(sql, ct) is { } root)
            {
                await ctx.QueueLibraryScanAsync(new OperationCreationData(Data.Enums.Operation.OperationType.LibraryScan, root.Id, null), ct);
            }
        }

        // Before the sets of a scanned games library are applied, what no longer waits with a set is a file of its own again.
        public static async Task ClearWaitingGameFilesAsync(this LogicContext ctx, long libraryRootId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "PartNumber" = NULL
                WHERE
                    file."LibraryRootId" = @Id
                    AND file."MediaAssetId" IS NULL
                    AND file."PartNumber" IS NOT NULL;
                """;
            sql.Parameters.Add(new LibraryRootIdData(libraryRootId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A set with one asset takes its unassigned rest. A set without one waits: only its start counts as unassigned file. Two assets are never merged.
        public static async Task ApplyGameFileSetsAsync(this LogicContext ctx, long libraryRootId, IReadOnlyList<GameSet> sets, CancellationToken ct)
        {
            if (sets.Count == 0)
            {
                return;
            }

            var files = JsonSerializer.Serialize(sets.SelectMany((set, index) => set.Files.Select(file => new { Set = index, RelativePath = file.Path, file.PartNumber })));
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH member AS (
                    SELECT
                        file."Id",
                        file."MediaAssetId",
                        item."Set",
                        item."PartNumber"
                    FROM
                        jsonb_to_recordset(@Files::jsonb) AS item ("Set" integer, "RelativePath" text, "PartNumber" integer)
                        JOIN "StoredFiles" AS file ON file."LibraryRootId" = @LibraryRootId AND file."RelativePath" = item."RelativePath" AND file."MissingSince" IS NULL
                ),
                owner AS (
                    SELECT
                        member."Set",
                        count(DISTINCT member."MediaAssetId") AS "Assets",
                        min(member."MediaAssetId") AS "MediaAssetId"
                    FROM
                        member
                    GROUP BY
                        member."Set"
                )
                UPDATE
                    "StoredFiles" AS file
                SET
                    "MediaAssetId" = CASE WHEN owner."Assets" = 1 THEN owner."MediaAssetId" ELSE file."MediaAssetId" END,
                    "PartNumber" = CASE
                        WHEN owner."Assets" = 1 THEN member."PartNumber"
                        WHEN file."MediaAssetId" IS NOT NULL THEN file."PartNumber"
                        WHEN owner."Assets" = 0 THEN CASE WHEN member."PartNumber" = 1 THEN 1 ELSE coalesce(member."PartNumber", @WaitingPart) END
                        WHEN member."PartNumber" IS NULL THEN @WaitingPart
                    END
                FROM
                    member
                    JOIN owner ON owner."Set" = member."Set"
                WHERE
                    file."Id" = member."Id";
                """.Replace("@WaitingPart", GameFileSet.WaitingPart.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            sql.Parameters.Add(new StoredFileBatchData(libraryRootId, DateTime.UtcNow, files));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
