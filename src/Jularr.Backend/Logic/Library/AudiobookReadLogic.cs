using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Storage;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;

namespace Jularr.Backend.Logic.Library
{
    // What a page or an app reads about audiobooks: every read is a fixed number of statements.
    internal static class AudiobookReadLogic
    {
        // The audio assets of book works the profile may open that have a present file, each with its parts summed up and the profile's place.
        public static SqlStatement Statement(AudiobookQueryData data, string filter, string order)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    asset."Id" AS "MediaAssetId",
                    asset."WorkId",
                    version."WorkEditionId",
                    edition."EditionFormatId",
                    visible."Title" AS "BookTitle",
                    edition."Title" AS "EditionTitle",
                    edition."Name" AS "EditionName",
                    edition."LanguageCode",
                    edition."Publisher",
                    edition."ReleaseYear"::integer AS "ReleaseYear",
                    unit."Number" AS "VolumeNumber",
                    parts."PartCount",
                    parts."KnownMs",
                    parts."HasUnknownLength",
                    first."Id" AS "FirstFileId",
                    first."SizeBytes" AS "FirstSizeBytes",
                    first."ModifiedAt" AS "FirstModifiedAt",
                    place."PositionMs",
                    COALESCE(place."IsCompleted", FALSE) AS "IsCompleted",
                    place."UpdatedAt",
                    root."StorageMountId",
                    root."RelativePath" AS "RootRelativePath",
                    first."RelativePath" AS "FirstRelativePath"
                FROM
                    "MediaAssets" AS asset
                    JOIN "Works" AS work ON work."Id" = asset."WorkId" AND work."MediaTypeId" = 3
                    JOIN LATERAL (
                        SELECT visible."Title", visible."IsHidden" FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId OFFSET 0
                    ) AS visible ON TRUE
                    JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                    JOIN "WorkEditions" AS edition ON edition."Id" = version."WorkEditionId"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                    JOIN LATERAL (
                        SELECT
                            count(*)::integer AS "PartCount",
                            coalesce(sum(file."DurationMs"), 0)::bigint AS "KnownMs",
                            coalesce(bool_or(file."DurationMs" IS NULL), FALSE) AS "HasUnknownLength",
                            (array_agg(file."Id" ORDER BY file."PartNumber" NULLS LAST, file."Id"))[1] AS "FirstFileId"
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                    ) AS parts ON parts."PartCount" > 0
                    JOIN "StoredFiles" AS first ON first."Id" = parts."FirstFileId"
                    JOIN "LibraryRoots" AS root ON root."Id" = first."LibraryRootId"
                    LEFT JOIN "ListeningProgress" AS place ON place."ProfileId" = @ProfileId
                        AND place."WorkId" = asset."WorkId"
                        AND place."WorkEditionId" = version."WorkEditionId"
                        AND place."WorkUnitId" IS NOT DISTINCT FROM asset."WorkUnitId"
                WHERE
                    asset."MediaAssetTypeId" = 2
                    AND {filter}
                ORDER BY
                    {order}
                """;
            sql.Parameters.Add(data);
            return sql;
        }

        // The last read of a request: it ends the read to look at the storage for the pictures beside the parts.
        public static async Task<IReadOnlyList<AudiobookV1>> ReadAudiobooksAsync(this LogicContext ctx, IReadOnlyList<AudiobookRowData> rows, StorageAccess storage, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    credit."WorkEditionId",
                    person."Name",
                    credit."Credit"
                FROM
                    "WorkPeople" AS credit
                    JOIN "People" AS person ON person."Id" = credit."PersonId"
                WHERE
                    credit."WorkEditionId" = ANY(@Ids)
                    AND credit."PersonRoleId" = 11
                ORDER BY
                    credit."WorkEditionId",
                    credit."Position"
                LIMIT 5000;
                """;
            sql.Parameters.Add(new AudiobookIdsData([.. rows.Select(row => row.WorkEditionId).Distinct()]));
            var narrators = (await ctx.ReadSql.ReadListAsync<AudiobookNarratorRowData>(sql, ct)).ToLookup(narrator => narrator.WorkEditionId);
            var versions = await ctx.ReadCoverVersionsAsync(rows, storage, ct);
            return [.. rows.Select(row =>
            {
                // A completed audiobook that got a new part is unfinished again.
                var isCompleted = row.IsCompleted && !(row.PositionMs is { } place && AudiobookTimeline.HasGrown(row.KnownMs, place));
                return new AudiobookV1(row.MediaAssetId, row.EditionFormatId, row.EditionTitle ?? row.BookTitle, row.EditionName, row.LanguageCode,
                    [.. narrators[row.WorkEditionId].Select(narrator => new AudiobookNarratorV1(narrator.Name, narrator.Credit))], row.Publisher, row.ReleaseYear, row.VolumeNumber,
                    TotalMs(row), row.PartCount, row.PositionMs, isCompleted, row.UpdatedAt, CoverUrl(row, versions[row.MediaAssetId]));
            })];
        }

        public static long? TotalMs(AudiobookRowData row) => row.HasUnknownLength || row.KnownMs == 0 ? null : row.KnownMs;

        // The picture inside the first file is named by that file's id, size and time, so a new file brings a new address.
        public static string CoverKey(AudiobookRowData row) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"audiobook:{row.FirstFileId}:{row.FirstSizeBytes}:{row.FirstModifiedAt.Ticks}"))))[..32];

        // The version of a cover: the file, and with a picture beside the parts that too, so a changed one brings a new address.
        public static string CoverVersion(AudiobookRowData row, IReadOnlyList<BesidePicture> pictures) => pictures.Count == 0 ? CoverKey(row)[..12]
            : CoverKey(row)[..12] + "-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(BesidePictures.Identity(pictures))))[..8];

        public static string BesideCoverKey(AudiobookRowData row, IReadOnlyList<BesidePicture> pictures) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CoverKey(row) + BesidePictures.Identity(pictures))))[..32];

        public static string CoverUrl(AudiobookRowData row, string version) => FormattableString.Invariant($"/api/v1/audiobooks/{row.MediaAssetId}/cover?v={version}");

        // The cover version of each row. Ends the read, so no connection is held while the storage is asked; a storage out of reach is asked once and leaves the file's version.
        public static async Task<Dictionary<long, string>> ReadCoverVersionsAsync(this LogicContext ctx, IReadOnlyList<AudiobookRowData> rows, StorageAccess storage, CancellationToken ct)
        {
            var mounts = new Dictionary<long, StorageMountData>();
            foreach (var id in rows.Select(row => row.StorageMountId).Distinct())
            {
                mounts[id] = await ctx.ReadStorageMountAsync(id, ct);
            }

            await ctx.EndReadAsync(ct);
            var unreachable = new HashSet<long>();
            var versions = new Dictionary<long, string>();
            foreach (var row in rows)
            {
                IReadOnlyList<BesidePicture> pictures = [];
                if (!unreachable.Contains(row.StorageMountId))
                {
                    try
                    {
                        pictures = await BesidePictures.FindAsync(storage.Open(mounts[row.StorageMountId]), row.RootRelativePath, row.FirstRelativePath, ct);
                    }
                    catch (Exception exception) when (exception is NasMountException or ServiceUnavailableException or IOException)
                    {
                        unreachable.Add(row.StorageMountId);
                    }
                }

                versions[row.MediaAssetId] = CoverVersion(row, pictures);
            }

            return versions;
        }

        // The parts and the chapters over the whole length of each asset. A part without chapters of its own is one chapter with its title.
        public static async Task<Dictionary<long, (IReadOnlyList<AudiobookPartV1> Parts, IReadOnlyList<AudiobookChapterV1> Chapters)>> ReadContentsAsync(this LogicContext ctx,
            long[] mediaAssetIds, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."MediaAssetId",
                    file."Id" AS "StoredFileId",
                    file."PartNumber",
                    file."PartTitle",
                    file."DurationMs"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."MediaAssetId" = ANY(@Ids) AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                ORDER BY
                    file."MediaAssetId",
                    file."PartNumber" NULLS LAST,
                    file."Id"
                LIMIT 1000 * cardinality(@Ids);
                """;
            sql.Parameters.Add(new AudiobookIdsData(mediaAssetIds));
            var files = await ctx.ReadSql.ReadListAsync<AudiobookPartRowData>(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    chapter."StoredFileId",
                    chapter."StartMs",
                    chapter."EndMs",
                    chapter."Title"
                FROM
                    "StoredFiles" AS file
                    JOIN "MediaChapters" AS chapter ON chapter."StoredFileId" = file."Id"
                WHERE
                    file."MediaAssetId" = ANY(@Ids) AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                ORDER BY
                    chapter."StoredFileId",
                    chapter."ChapterIndex"
                LIMIT 5000 * cardinality(@Ids);
                """;
            sql.Parameters.Add(new AudiobookIdsData(mediaAssetIds));
            var inside = (await ctx.ReadSql.ReadListAsync<AudiobookChapterRowData>(sql, ct)).ToLookup(chapter => chapter.StoredFileId);

            return files.GroupBy(file => file.MediaAssetId).ToDictionary(group => group.Key, group =>
            {
                var rows = group.ToList();
                var timeline = new AudiobookTimeline([.. rows.Select(file => file.DurationMs)]);
                var parts = new List<AudiobookPartV1>();
                var chapters = new List<AudiobookChapterV1>();
                for (var index = 0; index < rows.Count; index++)
                {
                    var file = rows[index];
                    var number = file.PartNumber ?? index + 1;
                    var offset = timeline.Offset(index);
                    parts.Add(new AudiobookPartV1(number, file.PartTitle, offset, file.DurationMs));
                    if (!inside[file.StoredFileId].Any())
                    {
                        chapters.Add(new AudiobookChapterV1(chapters.Count + 1, file.PartTitle, offset, file.DurationMs, number));
                    }

                    foreach (var chapter in inside[file.StoredFileId])
                    {
                        chapters.Add(new AudiobookChapterV1(chapters.Count + 1, string.IsNullOrWhiteSpace(chapter.Title) ? null : chapter.Title, offset + chapter.StartMs,
                            chapter.EndMs - chapter.StartMs, number));
                    }
                }

                return ((IReadOnlyList<AudiobookPartV1>)parts, (IReadOnlyList<AudiobookChapterV1>)chapters);
            });
        }
    }
}
