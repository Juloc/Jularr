using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>A save state of one version of a game: the version (its media asset) the state is loaded with, and the entry.</summary>
public sealed record GameState(GameVersionV1 Version, GameSaveEntryV1 Entry);

/// <summary>
/// What the title page of a game shows, out of the versions and their save states: the version "Weiterspielen" starts, the states of the list and whether the game was played at all. No database and no markup.
/// </summary>
public sealed class GameTitle
{
    public const int MaxStates = 6;

    private GameTitle(IReadOnlyList<GameVersionV1> versions, GameVersionV1? main, IReadOnlyList<GameState> states, GameState? automatic)
    {
        Versions = versions;
        Main = main;
        States = states;
        Automatic = automatic;
    }

    public IReadOnlyList<GameVersionV1> Versions { get; }

    /// <summary>The playable version played last (its saves written last), else the first playable one; null when the browser plays none.</summary>
    public GameVersionV1? Main { get; }

    /// <summary>The newest save states over all versions.</summary>
    public IReadOnlyList<GameState> States { get; }

    /// <summary>The automatic state of <see cref="Main"/>'s saves.</summary>
    public GameState? Automatic { get; }

    public bool Played => Versions.Any(version => version.PlayedMs > 0 || version.SavedAt is not null);

    public long PlayedMs => Versions.Count > 0 ? Versions.Max(version => version.PlayedMs) : 0;

    public DateTime? PlayedAt => Versions.Max(version => version.PlayedAt);

    /// <summary>One section only when there is something to tell apart or to name: more than one version, or one with a region.</summary>
    public bool ShowsVersions => Versions.Count > 1 || Versions.Count == 1 && Versions[0].Regions.Length > 0;

    public string MainHref => Main is null ? "" : PlayHref(Main.MediaAssetId, Automatic?.Entry.Id);

    public static string PlayHref(long asset, long? state = null) =>
        "/play/" + asset.ToString(CultureInfo.InvariantCulture) + (state is { } id ? "?state=" + id.ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>One version of each save set the browser plays: the one the set is linked to, else the first. Its saves are read through it.</summary>
    public static IEnumerable<GameVersionV1> SaveSets(IReadOnlyList<GameVersionV1> versions) => versions
        .Where(version => version.Emulator is not null && version.GameSaveId is not null)
        .GroupBy(version => version.GameSaveId!.Value)
        .Select(set => set.FirstOrDefault(version => version.IsSaveLinked) ?? set.First());

    public static GameTitle Of(IReadOnlyList<GameVersionV1> versions, IReadOnlyList<GameState> entries)
    {
        var main = versions.Where(version => version.Emulator is not null)
            .OrderByDescending(version => version.SavedAt).ThenByDescending(version => version.IsSaveLinked).ThenBy(version => version.MediaAssetId)
            .FirstOrDefault();
        var states = entries.Where(state => state.Entry.GameSaveTypeId == GameSaveType.State)
            .OrderByDescending(state => state.Entry.UpdatedAt).ThenByDescending(state => state.Entry.Id).ToArray();
        var automatic = states.FirstOrDefault(state => state.Entry.IsAutomatic && main?.GameSaveId is { } set && state.Version.GameSaveId == set);
        return new GameTitle(versions, main, [.. states.Take(MaxStates)], automatic);
    }

    /// <summary>The system of a version as the play page names it, else its platform's name.</summary>
    public static string? SystemOf(GameVersionV1 version) => version.Emulator is { } emulator ? GameSystems.Of(emulator, version.FileName).Name : version.System;

    /// <summary>"Europa" or "USA, Europa (Rev 1)"; a name without a region shows the file.</summary>
    public static string NameOf(GameVersionV1 version, TextSet texts)
    {
        if (version.Regions.Length == 0) return version.FileName;
        var name = string.Join(", ", version.Regions.Select(region => MediaCards.Plain(texts, "game.region." + region.ToLowerInvariant())));
        return version.Revision is { } revision ? name + " (" + revision + ")" : name;
    }

    /// <summary>The languages the name lists; a release of one country without a list is in that country's language. Empty when nothing says.</summary>
    public static IEnumerable<string> LanguagesOf(GameVersionV1 version, TextSet texts)
    {
        var codes = version.Languages.Length > 0 ? version.Languages : version.Regions is [var region] && LanguageOfRegion(region) is { } only ? [only] : [];
        return codes.Select(code => Languages.Contains(code) ? MediaCards.Plain(texts, "game.language." + code.ToLowerInvariant()) : code);
    }

    private static string? LanguageOfRegion(string region) => region switch
    {
        "USA" or "UK" or "Australia" => "En", "Japan" => "Ja", "Germany" => "De", "France" => "Fr", "Spain" => "Es", "Italy" => "It",
        "Netherlands" => "Nl", "Sweden" => "Sv", "Brazil" => "Pt", "Korea" => "Ko", "China" => "Zh", _ => null,
    };

    private static readonly HashSet<string> Languages = ["En", "Ja", "De", "Fr", "Es", "It", "Nl", "Pt", "Sv", "No", "Da", "Fi", "Pl", "Ru", "Ko", "Zh"];

    /// <summary>The tags under the name: kind, year, first genre and system; a game the browser cannot play says where it stands, and a finished one says so.</summary>
    public IEnumerable<MediaTag> Tags(WorkDetailsV1 work, TextSet texts)
    {
        var tags = TitleHead.Tags(work, 0, texts).ToList();
        yield return tags[0];
        if (work.ReleaseYear is { } year) yield return new MediaTag(year.ToString(CultureInfo.InvariantCulture));
        if (Genres(work).FirstOrDefault() is { } genre) yield return new MediaTag(genre);
        var shown = Main ?? Versions.FirstOrDefault();
        if (shown is not null && SystemOf(shown) is { } system) yield return new MediaTag(system);
        if (work.ProgressStateId == Jularr.Backend.Data.Enums.Media.ProgressStateType.Finished) yield return new MediaTag(MediaCards.Plain(texts, "game.title.finished"), Dot: MediaDot.Ok);
        if (Main is null) yield return tags.First(tag => tag.Dot != MediaDot.None);
    }

    public static string[] Genres(WorkDetailsV1 work) => work.Genres?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
}
