using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;

namespace Jularr.Backend.Logic.Acquisition
{
    // The one cutoff and upgrade policy of every media type (Movie, TV, Anime, Music, Books).
    internal static class UpgradePolicy
    {
        public static int RankOf(QualityProfile profile, string? quality)
        {
            if (string.IsNullOrWhiteSpace(quality))
            {
                return int.MaxValue;
            }

            var item = profile.Item(quality);
            var index = Array.FindIndex(profile.QualityOrder, entry => entry.Equals(item, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? int.MaxValue : index;
        }

        // The best (lowest-ranked) known quality among the installed versions of one target, or null when none is comparable.
        public static string? Best(QualityProfile profile, IEnumerable<string?> qualities) =>
            qualities
                .Where(quality => RankOf(profile, quality) != int.MaxValue)
                .OrderBy(quality => RankOf(profile, quality))
                .FirstOrDefault();

        // Whether the installed quality reaches the profile's upgrade cutoff.
        public static bool IsCutoffMet(QualityProfile profile, string? installedQuality)
        {
            var cutoffRank = RankOf(profile, profile.UpgradeCutoffQuality);
            var rank = RankOf(profile, installedQuality);
            return cutoffRank != int.MaxValue && rank != int.MaxValue && rank <= cutoffRank;
        }

        public static UpgradeAssessment Assess(QualityProfile profile, string? installedQuality)
        {
            ArgumentNullException.ThrowIfNull(profile);

            var rank = RankOf(profile, installedQuality);
            if (rank == int.MaxValue)
            {
                return new UpgradeAssessment(UpgradeState.Final, new ReleaseReason("InstalledQualityUnknown"));
            }

            if (!profile.UpgradeAllowed)
            {
                return new UpgradeAssessment(UpgradeState.Final, new ReleaseReason("UpgradesDisabled"));
            }

            if (IsCutoffMet(profile, installedQuality))
            {
                return new UpgradeAssessment(UpgradeState.Final, new ReleaseReason("CutoffMet", installedQuality));
            }

            return rank == 0
                ? new UpgradeAssessment(UpgradeState.Final, new ReleaseReason("BestQuality", installedQuality))
                : new UpgradeAssessment(UpgradeState.Upgradable, new ReleaseReason("BelowCutoff", installedQuality));
        }

        // Whether a candidate is a meaningful upgrade of what is installed: a better quality below the cutoff, or as in Sonarr the same quality with
        // a format score higher by at least the increment while the installed one is below the cutoff score.
        public static bool IsUpgrade(QualityProfile profile, string? installedQuality, string? candidateQuality, bool upgradeUnknownInstalled = false,
            int? installedFormatScore = null, int? candidateFormatScore = null, IReadOnlyList<string>? installedLanguages = null, IReadOnlyList<string>? candidateLanguages = null)
        {
            ArgumentNullException.ThrowIfNull(profile);

            var installed = RankOf(profile, installedQuality);
            var candidate = RankOf(profile, candidateQuality);
            if (!profile.UpgradeAllowed || installed == int.MaxValue && !upgradeUnknownInstalled)
            {
                return false;
            }

            // A video's language comes before its quality: a release that serves the chain better replaces the file, one that serves it worse never does (both audios must be known).
            if (profile.IsVideo && installedLanguages is { Count: > 0 } && candidateLanguages is { Count: > 0 })
            {
                if (IsBetterLanguage(profile, candidateLanguages, installedLanguages)) return true;
                if (IsBetterLanguage(profile, installedLanguages, candidateLanguages)) return false;
            }

            var formatUpgrade = installedFormatScore is { } before && candidateFormatScore is { } after
                && before < profile.CutoffFormatScore && after >= before + Math.Max(1, profile.MinimumUpgradeFormatScore);
            if (candidate < installed)
            {
                return formatUpgrade || !IsCutoffMet(profile, installedQuality)
                    && (installed == int.MaxValue || installed - candidate >= Math.Max(1, profile.UpgradeMinimumQualitySteps));
            }

            var languageUpgrade = profile.IsBook && installedLanguages is not null && candidateLanguages is not null
                && candidateFormatScore >= installedFormatScore && LanguageRank(profile, candidateLanguages) < LanguageRank(profile, installedLanguages);
            return candidate == installed && (formatUpgrade || languageUpgrade);
        }

        // Requests supply the ordered languages; a quality group and format score still decide before this tie-break.
        public static int LanguageRank(QualityProfile profile, IReadOnlyList<string> languages)
        {
            if (profile.LanguageOrder.Length == 0) return 0;
            var best = languages.Select(language => Array.FindIndex(profile.LanguageOrder, wanted => Same(wanted, language)))
                .Where(index => index >= 0).DefaultIfEmpty(-1).Min();
            return best >= 0 ? best : languages.Count == 0 ? profile.LanguageOrder.Length : profile.LanguageOrder.Length + 1;
        }

        // The first languages of the chains (every open chain of the target) the audio covers.
        public static string[] FirstLanguages(QualityProfile profile) =>
            [.. profile.LanguageOrder.Take(Math.Min(profile.FirstLanguages ?? profile.LanguageOrder.Length, profile.LanguageOrder.Length))];

        public static string[] FirstsIn(QualityProfile profile, IReadOnlyList<string> languages) =>
            [.. FirstLanguages(profile).Where(first => Carries(languages, first))];

        public static int FirstsCovered(QualityProfile profile, IReadOnlyList<string> languages) => FirstsIn(profile, languages).Length;

        // The file has a first language the release lacks: it would have to stay beside the release (both audios must be known).
        public static bool LosesFirstLanguage(QualityProfile profile, IReadOnlyList<string> installed, IReadOnlyList<string> candidate) =>
            profile.IsVideo && candidate.Count > 0 && FirstsIn(profile, installed).Any(first => !Carries(candidate, first));

        public static bool Carries(IReadOnlyList<string> languages, string wanted) => languages.Any(language => Same(wanted, language));

        // A video file whose audio is known but lacks a first language of the chains (one of several first languages too): a release that has it may replace the file.
        public static bool FirstLanguageOpen(QualityProfile profile, IReadOnlyList<string> languages) =>
            profile.IsVideo && languages.Count > 0 && FirstLanguages(profile) is { Length: > 0 } firsts && FirstsCovered(profile, languages) < firsts.Length;

        // How well a video's audio serves the chain: the first languages it covers (more is better: a Multi release has all of them), then the step it stands in
        // (first, second, original, another language, unknown).
        public static (int Covered, int Step) LanguageValue(QualityProfile profile, IReadOnlyList<string> languages)
        {
            var firsts = Math.Min(profile.FirstLanguages ?? profile.LanguageOrder.Length, profile.LanguageOrder.Length);
            var best = languages.Select(language => Array.FindIndex(profile.LanguageOrder, wanted => Same(wanted, language))).Where(index => index >= 0).DefaultIfEmpty(-1).Min();
            var step = best >= 0 ? best < firsts ? 0 : 1 : IsOriginal(profile, languages) ? 2 : languages.Count > 0 ? 3 : 4;
            return (FirstsCovered(profile, languages), step);
        }

        public static bool IsBetterLanguage(QualityProfile profile, IReadOnlyList<string> languages, IReadOnlyList<string> than)
        {
            var (covered, step) = LanguageValue(profile, languages);
            var (otherCovered, otherStep) = LanguageValue(profile, than);
            return covered > otherCovered || covered == otherCovered && step < otherStep;
        }

        // The file carries one of the languages a request asks for.
        public static bool IsRequested(QualityProfile profile, IReadOnlyList<string> languages) => languages.Any(language => profile.LanguageOrder.Any(wanted => Same(wanted, language)));

        // The file carries one of the languages a book is wanted in, covered by a file or not.
        public static bool IsWantedLanguage(QualityProfile profile, IReadOnlyList<string> languages) => languages.Any(language => profile.WantedLanguages.Any(wanted => Same(wanted, language)));

        // The file carries the original language of the work; it is the next choice after the asked ones.
        public static bool IsOriginal(QualityProfile profile, IReadOnlyList<string> languages) =>
            profile.OriginalLanguage is { Length: > 0 } original && languages.Any(language => Same(original, language));

        // The fallback when no file carries an asked language: the original language, English, or nothing. Flexible (Any) allows the original language here and shows
        // every other language to a person in the manual search; no automatic choice takes a language that is neither asked for nor allowed, nor a file that states none.
        public static bool IsFallback(QualityProfile profile, IReadOnlyList<string> languages) => profile.LanguageFallback switch
        {
            LanguageFallbackType.English => languages.Any(language => Same("EN", language)),
            LanguageFallbackType.None => false,
            _ => IsOriginal(profile, languages)
        };

        private static bool Same(string wanted, string language) =>
            language.StartsWith(wanted, StringComparison.OrdinalIgnoreCase) || wanted.StartsWith(language, StringComparison.OrdinalIgnoreCase);
    }
}
