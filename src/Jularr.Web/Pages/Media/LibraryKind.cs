using System.Collections.Frozen;
using Jularr.Backend.Data.Enums.Media;
using Npgsql;

namespace Jularr.Web.Pages;

/// <summary>One medium of the library: the word in the address, its name and what the service filters by (a type lists its titles without subtype).</summary>
public sealed record LibraryKind(string Key, string TextKey, MediaType? Type, MediaSubtype? Subtype = null)
{
    public static readonly IReadOnlyList<LibraryKind> All =
    [
        new("filme", "rules.media.movie", MediaType.Movie), new("serien", "rules.media.series", MediaType.Series), new("anime", "rules.media.anime", null, MediaSubtype.Anime),
        new("manga", "rules.media.manga", null, MediaSubtype.Manga), new("lightnovels", "rules.media.lightnovel", null, MediaSubtype.LightNovel), new("buecher", "rules.media.book", MediaType.Book),
        new("musik", "rules.media.music", MediaType.Music), new("spiele", "rules.media.game", MediaType.Game),
    ];

    /// <summary>The colour of the medium, one of base's category colours, the same wherever a medium has one: films amber, series blue, anime pink, manga orange, light novels teal, books green, music purple, games coral.</summary>
    public int Cat => Key switch { "filme" => 1, "serien" => 0, "anime" => 3, "manga" => 5, "lightnovels" => 4, "buecher" => 2, "musik" => 6, _ => 8 };

    /// <summary>The word of the address for every medium: "/library/alles" is "/library" (the menu needs an address for the head of a group and one for its first place).</summary>
    public const string Everything = "alles";

    /// <summary>The place of a list in the menu: its medium, or every medium.</summary>
    public static string PlaceOf(string list, LibraryKind? kind) => list + "/" + (kind?.Key ?? Everything);

    /// <summary>The medium of an address part (null with true: every medium); false for a word that is none.</summary>
    public static bool TryRead(string? word, out LibraryKind? kind)
    {
        kind = All.FirstOrDefault(k => k.Key == word);
        return kind is not null || word == Everything;
    }

    /// <summary>The medium a title belongs to; null when none fits.</summary>
    public static LibraryKind? Of(MediaType? type, MediaSubtype? subtype) =>
        All.FirstOrDefault(k => k.Subtype is { } own && own == subtype) ?? All.FirstOrDefault(k => k.Type is { } own && own == type);

    // the media that are switched off (Features): read at the start and after a save, so the menu asks memory only
    private static FrozenSet<string> _off = FrozenSet<string>.Empty;

    /// <summary>Whether the medium is switched on for this installation.</summary>
    public bool IsOn => !_off.Contains(Subtype?.ToString() ?? Type.ToString()!);

    /// <summary>The media that are switched on, in the order of the menu.</summary>
    public static IEnumerable<LibraryKind> Shown => All.Where(k => k.IsOn);

    /// <summary>Reads which media are switched on; without Jularr's tables every medium counts as on.</summary>
    public static async Task ReadOnAsync(string connection, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        await using (var has = new NpgsqlCommand("""SELECT to_regclass('public."MediaCategories"') IS NOT NULL""", conn))
            if (!(bool)(await has.ExecuteScalarAsync(ct))!) return;
        await using var cmd = new NpgsqlCommand("""SELECT "Key" FROM public."MediaCategories" WHERE NOT "IsAvailable" """, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var off = new List<string>();
        while (await reader.ReadAsync(ct)) off.Add(reader.GetString(0));
        SetOff(off);
    }

    /// <summary>Notes which media are off, by the key of their category.</summary>
    public static void SetOff(IEnumerable<string> keys) => _off = keys.ToFrozenSet(StringComparer.Ordinal);
}
