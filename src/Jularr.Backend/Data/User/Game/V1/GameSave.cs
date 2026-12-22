using System.Text.Json.Serialization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Game.V1
{
    public sealed class GameSaveParametersV1 : BaseParameters
    {
        public GameSaveParametersV1(long mediaAssetId, GameSaveType gameSaveTypeId)
        {
            MediaAssetId = mediaAssetId;
            GameSaveTypeId = gameSaveTypeId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveTypeId))]
        public GameSaveType GameSaveTypeId { get; }
    }

    public sealed class GameSaveEntryParametersV1 : BaseParameters
    {
        public GameSaveEntryParametersV1(long mediaAssetId, long entryId)
        {
            MediaAssetId = mediaAssetId;
            EntryId = entryId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }
    }

    public sealed class GameSaveV1 : BaseResponse
    {
        public GameSaveV1(byte[] data, DateTime updatedAt, long revision)
        {
            Data = data;
            UpdatedAt = updatedAt;
            Revision = revision;
        }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }

        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt))]
        public DateTime UpdatedAt { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }
    }

    // BasedOn names the revision of the save memory the content was made from; without it the content becomes current.
    public sealed class UpdateGameSaveDataV1 : BaseData
    {
        public UpdateGameSaveDataV1(byte[] data, long? basedOn = null)
        {
            Data = data;
            BasedOn = basedOn;
        }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision), false)]
        public long? BasedOn { get; }
    }

    public sealed class CreateGameSaveStateDataV1 : BaseData
    {
        public CreateGameSaveStateDataV1(byte[] data, string? name = null, byte[]? picture = null, bool automatic = false)
        {
            Data = data;
            Name = name;
            Picture = picture;
            Automatic = automatic;
        }

        [DataField(typeof(GameFields), nameof(GameFields.Data))]
        public byte[] Data { get; }

        [DataField(typeof(GameFields), nameof(GameFields.SaveName), false)]
        public string? Name { get; }

        // A PNG.
        [DataField(typeof(GameFields), nameof(GameFields.Picture), false)]
        public byte[]? Picture { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsAutomatic))]
        public bool Automatic { get; }
    }

    public sealed class RenameGameSaveStateDataV1 : BaseData
    {
        public RenameGameSaveStateDataV1(string? name)
        {
            Name = name;
        }

        [DataField(typeof(GameFields), nameof(GameFields.SaveName), false)]
        public string? Name { get; }
    }

    // IsCurrent false: the current save memory stayed, the content waits as the entry, and Revision is the current one.
    public sealed class GameSaveWriteResultV1 : BaseResponse
    {
        public GameSaveWriteResultV1(bool isCurrent, long revision, long entryId)
        {
            IsCurrent = isCurrent;
            Revision = revision;
            EntryId = entryId;
        }

        [DataField(typeof(GameFields), nameof(GameFields.IsCurrent))]
        public bool IsCurrent { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long EntryId { get; }
    }

    // A save memory version or save state without its content and picture.
    public sealed class GameSaveEntryV1 : BaseResponse
    {
        public GameSaveEntryV1(long id, GameSaveType gameSaveTypeId, bool isCurrent, bool isAutomatic, string? name, bool hasPicture, int sizeBytes,
            DateTime createdAt, DateTime updatedAt, long revision)
        {
            Id = id;
            GameSaveTypeId = gameSaveTypeId;
            IsCurrent = isCurrent;
            IsAutomatic = isAutomatic;
            Name = name;
            HasPicture = hasPicture;
            SizeBytes = sizeBytes;
            CreatedAt = createdAt;
            UpdatedAt = updatedAt;
            Revision = revision;
        }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId))]
        public long Id { get; }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveTypeId))]
        public GameSaveType GameSaveTypeId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsCurrent))]
        public bool IsCurrent { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsAutomatic))]
        public bool IsAutomatic { get; }

        [DataField(typeof(GameFields), nameof(GameFields.SaveName), false)]
        public string? Name { get; }

        [DataField(typeof(GameFields), nameof(GameFields.HasPicture))]
        public bool HasPicture { get; }

        [DataField(typeof(GameFields), nameof(GameFields.SizeBytes))]
        public int SizeBytes { get; }

        [DataField(typeof(GameFields), nameof(GameFields.CreatedAt))]
        public DateTime CreatedAt { get; }

        // When the content was made.
        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt))]
        public DateTime UpdatedAt { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revision))]
        public long Revision { get; }
    }

    public sealed class GameSavePictureV1 : BaseResponse, ICacheableFileOutput
    {
        public GameSavePictureV1(byte[] picture, string etag, DateTime updatedAt)
        {
            Content = new MemoryStream(picture, false);
            ETag = etag;
            LastModified = new DateTimeOffset(DateTime.SpecifyKind(updatedAt, DateTimeKind.Utc));
        }

        [JsonIgnore]
        public Stream Content { get; }

        [JsonIgnore]
        public string ContentType => "image/png";

        [JsonIgnore]
        public string ETag { get; }

        [JsonIgnore]
        public DateTimeOffset LastModified { get; }

        [JsonIgnore]
        public bool IsVersioned => false;

        // The automatic state keeps its address when it is replaced, so the browser asks each time.
        [JsonIgnore]
        public TimeSpan? MaxAge => null;
    }
}
