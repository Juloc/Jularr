using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Localization;

namespace Jularr.Backend.Data.Logic.Localization
{
    internal sealed class UiLocaleParameters : BaseData
    {
        public UiLocaleParameters(long uiLocaleId)
        {
            UiLocaleId = uiLocaleId;
        }

        [DataField(typeof(UiLocaleFields), nameof(UiLocaleFields.Id))]
        public long UiLocaleId { get; }
    }

    // What a read of the texts of one language filters by (the paging is the statement's own).
    internal sealed class UiMessageFilterData : BaseData
    {
        public UiMessageFilterData(long uiLocaleId, string? search, bool missingOnly, string? key)
        {
            UiLocaleId = uiLocaleId;
            Search = search;
            MissingOnly = missingOnly;
            Key = key;
        }

        [DataField(typeof(UiLocaleFields), nameof(UiLocaleFields.Id))]
        public long UiLocaleId { get; }

        [DataField(typeof(UiTextQueryFields), nameof(UiTextQueryFields.Search), false)]
        public string? Search { get; }

        [DataField(typeof(UiTextQueryFields), nameof(UiTextQueryFields.MissingOnly))]
        public bool MissingOnly { get; }

        [DataField(typeof(UiTranslationMessageFields), nameof(UiTranslationMessageFields.Key), false)]
        public string? Key { get; }
    }

    internal sealed class UiLocaleData : BaseData
    {
        public UiLocaleData(long id)
        {
            Id = id;
        }

        [DataField(typeof(UiLocaleFields), nameof(UiLocaleFields.Id))]
        public long Id { get; }
    }
}
