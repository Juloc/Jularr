using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.Logic.Playback
{
    internal sealed class GameVersionData : BaseData
    {
        public GameVersionData(long mediaAssetId, string relativePath, string? dumpName, string? platformName, int? igdbId, long? gameSaveId, DateTime? savedAt, bool isSaveLinked, long playedMs, DateTime? playedAt)
        {
            MediaAssetId = mediaAssetId;
            RelativePath = relativePath;
            DumpName = dumpName;
            PlatformName = platformName;
            IgdbId = igdbId;
            GameSaveId = gameSaveId;
            SavedAt = savedAt;
            IsSaveLinked = isSaveLinked;
            PlayedMs = playedMs;
            PlayedAt = playedAt;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(GameFields), nameof(GameFields.DumpName), false)]
        public string? DumpName { get; }

        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Name), false)]
        public string? PlatformName { get; }

        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.IgdbId))]
        public int? IgdbId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.GameSaveId), false)]
        public long? GameSaveId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt), false)]
        public DateTime? SavedAt { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsSame))]
        public bool IsSaveLinked { get; }

        [DataField(typeof(GameFields), nameof(GameFields.PlayedMs))]
        public long PlayedMs { get; }

        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt), false)]
        public DateTime? PlayedAt { get; }
    }
}
