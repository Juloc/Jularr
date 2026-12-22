using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The title page of a game (docs/plans/games.md, G1): the banner with the game's own buttons, and below it the save states, the versions and the details.
/// The banner is written here and not with base's <c>MediaHero</c>: that one takes links only, and "Durchgespielt" and "Merken" are posts. A stopgap until base's banner takes a form's button (C-14).
/// </summary>
internal sealed class GameTitleView(GameTitle game, WorkDetailsV1 work, string back, IReadOnlyList<LinkButton> more, LinkButton? otherMain) : IComponent
{
    private delegate void Body(ref Html h);

    private static readonly Attr Loading = Attr.Of("loading");

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public void Write(ref Html h)
    {
        h.Use("game-title.css");
        h.Open(Tag.Div); h.Class("game-title"u8);
        WriteBanner(ref h);
        WriteSections(ref h);
        h.Close(Tag.Div);
    }

    private void WriteBanner(ref Html h)
    {
        var image = MediaCards.Image(work.BackdropUrl);
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("media-hero"u8); if (image is not null) h.Class("has-image"u8); h.Class("has-back"u8);
        if (image is not null)
        {
            h.Open(Tag.Div); h.Class("media-bg"u8); h.Set(Attr.AriaHidden, "true");
            h.Open(Tag.Img); h.Set(Attr.Src, image); h.Set(Attr.Alt, ""); h.Close(Tag.Img);
            h.Close(Tag.Div);
        }

        h.Use("c/MediaBack.js");
        h.Open(Tag.Div); h.Class("media-hero-back"u8);
        h.Open(Tag.BBack);
        new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }.Write(ref h);
        h.Close(Tag.BBack);
        h.Close(Tag.Div);

        // without a picture behind it the cover stands for the game
        if (image is null && MediaCards.Image(work.PosterUrl) is { } poster)
        {
            h.Open(Tag.Div); h.Class("media-hero-poster"u8); h.Set(Attr.AriaHidden, "true");
            h.Open(Tag.Img); h.Set(Attr.Src, poster); h.Set(Attr.Alt, ""); h.Set(Loading, "lazy"); h.Close(Tag.Img);
            h.Close(Tag.Div);
        }

        h.Open(Tag.Div); h.Class("stack"u8);
        h.Open(Tag.H2); h.Class("h1"u8); h.Text(work.CanonicalTitle); h.Close(Tag.H2);
        h.Open(Tag.Div); h.Class("media-tags"u8);
        foreach (var tag in game.Tags(work, h.Texts))
        {
            h.Open(Tag.Span); h.Class("media-tag"u8);
            if (tag.Dot != MediaDot.None) { h.Open(Tag.I); h.Class("media-dot"u8); h.Class(tag.Dot == MediaDot.Ok ? "ok" : "info"); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.I); }
            h.Text(tag.Text);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
        if (TitleHead.Synopsis(work.Overview) is { Length: > 0 } synopsis) { h.Open(Tag.P); h.Text(synopsis); h.Close(Tag.P); }
        WritePlayed(ref h);
        WriteActions(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }

    private void WritePlayed(ref Html h)
    {
        var time = game.PlayedMs >= 60_000 ? TimeSpan.FromMilliseconds(game.PlayedMs) : (TimeSpan?)null;
        if (time is null && game.PlayedAt is null) return;
        h.Open(Tag.Div); h.Class("media-hero-progress"u8);
        h.Open(Tag.P);
        if (time is { } played)
        {
            h.Open(Tag.B);
            if (played.TotalHours >= 1) h.T("game.play.played", ("h", (int)Math.Min(int.MaxValue, (long)played.TotalHours)), ("m", played.Minutes));
            else h.T("game.play.played_minutes", ("m", played.Minutes));
            h.Close(Tag.B);
        }

        if (game.PlayedAt is { } at)
        {
            h.Open(Tag.Span); h.T("game.title.last"); h.Text(" "); h.Stamp(Utc(at)); h.Close(Tag.Span);
        }

        h.Close(Tag.P);
        h.Close(Tag.Div);
    }

    private void WriteActions(ref Html h)
    {
        h.Open(Tag.Div); h.Class("cluster"u8); h.Class("media-actions"u8);
        if (game.Main is { } main)
        {
            new LinkButton(game.MainHref, game.Played ? "game.play.continue" : "game.files.play", true) { IconName = "play" }.Write(ref h);
            if (game.Played) new LinkButton(GameTitle.PlayHref(main.MediaAssetId), "game.title.restart", ButtonKind.Outline) { IconName = Ic.Refresh }.Write(ref h);
        }
        else otherMain?.Write(ref h);

        var finished = work.ProgressStateId == Jularr.Backend.Data.Enums.Media.ProgressStateType.Finished;
        Post(ref h, "finished", finished ? "game.title.unfinish" : "game.title.finished", finished ? Ic.X : Ic.Check, !finished);
        Post(ref h, "watchlist", work.IsWatchlisted ? "game.title.unwatch" : "game.title.watch", work.IsWatchlisted ? "heart-filled" : "heart", !work.IsWatchlisted);
        foreach (var button in more) button.Write(ref h);
        h.Close(Tag.Div);
    }

    private void Post(ref Html h, string door, string labelKey, string icon, bool on) =>
        new PostButton(TitlePage.Path + N(work.Id) + "/" + door, labelKey) { Kind = ButtonKind.Outline, Mini = false, IconName = icon, Fields = [("on", on ? "1" : "0"), ("from", back)] }.Write(ref h);

    // ---- under the banner ----

    private void WriteSections(ref Html h)
    {
        var details = Details(h.Texts);
        var states = game.States.Count > 0;
        if (!states && !game.ShowsVersions && details.Count == 0) return;

        h.Open(Tag.Div); h.Class("game-columns"u8); if (!states) h.Class("even"u8);
        if (states)
        {
            Panel(ref h, "game.play.saves", WriteStates);
            h.Open(Tag.Div); h.Class("game-column"u8);
        }

        if (game.ShowsVersions) Panel(ref h, "game.title.versions", WriteVersions);
        if (details.Count > 0) Panel(ref h, "game.title.details", (ref Html w) => WriteDetails(ref w, details));
        if (states) h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Panel(ref Html h, string titleKey, Body body)
    {
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("game-panel"u8);
        h.Open(Tag.H2); h.T(titleKey); h.Close(Tag.H2);
        body(ref h);
        h.Close(Tag.Section);
    }

    private void WriteStates(ref Html h)
    {
        foreach (var state in game.States)
        {
            var entry = state.Entry;
            var asset = state.Version.MediaAssetId;
            h.Open(Tag.Div); h.Class("game-slot"u8);
            if (entry.HasPicture)
            {
                h.Open(Tag.Img); h.Class("game-thumb"u8); h.Set(Attr.Src, "/play/" + N(asset) + "/saves/entries/" + N(entry.Id) + "/picture?r=" + N(entry.Revision)); h.Set(Attr.Alt, "");
            }
            else { h.Open(Tag.Span); h.Class("game-thumb"u8); Icon.Write(ref h, Ic.Disk); h.Close(Tag.Span); }

            h.Open(Tag.Div); h.Class("game-slot-text"u8);
            h.Open(Tag.B);
            if (entry.IsAutomatic) h.T("game.play.automatic"); else if (entry.Name is { Length: > 0 } name) h.Text(name); else h.T("game.play.state");
            h.Close(Tag.B);
            h.Open(Tag.Span); h.Stamp(Utc(entry.UpdatedAt)); h.Close(Tag.Span);
            h.Close(Tag.Div);
            new LinkButton(GameTitle.PlayHref(asset, entry.Id), "game.play.load", ButtonKind.Outline).Write(ref h);
            h.Close(Tag.Div);
        }
    }

    private void WriteVersions(ref Html h)
    {
        foreach (var version in game.Versions)
        {
            h.Open(Tag.Div); h.Class("game-slot"u8);
            h.Open(Tag.Div); h.Class("game-slot-text"u8);
            h.Open(Tag.B); h.Text(GameTitle.NameOf(version, h.Texts)); h.Close(Tag.B);
            var last = game.Played && game.Versions.Count > 1 && version.MediaAssetId == game.Main?.MediaAssetId;
            var line = new[] { GameTitle.SystemOf(version), last ? MediaCards.Plain(h.Texts, "game.title.last_version") : string.Join(", ", GameTitle.LanguagesOf(version, h.Texts)) };
            h.Open(Tag.Span); h.Text(string.Join(" · ", line.Where(part => !string.IsNullOrEmpty(part)))); h.Close(Tag.Span);
            h.Close(Tag.Div);
            if (version.Emulator is not null) new LinkButton(GameTitle.PlayHref(version.MediaAssetId), "game.files.play", ButtonKind.Outline) { IconName = "play" }.Write(ref h);
            h.Close(Tag.Div);
        }
    }

    // only what is known
    private List<(string Key, string Value)> Details(TextSet texts)
    {
        var details = new List<(string, string)>(3);
        if (!string.IsNullOrWhiteSpace(work.Studio)) details.Add(("game.title.developer", work.Studio));
        if (work.ReleasedOn is { } day) details.Add(("game.title.released", day.ToString(texts.Language == "de" ? "d. MMMM yyyy" : "d MMMM yyyy", CultureInfo.GetCultureInfo(texts.Language))));
        if (GameTitle.Genres(work) is { Length: > 0 } genres) details.Add(("game.title.genre", string.Join(", ", genres)));
        return details;
    }

    private static void WriteDetails(ref Html h, List<(string Key, string Value)> details)
    {
        h.Open(Tag.Dl); h.Class("game-facts"u8);
        foreach (var (key, value) in details)
        {
            h.Open(Tag.Dt); h.T(key); h.Close(Tag.Dt);
            h.Open(Tag.Dd); h.Text(value); h.Close(Tag.Dd);
        }
        h.Close(Tag.Dl);
    }
}
