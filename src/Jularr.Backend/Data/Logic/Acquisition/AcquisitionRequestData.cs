using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Notification;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Localization;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Acquisition
{
    internal sealed class AcquisitionRequestCreationData : BaseData
    {
        public AcquisitionRequestCreationData(long workId, long requestedByProfileId, long requestedByAccountId, long uiLocaleId, long? gamePlatformId, long? acquisitionProfileId, bool isOwner,
            bool isEbookWanted = true, bool isAudiobookWanted = false, string? contentLanguage = null, EditionFormat? audioEditionFormatId = null, long[]? workUnitIds = null)
        {
            WorkUnitIds = workUnitIds is { Length: > 0 } ? workUnitIds : null;
            AudioEditionFormatId = audioEditionFormatId;
            ContentLanguage = contentLanguage;
            IsEbookWanted = isEbookWanted;
            IsAudiobookWanted = isAudiobookWanted;
            WorkId = workId;
            RequestedByProfileId = requestedByProfileId;
            RequestedByAccountId = requestedByAccountId;
            UiLocaleId = uiLocaleId;
            GamePlatformId = gamePlatformId;
            AcquisitionProfileId = acquisitionProfileId;
            IsOwner = isOwner;
        }

        // Which recording the audiobook wish means: a reading (Audiobook) or an AudioPlay; empty for either.
        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.KindId), false)]
        public EditionFormat? AudioEditionFormatId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long RequestedByProfileId { get; }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long RequestedByAccountId { get; }

        [DataField(typeof(UiLocaleFields), nameof(UiLocaleFields.Id))]
        public long UiLocaleId { get; }

        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Id), false)]
        public long? GamePlatformId { get; }

        // A quality the requester's rule offers; without one the defaults apply.
        [DataField(typeof(AcquisitionProfileFields), nameof(AcquisitionProfileFields.Id), false)]
        public long? AcquisitionProfileId { get; }

        // The session's role: a device paired to the Owner requests like a normal user.
        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsOwner))]
        public bool IsOwner { get; }

        // The language to search in, where the title is known to be in one; else the requester's.
        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.SearchLanguage), false)]
        public string? ContentLanguage { get; }

        // A book is asked for as e-book, audiobook or both; everything else is what e-book stands for.
        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsEbookWanted))]
        public bool IsEbookWanted { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsAudiobookWanted))]
        public bool IsAudiobookWanted { get; }

        // Only these seasons and episodes; without any the whole title.
        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.WorkUnitIds), false)]
        public long[]? WorkUnitIds { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsPartial))]
        public bool IsPartial => WorkUnitIds is not null;
    }

    // A chosen season or episode, and whether a running request of the profile asks for it already.
    internal sealed class RequestUnitData : BaseData
    {
        public RequestUnitData(long id, bool isAsked)
        {
            Id = id;
            IsAsked = isAsked;
        }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id))]
        public long Id { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsAsked))]
        public bool IsAsked { get; }
    }

    internal sealed class RequestUnitsData : BaseData
    {
        public RequestUnitsData(long id, long[] workUnitIds)
        {
            Id = id;
            WorkUnitIds = workUnitIds;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.WorkUnitIds))]
        public long[] WorkUnitIds { get; }
    }

    // Whether only the parts of a title that are still asked for are left.
    internal sealed class RequestScopeData : BaseData
    {
        public RequestScopeData(bool isNarrowed)
        {
            IsNarrowed = isNarrowed;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsNarrowed))]
        public bool IsNarrowed { get; }
    }

    // The kinds the running requests of one profile for one title already ask for.
    internal sealed class ActiveRequestKindData : BaseData
    {
        public ActiveRequestKindData(long id, bool isEbookWanted, bool isAudiobookWanted)
        {
            Id = id;
            IsEbookWanted = isEbookWanted;
            IsAudiobookWanted = isAudiobookWanted;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsEbookWanted))]
        public bool IsEbookWanted { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsAudiobookWanted))]
        public bool IsAudiobookWanted { get; }
    }

    internal sealed class WantedKindData : BaseData
    {
        public WantedKindData(long id, bool isAudiobook)
        {
            Id = id;
            IsAudiobook = isAudiobook;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsAudiobook))]
        public bool IsAudiobook { get; }
    }

    internal sealed class AcquisitionRequestData : BaseData
    {
        public AcquisitionRequestData(long id, long workId, long? gamePlatformId)
        {
            Id = id;
            WorkId = workId;
            GamePlatformId = gamePlatformId;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Id), false)]
        public long? GamePlatformId { get; }
    }

    // A requester asking for their own request in another language.
    internal sealed class AcquisitionRequestLanguageData : BaseData
    {
        public AcquisitionRequestLanguageData(long id, long requestedByProfileId, string language)
        {
            Id = id;
            RequestedByProfileId = requestedByProfileId;
            Language = language;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long RequestedByProfileId { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.SearchLanguage))]
        public string Language { get; }
    }

    internal sealed class AcquisitionRequestLanguageStateData : BaseData
    {
        public AcquisitionRequestLanguageStateData(AcquisitionRequestStatusType acquisitionRequestStatusTypeId, bool hasLanguage, bool isLanguageFixed)
        {
            AcquisitionRequestStatusTypeId = acquisitionRequestStatusTypeId;
            HasLanguage = hasLanguage;
            IsLanguageFixed = isLanguageFixed;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.AcquisitionRequestStatusTypeId))]
        public AcquisitionRequestStatusType AcquisitionRequestStatusTypeId { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.HasLanguage))]
        public bool HasLanguage { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsLanguageFixed))]
        public bool IsLanguageFixed { get; }
    }

    // A requester switching "keep searching and tell me" on or off.
    internal sealed class AcquisitionRequestKeepData : BaseData
    {
        public AcquisitionRequestKeepData(long id, long requestedByProfileId, bool keepSearching)
        {
            Id = id;
            RequestedByProfileId = requestedByProfileId;
            KeepSearching = keepSearching;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long RequestedByProfileId { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsKeptSearching))]
        public bool KeepSearching { get; }
    }

    // A kept request that is there now and whose requester has not been told.
    internal sealed class RequestNoticeData : BaseData
    {
        public RequestNoticeData(long id, Guid baseUserId, string canonicalTitle, string locale, bool isTold)
        {
            IsTold = isTold;
            Id = id;
            BaseUserId = baseUserId;
            CanonicalTitle = canonicalTitle;
            Locale = locale;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(UiLocaleFields), nameof(UiLocaleFields.Locale))]
        public string Locale { get; }

        // Told already by the notice that the title is there, or the person muted that kind.
        [DataField(typeof(NotificationFields), nameof(NotificationFields.IsRead))]
        public bool IsTold { get; }
    }

    // A requester taking back their own request.
    internal sealed class AcquisitionRequestWithdrawData : BaseData
    {
        public AcquisitionRequestWithdrawData(long id, long requestedByProfileId)
        {
            Id = id;
            RequestedByProfileId = requestedByProfileId;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long RequestedByProfileId { get; }
    }

    internal sealed class AcquisitionRequestStateData : BaseData
    {
        public AcquisitionRequestStateData(AcquisitionRequestStatusType acquisitionRequestStatusTypeId)
        {
            AcquisitionRequestStatusTypeId = acquisitionRequestStatusTypeId;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.AcquisitionRequestStatusTypeId))]
        public AcquisitionRequestStatusType AcquisitionRequestStatusTypeId { get; }
    }

    internal sealed class AcquisitionRequestUpdateData : BaseData
    {
        public AcquisitionRequestUpdateData(long id, AcquisitionRequestStatusType acquisitionRequestStatusTypeId, long version, long actorAccountId)
        {
            Id = id;
            AcquisitionRequestStatusTypeId = acquisitionRequestStatusTypeId;
            Version = version;
            ActorAccountId = actorAccountId;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.AcquisitionRequestStatusTypeId))]
        public AcquisitionRequestStatusType AcquisitionRequestStatusTypeId { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Version))]
        public long Version { get; }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long ActorAccountId { get; }
    }

    internal sealed class WantedItemFilterData : BaseData
    {
        public WantedItemFilterData(long? wantedItemId)
        {
            WantedItemId = wantedItemId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id), false)]
        public long? WantedItemId { get; }
    }

    internal sealed class WantedTakeoverData : BaseData
    {
        public WantedTakeoverData(long workId, long? acquisitionProfileId, long? libraryRootId = null, bool isPaused = true, bool isAudiobook = false)
        {
            WorkId = workId;
            AcquisitionProfileId = acquisitionProfileId;
            LibraryRootId = libraryRootId;
            IsPaused = isPaused;
            IsAudiobook = isAudiobook;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsAudiobook))]
        public bool IsAudiobook { get; }

        [DataField(typeof(AcquisitionProfileFields), nameof(AcquisitionProfileFields.Id), false)]
        public long? AcquisitionProfileId { get; }

        // The library its root folder was matched to.
        [DataField(typeof(Fields.Library.LibraryRootFields), nameof(Fields.Library.LibraryRootFields.Id), false)]
        public long? LibraryRootId { get; }

        // A takeover waits for the Owner; a list import that monitors starts searching.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsPaused))]
        public bool IsPaused { get; }
    }

    internal sealed class WantedItemPauseData : BaseData
    {
        public WantedItemPauseData(bool isPaused)
        {
            IsPaused = isPaused;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsPaused))]
        public bool IsPaused { get; }
    }

    internal sealed class WantedItemUpdateData : BaseData
    {
        public WantedItemUpdateData(long id, bool isPaused, long? acquisitionProfileId, long? libraryRootId, bool? monitorsNewUnits, long version, long[]? tagIds = null)
        {
            TagIds = tagIds;
            MonitorsNewUnits = monitorsNewUnits;
            Id = id;
            IsPaused = isPaused;
            AcquisitionProfileId = acquisitionProfileId;
            LibraryRootId = libraryRootId;
            Version = version;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long Id { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsPaused))]
        public bool IsPaused { get; }

        [DataField(typeof(AcquisitionProfileFields), nameof(AcquisitionProfileFields.Id), false)]
        public long? AcquisitionProfileId { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Id), false)]
        public long? LibraryRootId { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.MonitorsNewUnits), false)]
        public bool? MonitorsNewUnits { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Version))]
        public long Version { get; }
        [DataField(typeof(AcquisitionPolicyFields), nameof(AcquisitionPolicyFields.TagIds), false)]
        public long[]? TagIds { get; }
    }

    // Several targets and the priority they take.
    internal sealed class WantedPriorityData : BaseData
    {
        public WantedPriorityData(long[] wantedItemIds, WantedPriorityType wantedPriorityTypeId)
        {
            WantedItemIds = wantedItemIds;
            WantedPriorityTypeId = wantedPriorityTypeId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Ids))]
        public long[] WantedItemIds { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.WantedPriorityTypeId))]
        public WantedPriorityType WantedPriorityTypeId { get; }
    }

    // The targets whose next search is brought forward to now; none names every target.
    internal sealed class WantedSearchStartData : BaseData
    {
        public WantedSearchStartData(long[] wantedItemIds, MediaType[] mediaTypeIds, MediaSubtype[] mediaSubtypeIds)
        {
            WantedItemIds = wantedItemIds;
            MediaTypeIds = mediaTypeIds;
            MediaSubtypeIds = mediaSubtypeIds;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Ids))]
        public long[] WantedItemIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }
    }

    // One unit's, or a season's, monitoring for a wanted Work.
    internal sealed class WantedUnitMonitoringData : BaseData
    {
        public WantedUnitMonitoringData(long wantedItemId, long workUnitId, bool isMonitored)
        {
            WantedItemId = wantedItemId;
            WorkUnitId = workUnitId;
            IsMonitored = isMonitored;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long WantedItemId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId))]
        public long WorkUnitId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.IsMonitored))]
        public bool IsMonitored { get; }
    }

    internal sealed class RequestPlatformCheckData : BaseData
    {
        public RequestPlatformCheckData(bool isGame, bool isPlatformListed, bool isPlainBook)
        {
            IsPlainBook = isPlainBook;
            IsGame = isGame;
            IsPlatformListed = isPlatformListed;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsGame))]
        public bool IsGame { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsPlatformListed))]
        public bool IsPlatformListed { get; }

        // A book that is neither manga nor light novel: the only one an audiobook is wished of.
        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsPlainBook))]
        public bool IsPlainBook { get; }
    }
}
