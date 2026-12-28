using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;

namespace Jularr.Backend.Logic.Acquisition
{
    // The one release-selection engine of automatic and manual acquisition.
    internal static class ReleaseSelectionEngine
    {
        public static SelectionResult Select(QualityProfile profile, IReadOnlyList<SelectionCandidate> candidates)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(candidates);

            var evaluations = candidates.Select(candidate => Evaluate(profile, candidate, false)).ToArray();

            // Last resort of a book request: when no release in the language chain can be taken at all, one whose language is unknown (the name and its title say none) is taken
            // rather than nothing. A strict profile never does, and a release in a known other language is only ever taken by hand.
            if (profile.AppliesLanguages && profile.LanguageOrder.Length > 0 && profile.LanguageFallback != LanguageFallbackType.None
                && !evaluations.Any(evaluation => evaluation.IsSelectable && evaluation.Candidate.Languages.Count > 0))
            {
                evaluations = [.. evaluations.Select(evaluation => evaluation.Reasons[^1].Code == "LanguageUnknown" ? Evaluate(profile, evaluation.Candidate, true) : evaluation)];
            }

            // A complete book outranks a partial one. For books the requested language then wins ahead of
            // source priority; other media retain source priority. Profile rules still decide eligibility.
            var ranked = evaluations
                .OrderBy(evaluation => profile.IsBook && evaluation.Candidate.IsPart ? 1 : 0)
                .ThenByDescending(evaluation => CarriesLeadingLanguage(profile, evaluation.Candidate))
                .ThenByDescending(evaluation => profile.IsVideo ? UpgradePolicy.FirstsCovered(profile, evaluation.Candidate.Languages) : 0)
                .ThenBy(evaluation => profile.AppliesLanguages ? LanguageTier(profile, evaluation.Candidate) : 0)
                .ThenBy(evaluation => profile.IsBook && profile.LanguageFallback == LanguageFallbackType.Any
                    && LanguageTier(profile, evaluation.Candidate) >= OtherKnownStep(profile) ? evaluation.QualityRank : 0)
                .ThenBy(evaluation => evaluation.Candidate.IndexerPriority)
                .ThenBy(evaluation => evaluation.Candidate.IsPart ? 1 : 0)
                .ThenBy(evaluation => evaluation.Decision switch { SelectionDecision.Eligible => 0, SelectionDecision.ManualReview => 1, _ => 2 })
                .ThenBy(evaluation => evaluation.QualityRank)
                .ThenByDescending(evaluation => evaluation.Score?.FormatScore ?? 0)
                .ThenBy(evaluation => !profile.IsVideo || evaluation.Candidate.SizeBytes is not { } size ? 0L
                    : profile.SizePreference switch { SizePreference.Smaller => size, SizePreference.Larger => -size, _ => 0L })
                .ThenBy(evaluation => UpgradePolicy.LanguageRank(profile, evaluation.Candidate.Languages))
                .ThenByDescending(evaluation => evaluation.Candidate.ContextScore)
                .ThenBy(evaluation => evaluation.Candidate.Identity.Confidence)
                .ThenByDescending(evaluation => evaluation.Candidate.Coverage.Utility)
                .ThenByDescending(evaluation => evaluation.ReliabilityPoints)
                .ThenByDescending(evaluation => evaluation.Candidate.PublishedAt)
                .ThenBy(evaluation => PreferredDistance(profile, evaluation))
                .ThenBy(evaluation => evaluation.Candidate.Id, StringComparer.Ordinal)
                .ToArray();

            var winner = ranked.FirstOrDefault(evaluation => evaluation.IsSelectable);
            var runnerUp = winner is null ? null : ranked.SkipWhile(evaluation => !ReferenceEquals(evaluation, winner)).Skip(1).FirstOrDefault(evaluation => evaluation.IsSelectable);
            return new SelectionResult(ranked, winner, winner is null ? null : WinnerReason(profile, winner, runnerUp), OutcomeOf(ranked));
        }

        // A video in the first language of the order (the requester's, else the first account's) goes before one without it.
        private static bool CarriesLeadingLanguage(QualityProfile profile, SelectionCandidate candidate) =>
            profile.IsVideo && profile.LanguageOrder.Length > 0 && UpgradePolicy.Carries(candidate.Languages, profile.LanguageOrder[0]);

        // The step of the language chain a release is in: the first languages, the second ones, then the original language (with subtitles in the chain's languages first, for a
        // video), then another known language and finally an unknown one; the profile's fallback decides what is allowed. A lower step always wins, before source priority and quality.
        private static int LanguageTier(QualityProfile profile, SelectionCandidate candidate)
        {
            var languages = candidate.Languages;
            var firsts = Math.Min(profile.FirstLanguages ?? profile.LanguageOrder.Length, profile.LanguageOrder.Length);
            var steps = profile.LanguageOrder.Length > firsts ? 2 : 1;
            if (UpgradePolicy.IsRequested(profile, languages))
            {
                return UpgradePolicy.LanguageRank(profile, languages) < firsts ? 0 : 1;
            }

            var original = steps + (profile.IsVideo && !candidate.SubtitlesInChain ? 1 : 0);
            if (profile.LanguageFallback == LanguageFallbackType.Any)
            {
                if (UpgradePolicy.IsOriginal(profile, languages)) return original;
                return languages.Count > 0 ? steps + 2 : steps + 3;
            }

            return UpgradePolicy.IsFallback(profile, languages) ? original : steps + 4;
        }

        // The first step whose releases are of another language than the chain's: quality ranks there before source priority (books with a flexible fallback).
        private static int OtherKnownStep(QualityProfile profile) =>
            (profile.LanguageOrder.Length > Math.Min(profile.FirstLanguages ?? profile.LanguageOrder.Length, profile.LanguageOrder.Length) ? 2 : 1) + 2;

        // Closer to the preferred size wins a tie, as in Sonarr.
        private static decimal PreferredDistance(QualityProfile profile, CandidateEvaluation evaluation) =>
            profile.RuntimeMinutes is { } minutes && evaluation.Candidate.SizeBytes is { } bytes && evaluation.Score?.QualityKey is { } quality
            && profile.Sizes.TryGetValue(quality, out var size) && size.Preferred is { } preferred
                ? Math.Abs(bytes / 1_048_576m - preferred * minutes)
                : decimal.MaxValue;

        private static CandidateEvaluation Evaluate(QualityProfile profile, SelectionCandidate candidate, bool languageLastResort)
        {
            var reasons = new List<SelectionReason>();
            var reliability = candidate.Reliability?.Points ?? 0;
            if (candidate.SafetyRejection is { } safety)
            {
                reasons.Add(new SelectionReason(SelectionReasonKind.Safety, safety));
                return new CandidateEvaluation(candidate, SelectionDecision.Rejected, null, reliability, reasons);
            }

            if (candidate.Parsed is null)
            {
                reasons.Add(new SelectionReason(SelectionReasonKind.Safety, "Unparseable"));
                return new CandidateEvaluation(candidate, SelectionDecision.Rejected, null, reliability, reasons);
            }

            // The score is computed for every parsed candidate so Manual Search can show it, but it is only consulted after identity.
            var score = ReleaseScorer.Score(profile, new ReleaseCandidate(candidate.Parsed, candidate.SizeBytes, candidate.Indexer, candidate.Id)
                { IndexerId = candidate.IndexerId, IndexerFlags = candidate.IndexerFlags, Languages = candidate.Languages.Count > 0 ? candidate.Languages : null, RuntimeMinutes = candidate.RuntimeMinutes });
            reasons.Add(new SelectionReason(SelectionReasonKind.Identity, candidate.Identity.Code, candidate.Identity.Value));
            if (candidate.Identity.Confidence == IdentityConfidence.Conflict)
            {
                return new CandidateEvaluation(candidate, SelectionDecision.Rejected, score, reliability, reasons);
            }

            // A hard rule of the media type (a wrong kind, a size outside its limits) rejects with its own reason; the score stays visible.
            if (candidate.Rejection is { } rejected)
            {
                reasons.Add(rejected);
                return new CandidateEvaluation(candidate, SelectionDecision.Rejected, score, reliability, reasons);
            }

            foreach (var rejection in score.RejectionReasons)
            {
                reasons.Add(new SelectionReason(rejection.Code == "QualityNotAllowed" ? SelectionReasonKind.Quality : SelectionReasonKind.Profile, rejection.Code, rejection.Value));
            }

            if (!score.Accepted)
            {
                return new CandidateEvaluation(candidate, SelectionDecision.Rejected, score, reliability, reasons);
            }

            // A manual search only marks what an automatic one rejects; a person may still take it.
            if (candidate.Flag is { } flag)
            {
                reasons.Add(flag);
                return new CandidateEvaluation(candidate, SelectionDecision.ManualReview, score, reliability, reasons);
            }

            // An unrequested language, or one the release does not state, needs a deliberate manual choice; no fallback is an unrestricted download.
            var lastResort = languageLastResort && candidate.Languages.Count == 0;
            if (!lastResort && profile.AppliesLanguages && (profile.LanguageOrder.Length > 0 || profile.LanguageFallback == LanguageFallbackType.None)
                && (candidate.Identity.Confidence != IdentityConfidence.Ambiguous || profile.AllowAmbiguousIdentity)
                && !UpgradePolicy.IsRequested(profile, candidate.Languages) && !UpgradePolicy.IsFallback(profile, candidate.Languages))
            {
                reasons.Add(candidate.Languages.Count == 0 ? new SelectionReason(SelectionReasonKind.Profile, "LanguageUnknown")
                    : new SelectionReason(SelectionReasonKind.Profile, "LanguageNotAllowed", string.Join(", ", candidate.Languages.Select(language => language.ToUpperInvariant()).Distinct())));
                return new CandidateEvaluation(candidate, SelectionDecision.ManualReview, score, reliability, reasons);
            }

            // A release the library already holds is only taken by hand, as another version.
            if (candidate.IsInstalledRelease)
            {
                reasons.Add(new SelectionReason(SelectionReasonKind.Quality, "AlreadyInLibrary", candidate.Rivals.FirstOrDefault()?.Quality));
                return new CandidateEvaluation(candidate, SelectionDecision.ManualReview, score, reliability, reasons);
            }

            // What is no upgrade of the present quality is only taken by hand, as another version; a file with more of the wanted languages stays even when its quality is no longer allowed.
            if (candidate.Rivals.FirstOrDefault(rival => UpgradePolicy.LosesFirstLanguage(profile, rival.Languages, candidate.Languages) || !(rival.NeedsReplacement && profile.UpgradeAllowed) && !UpgradePolicy.IsUpgrade(profile, rival.Quality, score.QualityKey, false,
                rival.FormatScore, score.FormatScore, rival.Languages, candidate.Languages)) is { } kept)
            {
                reasons.Add(new SelectionReason(SelectionReasonKind.Quality, "NotAnUpgrade", kept.Quality));
                return new CandidateEvaluation(candidate, SelectionDecision.ManualReview, score, reliability, reasons);
            }

            if (candidate.Identity.Confidence == IdentityConfidence.Ambiguous && !profile.AllowAmbiguousIdentity)
            {
                return new CandidateEvaluation(candidate, SelectionDecision.ManualReview, score, reliability, reasons);
            }

            // An eligible release names its groups' ratings; the points are in the score.
            foreach (var rating in ReleaseScorer.GroupRatings(profile, candidate.Parsed).Select(rated => rated.Rating).Where(rating => rating != ReleaseGroupRating.Blocked).Distinct().Order())
            {
                reasons.Add(new SelectionReason(SelectionReasonKind.Profile, "GroupRated" + rating));
            }

            if (lastResort)
            {
                reasons.Add(new SelectionReason(SelectionReasonKind.Profile, "LanguageUnknownLastResort"));
            }

            return new CandidateEvaluation(candidate, SelectionDecision.Eligible, score, reliability, reasons);
        }

        private static SelectionOutcome OutcomeOf(IReadOnlyList<CandidateEvaluation> ranked)
        {
            if (ranked.Count == 0)
            {
                return SelectionOutcome.NoCandidates;
            }

            if (ranked.Any(evaluation => evaluation.IsSelectable))
            {
                return SelectionOutcome.Usable;
            }

            if (ranked.Any(evaluation => evaluation.Decision == SelectionDecision.ManualReview))
            {
                return SelectionOutcome.ManualReviewOnly;
            }

            return ranked.Any(evaluation => evaluation.Reasons.Any(reason => reason.Kind is SelectionReasonKind.Profile or SelectionReasonKind.Quality))
                ? SelectionOutcome.ProfileRejected
                : SelectionOutcome.IdentityInvalid;
        }

        // Why the winner beat the next selectable candidate.
        private static ReleaseReason WinnerReason(QualityProfile profile, CandidateEvaluation winner, CandidateEvaluation? runnerUp)
        {
            if (winner.Reasons.Any(reason => reason.Code == "LanguageUnknownLastResort"))
            {
                return new ReleaseReason("LanguageUnknownLastResort");
            }

            if (runnerUp is null)
            {
                return new ReleaseReason("OnlyCandidate");
            }

            if (profile.AppliesLanguages && (LanguageTier(profile, winner.Candidate) != LanguageTier(profile, runnerUp.Candidate)
                || CarriesLeadingLanguage(profile, winner.Candidate) != CarriesLeadingLanguage(profile, runnerUp.Candidate)
                || profile.IsVideo && UpgradePolicy.FirstsCovered(profile, winner.Candidate.Languages) != UpgradePolicy.FirstsCovered(profile, runnerUp.Candidate.Languages)))
            {
                return new ReleaseReason("PreferredLanguage");
            }

            if (profile.IsBook && profile.LanguageFallback == LanguageFallbackType.Any
                && LanguageTier(profile, winner.Candidate) >= OtherKnownStep(profile) && LanguageTier(profile, runnerUp.Candidate) >= OtherKnownStep(profile)
                && winner.QualityRank != runnerUp.QualityRank)
            {
                return new ReleaseReason("HigherQuality", winner.Score!.QualityKey);
            }

            if (winner.Candidate.IndexerPriority != runnerUp.Candidate.IndexerPriority)
            {
                return new ReleaseReason("IndexerPriority");
            }

            if (winner.QualityRank != runnerUp.QualityRank)
            {
                return new ReleaseReason("HigherQuality", winner.Score!.QualityKey);
            }

            if (winner.Score?.FormatScore != runnerUp.Score?.FormatScore)
            {
                return new ReleaseReason("HigherPreference", winner.Score!.FormatScore.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (UpgradePolicy.LanguageRank(profile, winner.Candidate.Languages) != UpgradePolicy.LanguageRank(profile, runnerUp.Candidate.Languages))
            {
                return new ReleaseReason("PreferredLanguage");
            }

            if (winner.PreferenceScore != runnerUp.PreferenceScore)
            {
                return new ReleaseReason("HigherPreference", winner.PreferenceScore.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (winner.Candidate.Coverage.Utility != runnerUp.Candidate.Coverage.Utility)
            {
                return new ReleaseReason("BetterCoverage", winner.Candidate.Coverage.WantedCovered.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (winner.ReliabilityPoints != runnerUp.ReliabilityPoints)
            {
                return new ReleaseReason("BetterReliability");
            }

            return winner.Candidate.PublishedAt != runnerUp.Candidate.PublishedAt ? new ReleaseReason("PostedLater") : new ReleaseReason("StableOrder");
        }
    }
}
