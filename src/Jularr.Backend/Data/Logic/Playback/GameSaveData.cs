using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Playback
{
    internal sealed class GameSaveAssetData : BaseData
    {
        public GameSaveAssetData(long profileId, long mediaAssetId)
        {
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }
    }

    internal sealed class GameSaveLookupData : BaseData
    {
        public GameSaveLookupData(long profileId, long mediaAssetId, GameSaveType gameSaveTypeId)
        {
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
            GameSaveTypeId = gameSaveTypeId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveTypeId))]
        public GameSaveType GameSaveTypeId { get; }
    }

    internal sealed class GameSaveEntryLookupData : BaseData
    {
        public GameSaveEntryLookupData(long profileId, long mediaAssetId, long entryId)
        {
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
            EntryId = entryId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }
    }

    internal sealed class GameSaveNameData : BaseData
    {
        public GameSaveNameData(long profileId, long mediaAssetId, long entryId, string? name)
        {
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
            EntryId = entryId;
            Name = name;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.SaveName), false)]
        public string? Name { get; }
    }

    internal sealed class GameSaveClaimData : BaseData
    {
        public GameSaveClaimData(long profileId, long mediaAssetId, int[] emulatedPlatforms)
        {
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
            EmulatedPlatforms = emulatedPlatforms;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EmulatedPlatforms))]
        public int[] EmulatedPlatforms { get; }
    }

    internal sealed class GameSaveMemoryData : BaseData
    {
        public GameSaveMemoryData(long profileId, long mediaAssetId, byte[] data, long? basedOn, int[] emulatedPlatforms)
        {
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
            Data = data;
            BasedOn = basedOn;
            EmulatedPlatforms = emulatedPlatforms;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision), false)]
        public long? BasedOn { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EmulatedPlatforms))]
        public int[] EmulatedPlatforms { get; }
    }

    internal sealed class GameSaveStateData : BaseData
    {
        public GameSaveStateData(long profileId, long mediaAssetId, byte[] data, string? name, byte[]? picture, bool isAutomatic, int[] emulatedPlatforms)
        {
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
            Data = data;
            Name = name;
            Picture = picture;
            IsAutomatic = isAutomatic;
            EmulatedPlatforms = emulatedPlatforms;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }

        [DataField(typeof(GameFields), nameof(GameFields.SaveName), false)]
        public string? Name { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Picture), false)]
        public byte[]? Picture { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsAutomatic))]
        public bool IsAutomatic { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EmulatedPlatforms))]
        public int[] EmulatedPlatforms { get; }
    }

    internal sealed class GameSaveStateEntryData : BaseData
    {
        public GameSaveStateEntryData(long gameSaveId, byte[] data, string? name, byte[]? picture, bool isAutomatic)
        {
            GameSaveId = gameSaveId;
            Data = data;
            Name = name;
            Picture = picture;
            IsAutomatic = isAutomatic;
        }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveId))]
        public long GameSaveId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }

        [DataField(typeof(GameFields), nameof(GameFields.SaveName), false)]
        public string? Name { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Picture), false)]
        public byte[]? Picture { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsAutomatic))]
        public bool IsAutomatic { get; }
    }

    internal sealed class GameSaveSetData : BaseData
    {
        public GameSaveSetData(long gameSaveId)
        {
            GameSaveId = gameSaveId;
        }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveId))]
        public long GameSaveId { get; }
    }

    internal sealed class GameSaveContentData : BaseData
    {
        public GameSaveContentData(long gameSaveId, byte[] data)
        {
            GameSaveId = gameSaveId;
            Data = data;
        }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveId))]
        public long GameSaveId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }
    }

    internal sealed class GameSaveRevisionData : BaseData
    {
        public GameSaveRevisionData(long basedOn, long revision)
        {
            BasedOn = basedOn;
            Revision = revision;
        }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long BasedOn { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }
    }

    internal sealed class GameSaveLimitData : BaseData
    {
        public GameSaveLimitData(int limit)
        {
            Limit = limit;
        }

        [DataField(typeof(GameFields), nameof(GameFields.Limit))]
        public int Limit { get; }
    }

    internal sealed class GameSaveEntryIdData : BaseData
    {
        public GameSaveEntryIdData(long entryId)
        {
            EntryId = entryId;
        }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }
    }

    internal sealed class GameSaveCurrentData : BaseData
    {
        public GameSaveCurrentData(long entryId, long revision, bool isSame)
        {
            EntryId = entryId;
            Revision = revision;
            IsSame = isSame;
        }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsSame))]
        public bool IsSame { get; }
    }

    internal sealed class GameSaveVersionData : BaseData
    {
        public GameSaveVersionData(long gameSaveId, byte[] data, long entryId, long revision, bool isSame)
        {
            GameSaveId = gameSaveId;
            Data = data;
            EntryId = entryId;
            Revision = revision;
            IsSame = isSame;
        }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveId))]
        public long GameSaveId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsSame))]
        public bool IsSame { get; }
    }

    internal sealed class GameSaveWrittenData : BaseData
    {
        public GameSaveWrittenData(long entryId, long revision, bool isCurrent)
        {
            EntryId = entryId;
            Revision = revision;
            IsCurrent = isCurrent;
        }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsCurrent))]
        public bool IsCurrent { get; }
    }

    internal sealed class GameSavePictureData : BaseData
    {
        public GameSavePictureData(long entryId, byte[] picture, long revision, DateTime updatedAt)
        {
            EntryId = entryId;
            Picture = picture;
            Revision = revision;
            UpdatedAt = updatedAt;
        }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Picture))]
        public byte[] Picture { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }

        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt))]
        public DateTime UpdatedAt { get; }
    }
}
