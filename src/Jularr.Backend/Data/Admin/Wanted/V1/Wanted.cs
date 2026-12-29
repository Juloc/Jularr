using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Admin.Wanted.V1
{
    public sealed class ReadWantedParametersV1 : BaseParameters
    {
        public ReadWantedParametersV1(int page = 1, int pageSize = 25, WantedViewType wantedViewTypeId = WantedViewType.All, MediaType[]? mediaTypeIds = null, MediaSubtype[]? mediaSubtypeIds = null)
        {
            Page = page;
            PageSize = pageSize;
            WantedViewTypeId = wantedViewTypeId;
            MediaTypeIds = mediaTypeIds ?? [];
            MediaSubtypeIds = mediaSubtypeIds ?? [];
        }

        // A type lists its titles without subtype and a subtype lists that subtype across types; none of either lists all.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }

        public int Page { get; }
        public int PageSize { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.WantedViewTypeId))]
        public WantedViewType WantedViewTypeId { get; }
    }

    // The numbers of the wanted list's filter chips and figures.
    public sealed class WantedSummaryV1 : BaseResponse
    {
        public WantedSummaryV1(int totalCount, int missingCount, int cutoffUnmetCount, int highCount, int pausedCount)
        {
            TotalCount = totalCount;
            MissingCount = missingCount;
            CutoffUnmetCount = cutoffUnmetCount;
            HighCount = highCount;
            PausedCount = pausedCount;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.TargetCount))]
        public int TotalCount { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.TargetCount))]
        public int MissingCount { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.TargetCount))]
        public int CutoffUnmetCount { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.TargetCount))]
        public int HighCount { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.TargetCount))]
        public int PausedCount { get; }
    }

    // One page of a view of the wanted list with the numbers of all views, read together; an empty page keeps its numbers.
    public sealed class WantedPageV1 : BaseResponse
    {
        public WantedPageV1(PageResult<WantedDetailsV1> entries, WantedSummaryV1 summary)
        {
            Entries = entries;
            Summary = summary;
        }

        public PageResult<WantedDetailsV1> Entries { get; }

        public WantedSummaryV1 Summary { get; }

        public override void Validate()
        {
            base.Validate();
            Entries.Validate();
            Summary.Validate();
        }
    }

    public sealed class UpdateWantedParametersV1 : BaseParameters
    {
        public UpdateWantedParametersV1(long wantedItemId)
        {
            WantedItemId = wantedItemId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long WantedItemId { get; }
    }

    public sealed class UpdateWantedDataV1 : BaseData
    {
        public UpdateWantedDataV1(bool isPaused, long version, long? acquisitionProfileId = null, long? libraryRootId = null, bool? monitorsNewUnits = null, long[]? tagIds = null)
        {
            TagIds = tagIds;
            MonitorsNewUnits = monitorsNewUnits;
            IsPaused = isPaused;
            Version = version;
            AcquisitionProfileId = acquisitionProfileId;
            LibraryRootId = libraryRootId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsPaused))]
        public bool IsPaused { get; }

        [DataField(typeof(AcquisitionProfileFields), nameof(AcquisitionProfileFields.Id), false)]
        public long? AcquisitionProfileId { get; }

        // Without a choice the first library of the subtype, then of the type, receives imports.
        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Id), false)]
        public long? LibraryRootId { get; }

        // Missing keeps the current choice.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.MonitorsNewUnits), false)]
        public bool? MonitorsNewUnits { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Version))]
        public long Version { get; }
        [DataField(typeof(AcquisitionPolicyFields), nameof(AcquisitionPolicyFields.TagIds), false)]
        public long[]? TagIds { get; }
    }

    // Several targets at once get one priority.
    public sealed class UpdateWantedPriorityParametersV1 : BaseParameters
    {
    }

    public sealed class UpdateWantedPriorityDataV1 : BaseData
    {
        public UpdateWantedPriorityDataV1(long[] wantedItemIds, WantedPriorityType wantedPriorityTypeId)
        {
            WantedItemIds = wantedItemIds;
            WantedPriorityTypeId = wantedPriorityTypeId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Ids))]
        public long[] WantedItemIds { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.WantedPriorityTypeId))]
        public WantedPriorityType WantedPriorityTypeId { get; }
    }

    // The chosen targets are searched as soon as the search runs; none chosen means every target that is due, or, with media types, every target of those types.
    public sealed class StartWantedSearchParametersV1 : BaseParameters
    {
    }

    public sealed class StartWantedSearchDataV1 : BaseData
    {
        public StartWantedSearchDataV1(long[] wantedItemIds, MediaType[]? mediaTypeIds = null, MediaSubtype[]? mediaSubtypeIds = null)
        {
            WantedItemIds = wantedItemIds;
            MediaTypeIds = mediaTypeIds ?? [];
            MediaSubtypeIds = mediaSubtypeIds ?? [];
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Ids))]
        public long[] WantedItemIds { get; }

        // Without chosen targets: a type searches its titles without subtype, a subtype that subtype across types; none of either is every target that is due.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }
    }

    public sealed class WantedDetailsV1 : BaseResponse
    {
        public WantedDetailsV1(long id, long workId, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string canonicalTitle, string? platformName, bool isPaused, WantedPriorityType wantedPriorityTypeId, long version, string[] requestedLanguages, bool hasMedia,
            bool isDownloading, int? progressPercent, DateTime? lastSearchedAt, string? outcomeKey, long? acquisitionProfileId, long? libraryRootId, bool monitorsNewUnits, bool hasUnits, long[]? tagIds = null, string? bookLanguage = null, bool isLanguageOpen = false,
            bool isAudiobook = false)
        {
            IsAudiobook = isAudiobook;
            IsLanguageOpen = isLanguageOpen;
            BookLanguage = bookLanguage;
            TagIds = tagIds ?? [];
            HasUnits = hasUnits;
            MonitorsNewUnits = monitorsNewUnits;
            LibraryRootId = libraryRootId;
            PlatformName = platformName;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Id = id;
            WorkId = workId;
            CanonicalTitle = canonicalTitle;
            IsPaused = isPaused;
            WantedPriorityTypeId = wantedPriorityTypeId;
            Version = version;
            RequestedLanguages = requestedLanguages;
            HasMedia = hasMedia;
            IsDownloading = isDownloading;
            ProgressPercent = progressPercent;
            LastSearchedAt = lastSearchedAt;
            OutcomeKey = outcomeKey;
            AcquisitionProfileId = acquisitionProfileId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        // The platform a game is wanted for.
        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Name), false)]
        public string? PlatformName { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsPaused))]
        public bool IsPaused { get; }

        // Which of a book's two wishes this is.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsAudiobook))]
        public bool IsAudiobook { get; }

        // High targets are searched first; it changes the order only.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.WantedPriorityTypeId))]
        public WantedPriorityType WantedPriorityTypeId { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Version))]
        public long Version { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.RequestedLanguages))]
        public string[] RequestedLanguages { get; }

        // The entry of a book is one language of it ("de"), with the status of that language; none for other media and for the title as a whole.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.BookLanguage), false)]
        public string? BookLanguage { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.HasMedia))]
        public bool HasMedia { get; }

        // The files of a film or series lack the first language of its chains; a release that has it may come beside them (the feed offers it).
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsLanguageOpen))]
        public bool IsLanguageOpen { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsDownloading))]
        public bool IsDownloading { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ProgressPercent))]
        public int? ProgressPercent { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.LastSearchedAt))]
        public DateTime? LastSearchedAt { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.OutcomeKey))]
        public string? OutcomeKey { get; }

        [DataField(typeof(AcquisitionProfileFields), nameof(AcquisitionProfileFields.Id), false)]
        public long? AcquisitionProfileId { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Id), false)]
        public long? LibraryRootId { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.MonitorsNewUnits))]
        public bool MonitorsNewUnits { get; }
        [DataField(typeof(AcquisitionPolicyFields), nameof(AcquisitionPolicyFields.TagIds))]
        public long[] TagIds { get; }

        // Series and Manga are monitored unit by unit.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.HasUnits))]
        public bool HasUnits { get; }
    }

    // A season, episode or volume of the wanted Work and whether it is searched.
    public sealed class WantedUnitV1 : BaseResponse
    {
        public WantedUnitV1(long id, long? parentWorkUnitId, WorkUnitType workUnitTypeId, decimal number, string? title, DateOnly? releasedOn, bool isMonitored, bool hasMedia,
            int episodes, int monitoredEpisodes)
        {
            Episodes = episodes;
            MonitoredEpisodes = monitoredEpisodes;
            Id = id;
            ParentWorkUnitId = parentWorkUnitId;
            WorkUnitTypeId = workUnitTypeId;
            Number = number;
            Title = title;
            ReleasedOn = releasedOn;
            IsMonitored = isMonitored;
            HasMedia = hasMedia;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId))]
        public long Id { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? ParentWorkUnitId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId))]
        public WorkUnitType WorkUnitTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber))]
        public decimal Number { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitTitle))]
        public string? Title { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleasedOn))]
        public DateOnly? ReleasedOn { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.IsMonitored))]
        public bool IsMonitored { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.HasMedia))]
        public bool HasMedia { get; }

        // A season's episodes and how many of them are monitored.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.SearchCount))]
        public int Episodes { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.SearchCount))]
        public int MonitoredEpisodes { get; }
    }

    // Seasons and volumes, plus one season's episodes when it is named.
    public sealed class ReadWantedUnitsParametersV1 : BaseParameters
    {
        public ReadWantedUnitsParametersV1(long wantedItemId, long? seasonId = null)
        {
            WantedItemId = wantedItemId;
            SeasonId = seasonId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long WantedItemId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? SeasonId { get; }
    }

    public sealed class WantedUnitParametersV1 : BaseParameters
    {
        public WantedUnitParametersV1(long wantedItemId, long workUnitId)
        {
            WantedItemId = wantedItemId;
            WorkUnitId = workUnitId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long WantedItemId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId))]
        public long WorkUnitId { get; }
    }

    // Which part of a title a unit is, in the numbers a search asks with: an episode with its season's number, a season or a volume with its own.
    public sealed class WantedUnitPlaceV1 : BaseResponse
    {
        public WantedUnitPlaceV1(WorkUnitType workUnitTypeId, decimal number, decimal? parentNumber, string? title)
        {
            WorkUnitTypeId = workUnitTypeId;
            Number = number;
            ParentNumber = parentNumber;
            Title = title;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId))]
        public WorkUnitType WorkUnitTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber))]
        public decimal Number { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? ParentNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitTitle), false)]
        public string? Title { get; }

        // What a search of this part asks for; null when its number is none a release name can carry (an episode 5.5) or its kind is not searched by itself.
        public SearchWantedDataV1? Search => WorkUnitTypeId switch
        {
            WorkUnitType.Season when Whole(Number) is { } season => new SearchWantedDataV1(season),
            WorkUnitType.Episode when Whole(ParentNumber) is { } season && Whole(Number) is { } episode => new SearchWantedDataV1(season, episode),
            WorkUnitType.Volume when Whole(Number) is { } volume => new SearchWantedDataV1(null, volume),
            _ => null
        };

        private static int? Whole(decimal? number) => number is { } value && value == decimal.Truncate(value) && value is >= 0 and <= int.MaxValue ? (int)value : null;
    }

    // A season applies to its episodes.
    public sealed class UpdateWantedUnitDataV1 : BaseData
    {
        public UpdateWantedUnitDataV1(bool isMonitored)
        {
            IsMonitored = isMonitored;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.IsMonitored))]
        public bool IsMonitored { get; }
    }

    public sealed class WantedLibraryV1 : BaseResponse
    {
        public WantedLibraryV1(long id, string name)
        {
            Id = id;
            Name = name;
        }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Id))]
        public long Id { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Name))]
        public string Name { get; }
    }

    public sealed class ReadWantedItemsParametersV1 : BaseParameters
    {
        public ReadWantedItemsParametersV1(long[] wantedItemIds)
        {
            WantedItemIds = wantedItemIds;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Ids))]
        public long[] WantedItemIds { get; }
    }

    public sealed class WantedItemParametersV1 : BaseParameters
    {
        public WantedItemParametersV1(long wantedItemId)
        {
            WantedItemId = wantedItemId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long WantedItemId { get; }
    }

    public sealed class WantedReleaseCandidateV1 : BaseResponse
    {
        public WantedReleaseCandidateV1(string candidateId, string title, string connectionName, long? sizeBytes, DateTime? publishedAt, string? qualityKey,
            ReleaseDecisionType releaseDecisionTypeId, int score, string reasonCode, string? reasonValue, BookReleaseKind? bookReleaseKindId = null, int? volumeStart = null,
            int? volumeEnd = null, bool isComplete = false, ReleaseSizeMark? releaseSizeMarkId = null, BaseDataList<ReleaseScorePointV1>? scorePoints = null, string? releaseGroup = null,
            ReleaseProtocol releaseProtocolId = ReleaseProtocol.Usenet, string[]? languages = null, bool languagesFromTitle = false, bool languagesAssumedOriginal = false, string[]? subtitleLanguages = null)
        {
            LanguagesAssumedOriginal = languagesAssumedOriginal;
            SubtitleLanguages = subtitleLanguages ?? [];
            LanguagesFromTitle = languagesFromTitle;
            ReleaseProtocolId = releaseProtocolId;
            Languages = languages ?? [];
            ReleaseGroup = releaseGroup;
            BookReleaseKindId = bookReleaseKindId;
            VolumeStart = volumeStart;
            VolumeEnd = volumeEnd;
            IsComplete = isComplete;
            ReleaseSizeMarkId = releaseSizeMarkId;
            ScorePoints = scorePoints ?? new([]);
            CandidateId = candidateId;
            Title = title;
            ConnectionName = connectionName;
            SizeBytes = sizeBytes;
            PublishedAt = publishedAt;
            QualityKey = qualityKey;
            ReleaseDecisionTypeId = releaseDecisionTypeId;
            Score = score;
            ReasonCode = reasonCode;
            ReasonValue = reasonValue;
        }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.CandidateId))]
        public string CandidateId { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Title))]
        public string Title { get; }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Name))]
        public string ConnectionName { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.SizeBytes))]
        public long? SizeBytes { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.PublishedAt))]
        public DateTime? PublishedAt { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.QualityKey))]
        public string? QualityKey { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReleaseDecisionTypeId))]
        public ReleaseDecisionType ReleaseDecisionTypeId { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Score))]
        public int Score { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReasonCode))]
        public string ReasonCode { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReasonValue))]
        public string? ReasonValue { get; }

        // What a book release name states: its kind, its volumes (a single volume has no end) and whether it is complete.
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.BookReleaseKindId))]
        public BookReleaseKind? BookReleaseKindId { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.UnitStart))]
        public int? VolumeStart { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.UnitEnd))]
        public int? VolumeEnd { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.IsComplete))]
        public bool IsComplete { get; }

        // The size per volume against the limits of the release's kind.
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReleaseSizeMarkId))]
        public ReleaseSizeMark? ReleaseSizeMarkId { get; }

        // Every rule that gave points; their sum is the score.
        public BaseDataList<ReleaseScorePointV1> ScorePoints { get; }

        // The group the release name states.
        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.ReleaseGroup))]
        public string? ReleaseGroup { get; }

        // How the release is fetched, and the languages it carries (audio languages, the language of a book); both are what a person filters by.
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReleaseProtocolId))]
        public ReleaseProtocol ReleaseProtocolId { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Languages))]
        public string[] Languages { get; }

        // The release names no language; they come from its title (a localized or the original title of the Work).
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.LanguagesFromTitle))]
        public bool LanguagesFromTitle { get; }

        // A video release without an audio tag: its language is the original language of the work.
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.LanguagesAssumedOriginal))]
        public bool LanguagesAssumedOriginal { get; }

        // The subtitle languages the name states ("*" for several that are not named).
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.SubtitleLanguages))]
        public string[] SubtitleLanguages { get; }
    }

    // The points of one score rule and what it saw.
    public sealed class ReleaseScorePointV1 : BaseData
    {
        public ReleaseScorePointV1(string code, string? value, int points)
        {
            Code = code;
            Value = value;
            Points = points;
        }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReasonCode))]
        public string Code { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReasonValue))]
        public string? Value { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Score))]
        public int Points { get; }
    }

    public sealed class SearchWantedDataV1 : BaseData
    {
        public SearchWantedDataV1(int? parentUnitNumber = null, int? unitNumber = null, string? language = null, long? acquisitionConnectionId = null)
        {
            AcquisitionConnectionId = acquisitionConnectionId;
            Language = language;
            ParentUnitNumber = parentUnitNumber;
            UnitNumber = unitNumber;
        }

        // A season, optionally with its episode, or a volume.
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ParentUnitNumber))]
        public int? ParentUnitNumber { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.UnitStart))]
        public int? UnitNumber { get; }

        // A book is searched for one edition: only releases in its language count.
        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.LanguageCode), false)]
        public string? Language { get; }

        // Only this source is asked (one of the sources the search lists); without it the manual search asks all of them.
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id), false)]
        public long? AcquisitionConnectionId { get; }
    }

    // An enabled search source that serves this target, in the order of its priority.
    public sealed class WantedSearchSourceV1 : BaseResponse
    {
        public WantedSearchSourceV1(long id, string name, AcquisitionConnectionType acquisitionConnectionTypeId)
        {
            Id = id;
            Name = name;
            AcquisitionConnectionTypeId = acquisitionConnectionTypeId;
        }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long Id { get; }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Name))]
        public string Name { get; }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.AcquisitionConnectionTypeId))]
        public AcquisitionConnectionType AcquisitionConnectionTypeId { get; }
    }

    public sealed class GrabWantedReleaseDataV1 : BaseData
    {
        public GrabWantedReleaseDataV1(string candidateId, bool startsNow = false, bool overridesRejection = false)
        {
            CandidateId = candidateId;
            StartsNow = startsNow;
            OverridesRejection = overridesRejection;
        }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.CandidateId))]
        public string CandidateId { get; }

        // The download goes before the others of its client (a forced priority, or first in the queue) instead of at the end.
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.StartsNow))]
        public bool StartsNow { get; }

        // Takes a release the profile rejected; without it only the releases the search allowed can be taken.
        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.OverridesRejection))]
        public bool OverridesRejection { get; }
    }

    // The release is in the queue; IsPrioritized says whether the requested priority could be set, which is false for a normal grab and when the client did not take it.
    public sealed class GrabWantedReleaseResultV1 : BaseResponse
    {
        public GrabWantedReleaseResultV1(bool success, bool isPrioritized)
        {
            Success = success;
            IsPrioritized = isPrioritized;
        }

        public bool Success { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.IsPrioritized))]
        public bool IsPrioritized { get; }
    }

    public sealed class WantedReleaseV1 : BaseResponse
    {
        public WantedReleaseV1(long id, string title, string? connectionName, string? qualityKey, AcquisitionReleaseStatusType acquisitionReleaseStatusTypeId, string? reasonKey,
            int? progressPercent, DateTime createdAt, bool isBlocked)
        {
            Id = id;
            Title = title;
            ConnectionName = connectionName;
            QualityKey = qualityKey;
            AcquisitionReleaseStatusTypeId = acquisitionReleaseStatusTypeId;
            ReasonKey = reasonKey;
            ProgressPercent = progressPercent;
            CreatedAt = createdAt;
            IsBlocked = isBlocked;
        }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Id))]
        public long Id { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Title))]
        public string Title { get; }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Name), false)]
        public string? ConnectionName { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.QualityKey))]
        public string? QualityKey { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.AcquisitionReleaseStatusTypeId))]
        public AcquisitionReleaseStatusType AcquisitionReleaseStatusTypeId { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReasonKey))]
        public string? ReasonKey { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ProgressPercent))]
        public int? ProgressPercent { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.CreatedAt))]
        public DateTime CreatedAt { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.IsBlocked))]
        public bool IsBlocked { get; }
    }

    public sealed class WantedReleaseParametersV1 : BaseParameters
    {
        public WantedReleaseParametersV1(long wantedItemId, long acquisitionReleaseId)
        {
            WantedItemId = wantedItemId;
            AcquisitionReleaseId = acquisitionReleaseId;
        }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id))]
        public long WantedItemId { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Id))]
        public long AcquisitionReleaseId { get; }
    }

    public sealed class MarkWantedReleaseDataV1 : BaseData
    {
        public MarkWantedReleaseDataV1(AcquisitionReleaseStatusType acquisitionReleaseStatusTypeId)
        {
            AcquisitionReleaseStatusTypeId = acquisitionReleaseStatusTypeId;
        }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.AcquisitionReleaseStatusTypeId))]
        public AcquisitionReleaseStatusType AcquisitionReleaseStatusTypeId { get; }
    }

    // How a search now ended: the release taken, or why none was.
    public sealed class AutomaticSearchResultV1 : BaseResponse
    {
        public AutomaticSearchResultV1(string outcomeKey, string? title)
        {
            OutcomeKey = outcomeKey;
            Title = title;
        }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.ReasonKey))]
        public string OutcomeKey { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Title), false)]
        public string? Title { get; }
    }
}
