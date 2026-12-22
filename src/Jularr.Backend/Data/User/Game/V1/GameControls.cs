using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Game.V1
{
    // The system is the emulator that plays it (GameV1.Emulator): every game of the system has the same controls.
    public sealed class GameControlsParametersV1 : BaseParameters
    {
        public GameControlsParametersV1(string emulator)
        {
            Emulator = emulator;
        }

        [DataField(typeof(GameFields), nameof(GameFields.System))]
        public string Emulator { get; }
    }

    // What differs from the emulator's default, as "button=key name" and "button=gamepad input".
    public sealed class GameControlsDataV1 : BaseData
    {
        public GameControlsDataV1(string[] keyboard, string[] gamepad)
        {
            Keyboard = keyboard;
            Gamepad = gamepad;
        }

        [DataField(typeof(GameFields), nameof(GameFields.Controls))]
        public string[] Keyboard { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Controls))]
        public string[] Gamepad { get; }
    }

    public sealed class GameControlsV1 : BaseResponse
    {
        public GameControlsV1(string[] keyboard, string[] gamepad)
        {
            Keyboard = keyboard;
            Gamepad = gamepad;
        }

        [DataField(typeof(GameFields), nameof(GameFields.Controls))]
        public string[] Keyboard { get; }

        [DataField(typeof(GameFields), nameof(GameFields.Controls))]
        public string[] Gamepad { get; }
    }
}
