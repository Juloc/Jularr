using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Game.V1
{
    // One version of a game the profile sees: a present file of it, what its name says and the profile's own saves and play time.
    public sealed class GameVersionV1 : BaseResponse
    {
        public GameVersionV1(long mediaAssetId, string fileName, string? system, string? emulator, string[] regions, string[] languages, string? revision,
            long? gameSaveId, DateTime? savedAt, bool isSaveLinked, long playedMs, DateTime? playedAt)
        {
            MediaAssetId = mediaAssetId;
            FileName = fileName;
            System = system;
            Emulator = emulator;
            Regions = regions;
            Languages = languages;
            Revision = revision;
            GameSaveId = gameSaveId;
            SavedAt = savedAt;
            IsSaveLinked = isSaveLinked;
            PlayedMs = playedMs;
            PlayedAt = playedAt;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.FileName))]
        public string FileName { get; }

        // The platform's name.
        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Name), false)]
        public string? System { get; }

        // No emulator: the browser does not play this version.
        [DataField(typeof(GameFields), nameof(GameFields.Emulator))]
        public string? Emulator { get; }

        [DataField(typeof(GameFields), nameof(GameFields.NameTags))]
        public string[] Regions { get; }

        [DataField(typeof(GameFields), nameof(GameFields.NameTags))]
        public string[] Languages { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Revised), false)]
        public string? Revision { get; }

        // The save set that belongs to this version (the rule of every read and write of a save) and when anything in it was last written.
        [DataField(typeof(GameFields), nameof(GameFields.GameSaveId), false)]
        public long? GameSaveId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt), false)]
        public DateTime? SavedAt { get; }

        // The save set is linked to this very version, not only fitting it by its ROM or name.
        [DataField(typeof(GameFields), nameof(GameFields.IsSame))]
        public bool IsSaveLinked { get; }

        // Play time and the last play belong to the game (its progress), so every version of one game shows the same.
        [DataField(typeof(GameFields), nameof(GameFields.PlayedMs))]
        public long PlayedMs { get; }

        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt), false)]
        public DateTime? PlayedAt { get; }
    }
}
