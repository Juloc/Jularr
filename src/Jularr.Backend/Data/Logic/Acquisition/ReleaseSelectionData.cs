using Jularr.Backend.Data.Enums.Acquisition;

namespace Jularr.Backend.Data.Logic.Acquisition
{
    internal sealed class ReleaseIdentityEvidence
    {
        public ReleaseIdentityEvidence(IdentityConfidence confidence, string code, string? value = null)
        {
            Confidence = confidence;
            Code = code;
            Value = value;
        }

        public IdentityConfidence Confidence { get; }
        public string Code { get; }
        public string? Value { get; }

        public static ReleaseIdentityEvidence Exact(string code, string? value = null) => new(IdentityConfidence.Exact, code, value);

        public static ReleaseIdentityEvidence Strong(string code, string? value = null) => new(IdentityConfidence.Strong, code, value);

        public static ReleaseIdentityEvidence Ambiguous(string code, string? value = null) => new(IdentityConfidence.Ambiguous, code, value);

        public static ReleaseIdentityEvidence Conflict(string code, string? value = null) => new(IdentityConfidence.Conflict, code, value);
    }

    // What a candidate would satisfy among the wanted targets of the request.
    internal sealed class SelectionCoverage
    {
        public SelectionCoverage(int wantedCovered, int wantedTotal, int unwanted)
        {
            WantedCovered = wantedCovered;
            WantedTotal = wantedTotal;
            Unwanted = unwanted;
        }

        public int WantedCovered { get; }
        public int WantedTotal { get; }
        public int Unwanted { get; }
        public static SelectionCoverage Single { get; } = new(1, 1, 0);

        // The storage or duplicate-download cost of taking the candidate, in utility points (an oversized release for a small target).
        public int Cost { get; init; }

        public int Utility => WantedCovered * 100 - Unwanted * 10 - Cost;
    }

    // Observed outcomes of a release group or indexer.
    internal sealed class ReleaseReliability
    {
        public ReleaseReliability(int samples, int successes)
        {
            Samples = samples;
            Successes = successes;
        }

        public int Samples { get; }
        public int Successes { get; }

        public const int MinimumSamples = 5;
        public const int MaximumPoints = 3;

        // The bounded contribution in points.
        public int Points =>
            Samples < MinimumSamples
                ? 0
                : Math.Clamp((int)Math.Round(((double)Successes / Samples - 0.5) * 2 * MaximumPoints), -MaximumPoints, MaximumPoints);
    }

    // A present file a release is measured against. No languages: its audio is unknown. No quality: nothing is ever an upgrade of it.
    internal sealed record InstalledVersion(string? Quality, int FormatScore, IReadOnlyList<string> Languages, bool NeedsReplacement);

    // One normalized release as selection sees it.
    internal sealed class SelectionCandidate
    {
        public SelectionCandidate(string id, ReleaseInfo? parsed, long? sizeBytes, string? indexer, int indexerPriority, DateTimeOffset? publishedAt, ReleaseIdentityEvidence identity, SelectionCoverage coverage)
        {
            Id = id;
            Parsed = parsed;
            SizeBytes = sizeBytes;
            Indexer = indexer;
            IndexerPriority = indexerPriority;
            PublishedAt = publishedAt;
            Identity = identity;
            Coverage = coverage;
        }

        public string Id { get; }
        public ReleaseInfo? Parsed { get; }
        public long? SizeBytes { get; }
        public string? Indexer { get; }
        public int IndexerPriority { get; }
        public DateTimeOffset? PublishedAt { get; }
        public ReleaseIdentityEvidence Identity { get; }
        public SelectionCoverage Coverage { get; }

        // A hard safety or integrity finding (no download link, not usenet, unparseable, blocklisted).
        public string? SafetyRejection { get; init; }
        public ReleaseReliability? Reliability { get; init; }

        // The file is one part of a work; the rest of it is elsewhere.
        public bool IsPart { get; init; }

        // Preference points the media type resolves from the request rather than from the profile (a named author, a format's rank), each with its rule; their sum adds to the profile's
        // preference score.
        public IReadOnlyList<ScorePoint> ContextPoints { get; init; } = [];
        public int ContextScore => ContextPoints.Sum(point => point.Points);

        // A rule of the media type that rejects the release (a wrong kind, a size outside the limits) or, in a manual search, only marks it for a person.
        public SelectionReason? Rejection { get; init; }
        public SelectionReason? Flag { get; init; }
        public ReleaseSizeMark? SizeMark { get; init; }

        // The languages the release carries (audio languages, the language of a book or chapter).
        public IReadOnlyList<string> Languages { get; init; } = [];
        public bool LanguagesFromTitle { get; init; }
        public bool LanguagesAssumedOriginal { get; init; }

        // A video release with subtitles in a language of the chain (or in several that are not named): preferred at the step of the original language.
        public bool SubtitlesInChain { get; init; }
        public IReadOnlyList<string> SubtitleLanguages { get; init; } = [];

        // The present files the release competes with, one per unit it would bring; only an upgrade of every one can be taken.
        public IReadOnlyList<InstalledVersion> Rivals { get; init; } = [];

        // The present file is this very release (its name on the file, or an import of it): never an upgrade of itself, whatever the file's own evidence says.
        public bool IsInstalledRelease { get; init; }
        public decimal? RuntimeMinutes { get; init; }

        // The indexer entry the release came from, for release profiles bound to one.
        public long? IndexerId { get; init; }
        public IReadOnlyList<string> IndexerFlags { get; init; } = [];
    }

    internal sealed class SelectionReason
    {
        public SelectionReason(SelectionReasonKind kind, string code, string? value = null)
        {
            Kind = kind;
            Code = code;
            Value = value;
        }

        public SelectionReasonKind Kind { get; }
        public string Code { get; }
        public string? Value { get; }
    }

    internal sealed class CandidateEvaluation
    {
        public CandidateEvaluation(SelectionCandidate candidate, SelectionDecision decision, ReleaseScoreResult? score, int reliabilityPoints, IReadOnlyList<SelectionReason> reasons)
        {
            Candidate = candidate;
            Decision = decision;
            Score = score;
            ReliabilityPoints = reliabilityPoints;
            Reasons = reasons;
        }

        public SelectionCandidate Candidate { get; }
        public SelectionDecision Decision { get; }
        public ReleaseScoreResult? Score { get; }
        public int ReliabilityPoints { get; }
        public IReadOnlyList<SelectionReason> Reasons { get; }

        public bool IsSelectable => Decision == SelectionDecision.Eligible;

        public int QualityRank => Score?.QualityRank ?? int.MaxValue;

        public int PreferenceScore => (Score?.Score ?? 0) + Candidate.ContextScore;
    }

    internal sealed class SelectionResult
    {
        public SelectionResult(IReadOnlyList<CandidateEvaluation> ranked, CandidateEvaluation? winner, ReleaseReason? winnerReason, SelectionOutcome outcome)
        {
            Ranked = ranked;
            Winner = winner;
            WinnerReason = winnerReason;
            Outcome = outcome;
        }

        public IReadOnlyList<CandidateEvaluation> Ranked { get; }
        public CandidateEvaluation? Winner { get; }
        public ReleaseReason? WinnerReason { get; }
        public SelectionOutcome Outcome { get; }
    }
}
