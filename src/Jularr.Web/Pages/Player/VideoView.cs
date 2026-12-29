using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Ui;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The markup of the player: the picture, the keys over it, and the panels in which one chooses (sound, subtitles, speed, quality, episodes, chapters, settings). A panel is a popover of the browser, so one closes the other and a tap beside it closes it.
/// A choice is a line with a radio button in it: <c>data-setting</c> names what it sets, and what is chosen shows again wherever <c>data-shows</c> names it.
/// </summary>
internal sealed class VideoView(string program) : IComponent
{
    // The next episode starts after this many seconds unless the person stops it.
    private const int CountdownSeconds = 10, PictureWidth = 480;
    private const string EpisodesId = "player-episodes";
    private const string SettingsId = "player-settings";
    private const string ChaptersId = "player-chapters";

    private static readonly string[] SpeedSteps = ["0.5", "0.75", "1", "1.25", "1.5", "2", "3"];
    private static readonly string[] Statuses = ["storage_waking", "storage_unavailable", "playback_file_missing", "playback_conversion_unavailable", "playback_capacity_exhausted", "playback_evicted", "playback_reduced", "playback_slow",
        "cast_unreachable", "cast_insecure", "tv_starting", "tv_unanswered", "not_found", "failed", "setting_not_saved"];

    private static readonly Attr Act = Attr.Data("action"), Role = Attr.Data("role"), Setting = Attr.Data("setting"), Shows = Attr.Data("shows"), Chapter = Attr.Data("chapter");

    public required PlaybackItemV1 Item { get; init; }
    public required WorkDetailsV1 Work { get; init; }
    public required IReadOnlyList<PlaybackTrackV1> Tracks { get; init; }
    public required IReadOnlyList<PlaybackMarkerV1> Markers { get; init; }
    public required IReadOnlyList<PlaybackChapterV1> Chapters { get; init; }
    public required PlaybackPreferencesV1 Preferences { get; init; }
    public required IReadOnlyList<WorkEpisodeV1> Episodes { get; init; }

    /// <summary>Small pictures while one moves along the line, and subtitles translated by the server: only where the module is on.</summary>
    public bool Previews { get; init; }
    public bool Translates { get; init; }

    private IEnumerable<PlaybackTrackV1> Sound => Tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Audio);
    private IEnumerable<PlaybackTrackV1> Subtitles => Tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Subtitle);

    public void Write(ref Html h)
    {
        h.Use("video.css"); h.Use("video.js"); h.Use("kit.js");
        var files = "/api/v1/playback/assets/" + N(Item.MediaAssetId);
        h.Open(Tag.Main); h.Class("player-main"u8); h.Set(Attr.Data("program"), program);
        h.Open(Tag.Div); h.Class("player"u8);
        h.Set(Attr.Data("address"), VideoPage.AddressOf(Item.MediaAssetId)); h.Set(Attr.Data("back"), TitlePage.AddressOf(Item.WorkId));
        h.Set(Attr.Data("start-url"), files + "/sessions"); h.Set(Attr.Data("session-url"), "/api/v1/playback/sessions/"); h.Set(Attr.Data("subtitle-url"), files + "/subtitles/");
        h.Set(Attr.Data("trickplay-url"), Previews ? files + "/trickplay" : "");
        h.Set(Attr.Data("preferred-speed"), Speed(Preferences.Speed)); h.Set(Attr.Data("speed-url"), "/api/v1/playback/preferences/speed");
        h.Set(Attr.Data("autoplay"), Preferences.AutoplayNext ? "true" : "false"); h.Set(Attr.Data("countdown"), Item.WorkUnitTypeId == WorkUnitType.Episode ? N(CountdownSeconds) : "0");
        h.Set(Attr.Data("skip-intro"), Preferences.IntroSkipModeTypeId.ToString()); h.Set(Attr.Data("skip-outro"), Preferences.OutroSkipModeTypeId.ToString());
        h.Set(Attr.Data("markers"), JsonSerializer.Serialize(Markers.Select(marker => new { kind = marker.MediaMarkerKindTypeId.ToString(), start = marker.StartMs / 1000d, end = marker.EndMs / 1000d })));
        h.Set(Attr.Data("sync-sound"), h.Plain("video.sync.sound")); h.Set(Attr.Data("sync-subtitles"), h.Plain("video.subtitles"));
        h.Set(Attr.Data("sync-second"), h.Plain("video.second")); h.Set(Attr.Data("sync-loading"), h.Plain("video.sync.loading"));
        h.Set(Attr.Data("second-language"), Preferences.SecondSubtitleLanguage ?? "");
        h.Set(Attr.Data("languages"), string.Join(',', new[] { Preferences.SubtitleLanguage, Preferences.ProfileLanguage, Preferences.SecondSubtitleLanguage, Preferences.AudioLanguage }.Where(code => !string.IsNullOrEmpty(code)).Distinct()));
        if (TranslateInto() is { } into)
        {
            h.Set(Attr.Data("translate-url"), files + "/subtitle-translations"); h.Set(Attr.Data("translate-language"), into);
            h.Set(Attr.Data("translating-label"), h.Plain("video.translating")); h.Set(Attr.Data("translated-label"), h.Plain("video.translated")); h.Set(Attr.Data("translate-failed-label"), h.Plain("video.translate_failed"));
        }

        Stage(ref h);
        Mini(ref h);
        Side(ref h);
        SyncStrip(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Main);
    }

    // ---- the picture and what lies over it ----

    private void Stage(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__stage"u8);
        h.Open(Tag.Video); h.Class("player__video"u8); h.Flag(Attr.Playsinline); h.Set(Attr.Preload, "none"); h.Set(Attr.AriaLabel, Item.CanonicalTitle); h.Close(Tag.Video);
        h.Open(Tag.Div); h.Class("player__lines"u8); h.Set(Role, "lines"); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Div); h.Set(Role, "lines-second"); h.Close(Tag.Div); h.Open(Tag.Div); h.Set(Role, "lines-first"); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__loading"u8); Hidden(ref h, "loading"); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__feedback"u8); Hidden(ref h, "transport-feedback"); Icon.Write(ref h, "play", "player__to-play"); Icon.Write(ref h, Ic.Pause, "player__to-pause"); h.Close(Tag.Div);
        foreach (var side in (ReadOnlySpan<string>)["left", "right"])
        {
            h.Open(Tag.Div); h.Class("player__seek"u8); h.Set(Attr.Data("side"), side); h.Set(Attr.AriaHidden, "true"); h.Flag(Attr.Hidden);
            Icon.Write(ref h, side == "left" ? "rewind-10" : "forward-30", "player__seek-sign"); h.Open(Tag.Span); h.Set(Role, "seek-text"); h.Close(Tag.Span); h.Close(Tag.Div);
        }

        // what a finger does on the picture says so in a pill: how loud, how bright, how fast
        h.Open(Tag.Div); h.Class("player__gesture"u8); h.Set(Attr.Data("auto"), h.Plain("video.brightness_auto")); Hidden(ref h, "gesture");
        foreach (var (kind, icon) in (ReadOnlySpan<(string, string)>)[("volume", Ic.Volume), ("muted", Ic.VolumeOff), ("brightness", Ic.Sun)])
        {
            h.Open(Tag.Span); h.Set(Attr.Data("gesture-icon"), kind); Icon.Write(ref h, icon); h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("player__gesture-bar"u8); h.Open(Tag.Span); h.Class("player__gesture-fill"u8); h.Close(Tag.Span); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Set(Role, "gesture-text"); h.Close(Tag.Span);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("player__chrome"u8);
        Head(ref h);
        Foot(ref h);
        h.Close(Tag.Div);

        Offers(ref h);
        Panels(ref h);
        Words(ref h);
        h.Close(Tag.Div);
    }

    // The small player (the card at a corner, on a phone the bar): the keys lie on the picture, what plays and how far it is stand under it (beside it on a phone).
    private void Mini(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__mini"u8);
        h.Open(Tag.Div); h.Class("player__mini-keys"u8);
        new OverKey("video.back", "rewind-10") { Data = [("action", "back")] }.Write(ref h);
        new OverKey("video.play", "play") { OtherIcon = Ic.Pause, Data = [("action", "mini-toggle")] }.Write(ref h);
        new OverKey("video.big", Ic.Expand) { Data = [("action", "expand")] }.Write(ref h);
        Key(ref h, "close", "common.close", Ic.X);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__mini-names"u8); h.Set(Act, "expand");
        h.Open(Tag.B); h.Text(Item.CanonicalTitle); h.Close(Tag.B);
        if (Context(h.Texts) is { } context) { h.Open(Tag.Span); h.Text(context); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("player__mini-line"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    // The top row: the key that makes the player small, what plays with the way to it, and at the right the keys about the playback as a whole.
    private void Head(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__top"u8);
        new OverTool("video.small", Ic.Collapse) { Data = [("action", "minimize")] }.Write(ref h);
        h.Open(Tag.Div); h.Class("player__heading"u8);
        h.Open(Tag.P); h.Class("player__title"u8); TitleLink(ref h); h.Close(Tag.P);
        if (Context(h.Texts) is { } context) { h.Open(Tag.P); h.Class("player__context"u8); ContextLink(ref h, context); h.Close(Tag.P); }
        h.Close(Tag.Div);
        if (Episodes.Count > 0) new OverTool("video.episodes", Ic.List) { Opens = EpisodesId, Data = [("action", "episodes")] }.Write(ref h);
        if (Chapters.Count > 0) new OverTool("video.chapters", "chapters") { Opens = ChaptersId, Data = [("action", "chapters")] }.Write(ref h);
        Key(ref h, "airplay", "video.airplay", "airplay", hidden: true);
        Key(ref h, "cast", "video.cast", Ic.Cast, hidden: true);
        Key(ref h, "pip", "video.pip", "picture-in-picture", hidden: true);
        Key(ref h, "close", "common.close", Ic.X);
        h.Close(Tag.Div);
    }

    private void TitleLink(ref Html h) { h.Open(Tag.A); h.Set(Attr.Href, TitlePage.AddressOf(Item.WorkId)); h.Text(Item.CanonicalTitle); h.Close(Tag.A); }

    // the season of the episode, as the title page addresses it
    private void ContextLink(ref Html h, string context)
    {
        var season = Item.ParentUnitNumber is { } number ? "&season=" + N((long)number) : "";
        h.Open(Tag.A); h.Set(Attr.Href, TitlePage.AddressOf(Item.WorkId) + "?tab=" + TitleBody.Units + season); h.Text(context); h.Close(Tag.A);
    }

    private void Foot(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__bottom"u8);
        h.Open(Tag.Div); h.Class("player__progress"u8);
        h.Open(Tag.Span); h.Class("player__time"u8); h.Set(Role, "time"); h.Text("0:00"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("player__track"u8);
        h.Open(Tag.Input); h.Class("rng player__timeline"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "0"); h.Set(Attr.Step, "1"); h.Set(Attr.Value, "0"); h.Set(Role, "timeline"); h.AttrT(Attr.AriaLabel, "video.position"); h.Close(Tag.Input);
        h.Open(Tag.Div); h.Class("player__preview"u8); Hidden(ref h, "preview"); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("player__time"u8); h.Set(Role, "remaining"); h.Close(Tag.Span);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("player__actions"u8);
        h.Open(Tag.Div); h.Class("player__audio"u8);
        new OverKey("video.mute", Ic.Volume) { OtherIcon = Ic.VolumeOff, Pressed = false, Data = [("action", "mute")] }.Write(ref h);
        h.Open(Tag.Input); h.Class("rng player__volume"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "1"); h.Set(Attr.Step, "0.05"); h.Set(Attr.Value, "1"); h.Set(Role, "volume"); h.AttrT(Attr.AriaLabel, "video.volume"); h.Close(Tag.Input);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__middle"u8);
        // the sizes of the keys in the bar; where they stand in the middle of the picture (a finger) the program makes them larger
        Key(ref h, "previous", "video.previous", Ic.SkipBack, href: Neighbour(Item.PreviousMediaAssetId), whenNone: true);
        Key(ref h, "back", "video.back", "rewind-10");
        Toggle(ref h);
        Key(ref h, "forward", "video.forward", "forward-30");
        Key(ref h, "next", "video.next", Ic.SkipNext, href: Neighbour(Item.NextMediaAssetId), whenNone: true);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__options"u8);
        Choice(ref h, "audio", "video.sound", Ic.Volume, "player-audio");
        if (Subtitles.Any()) Choice(ref h, "subtitles", "video.subtitles", Ic.Subtitles, "player-subtitles");
        Choice(ref h, "speed", "video.speed", Ic.Gauge, "player-speed", "speed");
        Choice(ref h, "quality", "video.quality", Ic.Layers, "player-quality", "quality");
        Key(ref h, "settings", "video.settings", Ic.Settings, opens: SettingsId);
        Key(ref h, "fullscreen", "video.fullscreen", Ic.Fullscreen, hidden: true);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    // The chapters, each with a small picture where the file has them (the program adds those), its name and where it starts; the program marks the one that plays.
    private void ChapterList(ref Html h)
    {
        var texts = h.Texts;
        h.Open(Tag.Div); h.Set(Attr.Id, "player-chapter-list");
        for (var index = 0; index < Chapters.Count; index++)
        {
            var chapter = Chapters[index];
            var name = chapter.Title is { Length: > 0 } own ? own : MediaCards.Fill(texts, "video.chapter", index + 1);
            h.Open(Tag.Button); h.Class("over-line player__chapter"u8); h.Set(Attr.Type, "button"); h.Set(Chapter, Seconds(chapter.StartMs)); h.Set(Attr.Data("title"), name);
            h.Open(Tag.Span); h.Class("player__chapter-picture"u8); h.Set(Attr.AriaHidden, "true"); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("over-name"u8); h.Text(name); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("over-value"u8); h.Text(Clock(chapter.StartMs)); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
    }

    // What comes up over the picture by itself: a stretch to skip, the note after one was skipped, the next episode, a message.
    private static void Offers(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__offers"u8);
        h.Open(Tag.P); h.Class("player__note"u8); h.Set(Attr.Role, "status"); h.Set(Role, "status"); h.Flag(Attr.Hidden); h.Close(Tag.P);
        h.Open(Tag.P); h.Class("player__note"u8); h.Set(Attr.Role, "status"); h.Set(Role, "save-error"); h.Flag(Attr.Hidden); h.T("video.not_saved"); h.Close(Tag.P);
        h.Open(Tag.P); h.Class("player__note"u8); h.Set(Attr.AriaLive, "polite"); h.Set(Role, "casting"); h.Flag(Attr.Hidden);
        h.Open(Tag.Span); h.Set(Role, "casting-text"); h.Set(Attr.Data("template"), h.Plain("video.casting")); h.Close(Tag.Span); h.Close(Tag.P);

        h.Open(Tag.P); h.Class("player__note"u8); h.Set(Attr.Role, "status"); h.Set(Role, "subtitle-state"); h.Set(Attr.Data("loading"), h.Plain("video.subtitles_loading")); h.Set(Attr.Data("failed"), h.Plain("video.subtitles_failed")); h.Flag(Attr.Hidden); h.Close(Tag.P);

        h.Open(Tag.Div); h.Set(Act, "skip"); h.Flag(Attr.Hidden);
        foreach (var kind in (ReadOnlySpan<string>)["Intro", "Credits", "Recap", "Preview"])
        {
            h.Open(Tag.Span); h.Set(Attr.Data("skip-kind"), kind); h.Flag(Attr.Hidden);
            Button.Primary("video.skip." + kind.ToLowerInvariant(), Ic.SkipNext).Write(ref h);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("player__note"u8); h.Set(Attr.Role, "status"); h.Set(Role, "skipped"); h.Flag(Attr.Hidden);
        h.Open(Tag.Span); h.Set(Role, "skipped-text"); h.Close(Tag.Span); Word(ref h, "skip-undo", "video.undo"); h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("player__note"u8); h.Set(Attr.Role, "status"); h.Set(Role, "next"); h.Flag(Attr.Hidden);
        h.Open(Tag.Span); h.Set(Role, "next-text"); h.Set(Attr.Data("template"), h.Plain("video.next_in")); h.Close(Tag.Span);
        Word(ref h, "next-cancel", "common.cancel"); Word(ref h, "next-now", "video.next_now", ButtonKind.Primary);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    // The words the program shows when it needs them.
    private static void Words(ref Html h)
    {
        h.Open(Tag.Div); h.Flag(Attr.Hidden);
        foreach (var status in Statuses) Line(ref h, "status", status, "video.status." + status);
        foreach (var mode in (ReadOnlySpan<string>)["DirectPlay", "Remux", "Transcode"]) Line(ref h, "mode", mode, "video.mode." + mode.ToLowerInvariant());
        foreach (var kind in (ReadOnlySpan<string>)["Intro", "Credits", "Recap", "Preview"])
        {
            Line(ref h, "skipped-label", kind, "video.skipped." + kind.ToLowerInvariant());
        }
        Line(ref h, "skipped-label", "Next", "video.skipped.next");
        h.Close(Tag.Div);

        static void Line(ref Html h, string name, string value, string text) { h.Open(Tag.Span); h.Set(Attr.Data(name), value); h.T(text); h.Close(Tag.Span); }
    }

    // ---- the strip that sets sound or subtitles against the picture ----

    private static readonly string[] TempoNames = ["off", "25_23", "23_25", "24_25", "25_24"];
    private static readonly string[] TempoValues = ["1", "0.95904", "1.04271", "1.04167", "0.96"];

    private static void SyncStrip(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__sync"u8); h.Set(Role, "sync"); h.Flag(Attr.Hidden);
        h.Open(Tag.Div); h.Class("player__sync-row"u8);
        h.Open(Tag.H2); h.Set(Role, "sync-title"); h.Close(Tag.H2);
        SyncKey(ref h, "reset", "video.look.reset"); SyncKey(ref h, "close", "video.sync.done", kind: ButtonKind.Primary);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__sync-row player__sync-keys"u8);
        SyncKey(ref h, "by", "video.sync.less_large", "-1000"); SyncKey(ref h, "by", "video.sync.less", "-50");
        h.Open(Tag.Input); h.Class("input player__figure"u8); h.Set(Attr.Type, "text"); h.Set(Role, "sync-figure"); h.AttrT(Attr.AriaLabel, "video.sync.figure"); h.Close(Tag.Input);
        SyncKey(ref h, "by", "video.sync.more", "50"); SyncKey(ref h, "by", "video.sync.more_large", "1000");
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("player__hint player__sync-words"u8); h.Set(Role, "sync-words"); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("player__ruler"u8); h.Set(Role, "sync-ruler"); h.Set(Attr.Role, "slider"); h.Set(Attr.Tabindex, "0"); h.AttrT(Attr.AriaLabel, "video.sync.ruler");
        h.Open(Tag.Div); h.Set(Role, "sync-blocks"); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("player__now"u8); h.Set(Role, "sync-now"); h.Set(Attr.AriaHidden, "true"); h.Flag(Attr.Hidden); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__sync-row"u8);
        h.Open(Tag.P); h.Class("player__hint"u8); h.Set(Role, "sync-note"); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.P);
        new OverTool("video.sync.drift", Ic.Gauge) { Opens = "player-tempo" }.Write(ref h);
        h.Close(Tag.Div);
        foreach (var word in (ReadOnlySpan<string>)["off", "tempo", "same", "later", "earlier", "hint.subtitles", "hint.sound", "fitted", "tooClose", "doesNotFit"])
        {
            h.Open(Tag.Span); h.Set(Attr.Data("sync-word"), word); h.Flag(Attr.Hidden); h.T("video.sync." + word.ToLowerInvariant()); h.Close(Tag.Span);
        }
        h.Close(Tag.Div);

        new OverPanel("player-tempo", "video.sync.drift",
            new OverGroup("video.sync.tempo"),
            new OverPicks("player-sync-tempo", "video.sync.tempo", [.. TempoValues.Select((value, index) => new OverPick(value, "video.sync.tempo." + TempoNames[index]))]),
            new OverStep("video.sync.tempo.own", "", "video.sync.slower", "video.sync.faster")
            {
                ValueData = [("shows", "sync-tempo")], LessData = [("sync", "tempo-by"), ("by", "-1")], MoreData = [("sync", "tempo-by"), ("by", "1")],
            },
            new OverGroup("video.sync.two"),
            new OverAct("video.sync.step_first") { Note = "", Data = [("sync", "first")] },
            new OverAct("video.sync.step_second") { Data = [("sync", "second")] },
            new Compose(FitState)).Write(ref h);
    }

    private static void FitState(ref Html h) { h.Open(Tag.P); h.Class("player__hint"u8); h.Set(Role, "sync-fit"); h.Set(Attr.AriaLive, "polite"); h.Flag(Attr.Hidden); h.Close(Tag.P); }

    private static void SyncKey(ref Html h, string what, string text, string? by = null, ButtonKind kind = ButtonKind.Neutral)
    {
        // the four steps are small, so that they stand beside the figure on a phone
        h.Open(Tag.Span); h.Set(Attr.Data("sync"), what); if (by is not null) h.Set(Attr.Data("by"), by);
        new Button(text, kind) { Size = by is null ? ButtonSize.Normal : ButtonSize.Small }.Write(ref h);
        h.Close(Tag.Span);
    }

    // ---- the panels ----

    // The settings come first: a panel opened from them lies over them and leads back to them.
    private void Panels(ref Html h)
    {
        var texts = h.Texts;
        var speed = Speed(Preferences.Speed);
        var episode = Item.WorkUnitTypeId == WorkUnitType.Episode;
        List<IComponent> settings = [Opens("quality"), Opens("speed"), Opens("audio", "video.sound")];
        if (Subtitles.Any()) settings.Add(Opens("subtitles", shows: "subtitle"));
        settings.Add(Opens("fit"));
        if (Markers.Count > 0 || episode) settings.Add(Opens("skip", "video.skipping", null));
        if (episode) settings.Add(new OverSwitch("player-autoplay", "video.autoplay", Preferences.AutoplayNext) { Data = Set("autoplay") });
        settings.Add(Opens("info", shows: null));
        new OverPanel(SettingsId, "video.settings", [.. settings]).Write(ref h);
        if (Episodes.Count > 0) new OverPanel(EpisodesId, "video.episodes").Write(ref h);
        if (Chapters.Count > 0) new OverPanel(ChaptersId, "video.chapters", new Compose(ChapterList)).Write(ref h);

        new OverPanel("player-quality", "video.quality", Picks("quality", "video.quality", [.. Enum.GetValues<PlaybackQuality>().Select(quality => Pick(quality == Preferences.DeviceQuality, N((byte)quality), "video.quality." + quality.ToString().ToLowerInvariant()))])).Write(ref h);
        new OverPanel("player-speed", "video.speed",
            new OverRange("player-speed-range", "video.speed", 0.25m, 4m, Preferences.Speed) { Step = 0.05m, Unit = "×", Data = [("setting", "speed-range")] },
            Picks("rate", "video.speed", [.. SpeedSteps.Select(value => new OverPick(value) { Text = Shown(texts, value), Chosen = value == speed })])).Write(ref h);
        new OverPanel("player-audio", "video.sound", new Compose(SoundTools), Picks("audio", "video.sound", [.. Sound.Select((track, index) => Of(texts, track, index, track.Key[1..], track.IsSelected))])).Write(ref h);

        if (Subtitles.Any())
        {
            var off = !Subtitles.Any(track => track.IsSelected);
            List<IComponent> lines = [];
            if (Subtitles.Any(track => track.IsSupported)) lines.Add(new Compose(SubtitleTools));
            lines.Add(new OverGroup("video.your_languages"));
            lines.Add(Picks("subtitle", "video.subtitles", [Pick(off, "", "video.subtitles_off"), .. Subtitles.Select((track, index) => Of(texts, track, index, track.Key, track.IsSelected))]));
            lines.Add(MoreLanguages(texts));
            if (Subtitles.Any(track => track.IsSupported))
            {
            }
            new OverPanel("player-subtitles", "video.subtitles", [.. lines]) { Data = [("sorted", "subtitle")] }.Write(ref h);
            new OverPanel("player-look", "video.look", Look()) { Data = [("example", h.Plain("video.look.example")), ("example-second", h.Plain("video.look.example_second"))] }.Write(ref h);
            new OverPanel("player-second", "video.second", new Compose(SecondHint), Picks("subtitle2", "video.second", [Pick(true, "", "video.subtitles_off"), .. Subtitles.Select((track, index) => Of(texts, track, index, track.Key, false)),
                .. TranslateInto() is { } into ? new[] { new OverPick("translate") { Text = MediaCards.Fill(texts, "video.translate", TitleHead.Language(texts, into)), Data = Set("subtitle2") } } : []]), new Compose(Translating),
                new OverAct("video.sync_second") { IconName = Ic.Timer, Data = [("action", "sync-second")] }).Write(ref h);
        }

        new OverPanel("player-fit", "video.fit", Picks("fit", "video.fit", [.. new[] { "contain", "cover", "original" }.Select(fit => Pick(fit == "contain", fit, "video.fit." + fit))])).Write(ref h);
        new OverPanel("player-skip", "video.skipping", new OverGroup("video.skip_intro"), Skips("skip-intro", "video.skip_intro", Preferences.IntroSkipModeTypeId),
            new OverGroup("video.skip_outro"), Skips("skip-outro", "video.skip_outro", Preferences.OutroSkipModeTypeId)).Write(ref h);
        new OverPanel("player-info", "video.info", new Compose(Info)) { Data = [("role", "info-panel")] }.Write(ref h);
        new OverPanel("player-cast", "video.cast", new Compose(CastTargets)) { Data = [("chromecast", h.Plain("video.chromecast")), ("tv", h.Plain("video.tv"))] }.Write(ref h);
    }

    private static OverOpens Opens(string name, string? text = null, string? shows = "") =>
        new("player-" + name, text ?? "video." + name) { ValueData = shows is null ? [] : [("shows", shows.Length > 0 ? shows : name)] };

    private static OverPicks Skips(string setting, string label, SkipMode chosen) =>
        Picks(setting, label, [.. Enum.GetValues<SkipMode>().Select(mode => Pick(mode == chosen, mode.ToString(), "video.skip_mode." + mode.ToString().ToLowerInvariant()))]);

    // Side by side above the list of the languages: the keys for what else one does with subtitles.
    private static void SubtitleTools(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__tools"u8);
        new OverTool("video.sync_short", Ic.Timer) { Data = [("action", "sync-subtitle")] }.Write(ref h);
        new OverTool("video.look_short", Ic.Palette) { Opens = "player-look", Data = [("action", "look")] }.Write(ref h);
        new OverTool("video.second_short", Ic.Layers) { Opens = "player-second", Data = [("action", "second")] }.Write(ref h);
        h.Close(Tag.Div);
    }

    private static void SoundTools(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__tools"u8);
        new OverTool("video.sync_short", Ic.Timer) { Data = [("action", "sync-sound")] }.Write(ref h);
        h.Close(Tag.Div);
    }

    private static readonly (string Field, string Text, string[] Values, string Words)[] LookSteps =
    [
        ("font", "video.look.font", ["plain", "serif", "typewriter"], "font"), ("color", "video.look.color", ["white", "yellow", "grey", "green", "blue"], "color"),
        ("background", "video.look.background", ["none", "light", "dark", "black"], "background"), ("edge", "video.look.edge", ["none", "shadow", "outline"], "edge"),
    ];

    // How the lines look; the program keeps it in the browser and shows an example line while the panel is open.
    private IComponent[] Look()
    {
        List<IComponent> parts = [Range("size", "video.look.size", 50, 200, 100, 10, " %")];
        parts.AddRange(LookSteps.Select(step => Step(step.Field, step.Text)));
        parts.Add(Range("height", "video.look.height", 0, 80, 3, 1, " %"));
        parts.Add(Range("side", "video.look.side", -40, 40, 0, 1, " %"));
        parts.Add(new OverSwitch("player-look-bold", "video.look.bold", false) { Data = [("look", "bold")] });
        parts.Add(new OverGroup("video.second"));
        parts.Add(Step("secondPlace", "video.look.place"));
        parts.Add(Range("secondSize", "video.look.size", 50, 200, 80, 10, " %"));
        parts.Add(Step("secondColor", "video.look.color"));
        if (Subtitles.Any(track => track.IsStyled)) parts.Add(new OverSwitch("player-libass", "video.styled", true) { Data = Set("libass") });
        parts.Add(new OverAct("video.look.reset") { IconName = Ic.Refresh, Data = [("look-reset", "true")] });
        parts.Add(new Compose(LookWords));
        return [.. parts];

        static OverRange Range(string field, string text, int min, int max, int value, int step, string unit) =>
            new("player-look-" + field, text, min, max, value) { Step = step, Unit = unit, Data = [("look", field)] };

        static OverStep Step(string field, string text) => new(text, "", "video.look.less", "video.look.more")
        {
            ValueData = [("shows", "look-" + field)], LessData = [("look-field", field), ("by", "-1")], MoreData = [("look-field", field), ("by", "1")],
        };
    }

    private static void LookWords(ref Html h)
    {
        h.Open(Tag.Div); h.Flag(Attr.Hidden);
        foreach (var (field, _, values, words) in LookSteps) foreach (var value in values) Line(ref h, words + "." + value, "video.look." + field + "." + value);
        foreach (var value in (ReadOnlySpan<string>)["above", "top"]) Line(ref h, "secondPlace." + value, "video.look.place." + value);
        foreach (var value in (ReadOnlySpan<string>)["middle", "left", "right"]) Line(ref h, "side." + value, "video.look.side." + value);
        h.Close(Tag.Div);

        static void Line(ref Html h, string name, string text) { h.Open(Tag.Span); h.Set(Attr.Data("look-word"), name); h.T(text); h.Close(Tag.Span); }
    }

    // Languages beyond the person's own are folded away; the program sorts them there when the panel opens, with a field to find one among many.
    private static IComponent MoreLanguages(TextSet texts) => new FoldCard("video.more_languages", new FormControl("find-language", "video.find_language", FormState.Empty, ControlKind.Search).LabelHidden())
    {
        Quiet = true, TitleText = "", Data = [("data-more", MediaCards.Plain(texts, "video.more_languages"))],
    };

    private static void SecondHint(ref Html h) { h.Open(Tag.P); h.Class("player__hint"u8); h.T("video.second_hint"); h.Close(Tag.P); }

    private static void Translating(ref Html h) { h.Open(Tag.P); h.Class("player__hint"u8); h.Set(Role, "translate-status"); h.Set(Attr.AriaLive, "polite"); h.Flag(Attr.Hidden); h.Close(Tag.P); }

    private static void CastTargets(ref Html h) { h.Open(Tag.Div); h.Set(Role, "cast-targets"); h.Set(Attr.Data("line"), "over-line"); h.Close(Tag.Div); }

    // What runs right now: the file as the server knows it, and what the program measures while the panel is open.
    private static void Info(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__info"u8); h.Set(Attr.Data("copied"), h.Plain("video.info.copied")); h.Set(Attr.Data("converted"), h.Plain("video.info.converted"));
        h.Open(Tag.Dl); h.Class("player__facts"u8);
        foreach (var (text, role) in (ReadOnlySpan<(string, string)>)[("delivery", "mode"), ("picture", "resolution"), ("container", "fact-container"), ("bitrate", "fact-bitrate"), ("video", "fact-video"), ("sound", "fact-audiofile"),
            ("video_way", "fact-videopath"), ("sound_way", "fact-audiopath"), ("frames", "fact-frames"), ("ahead", "fact-buffer"), ("codecs", "fact-codecs"), ("network", "fact-network")])
        {
            h.Open(Tag.Div); h.Open(Tag.Dt); h.T("video.info." + text); h.Close(Tag.Dt); h.Open(Tag.Dd); h.Set(Role, role); h.Close(Tag.Dd); h.Close(Tag.Div);
        }
        h.Close(Tag.Dl);
        Word(ref h, "copy-info", "video.info.copy", hidden: true);
        h.Close(Tag.Div);
    }

    // ---- the episodes ----

    // What a phone held upright shows under the picture: what plays and what follows. In a wider window the program carries the list into the panel over the picture.
    private void Side(ref Html h)
    {
        h.Open(Tag.Aside); h.Class("player__side"u8);
        if (Episodes.Count > 0) h.AttrT(Attr.AriaLabel, "video.episodes");
        Names(ref h);
        if (Episodes.Count > 0)
        {
            h.Open(Tag.H2); h.Class("player__side-head"u8); h.T("video.episodes"); h.Close(Tag.H2);
            EpisodeList(ref h);
        }
        h.Close(Tag.Aside);
    }

    private void Names(ref Html h)
    {
        var context = Context(h.Texts);
        h.Open(Tag.Div); h.Class("player__names"u8);
        h.Open(Tag.H2); TitleLink(ref h); h.Close(Tag.H2);
        if (context is not null) { h.Open(Tag.P); ContextLink(ref h, context); h.Close(Tag.P); }
        var about = TitleHead.Synopsis(Episodes.FirstOrDefault(episode => episode.MediaAssetId == Item.MediaAssetId)?.Overview ?? Work.Overview);
        if (about is { Length: > 0 }) { h.Open(Tag.P); h.Class("player__about"u8); h.Text(about); h.Close(Tag.P); }
        h.Close(Tag.Div);
    }

    private void EpisodeList(ref Html h)
    {
        var texts = h.Texts;
        h.Open(Tag.Div); h.Class("player__episodes"u8);
        new EpisodeGrid([.. Episodes.Select(episode => Card(texts, episode))]) { Layout = EpisodeLayout.List, Size = 25 }.Write(ref h);
        h.Close(Tag.Div);
    }

    private EpisodeCard Card(TextSet texts, WorkEpisodeV1 x)
    {
        var (label, title) = TitleUnits.Name(texts, "title.unit.episode", x.Number, x.Title);
        int? minutes = x.RuntimeMinutes ?? (x.DurationMs is > 0 and { } length ? (int)Math.Max(1, Math.Round(length / 60000d)) : null);
        return new EpisodeCard(label, title)
        {
            Image = MediaCards.Image(x.ImageUrl, PictureWidth), PlayHref = VideoPage.AddressOf(x.MediaAssetId!.Value),
            Facts = MediaCards.LeftText(texts, x.IsCompleted ? null : x.ResumePositionMs, x.DurationMs) ?? (minutes is { } m ? MediaCards.Fill(texts, "title.minutes", m) : null),
            HereText = x.MediaAssetId == Item.MediaAssetId ? MediaCards.Plain(texts, "video.playing") : null,
            State = x.IsCompleted ? EpisodeState.Seen : EpisodeState.New,
            Progress = !x.IsCompleted && x.ResumePositionMs is > 0 && x.DurationMs is > 0 and { } all ? (int)Math.Clamp(x.ResumePositionMs.Value * 100 / all, 1, 100) : null,
        };
    }

    // ---- the parts ----

    private static void Hidden(ref Html h, string role) { h.Set(Role, role); h.Set(Attr.AriaHidden, "true"); h.Flag(Attr.Hidden); }

    // The keys are the kit's. What a browser cannot do stands hidden around its key until the program knows; a key without a neighbour is switched off by the program.
    private static void Key(ref Html h, string action, string text, string icon, string? opens = null, bool hidden = false, string? href = null, bool whenNone = false, OverKeySize size = OverKeySize.Usual)
    {
        if (hidden) { h.Open(Tag.Span); h.Class("player__when"u8); h.Set(Attr.Data("when"), action); h.Flag(Attr.Hidden); }
        (string, string)[] data = href is not null ? [("action", action), ("href", href)] : whenNone ? [("action", action), ("none", "true")] : [("action", action)];
        new OverKey(text, icon) { Size = size, Opens = opens, Data = data }.Write(ref h);
        if (hidden) h.Close(Tag.Span);
    }

    private static void Toggle(ref Html h) =>
        new OverKey("video.play", "play") { OtherIcon = Ic.Pause, Size = OverKeySize.MainInBar, Data = [("action", "toggle"), ("label-play", h.Plain("video.play")), ("label-pause", h.Plain("video.pause"))] }.Write(ref h);

    // A key with its word where the picture is wide enough, else the sign alone with the word as its hint.
    private static void Choice(ref Html h, string action, string text, string icon, string opens, string? shows = null)
    {
        h.Open(Tag.Span); h.Class("player__worded"u8); h.Set(Attr.Data("for"), action);
        new OverTool(text, icon) { Opens = opens, Data = [("action", action)], TextData = shows is null ? [] : [("shows", shows)] }.Write(ref h);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("player__signed"u8); h.Set(Attr.Data("for"), action);
        new OverKey(text, icon) { Opens = opens, Data = [("action", action)] }.Write(ref h);
        h.Close(Tag.Span);
    }

    // A key of words: the program finds it by the action around it (the kit's button carries none of its own).
    private static void Word(ref Html h, string action, string text, ButtonKind kind = ButtonKind.Neutral, string? icon = null, bool hidden = false)
    {
        h.Open(Tag.Span); h.Set(Act, action); if (hidden) h.Flag(Attr.Hidden);
        new Button(text, kind) { IconName = icon }.Write(ref h);
        h.Close(Tag.Span);
    }

    // What the program finds a choice by: the name of what it sets, and for the one the server chose a mark of that.
    private static (string, string)[] Set(string setting) => [("setting", setting)];

    private static OverPick Pick(bool chosen, string value, string textKey) => new(value, textKey) { Chosen = chosen };

    private static OverPicks Picks(string setting, string label, IReadOnlyList<OverPick> picks) =>
        new("player-" + setting, label, [.. picks.Select(pick => pick with { Data = [.. pick.Data, ("setting", setting), .. pick.Chosen ? [("chosen", "true")] : Array.Empty<(string, string)>()] })]) { Data = [("choices", setting)] };

    // ---- the words of the data ----

    // track titles that say what their flags may not
    private static readonly Regex HardOfHearing = new(@"\b(sdh|cc|hearing.?impaired|hard of hearing|hörgeschädigte)\b", RegexOptions.IgnoreCase);
    private static readonly Regex PartOnly = new(@"\b(forced|signs?|songs?|foreign|erzwungen)\b", RegexOptions.IgnoreCase);

    private static OverPick Of(TextSet texts, PlaybackTrackV1 track, int index, string key, bool chosen)
    {
        var code = track.LanguageCode ?? track.Language;
        var channels = track.Channels switch { null => null, 1 => "Mono", 2 => "Stereo", 6 => "5.1", 8 => "7.1", { } n => MediaCards.Fill(texts, "video.channels", n) };
        // what a subtitle is; an embedded track says it with its flag, a file beside the video only with its name, else nothing is claimed
        var sounds = track.Title is { } title && HardOfHearing.IsMatch(title);
        var kind = track.MediaTrackTypeId != MediaTrackType.Subtitle ? null : track.IsForced ? "video.kind.forced" : sounds ? "video.kind.sounds"
            : track.Key.StartsWith('s') && !(track.Title is { } own && PartOnly.IsMatch(own)) ? "video.kind.full" : null;
        var notes = new[] { sounds && track.Title!.Length <= 3 ? null : track.Title, channels, kind is null ? null : MediaCards.Plain(texts, kind) }
            .Where(note => !string.IsNullOrWhiteSpace(note)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        List<(string, string)> data = [];
        if (code is not null) data.Add(("language", code));
        if (track.IsStyled) data.Add(("styled", "true"));
        if (track.IsForced) data.Add(("forced", "true"));
        if (track.OffsetMs != 0) data.Add(("offset", N(track.OffsetMs)));
        if (track.Tempo != 1m) data.Add(("tempo", track.Tempo.ToString("0.######", CultureInfo.InvariantCulture)));
        return new(key)
        {
            Text = code is null ? MediaCards.Fill(texts, "video.track", index + 1) : TitleHead.Language(texts, code), Note = notes.Length == 0 ? null : string.Join(" · ", notes),
            Lead = LanguageFlags.CountryOf(code) is { } country ? new Flag(country) { Width = 22, Label = "" } : null, Chosen = chosen, Off = !track.IsSupported, Data = data,
        };
    }

    // "S1 · F5 · Der Anfang" of an episode; nothing for a film.
    private string? Context(TextSet texts) => MediaCards.UnitText(texts, Item.WorkUnitTypeId, Item.UnitNumber, Item.ParentUnitNumber) is not { } unit ? null
        : string.IsNullOrWhiteSpace(Item.UnitTitle) ? unit : unit + " · " + Item.UnitTitle;

    // The language the server can make subtitles in: the person's second one, else their own, when the file has none in it.
    private string? TranslateInto()
    {
        var wanted = string.IsNullOrEmpty(Preferences.SecondSubtitleLanguage) ? Preferences.ProfileLanguage : Preferences.SecondSubtitleLanguage;
        return Translates && !string.IsNullOrEmpty(wanted) && Subtitles.Any(track => track.IsSupported) && !Subtitles.Any(track => (track.LanguageCode ?? track.Language) == wanted) ? wanted : null;
    }

    private string? Neighbour(long? asset) => asset is { } id ? VideoPage.AddressOf(id) : null;

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Speed(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Shown(TextSet texts, string speed) => speed.Replace(".", MediaCards.Plain(texts, "listen.js.decimal"), StringComparison.Ordinal) + "×";
    private static string Seconds(long ms) => (ms / 1000d).ToString("0.###", CultureInfo.InvariantCulture);

    private static string Clock(long ms)
    {
        var at = TimeSpan.FromMilliseconds(ms);
        return at.TotalHours >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)at.TotalHours}:{at.Minutes:00}:{at.Seconds:00}") : string.Create(CultureInfo.InvariantCulture, $"{at.Minutes}:{at.Seconds:00}");
    }
}
