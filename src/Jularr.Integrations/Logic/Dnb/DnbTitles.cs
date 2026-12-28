using System.Text;
using System.Text.RegularExpressions;
using Jularr.Integrations.Data.Dnb;

namespace Jularr.Integrations.Logic.Dnb
{
    // Which records are the same title. No calls: names and dates in, titles out.
    internal static partial class DnbTitles
    {
        [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
        private static partial Regex Bracketed();

        // "Simon Jäger liest …": two to four capitalised words before "liest".
        [GeneratedRegex(@"^\s*(?:\p{Lu}[\p{L}.'-]*\s+){2,4}liest\s+")]
        private static partial Regex ReadsPrefix();

        [GeneratedRegex(@"\s+[-–—:]\s+(?:(?:kein|ein)\s+)?(?:psycho-?)?(?:thriller|roman|kriminalroman|krimi)\s*$", RegexOptions.IgnoreCase)]
        private static partial Regex GenreSuffix();

        [GeneratedRegex(@"[^\p{L}\p{Nd}]+")]
        private static partial Regex NotWord();

        [GeneratedRegex("^(?:der|die|das|ein|eine|the|a|an) (?=.)")]
        private static partial Regex Article();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Space();

        // The DNB writes decomposed umlauts and marks the article that does not sort with U+0098 and U+009C.
        public static string Plain(string text) => text.Normalize(NormalizationForm.FormC).Replace("\u0098", "").Replace("\u009c", "").Trim();

        // The title as a person names it: without "(Ungekürzte Lesung)", "X liest Y," and "- Kein Thriller".
        public static string Clean(string title, string authorName)
        {
            var text = Bracketed().Replace(Plain(title), " ");
            if (ReadsPrefix().Match(text) is { Success: true } reads)
            {
                text = text[reads.Length..];
                if (text.StartsWith(authorName, StringComparison.OrdinalIgnoreCase))
                {
                    text = text[authorName.Length..].TrimStart(' ', ',', ':');
                }
            }

            text = Space().Replace(GenreSuffix().Replace(text.TrimEnd(), ""), " ").Trim(' ', ',', ':', '-');
            return text.Length > 0 ? text : Plain(title);
        }

        // Without case, punctuation and the leading article.
        public static string Key(string title, string authorName) =>
            Article().Replace(NotWord().Replace(Clean(title, authorName).ToLowerInvariant(), " ").Trim(), "");

        public static bool IsAudioPlay(DnbRecord record) =>
            new[] { record.Title, record.Subtitle, record.Edition }.Any(text => text is not null && Plain(text).Contains("Hörspiel", StringComparison.OrdinalIgnoreCase));

        public static IReadOnlyList<DnbTitle> Group(IReadOnlyList<DnbRecord> records, string authorName) =>
            [.. records
                .GroupBy(record => (Key: Cut(Key(record.Title, authorName), 500), IsAudioPlay: IsAudioPlay(record)))
                .Where(group => group.Key.Key.Length > 0)
                .Select(group => new DnbTitle(group.Key.Key, group.Key.IsAudioPlay,
                    Cut(group.Select(record => Clean(record.Title, authorName)).OrderBy(title => title.Length).ThenBy(title => title, StringComparer.Ordinal).First(), 500),
                    [.. group.SelectMany(record => record.Narrators).Distinct().Take(10)],
                    Earliest(group.Select(record => record.Date)),
                    [.. group.SelectMany(record => record.Isbns).Distinct().Take(40)]))];

        // The earliest year; within it a month says more than the year alone.
        private static string? Earliest(IEnumerable<string?> dates) =>
            dates.OfType<string>().OrderBy(date => date[..4], StringComparer.Ordinal).ThenBy(date => date.Length == 4).ThenBy(date => date, StringComparer.Ordinal).FirstOrDefault();

        private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
    }
}
