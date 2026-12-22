using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Playback
{
    internal sealed class GameControlsLookupData : BaseData
    {
        public GameControlsLookupData(long profileId, string emulator)
        {
            ProfileId = profileId;
            Emulator = emulator;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.System))]
        public string Emulator { get; }
    }

    internal sealed class GameControlsData : BaseData
    {
        public GameControlsData(long profileId, string emulator, string[] keyboard, string[] gamepad)
        {
            ProfileId = profileId;
            Emulator = emulator;
            Keyboard = keyboard;
            Gamepad = gamepad;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(GameFields), nameof(GameFields.System))]
        public string Emulator { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Controls))]
        public string[] Keyboard { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Controls))]
        public string[] Gamepad { get; }
    }
}
