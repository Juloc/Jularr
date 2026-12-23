using System.Diagnostics;
using System.Globalization;
using System.Text;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Listening.V1;
using Jularr.Integrations.Data.Common;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.System.Operation.V1
{
    // Makes the audio files of a book library the audiobooks of their books (docs/plans/audiobooks.md). I/O and catalog questions stay outside transactions.
    internal sealed class AudiobookIdentification(BookWorkMatching books, CoverStore covers, ILogger<AudiobookIdentification> logger)
    {
        private const int MaximumFolderFiles = 1000;

        // Returns whether folders were left because the catalog failed or the time was up, so that the next scan takes them.
        public async Task<bool> IdentifyAsync(LogicContext context, long libraryRootId, MediaSubtype? subtype, StorageFiles storage, string directory, CancellationToken ct)
        {
            var audio = new List<AudiobookScanFileData>();
            for (var afterId = 0L; ;)
            {
                var files = await context.ExecuteBatchAsync((ctx, token) => ReadFilesAsync(ctx, new StoredFileCursorData(libraryRootId, afterId), token), ct);
                if (files.Count == 0)
                {
                    break;
                }

                afterId = files[^1].Id;
                audio.AddRange(files.Where(file => LibraryFileTypes.GetAssetType(file.RelativePath) == MediaAssetType.Audio));
            }

            // A folder is read whole as soon as one of its files is new, changed or not yet part of an audiobook. What no scan has looked for yet comes first.
            var folders = audio.GroupBy(file => AudiobookFiles.FolderKey(file.RelativePath))
                .Where(folder => folder.Any(file => file.WorkId is null || file.EditionFormatId is not (EditionFormat.Audiobook or EditionFormat.AudioPlay) || !file.IsTagsChecked))
                .OrderByDescending(folder => folder.Any(file => !file.IsTagsChecked))
                .Select(folder => folder.ToArray()).ToArray();
            var search = new Search(subtype);
            foreach (var folder in folders)
            {
                var name = folder[0].RelativePath;
                if (folder.Length > MaximumFolderFiles)
                {
                    logger.LogWarning("Library scan {LibraryRootId}: the folder of {Example} holds more than {Maximum} audio files and is left as it is", libraryRootId, name, MaximumFolderFiles);
                    continue;
                }

                try
                {
                    var reasons = await IdentifyFolderAsync(context, folder, search, storage, directory, ct);
                    if (reasons.Count > 0)
                    {
                        logger.LogWarning("Library scan {LibraryRootId}: the folder of {Example} stays unassigned ({Reasons})", libraryRootId, name, string.Join("; ", reasons));
                    }
                }
                catch (Exception exception) when (exception is DataValidationException or IOException or UnauthorizedAccessException or NasMountException)
                {
                    logger.LogWarning(exception, "Library scan {LibraryRootId}: the audiobook of {Example} could not be read or saved", libraryRootId, name);
                }
            }

            await KeepPostersAsync(context, libraryRootId, storage, directory, ct);

            // Each further scan must have answered something new, else a catalog that is down would start one after the other.
            return search.Deferred && search.Answered;
        }

        // A book without an e-book and without a poster shows the audiobook's cover: the picture in its first file, else the one beside it.
        private async Task KeepPostersAsync(LogicContext context, long libraryRootId, StorageFiles storage, string directory, CancellationToken ct)
        {
            var targets = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadAudiobookPosterTargetsAsync(libraryRootId, token), ct);
            foreach (var target in targets)
            {
                try
                {
                    var path = StoragePath.Combine(directory, target.RelativePath);
                    (byte[] Bytes, string ContentType)? cover;
                    await using (var file = await storage.OpenReadAsync(path, ct))
                    await using (var limited = new ReadBudgetStream(file, CoverClient.MaximumBytes + 4 * 1024 * 1024))
                    {
                        cover = await Task.Run(() => AudioTagReader.ReadCover(StoragePath.Name(path), limited), ct);
                    }

                    cover ??= await BesidePictures.ReadAsync(storage, await BesidePictures.FindAsync(storage, directory, target.RelativePath, ct), ct);

                    // Without a picture the empty answer is remembered for a week.
                    await covers.StoreFileAsync(context, target.WorkId, cover?.Bytes ?? [], cover?.ContentType ?? "", ct);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException or InvalidDataException)
                {
                    logger.LogWarning(exception, "Library scan {LibraryRootId}: the cover of {Example} could not be kept", libraryRootId, target.RelativePath);
                }
            }
        }

        // Returns why recordings of this folder found no book.
        private async Task<IReadOnlyCollection<string>> IdentifyFolderAsync(LogicContext context, AudiobookScanFileData[] folder, Search search, StorageFiles storage, string directory,
            CancellationToken ct)
        {
            var sources = new List<AudiobookSourceFile>(folder.Length);
            foreach (var file in folder)
            {
                var path = StoragePath.Combine(directory, file.RelativePath);
                await using var stream = await storage.OpenReadAsync(path, ct);
                var tags = await Task.Run(() => AudioTagReader.ReadAudiobook(StoragePath.Name(path), stream), ct);
                sources.Add(new AudiobookSourceFile(file.Id, file.RelativePath, tags, file.Language, file.WorkId));
            }

            var byId = folder.ToDictionary(file => file.Id);
            var reasons = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (book, files, isNew) in AudiobookFiles.Group(sources)
                .Select(book => (Book: book, Files: book.Parts.Select(part => byId[part.StoredFileId]).ToArray()))
                .Select(found => (found.Book, found.Files, IsNew: found.Files.Any(file => !file.IsTagsChecked)))
                .OrderByDescending(found => found.IsNew))
            {
                search.IsOpen = false;
                var (workId, why) = await FindWorkAsync(context, book, files, search, ct);
                search.Deferred |= isNew && search.IsOpen;
                search.Answered |= isNew && !search.IsOpen;
                if (workId is null)
                {
                    reasons.Add(why!);
                    if (isNew && !search.IsOpen)
                    {
                        await context.ExecuteBatchAsync((ctx, token) => ctx.MarkTagsCheckedAsync(new AudiobookIdsData([.. files.Select(file => file.Id)]), token), ct);
                    }

                    continue;
                }

                // A volume a person chose stays.
                var volume = files.FirstOrDefault(file => file.IsProtected && file.VolumeNumber is not null)?.VolumeNumber ?? book.VolumeNumber;
                var data = AudiobookLogic.DataOf(book, workId.Value, volume);
                var handSet = files.FirstOrDefault(file => file.IsProtected && file.EditionFormatId is EditionFormat.Audiobook or EditionFormat.AudioPlay)?.Id;
                await context.ExecuteBatchAsync(async (ctx, token) =>
                    await ctx.SaveAudiobookAsync(handSet is { } fileId ? await ctx.KeepHandSetAsync(data, fileId, token) : data, token), ct);
            }

            return reasons;
        }

        // A person's placement, else the ids in the tags, else the one Work the files already belong to, else the title, as the scan matches books.
        private async Task<(long? WorkId, string? Why)> FindWorkAsync(LogicContext context, Audiobook book, AudiobookScanFileData[] files, Search search, CancellationToken ct)
        {
            var placed = files.Where(file => file.IsProtected && file.WorkId is not null).Select(file => file.WorkId!.Value).Distinct().ToArray();
            if (placed.Length > 0)
            {
                return placed.Length == 1 ? (placed[0], null) : (null, "files placed by hand belong to several works");
            }

            if (book.Isbn is not null || book.AniListId is not null)
            {
                var identity = new AudiobookIdentityData(book.Isbn, book.AniListId?.ToString(CultureInfo.InvariantCulture));
                var named = await context.ExecuteBatchAsync((ctx, token) => ReadIdentifiedWorksAsync(ctx, identity, token), ct);
                if (named.Count > 1)
                {
                    return (null, "the ids in the tags name several works");
                }

                if (named.Count == 1)
                {
                    return await CheckAuthorAsync(context, named[0].Id, book, ct);
                }
            }

            if (book.WorkIds.Count > 0)
            {
                return book.WorkIds.Count == 1 ? (book.WorkIds[0], null) : (null, "its files belong to several works");
            }

            var path = files[0].RelativePath;
            var why = "no title";
            var inTime = search.Lookups == 0 || search.Elapsed.Elapsed < ExecuteLibraryScanV1.LookupBudget;
            foreach (var title in new[] { book.SearchTitle, MediaPathParser.Parse(path, MediaType.Book).Title }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (title.Length is 0 or > 500)
                {
                    continue;
                }

                if (!search.Found.TryGetValue((title, book.Author), out var found))
                {
                    search.KnownWords ??= await books.ReadKnownWordsAsync(context, search.Subtype, ct);
                    var catalogAllowed = search.Failures < 3 && inTime;
                    // The author stands in the path, so that an entry by that author wins.
                    var (workId, usedCatalog, reason, failed) = await books.FindBookWorkAsync(context, title, search.Subtype, book.Author is null ? path : book.Author + "/" + path,
                        search.KnownWords, catalogAllowed, ct);
                    if (usedCatalog)
                    {
                        search.Lookups++;
                        search.Failures = failed ? search.Failures + 1 : 0;

                        // Open Library answers a burst of questions with errors; one question a second is welcome.
                        await Task.Delay(TimeSpan.FromSeconds(1), ct);
                    }

                    search.Found[(title, book.Author)] = found = (workId, reason, workId is null && (failed || !catalogAllowed));
                }

                search.IsOpen |= found.IsOpen;

                if (found.WorkId is { } id)
                {
                    search.IsOpen = false;
                    return await CheckAuthorAsync(context, id, book, ct);
                }

                why = found.Why!;
            }

            return (null, why);
        }

        private static async Task<(long? WorkId, string? Why)> CheckAuthorAsync(LogicContext context, long workId, Audiobook book, CancellationToken ct)
        {
            if (book.Author is null)
            {
                return (workId, null);
            }

            var work = await context.ExecuteBatchAsync((ctx, token) => ReadAuthorAsync(ctx, new WorkIdData(workId), token), ct);
            return Contradicts(book.Author, work?.Creator) ? (null, "the author in the tags is not the work's author") : (workId, null);
        }

        // Both are known and no last name of one side appears on the other.
        internal static bool Contradicts(string tagAuthors, string? creators)
        {
            static string[][] Names(string value) => [.. value.Split([',', ';', '&', '/'], StringSplitOptions.RemoveEmptyEntries).Select(Words).Where(words => words.Length > 0)];
            static string[] Words(string name)
            {
                var plain = string.Concat(name.Normalize(NormalizationForm.FormD).Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark));
                return new string([.. plain.ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            }

            var tagged = Names(tagAuthors);
            var known = Names(creators ?? "");
            var taggedWords = tagged.SelectMany(words => words).ToHashSet(StringComparer.Ordinal);
            var knownWords = known.SelectMany(words => words).ToHashSet(StringComparer.Ordinal);
            return tagged.Length > 0 && known.Length > 0 && !tagged.Any(words => knownWords.Contains(words[^1])) && !known.Any(words => taggedWords.Contains(words[^1]));
        }

        private static Task<IReadOnlyList<AudiobookScanFileData>> ReadFilesAsync(LogicContext ctx, StoredFileCursorData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."RelativePath",
                    asset."WorkId",
                    unit."Number" AS "VolumeNumber",
                    edition."EditionFormatId",
                    COALESCE(asset."IsProtected", FALSE) AS "IsProtected",
                    file."TagsCheckedAt" IS NOT NULL AS "IsTagsChecked",
                    (
                        SELECT
                            track."Language"
                        FROM
                            "MediaTracks" AS track
                        WHERE
                            track."StoredFileId" = file."Id"
                            AND track."MediaTrackTypeId" = 2
                        ORDER BY
                            track."StreamIndex"
                        LIMIT 1
                    ) AS "Language"
                FROM
                    "StoredFiles" AS file
                    LEFT JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                    LEFT JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                    LEFT JOIN "WorkEditions" AS edition ON edition."Id" = version."WorkEditionId"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId" AND unit."WorkUnitTypeId" = 3
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."Id" > @AfterId
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                ORDER BY
                    file."Id"
                LIMIT 500;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<AudiobookScanFileData>(sql, ct);
        }

        private static Task<IReadOnlyList<WorkIdData>> ReadIdentifiedWorksAsync(LogicContext ctx, AudiobookIdentityData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id"
                FROM
                    "Works" AS work
                    JOIN (
                        SELECT
                            identity."WorkId"
                        FROM
                            "WorkExternalIdentities" AS identity
                        WHERE
                            identity."Namespace" = 'isbn' AND identity."Value" = @Isbn
                            OR identity."Namespace" = 'anilist' AND identity."Value" = @AniListId
                        UNION
                        SELECT
                            edition."WorkId"
                        FROM
                            "WorkEditions" AS edition
                            JOIN "WorkEditionExternalIdentities" AS identity ON identity."WorkEditionId" = edition."Id"
                        WHERE
                            identity."Namespace" = 'isbn' AND identity."Value" = @Isbn
                    ) AS named ON named."WorkId" = work."Id"
                WHERE
                    work."MediaTypeId" = 3;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<WorkIdData>(sql, ct);
        }

        private static Task<AudiobookAuthorData?> ReadAuthorAsync(LogicContext ctx, WorkIdData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    creator."Creator"
                FROM
                    "WorkCreators" AS creator
                WHERE
                    creator."WorkId" = @Id;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadOptionalAsync<AudiobookAuthorData>(sql, ct);
        }

        // What one scan of a root knows and has asked so far.
        private sealed class Search(MediaSubtype? subtype)
        {
            public MediaSubtype? Subtype => subtype;
            public IReadOnlyList<(long Id, HashSet<string> Words)>? KnownWords { get; set; }
            public Dictionary<(string Title, string? Author), (long? WorkId, string? Why, bool IsOpen)> Found { get; } = [];
            public Stopwatch Elapsed { get; } = Stopwatch.StartNew();
            public int Lookups { get; set; }
            public int Failures { get; set; }

            // The recording in hand could not be asked for to the end.
            public bool IsOpen { get; set; }

            // Of the recordings no scan has looked for before: one was left open, one was answered.
            public bool Deferred { get; set; }
            public bool Answered { get; set; }
        }
    }
}
