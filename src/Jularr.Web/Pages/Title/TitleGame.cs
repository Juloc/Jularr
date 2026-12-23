using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>A game: its platforms as cards one can take, and its save games.</summary>
internal static class TitleGame
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>A game: each platform as a card one can take, with its files, and the facts.</summary>
    public static IComponent[] Overview(TitleBody t)
    {
        var parts = new List<IComponent>(3);
        var cards = new List<TakeCard>();
        var states = States(t); var newest = states.FirstOrDefault();
        var games = t.Files.Where(x => x.MediaAssetTypeId == MediaAssetType.Game).ToArray();
        foreach (var x in games)
        {
            var id = x.Id.ToString(Plain);
            var version = t.Versions.FirstOrDefault(v => v.MediaAssetId == x.Id);
            var region = version is null ? null : RegionOf(version, t.Texts);
            var platform = x.PlatformName ?? MediaCards.Plain(t.Texts, "title.platform");
            // two files of one system are told apart by their release: the short name and the region in the title, the system in full under it
            var twin = version is not null && games.Count(f => f.PlatformName == x.PlatformName) > 1;
            var lines = new List<(string, IComponent)>(4);
            if (!twin && region is not null) lines.Add((Ic.Globe, new Text(region)));
            if (version is not null && LanguagesOf(version, t.Texts) is { Length: > 0 } languages) lines.Add((Ic.Chat, new Text(languages)));
            lines.Add((Ic.Folder, new Text(x.FileCount == 1 ? MediaCards.Plain(t.Texts, "title.file_one") : MediaCards.Fill(t.Texts, "title.file_count", x.FileCount))));
            lines.Add((Ic.Disk, TitleFilm.Size(x.SizeBytes)));
            cards.Add(new TakeCard(twin ? (version!.Emulator is { } emulator ? GameSystems.Of(emulator, version.FileName).Name : platform) + " \u00b7 " + (region ?? Path.GetFileNameWithoutExtension(version.FileName)) : platform)
            {
                Image = MediaCards.Image(t.Work.PosterUrl, 500), Sources = MediaCards.Sources(t.Work.PosterUrl, 500), KindIcon = Ic.Gamepad, Current = newest.Version?.MediaAssetId == x.Id,
                Sub = twin ? new Text(platform) : new T(x.IsEmulated ? "title.game.browser" : "title.game.file_only"), Availability = x.IsAvailable ? MediaAvailability.Have : MediaAvailability.Missing,
                Lines = [.. lines],
                // the head has the one loud key; a card's is a quiet one
                Key = x is { IsEmulated: true, IsAvailable: true } ? new LinkButton(newest.Version?.MediaAssetId == x.Id ? LoadHref(x.Id, newest.Save.Id) : PlayHref(x.Id), newest.Version?.MediaAssetId == x.Id ? "title.game_on" : "title.game", ButtonKind.Neutral) { IconName = Ic.Gamepad } : new LinkButton(GameFilesPage.Path, "title.game.files", ButtonKind.Neutral) { IconName = Ic.Folder },
            });
        }
        foreach (var name in t.Work.Platforms.Where(name => t.Files.All(x => x.PlatformName != name)))
            cards.Add(new TakeCard(name) { Image = MediaCards.Image(t.Work.PosterUrl, 500), Sources = MediaCards.Sources(t.Work.PosterUrl, 500), KindIcon = Ic.Gamepad, Availability = MediaAvailability.Missing, Key = new LinkButton(TitleGameRequestPage.AddressOf(t.Work.Id), "title.request", ButtonKind.Neutral) { IconName = Ic.Plus, Dialog = true } });
        if (cards.Count > 0) parts.Add(new PanelPart("title.fact.platforms", new TakeGrid([.. cards])));
        if (states.Length > 0) parts.Add(new PanelPart("title.tab.saves", new TakeGrid([.. states.Take(3).Select(x => Save(t, x.Version, x.Save))])) { MoreHref = t.Href(TitleBody.Saves), MoreKey = "title.saves_all" });
        parts.Add(new FactGroups(TitleOverview.Facts(t)));
        return [.. parts];
    }

    /// <summary>What a game adds to the head of its page.</summary>
    /// <param name="Main">The big key: go on with the newest state, go on with the file played last, or play; null when the browser plays none of the files.</param>
    /// <param name="Tags">The play time and the last play, after the facts of the title; empty under a minute.</param>
    /// <param name="Restart">The line of "More" that starts the game without a state.</param>
    /// <param name="Finished">The key that marks the game finished or takes the mark back.</param>
    public sealed record GameHead(LinkButton? Main, MediaTag[] Tags, MenuItem? Restart, PostButton? Finished);

    public static GameHead Head(TitleBody t, string here)
    {
        var newest = States(t).FirstOrDefault();
        var played = t.Versions.Select(x => x.PlayedMs).DefaultIfEmpty().Max();
        // the version played last is the one whose saves were written last
        var version = newest.Version ?? t.Versions.Where(x => x.Emulator is not null).OrderByDescending(x => x.SavedAt).ThenByDescending(x => x.IsSaveLinked).ThenBy(x => x.MediaAssetId).FirstOrDefault();
        LinkButton? main = null; MenuItem? restart = null;
        if (version is not null)
        {
            var on = newest.Save is not null || played > 0;
            main = new LinkButton(newest.Save is { } state ? LoadHref(version.MediaAssetId, state.Id) : PlayHref(version.MediaAssetId), on ? "title.game_on" : "title.game", true) { IconName = Ic.Gamepad };
            if (on) restart = MenuItem.Link("title.restart", PlayHref(version.MediaAssetId), Ic.SkipBack);
        }

        var tags = new List<MediaTag>(2);
        if (played >= 60_000)
        {
            tags.Add(new MediaTag(MediaCards.Fill(t.Texts, "title.game.played", TitleHead.Length(t.Texts, (int)(played / 60000)))));
            if (t.Versions.Max(x => x.PlayedAt) is { } at)
            {
                Span<char> buffer = stackalloc char[Format.BufferSize];
                var stamp = buffer[..Format.Stamp(buffer, new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)), t.Clock.Now, t.Clock.Zone, t.Texts.Format)];
                tags.Add(new MediaTag(MediaCards.Fill(t.Texts, "title.game.last", new string(stamp))));
            }
        }

        var done = t.Work.ProgressStateId == ProgressStateType.Finished;
        // a game that has no file here has no mark to set, only one to take back
        var finished = !done && t.Versions.Count == 0 && t.Known.Files.All(x => x.MediaAssetTypeId != MediaAssetType.Game) ? null
            : new PostButton(TitleMarkPage.Door(t.Work.Id), done ? "title.game.finished" : "title.game.finish") { Kind = ButtonKind.Neutral, Mini = false, IconName = done ? Ic.Check : Ic.Trophy, Fields = [("back", here), (TitleMarkPage.FinishedField, done ? "false" : "true")] };
        return new GameHead(main, [.. tags], restart, finished);
    }

    /// <summary>One version of each save set the browser plays: the one the set is linked to, else the first. Its saves are read through it.</summary>
    public static IEnumerable<GameVersionV1> SaveSets(IReadOnlyList<GameVersionV1> versions) => versions
        .Where(x => x.Emulator is not null && x.GameSaveId is not null).GroupBy(x => x.GameSaveId!.Value).Select(set => set.FirstOrDefault(x => x.IsSaveLinked) ?? set.First());

    /// <summary>"Europa" or "USA, Europa (Rev 1)"; null when the name says no region.</summary>
    private static string? RegionOf(GameVersionV1 version, TextSet texts)
    {
        if (version.Regions.Length == 0) return null;
        var name = string.Join(", ", version.Regions.Select(region => MediaCards.Plain(texts, "game.region." + region.ToLowerInvariant())));
        return version.Revision is { } revision ? name + " (" + revision + ")" : name;
    }

    /// <summary>The languages the name lists; a release of one country without a list is in that country's language. Empty when nothing says.</summary>
    private static string LanguagesOf(GameVersionV1 version, TextSet texts)
    {
        var codes = version.Languages.Length > 0 ? version.Languages : version.Regions is [var region] && LanguageOfRegion(region) is { } only ? [only] : [];
        return string.Join(", ", codes.Select(code => texts.Has("game.language." + code.ToLowerInvariant()) ? MediaCards.Plain(texts, "game.language." + code.ToLowerInvariant()) : code));
    }

    private static string? LanguageOfRegion(string region) => region switch
    {
        "USA" or "UK" or "Australia" => "En", "Japan" => "Ja", "Germany" => "De", "France" => "Fr", "Spain" => "Es", "Italy" => "It",
        "Netherlands" => "Nl", "Sweden" => "Sv", "Brazil" => "Pt", "Korea" => "Ko", "China" => "Zh", _ => null,
    };

    private static string PlayHref(long asset) => "/play/" + asset.ToString(Plain);

    /// <summary>The play page with this state loaded after the start (the address of the play page's own <c>state</c>).</summary>
    private static string LoadHref(long asset, long entry) => PlayHref(asset) + "?state=" + entry.ToString(Plain);

    private static (GameVersionV1 Version, GameSaveEntryV1 Save)[] States(TitleBody t) => [.. t.GameSaves.Where(x => x.Save.GameSaveTypeId == GameSaveType.State).OrderByDescending(x => x.Save.UpdatedAt).ThenByDescending(x => x.Save.Id)];

    /// <summary>The save games of every platform of a game, the newest first: its picture, its name, when and on what; a state loads with one press, the game's own memory is there whenever it is opened.</summary>
    public static IComponent[] Saves(TitleBody t)
    {
        var saves = t.GameSaves.Where(x => x.Save.GameSaveTypeId == GameSaveType.State || x.Save.IsCurrent).OrderByDescending(x => x.Save.UpdatedAt).ToArray();
        if (saves.Length == 0) return [new EmptyState(Ic.Disk, "title.saves_none", "title.saves_none_text") { Compact = true }];
        return [new PanelPart("title.tab.saves", new TakeGrid([.. saves.Select(x => Save(t, x.Version, x.Save))]))];
    }

    private static TakeCard Save(TitleBody t, GameVersionV1 version, GameSaveEntryV1 save)
    {
        var asset = version.MediaAssetId.ToString(Plain);
        return new TakeCard(save.GameSaveTypeId == GameSaveType.Memory ? MediaCards.Plain(t.Texts, "title.save.memory") : save.IsAutomatic ? MediaCards.Plain(t.Texts, "game.play.automatic") : string.IsNullOrWhiteSpace(save.Name) ? MediaCards.Plain(t.Texts, "game.play.state") : save.Name)
        {
            Image = save.HasPicture ? "/play/" + asset + "/saves/entries/" + save.Id.ToString(Plain) + "/picture?r=" + save.Revision.ToString(Plain) : null, Wide = true, KindIcon = save.GameSaveTypeId == GameSaveType.Memory ? Ic.Memory : Ic.Disk,
            Sub = new Compose((ref Html h) => h.Ago(new DateTimeOffset(DateTime.SpecifyKind(save.UpdatedAt, DateTimeKind.Utc)))), Lines = [(Ic.Gamepad, new Text(version.System ?? "\u2013"))],
            Key = save.GameSaveTypeId == GameSaveType.State ? new LinkButton(LoadHref(version.MediaAssetId, save.Id), "title.save.load", ButtonKind.Neutral) { IconName = "play" } : new LinkButton("/play/" + asset, "title.save.open", ButtonKind.Neutral) { IconName = Ic.Gamepad },
        };
    }
}
