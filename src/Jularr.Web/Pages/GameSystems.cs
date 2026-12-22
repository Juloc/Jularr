namespace Jularr.Web.Pages;

/// <summary>A row of the controls card: what it does (a text key, or the button names of the system), the emulator's numbers of its buttons and the default keys for them.</summary>
public sealed record GameControl(string? LabelKey, string? Label, string? KeysKey, string? Keys, int[] Buttons);

/// <summary>What the play page shows of a system: its name, the shape of its picture (width to height) and the keys. These are the emulator's defaults; the page's script writes over them what the person changed.</summary>
public sealed record GameSystem(string Name, int Width, int Height, IReadOnlyList<GameControl> Controls);

public static class GameSystems
{
    private static readonly GameControl Move = new("game.play.move", null, "game.play.arrows", null, [4, 5, 6, 7]);
    // the Nintendo 64 is steered with the stick
    private static readonly GameControl Stick = new("game.play.move", null, null, "T · G · F · H", [19, 18, 17, 16]);
    private static readonly GameControl Start = new(null, "Start", null, "Enter", [3]);
    private static readonly GameControl Shoulders = Row("L · R", "Q · E", 10, 11);
    private static readonly GameControl Ab = Row("A · B", "Z · X", 8, 0);
    private static readonly GameControl Xy = Row("X · Y", "A · S", 9, 1);

    private static GameControl Row(string label, string keys, params int[] buttons) => new(null, label, null, keys, buttons);

    private static GameSystem Of(string name, int width, int height, params GameControl[] buttons) => new(name, width, height, [Move, .. buttons, Start]);

    private static GameSystem Stick64(GameSystem system) => system with { Controls = [Stick, .. system.Controls.Skip(1)] };

    /// <summary>The system of a game by its emulator core, and by the file's extension where one core plays two.</summary>
    public static GameSystem Of(string emulator, string fileName) => emulator switch
    {
        "fceumm" => Of("NES", 4, 3, Ab),
        "snes9x" => Of("Super Nintendo", 4, 3, Ab, Xy, Shoulders),
        "mupen64plus_next" => Stick64(Of("Nintendo 64", 4, 3, Row("A · B", "X · S", 0, 1), Shoulders)),
        "gambatte" => Of(Ends(fileName, ".gbc") ? "Game Boy Color" : "Game Boy", 10, 9, Ab),
        "mgba" => Of("Game Boy Advance", 3, 2, Ab, Shoulders),
        "melonds" => Of("Nintendo DS", 2, 3, Ab, Xy, Shoulders),
        "beetle_vb" => Of("Virtual Boy", 12, 7, Ab, Shoulders),
        "segaMD" => Of("Mega Drive", 4, 3, Row("A · B · C", "S · X · Z", 1, 0, 8)),
        "genesis_plus_gx" => Of("Master System", 4, 3, Row("1 · 2", "X · Z", 0, 8)),
        "segaGG" => Of("Game Gear", 10, 9, Row("1 · 2", "X · Z", 0, 8)),
        "stella2014" => Of("Atari 2600", 4, 3, new GameControl("game.play.fire", null, null, "X", [0])),
        "handy" => Of("Atari Lynx", 80, 51, Ab),
        "mednafen_pce" => Of("PC Engine", 4, 3, Row("I · II", "Z · X", 8, 0)),
        "mednafen_ngp" => Of("Neo Geo Pocket Color", 20, 19, Row("A · B", "X · Z", 0, 8)),
        "mednafen_wswan" => Of(Ends(fileName, ".wsc") ? "WonderSwan Color" : "WonderSwan", 14, 9, Ab),
        _ => Of(emulator, 4, 3, Ab),
    };

    private static bool Ends(string fileName, string extension) => fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
