using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Library
{
    // One recording of a book or of one of its volumes, as its files name it. All its files are given each time.
    internal sealed record AudiobookData(long WorkId, decimal? VolumeNumber, EditionFormat Format, string? LanguageCode, string? Name, string? Title, string? Publisher, int? ReleaseYear,
        IReadOnlyList<AudiobookNarratorData> Narrators, IReadOnlyList<AudiobookPartData> Parts);

    // In an audio play the credit is the figure.
    internal sealed record AudiobookNarratorData(string Name, string? Credit);

    internal sealed record AudiobookPartData(long StoredFileId, int PartNumber, string? PartTitle);

    // A present file of a book library, as the scan sorts it into audiobooks.
    internal sealed class AudiobookScanFileData : BaseData
    {
        public AudiobookScanFileData(long id, string relativePath, long? workId, decimal? volumeNumber, EditionFormat? editionFormatId, bool isProtected, bool isTagsChecked, string? language)
        {
            Id = id;
            RelativePath = relativePath;
            WorkId = workId;
            VolumeNumber = volumeNumber;
            EditionFormatId = editionFormatId;
            IsProtected = isProtected;
            IsTagsChecked = isTagsChecked;
            Language = language;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long Id { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? VolumeNumber { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.EditionFormatId), false)]
        public EditionFormat? EditionFormatId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.IsProtected))]
        public bool IsProtected { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.IsTagsChecked))]
        public bool IsTagsChecked { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Language), false)]
        public string? Language { get; }
    }

    // The ids an audiobook's tags carry.
    internal sealed class AudiobookIdentityData : BaseData
    {
        public AudiobookIdentityData(string? isbn, string? aniListId)
        {
            Isbn = isbn;
            AniListId = aniListId;
        }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.Isbn), false)]
        public string? Isbn { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.Isbn), false)]
        public string? AniListId { get; }
    }

    internal sealed class AudiobookAuthorData : BaseData
    {
        public AudiobookAuthorData(string? creator)
        {
            Creator = creator;
        }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.Creator), false)]
        public string? Creator { get; }
    }

    // A recording that went from one edition and volume to another.
    internal sealed class AudiobookMoveData : BaseData
    {
        public AudiobookMoveData(long earlierWorkEditionId, long? earlierWorkUnitId, long workId, long workEditionId, long? workUnitId)
        {
            EarlierWorkEditionId = earlierWorkEditionId;
            EarlierWorkUnitId = earlierWorkUnitId;
            WorkId = workId;
            WorkEditionId = workEditionId;
            WorkUnitId = workUnitId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkEditionId))]
        public long EarlierWorkEditionId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? EarlierWorkUnitId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkEditionId))]
        public long WorkEditionId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? WorkUnitId { get; }
    }

    internal sealed class AudiobookIdsData : BaseData
    {
        public AudiobookIdsData(long[] ids)
        {
            Ids = ids;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Ids))]
        public long[] Ids { get; }
    }

    // An asset a file of the audiobook belonged to before.
    internal sealed class AudiobookEarlierAssetData : BaseData
    {
        public AudiobookEarlierAssetData(long id, long workEditionId, long? workUnitId, bool isProtected)
        {
            Id = id;
            WorkEditionId = workEditionId;
            WorkUnitId = workUnitId;
            IsProtected = isProtected;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long Id { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkEditionId))]
        public long WorkEditionId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? WorkUnitId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.IsProtected))]
        public bool IsProtected { get; }
    }

    internal sealed class AudiobookEditionData : BaseData
    {
        public AudiobookEditionData(long workId, string? name, string? languageCode, EditionFormat editionFormatId, string? title, string? publisher, int? releaseYear)
        {
            WorkId = workId;
            Name = name;
            LanguageCode = languageCode;
            EditionFormatId = editionFormatId;
            Title = title;
            Publisher = publisher;
            ReleaseYear = releaseYear;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.EditionName), false)]
        public string? Name { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.LanguageCode), false)]
        public string? LanguageCode { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.EditionFormatId))]
        public EditionFormat EditionFormatId { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.EditionTitle), false)]
        public string? Title { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.Publisher), false)]
        public string? Publisher { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.EditionReleaseYear), false)]
        public int? ReleaseYear { get; }
    }

    // The files of the asset as a JSON list of StoredFileId, PartNumber and PartTitle.
    internal sealed class AudiobookPartsData : BaseData
    {
        public AudiobookPartsData(long mediaAssetId, string parts)
        {
            MediaAssetId = mediaAssetId;
            Parts = parts;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Payload))]
        public string Parts { get; }
    }

    // A part of an audiobook with the asset's book and recording and the profile's place in the whole.
    internal sealed class AudiobookPlaceRowData : BaseData
    {
        public AudiobookPlaceRowData(long storedFileId, int? partNumber, long? durationMs, long workId, long workEditionId, long? workUnitId, long? positionMs, bool isCompleted)
        {
            StoredFileId = storedFileId;
            PartNumber = partNumber;
            DurationMs = durationMs;
            WorkId = workId;
            WorkEditionId = workEditionId;
            WorkUnitId = workUnitId;
            PositionMs = positionMs;
            IsCompleted = isCompleted;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PartNumber), false)]
        public int? PartNumber { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkEditionId))]
        public long WorkEditionId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? WorkUnitId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }
    }

    internal sealed class ListeningPlaceData : BaseData
    {
        public ListeningPlaceData(long profileId, long workId, long workEditionId, long? workUnitId, long positionMs, long? durationMs, bool isCompleted, bool keepsCompleted)
        {
            ProfileId = profileId;
            WorkId = workId;
            WorkEditionId = workEditionId;
            WorkUnitId = workUnitId;
            PositionMs = positionMs;
            DurationMs = durationMs;
            IsCompleted = isCompleted;
            KeepsCompleted = keepsCompleted;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkEditionId))]
        public long WorkEditionId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? WorkUnitId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool KeepsCompleted { get; }
    }

    // The edition's narrators as a JSON list of Position, Name and Credit.
    internal sealed class AudiobookNarratorsData : BaseData
    {
        public AudiobookNarratorsData(long workId, long workEditionId, string narrators)
        {
            WorkId = workId;
            WorkEditionId = workEditionId;
            Narrators = narrators;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkEditionId))]
        public long WorkEditionId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Payload))]
        public string Narrators { get; }
    }
}
