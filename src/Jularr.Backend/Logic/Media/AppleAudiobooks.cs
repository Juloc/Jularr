using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Jularr.Backend.Logic.Reading;
using Jularr.Integrations.Data.Apple;
using Jularr.Integrations.Logic.Dnb;

namespace Jularr.Backend.Logic.Media
{
    // One title of an author as Apple lists it, in one language, as a reading or an audio play. Date is "yyyy-MM".
    internal sealed record AppleTitle(string Language, bool IsAudioPlay, string Key, string Title, string? FirstDate);

    // Which of Apple's results are the author's titles. No calls: results in, titles out.
    internal static partial class AppleAudiobooks
    {
        [GeneratedRegex("<[^>]*>")]
        private static partial Regex Tags();

        [GeneratedRegex("^(?<month>(19|20|21)[0-9]{2}-(0[1-9]|1[0-2]))-")]
        private static partial Regex Released();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Space();

        // German and English titles the author wrote. Without a clear language a result is left out.
        public static IReadOnlyList<AppleTitle> Titles(IReadOnlyList<AppleAudiobook> found, string authorName)
        {
            var author = Plain(authorName);
            return [.. found
                .Where(item => item.ArtistName.Split(',', '&').Any(person => Plain(person) == author))
                .Select(item => (Item: item, Language: Language(item.Description)))
                .Where(result => result.Language is "de" or "en")
                .GroupBy(result => (Language: result.Language!,
                    IsAudioPlay: IsAudioPlay(result.Item.CollectionName),
                    Key: Cut(DnbTitles.Key(result.Item.CollectionName, authorName), 500)))
                .Where(group => group.Key.Key.Length > 0)
                .Select(group => new AppleTitle(group.Key.Language, group.Key.IsAudioPlay, group.Key.Key,
                    Cut(group.Select(result => DnbTitles.Clean(result.Item.CollectionName, authorName)).OrderBy(title => title.Length).ThenBy(title => title, StringComparer.Ordinal).First(), 500),
                    group.Select(result => Released().Match(result.Item.ReleaseDate ?? "") is { Success: true } date ? date.Groups["month"].Value : null)
                        .Where(date => date is not null).Order(StringComparer.Ordinal).FirstOrDefault()))];
        }

        private static string? Language(string? description) =>
            description is null ? null : ReadingLanguage.Guess(WebUtility.HtmlDecode(Tags().Replace(description, " ")));

        private static bool IsAudioPlay(string title)
        {
            var plain = DnbTitles.Plain(title);
            return plain.Contains("Hörspiel", StringComparison.OrdinalIgnoreCase) || plain.Contains("Dramatized Adaptation", StringComparison.OrdinalIgnoreCase);
        }

        // Case, accents and spacing aside.
        private static string Plain(string name) =>
            Space().Replace(new string([.. name.Normalize(NormalizationForm.FormD).Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)]), " ")
                .Trim().ToLowerInvariant();

        private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
    }
}
