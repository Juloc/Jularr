using System.Collections.Frozen;
using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Logic.Playback
{
    // The controls a profile changed. Only the buttons and names the browser's emulator knows are kept (its emulator.js and gamepad.js).
    internal static class GameControlsLogic
    {
        // EmulatorJS's numbers: the buttons of a gamepad and the directions of the left stick.
        private static readonly FrozenSet<int> Buttons = FrozenSet.ToFrozenSet(Enumerable.Range(0, 13).Concat(Enumerable.Range(16, 4)));

        // Escape, the F keys, the Windows and Cmd keys and the menu key belong to the page and the browser. Tab is a default of the emulator and stays a name.
        private static readonly FrozenSet<string> Keys = new[]
        {
            "backspace", "tab", "enter", "shift", "ctrl", "alt", "pause/break", "caps lock", "space", "page up", "page down", "end", "home", "left arrow", "up arrow",
            "right arrow", "down arrow", "insert", "delete", "multiply", "add", "subtract", "decimal point", "divide", "num lock", "scroll lock", "semi-colon", "equal sign",
            "comma", "dash", "period", "forward slash", "grave accent", "open bracket", "back slash", "close braket", "single quote"
        }
            .Concat(Enumerable.Range('0', 10).Concat(Enumerable.Range('a', 26)).Select(code => ((char)code).ToString()))
            .Concat(Enumerable.Range(0, 10).Select(number => "numpad " + number.ToString(CultureInfo.InvariantCulture)))
            .ToFrozenSet(StringComparer.Ordinal);

        private static readonly FrozenSet<string> Inputs = new[]
        {
            "BUTTON_1", "BUTTON_2", "BUTTON_3", "BUTTON_4", "LEFT_TOP_SHOULDER", "RIGHT_TOP_SHOULDER", "LEFT_BOTTOM_SHOULDER", "RIGHT_BOTTOM_SHOULDER", "SELECT", "START",
            "LEFT_STICK", "RIGHT_STICK", "DPAD_UP", "DPAD_DOWN", "DPAD_LEFT", "DPAD_RIGHT"
        }
            .Concat(Enumerable.Range(0, 32).Select(number => "GAMEPAD_" + number.ToString(CultureInfo.InvariantCulture)))
            .Concat(new[] { "LEFT_STICK_X", "LEFT_STICK_Y", "RIGHT_STICK_X", "RIGHT_STICK_Y" }.SelectMany(axis => new[] { axis + ":+1", axis + ":-1" }))
            .ToFrozenSet(StringComparer.Ordinal);

        public static void RequireSystem(string emulator)
        {
            if (!GameRomMatching.Systems.Any(system => system.Emulator == emulator))
            {
                throw new DataValidationException("Emulator", "unknown_id");
            }
        }

        public static void Validate(string[] keyboard, string[] gamepad)
        {
            Validate(keyboard, Keys, "Keyboard");
            Validate(gamepad, Inputs, "Gamepad");
        }

        private static void Validate(string[] entries, FrozenSet<string> names, string field)
        {
            var seen = new HashSet<int>();
            foreach (var entry in entries)
            {
                var split = entry.IndexOf('=', StringComparison.Ordinal);
                if (split < 1 || !int.TryParse(entry.AsSpan(0, split), NumberStyles.None, CultureInfo.InvariantCulture, out var button)
                    || !Buttons.Contains(button) || !seen.Add(button) || !names.Contains(entry[(split + 1)..]))
                {
                    throw new DataValidationException(field, "invalid_format");
                }
            }
        }

        // Nothing that differs from the default is no row.
        public static async Task WriteGameControlsAsync(this LogicContext ctx, GameControlsData data, CancellationToken ct)
        {
            if (data.Keyboard.Length == 0 && data.Gamepad.Length == 0)
            {
                await ctx.DeleteGameControlsAsync(new GameControlsLookupData(data.ProfileId, data.Emulator), ct);
                return;
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "GameControls" ("ProfileId", "Emulator", "Keyboard", "Gamepad")
                VALUES
                    (@ProfileId, @Emulator, @Keyboard, @Gamepad)
                ON CONFLICT ("ProfileId", "Emulator") DO UPDATE
                SET
                    "Keyboard" = EXCLUDED."Keyboard",
                    "Gamepad" = EXCLUDED."Gamepad",
                    "UpdatedAt" = now();
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task DeleteGameControlsAsync(this LogicContext ctx, GameControlsLookupData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "GameControls"
                WHERE
                    "ProfileId" = @ProfileId
                    AND "Emulator" = @Emulator;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
