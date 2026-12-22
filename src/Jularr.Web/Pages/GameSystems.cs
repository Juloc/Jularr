namespace Jularr.Web.Pages;

/// <summary>A row of the controls card: what it does (a text key, or the button names of the system) and the keys of the emulator for it.</summary>
public sealed record GameControl(string? LabelKey, string? Label, string? KeysKey, string? Keys);

/// <summary>What the play page shows of a system: its name, the shape of its picture (width to height) and the keys. The keys are the emulator's own defaults, which nothing changes yet.</summary>
public sealed record GameSystem(string Name, int Width, int Height, IReadOnlyList<GameControl> Controls);

public static class GameSystems
{
    private static readonly GameControl Move = new("game.play.move", null, "game.play.arrows", null);
    private static readonly GameControl Start = new(null, "Start", null, "Enter");
    private static readonly GameControl Shoulders = Row("L · R", "Q · E");
    private static readonly GameControl Ab = Row("A · B", "Z · X");
    private static readonly GameControl Xy = Row("X · Y", "A · S");

    private static GameControl Row(string label, string keys) => new(null, label, null, keys);

    private static GameSystem Of(string name, int width, int height, params GameControl[] buttons) => new(name, width, height, [Move, .. buttons, Start]);

    /// <summary>The system of a game by its emulator core, and by the file's extension where one core plays two.</summary>
    public static GameSystem Of(string emulator, string fileName) => emulator switch
    {
        "fceumm" => Of("NES", 4, 3, Ab),
        "snes9x" => Of("Super Nintendo", 4, 3, Ab, Xy, Shoulders),
        "mupen64plus_next" => Of("Nintendo 64", 4, 3, Row("A · B", "X · S"), Shoulders),
        "gambatte" => Of(Ends(fileName, ".gbc") ? "Game Boy Color" : "Game Boy", 10, 9, Ab),
        "mgba" => Of("Game Boy Advance", 3, 2, Ab, Shoulders),
        "melonds" => Of("Nintendo DS", 2, 3, Ab, Xy, Shoulders),
        "beetle_vb" => Of("Virtual Boy", 12, 7, Ab, Shoulders),
        "segaMD" => Of("Mega Drive", 4, 3, Row("A · B · C", "S · X · Z")),
        "genesis_plus_gx" => Of("Master System", 4, 3, Row("1 · 2", "X · Z")),
        "segaGG" => Of("Game Gear", 10, 9, Row("1 · 2", "X · Z")),
        "stella2014" => Of("Atari 2600", 4, 3, new GameControl("game.play.fire", null, null, "X")),
        "handy" => Of("Atari Lynx", 80, 51, Ab),
        "mednafen_pce" => Of("PC Engine", 4, 3, Row("I · II", "Z · X")),
        "mednafen_ngp" => Of("Neo Geo Pocket Color", 20, 19, Row("A · B", "X · Z")),
        "mednafen_wswan" => Of(Ends(fileName, ".wsc") ? "WonderSwan Color" : "WonderSwan", 14, 9, Ab),
        _ => Of(emulator, 4, 3, Ab),
    };

    private static bool Ends(string fileName, string extension) => fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
