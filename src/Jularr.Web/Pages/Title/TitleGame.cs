using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;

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
        foreach (var x in t.Files.Where(x => x.MediaAssetTypeId == MediaAssetType.Game))
        {
            var id = x.Id.ToString(Plain);
            cards.Add(new TakeCard(x.PlatformName ?? MediaCards.Plain(t.Texts, "title.platform"))
            {
                Image = MediaCards.Image(t.Work.PosterUrl, 500), Sources = MediaCards.Sources(t.Work.PosterUrl, 500), KindIcon = Ic.Gamepad, Current = newest.File?.Id == x.Id,
                Sub = new T(x.IsEmulated ? "title.game.browser" : "title.game.file_only"), Availability = x.IsAvailable ? MediaAvailability.Have : MediaAvailability.Missing,
                Lines = [.. t.Games.TryGetValue(x.Id, out var game) && GamePlayPage.RegionOf(game.FileName) is { } region ? new (string, IComponent)[] { (Ic.Globe, new Text(region)) } : [], (Ic.Folder, new Text(x.FileCount == 1 ? MediaCards.Plain(t.Texts, "title.file_one") : MediaCards.Fill(t.Texts, "title.file_count", x.FileCount))), (Ic.Disk, TitleFilm.Size(x.SizeBytes))],
                Key = x is { IsEmulated: true, IsAvailable: true } ? new LinkButton(newest.File?.Id == x.Id ? LoadHref(x.Id, newest.Save.Id) : "/play/" + id, newest.File?.Id == x.Id ? "title.game_on" : "title.game", newest.File?.Id == x.Id || newest.File is null && cards.Count == 0 ? ButtonKind.Primary : ButtonKind.Neutral) { IconName = Ic.Gamepad } : new LinkButton(GameFilesPage.Path, "title.game.files", ButtonKind.Neutral) { IconName = Ic.Folder },
            });
        }
        foreach (var name in t.Work.Platforms.Where(name => t.Files.All(x => x.PlatformName != name)))
            cards.Add(new TakeCard(name) { Image = MediaCards.Image(t.Work.PosterUrl, 500), Sources = MediaCards.Sources(t.Work.PosterUrl, 500), KindIcon = Ic.Gamepad, Availability = MediaAvailability.Missing, Key = new LinkButton(TitleGameRequestPage.AddressOf(t.Work.Id), "title.request", ButtonKind.Neutral) { IconName = Ic.Plus, Dialog = true } });
        if (cards.Count > 0) parts.Add(new PanelPart("title.fact.platforms", new TakeGrid([.. cards])));
        if (states.Length > 0) parts.Add(new PanelPart("title.tab.saves", new TakeGrid([.. states.Take(3).Select(x => Save(t, x.File, x.Save))])) { MoreHref = t.Href(TitleBody.Saves), MoreKey = "title.saves_all" });
        var facts = TitleOverview.Facts(t);
        // how long the person played it belongs to the game, so every platform says the same
        if (t.Games.Values.Select(x => x.PlayedMs).DefaultIfEmpty().Max() is >= 60_000 and var played) facts[0] = facts[0] with { TitleKey = "title.group.when", Lines = [.. facts[0].Lines, ("title.fact.played", new Text(TitleHead.Length(t.Texts, (int)(played / 60000))))] };
        parts.Add(new FactGroups(facts));
        return [.. parts];
    }

    /// <summary>The play page with this state loaded after the start (the address of the play page's own <c>state</c>).</summary>
    private static string LoadHref(long asset, long entry) => "/play/" + asset.ToString(Plain) + "?state=" + entry.ToString(Plain);

    private static (WorkAvailabilityV1 File, GameSaveEntryV1 Save)[] States(TitleBody t) => [.. t.GameSaves.Where(x => x.Save.GameSaveTypeId == GameSaveType.State).OrderByDescending(x => x.Save.UpdatedAt)];

    /// <summary>The save games of every platform of a game, the newest first: its picture, its name, when and on what; a state loads with one press, the game's own memory is there whenever it is opened.</summary>
    public static IComponent[] Saves(TitleBody t)
    {
        var saves = t.GameSaves.Where(x => x.Save.GameSaveTypeId == GameSaveType.State || x.Save.IsCurrent).OrderByDescending(x => x.Save.UpdatedAt).ToArray();
        if (saves.Length == 0) return [new EmptyState(Ic.Disk, "title.saves_none", "title.saves_none_text") { Compact = true }];
        return [new PanelPart("title.tab.saves", new TakeGrid([.. saves.Select(x => Save(t, x.File, x.Save))]))];
    }

    private static TakeCard Save(TitleBody t, WorkAvailabilityV1 file, GameSaveEntryV1 save)
    {
        var asset = file.Id.ToString(Plain);
        return new TakeCard(save.GameSaveTypeId == GameSaveType.Memory ? MediaCards.Plain(t.Texts, "title.save.memory") : save.IsAutomatic ? MediaCards.Plain(t.Texts, "game.play.automatic") : string.IsNullOrWhiteSpace(save.Name) ? MediaCards.Plain(t.Texts, "game.play.state") : save.Name)
        {
            Image = save.HasPicture ? "/play/" + asset + "/saves/entries/" + save.Id.ToString(Plain) + "/picture?r=" + save.Revision.ToString(Plain) : null, Wide = true, KindIcon = save.GameSaveTypeId == GameSaveType.Memory ? Ic.Memory : Ic.Disk,
            Sub = new Compose((ref Html h) => h.Ago(new DateTimeOffset(DateTime.SpecifyKind(save.UpdatedAt, DateTimeKind.Utc)))), Lines = [(Ic.Gamepad, new Text(file.PlatformName ?? "\u2013"))],
            Key = save.GameSaveTypeId == GameSaveType.State ? new LinkButton(LoadHref(file.Id, save.Id), "title.save.load", ButtonKind.Neutral) { IconName = "play" } : new LinkButton("/play/" + asset, "title.save.open", ButtonKind.Neutral) { IconName = Ic.Gamepad },
        };
    }
}
