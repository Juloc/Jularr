using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;

namespace Jularr.Backend.Data.Logic.Library
{
    internal sealed record AudiobookFactsRowData(long MediaAssetId, string[] Authors, long? SeriesId, string? SeriesName, decimal? SeriesPosition, DateTime AddedAt);

    // A narrator or a series with the number of its audiobooks and the one whose cover stands for it.
    internal sealed record AudiobookGroupRowData(long Id, string Name, int Number, long CoverAssetId, long FirstFileId, long FirstSizeBytes, DateTime FirstModifiedAt);

    internal sealed class AudiobookListData : BaseData
    {
        public AudiobookListData(EditionFormat? kindId, string? queryText, long? narratorId, long? seriesId, string? languageCode, AudiobookListState? stateId, AudiobookListSort sortId)
        {
            KindId = kindId;
            QueryText = queryText;
            NarratorId = narratorId;
            SeriesId = seriesId;
            LanguageCode = languageCode;
            StateId = stateId;
            SortId = sortId;
        }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.KindId), false)]
        public EditionFormat? KindId { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.Query), false)]
        public string? QueryText { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.PersonId), false)]
        public long? NarratorId { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.SeriesId), false)]
        public long? SeriesId { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.LanguageCode), false)]
        public string? LanguageCode { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.StateId), false)]
        public AudiobookListState? StateId { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.SortId))]
        public AudiobookListSort SortId { get; }
    }
}
