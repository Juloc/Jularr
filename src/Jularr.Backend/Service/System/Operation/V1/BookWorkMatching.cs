using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.System.Operation.V1
{
    // Names the Work a book title and its path stand for: a Work here, else one of the catalog.
    internal sealed class BookWorkMatching(MetadataCatalog catalog)
    {
        // The titles of the Works of this kind, as the words that name them.
        public async Task<IReadOnlyList<(long Id, HashSet<string> Words)>> ReadKnownWordsAsync(LogicContext context, MediaSubtype? subtype, CancellationToken ct)
        {
            var known = await context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT work."Id", work."CanonicalTitle" AS "Title"
                    FROM "Works" AS work
                    WHERE work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS NOT DISTINCT FROM @MediaSubtypeId
                    UNION
                    SELECT name."WorkId", name."Title"
                    FROM "WorkTitles" AS name
                    JOIN "Works" AS work ON work."Id" = name."WorkId"
                    WHERE work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS NOT DISTINCT FROM @MediaSubtypeId;
                    """;
                sql.Parameters.Add(new BookSubtypeData(subtype));
                return ctx.ReadSql.ReadListAsync<BookWorkTitleData>(sql, ct);
            }, ct);
            return known.Select(work => (work.Id, Words: TitleMatcher.SignificantWords(work.Title))).Where(work => work.Words.Count > 0).ToArray();
        }

        private static readonly string[] ReleaseNoise =
        [
            "retail", "epub", "ebook", "pdf", "mobi", "azw3", "repack", "proper", "german", "english", "swedish", "danish", "french", "spanish", "italian", "dutch",
            "manga", "digital", "vol", "volume"
        ];

        // The words of a path or title that name the book: release tags, years and a trailing "-GROUP" are noise.
        internal static HashSet<string> BookWords(string value)
        {
            var words = TitleMatcher.SignificantWords(global::System.Text.RegularExpressions.Regex.Replace(value, @"-[A-Za-z0-9]+$", string.Empty));
            words.RemoveWhere(word => ReleaseNoise.Contains(word, StringComparer.OrdinalIgnoreCase) || word.Length == 4 && word.All(char.IsAsciiDigit));
            return words;
        }

        public async Task<(long? WorkId, bool UsedCatalog, string? Why, bool Failed)> FindBookWorkAsync(LogicContext context, string title, MediaSubtype? subtype, string relativePath,
            IReadOnlyList<(long Id, HashSet<string> Words)> knownWords, bool catalogAllowed, CancellationToken ct)
        {
            // A Work here: its title is exactly the folder's words, else (two words or more) lies inside the path's words, when only one Work does.
            var dot = relativePath.LastIndexOf('.');
            var pathWords = BookWords(dot > 0 ? relativePath[..dot] : relativePath);
            var wanted = BookWords(title);
            var exact = knownWords.Where(work => work.Words.SetEquals(wanted)).Select(work => work.Id).Distinct().ToArray();
            if (exact.Length == 1)
            {
                return (exact[0], false, null, false);
            }

            if (exact.Length == 0)
            {
                var inside = knownWords.Where(work => work.Words.Count >= 2 && work.Words.IsSubsetOf(pathWords)).Select(work => work.Id).Distinct().ToArray();
                if (inside.Length == 1)
                {
                    return (inside[0], false, null, false);
                }
            }
            else
            {
                return (null, false, "several Works here have that title", false);
            }

            if (!catalogAllowed)
            {
                return (null, false, "the catalog is not asked now", false);
            }

            // The catalog: the folder's name, and for "Author - Title" the title part alone.
            var query = string.Join(' ', title.Split([' ', '.', '_'], StringSplitOptions.RemoveEmptyEntries));
            IReadOnlyList<MetadataSearchResultV1> results;
            try
            {
                results = await catalog.SearchAsync(context, MediaType.Book, subtype, query, null, ct);
                if (results.Count == 0 && query.Contains(" - ", StringComparison.Ordinal))
                {
                    results = await catalog.SearchAsync(context, MediaType.Book, subtype, query[(query.LastIndexOf(" - ", StringComparison.Ordinal) + 3)..], null, ct);
                }
            }
            catch (ServiceUnavailableException exception)
            {
                return (null, true, "the catalog is unavailable: " + exception.Message, true);
            }

            // Best first: exactly the folder's words as title with its author in the path, then the first (most relevant) entry with exactly that title,
            // then an entry whose title and author both lie inside the path's words.
            bool AuthorInPath(MetadataSearchResultV1 result) => result.Author is { Length: > 0 } author && BookWords(author).IsSubsetOf(pathWords);
            bool SameTitle(MetadataSearchResultV1 result) => BookWords(result.Title).SetEquals(wanted)
                || result.OriginalTitle is { } original && BookWords(original).SetEquals(wanted);
            bool TitleInPath(MetadataSearchResultV1 result) => BookWords(result.Title) is { Count: > 0 } words && words.IsSubsetOf(pathWords);
            var chosen = results.FirstOrDefault(result => SameTitle(result) && AuthorInPath(result))
                ?? results.FirstOrDefault(SameTitle)
                ?? results.FirstOrDefault(result => TitleInPath(result) && AuthorInPath(result));
            if (chosen is null)
            {
                return (null, true, results.Count + " catalog entries, none with that title", false);
            }

            if (chosen.WorkId is { } existing)
            {
                return (existing, true, null, false);
            }

            try
            {
                return (await catalog.ImportAsync(context, MediaType.Book, subtype, chosen.Namespace, chosen.ExternalId, ct), true, null, false);
            }
            catch (Exception exception) when (exception is KeyNotFoundException or DataValidationException)
            {
                return (null, true, "the import of " + chosen.Namespace + " " + chosen.ExternalId + " failed: " + exception.GetType().Name, false);
            }
            catch (ServiceUnavailableException exception)
            {
                return (null, true, "the catalog is unavailable: " + exception.Message, true);
            }
        }
    }
}
