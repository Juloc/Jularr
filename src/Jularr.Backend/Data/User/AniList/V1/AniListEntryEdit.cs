using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Provider;

namespace Jularr.Backend.Data.User.AniList.V1
{
    // One category a person scores by, in the scale of their scores; no score is null.
    public sealed record AniListCategoryV1(string Name, decimal? Score);

    // One of the person's own lists and whether the title stands on it.
    public sealed record AniListOwnListV1(string Name, bool HasTitle);

    // The rest of an entry, as the person's own AniList editor shows it; read with the last pass. Dates are ISO days, empty when there is none.
    public sealed record AniListEntryDetailsV1(string Started, string Finished, int Repeats, string Notes, bool IsPrivate, IReadOnlyList<AniListCategoryV1> Categories, IReadOnlyList<AniListOwnListV1> Lists);

    // An entry as the person wants it. What is left out (null) stays as AniList has it, and only what is different is written.
    public sealed class SaveWorkAniListEntryDataV1 : BaseData
    {
        public SaveWorkAniListEntryDataV1(string? status = null, int? progress = null, int? score = null, string[]? categoryScores = null, string? started = null, string? finished = null, int? repeats = null,
            string? notes = null, bool? isPrivate = null, string[]? lists = null)
        {
            Status = status;
            Progress = progress;
            Score = score;
            CategoryScores = categoryScores;
            Started = started;
            Finished = finished;
            Repeats = repeats;
            Notes = notes;
            IsPrivate = isPrivate;
            Lists = lists;
        }

        [DataField(typeof(AniListFields), nameof(AniListFields.OptionalStatus))]
        public string? Status { get; }

        [DataField(typeof(AniListFields), nameof(AniListFields.OptionalCount))]
        public int? Progress { get; }

        // Points out of a hundred; 0 takes the score away.
        [DataField(typeof(AniListFields), nameof(AniListFields.OptionalPoints))]
        public int? Score { get; }

        // One number for each of the person's categories, in their order and scale; an empty one is no score.
        [DataField(typeof(AniListFields), nameof(AniListFields.CategoryScores))]
        public string[]? CategoryScores { get; }

        // ISO days; an empty one takes the date away.
        [DataField(typeof(AniListFields), nameof(AniListFields.Day))]
        public string? Started { get; }

        [DataField(typeof(AniListFields), nameof(AniListFields.Day))]
        public string? Finished { get; }

        [DataField(typeof(AniListFields), nameof(AniListFields.OptionalCount))]
        public int? Repeats { get; }

        [DataField(typeof(AniListFields), nameof(AniListFields.Notes))]
        public string? Notes { get; }

        [DataField(typeof(AniListFields), nameof(AniListFields.OptionalFlag))]
        public bool? IsPrivate { get; }

        // Every one of the person's own lists the title stands on, by name.
        [DataField(typeof(AniListFields), nameof(AniListFields.ListNames))]
        public string[]? Lists { get; }
    }
}
