using System.Globalization;
using System.Text.Json;
using Base.Ui;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The markup of the player: the picture, the keys over it, the row of the chapters under them, and the panels in which one chooses (sound, subtitles, speed, quality, episodes, settings). A panel is a popover of the browser, so one closes the other and a tap beside it closes it.
/// A choice is a line with a radio button in it: <c>data-setting</c> names what it sets, and what is chosen shows again wherever <c>data-shows</c> names it.
/// </summary>
internal sealed class VideoView(string program) : IComponent
{
    // The next episode starts after this many seconds unless the person stops it.
    private const int CountdownSeconds = 10, PictureWidth = 480;
    private const string EpisodesId = "player-episodes";
    private const string SettingsId = "player-settings";

    private static readonly string[] SpeedSteps = ["0.5", "0.75", "1", "1.25", "1.5", "2", "3"];
    private static readonly string[] Statuses = ["storage_waking", "storage_unavailable", "playback_file_missing", "playback_conversion_unavailable", "playback_capacity_exhausted", "playback_evicted", "playback_reduced", "playback_slow",
        "cast_unreachable", "cast_insecure", "tv_starting", "tv_unanswered", "not_found", "failed"];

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
        h.Set(Attr.Data("second-language"), Preferences.SecondSubtitleLanguage ?? "");
        if (TranslateInto() is { } into)
        {
            h.Set(Attr.Data("translate-url"), files + "/subtitle-translations"); h.Set(Attr.Data("translate-language"), into);
            h.Set(Attr.Data("translating-label"), h.Plain("video.translating")); h.Set(Attr.Data("translated-label"), h.Plain("video.translated")); h.Set(Attr.Data("translate-failed-label"), h.Plain("video.translate_failed"));
        }

        Stage(ref h);
        Side(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Main);
    }

    // ---- the picture and what lies over it ----

    private void Stage(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__stage"u8);
        h.Open(Tag.Video); h.Class("player__video"u8); h.Flag(Attr.Playsinline); h.Set(Attr.Preload, "none"); h.Set(Attr.AriaLabel, Item.CanonicalTitle); h.Close(Tag.Video);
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

    // The top row: what plays, with the way to it, and at the right the keys about the playback as a whole. The place before the title is for the key that makes the player small.
    private void Head(ref Html h)
    {
        h.Open(Tag.Div); h.Class("player__top"u8);
        h.Open(Tag.Div); h.Class("player__heading"u8);
        h.Open(Tag.P); h.Class("player__title"u8); TitleLink(ref h); h.Close(Tag.P);
        if (Context(h.Texts) is { } context) { h.Open(Tag.P); h.Class("player__context"u8); ContextLink(ref h, context); h.Close(Tag.P); }
        h.Close(Tag.Div);
        if (Episodes.Count > 0) Chip(ref h, "episodes", "video.episodes", Ic.List, EpisodesId, named: true);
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
        h.Open(Tag.Span); h.Class("player__chapter-now"u8); h.Set(Role, "chapter-now"); h.Flag(Attr.Hidden); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("player__time player__time--left"u8); h.Set(Role, "remaining"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("player__track"u8);
        h.Open(Tag.Div); h.Class("player__marks"u8); h.Set(Attr.AriaHidden, "true");
        foreach (var chapter in Chapters.Where(chapter => chapter.StartMs > 0)) { h.Open(Tag.Span); h.Class("player__mark"u8); h.Set(Chapter, Seconds(chapter.StartMs)); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Input); h.Class("player__timeline"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "0"); h.Set(Attr.Step, "1"); h.Set(Attr.Value, "0"); h.Set(Role, "timeline"); h.AttrT(Attr.AriaLabel, "video.position"); h.Close(Tag.Input);
        h.Open(Tag.Div); h.Class("player__preview"u8); Hidden(ref h, "preview"); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("player__actions"u8);
        h.Open(Tag.Div); h.Class("player__audio"u8);
        h.Open(Tag.Button); h.Class("player__key"u8); h.Set(Attr.Type, "button"); h.Set(Act, "mute"); h.AttrT(Attr.AriaLabel, "video.mute"); h.AttrT(Attr.Title, "video.mute"); h.Set(Attr.AriaPressed, "false");
        Icon.Write(ref h, Ic.Volume, "player__loud"); Icon.Write(ref h, Ic.VolumeOff, "player__silent");
        h.Close(Tag.Button);
        h.Open(Tag.Input); h.Class("rng player__volume"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "1"); h.Set(Attr.Step, "0.05"); h.Set(Attr.Value, "1"); h.Set(Role, "volume"); h.AttrT(Attr.AriaLabel, "video.volume"); h.Close(Tag.Input);
        if (Chapters.Count > 0) Chip(ref h, "chapters", "video.chapters", "chapters", null, pressed: false, named: true);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__middle"u8);
        Key(ref h, "previous", "video.previous", Ic.SkipBack, href: Neighbour(Item.PreviousMediaAssetId), whenNone: true);
        Key(ref h, "back", "video.back", "rewind-10");
        Toggle(ref h);
        Key(ref h, "forward", "video.forward", "forward-30");
        Key(ref h, "next", "video.next", Ic.SkipNext, href: Neighbour(Item.NextMediaAssetId), whenNone: true);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("player__options"u8);
        Chip(ref h, "audio", "video.sound", Ic.Volume, "player-audio");
        if (Subtitles.Any()) Chip(ref h, "subtitles", "video.subtitles", Ic.Subtitles, "player-subtitles");
        Chip(ref h, "speed", "video.speed", Ic.Gauge, "player-speed", "speed");
        Chip(ref h, "quality", "video.quality", Ic.Layers, "player-quality", "quality");
        Key(ref h, "settings", "video.settings", Ic.Settings, opens: SettingsId);
        Key(ref h, "fullscreen", "video.fullscreen", Ic.Fullscreen, hidden: true);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        if (Chapters.Count > 0) ChapterRow(ref h);
        h.Close(Tag.Div);
    }

    // The chapters as a row under the keys. The program adds the small pictures where the file has them.
    private void ChapterRow(ref Html h)
    {
        var texts = h.Texts;
        h.Open(Tag.Div); h.Class("player__strip-box swipe-box"u8);
        h.Open(Tag.Div); h.Class("player__strip swipe cols"u8); h.Set(Attr.Id, "player-strip"); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "video.chapters");
        for (var index = 0; index < Chapters.Count; index++)
        {
            var chapter = Chapters[index];
            var name = chapter.Title is { Length: > 0 } own ? own : MediaCards.Fill(texts, "video.chapter", index + 1);
            h.Open(Tag.Button); h.Class("player__chapter"u8); h.Set(Attr.Type, "button"); h.Set(Chapter, Seconds(chapter.StartMs)); h.Set(Attr.Data("title"), name); h.Set(Attr.AriaPressed, "false");
            h.Open(Tag.Span); h.Class("player__chapter-picture"u8); h.Set(Attr.AriaHidden, "true"); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("player__chapter-name"u8); h.Text(name); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("player__chapter-at"u8); h.Text(Clock(chapter.StartMs)); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
        h.Close(Tag.Div);
        new RowEnds().Write(ref h);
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

        h.Open(Tag.Button); h.Class("player__offer"u8); h.Set(Attr.Type, "button"); h.Set(Act, "skip"); h.Flag(Attr.Hidden); h.Open(Tag.Span); h.Set(Role, "skip-text"); h.Close(Tag.Span); Icon.Write(ref h, Ic.SkipNext); h.Close(Tag.Button);

        h.Open(Tag.Div); h.Class("player__note"u8); h.Set(Attr.Role, "status"); h.Set(Role, "skipped"); h.Flag(Attr.Hidden);
        h.Open(Tag.Span); h.Set(Role, "skipped-text"); h.Close(Tag.Span); Word(ref h, "skip-undo", "video.undo"); h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("player__note"u8); h.Set(Attr.Role, "status"); h.Set(Role, "next"); h.Flag(Attr.Hidden);
        h.Open(Tag.Span); h.Set(Role, "next-text"); h.Set(Attr.Data("template"), h.Plain("video.next_in")); h.Close(Tag.Span);
        Word(ref h, "next-cancel", "common.cancel"); Word(ref h, "next-now", "video.next_now", main: true);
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
            Line(ref h, "skip-label", kind, "video.skip." + kind.ToLowerInvariant());
            Line(ref h, "skipped-label", kind, "video.skipped." + kind.ToLowerInvariant());
        }
        Line(ref h, "skipped-label", "Next", "video.skipped.next");
        h.Close(Tag.Div);

        static void Line(ref Html h, string name, string value, string text) { h.Open(Tag.Span); h.Set(Attr.Data(name), value); h.T(text); h.Close(Tag.Span); }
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
        if (Chapters.Count > 0) settings.Add(new OverSwitch("player-chapter-row", "video.chapters", true) { Data = Set("chapter-row") });
        settings.Add(Opens("fit"));
        if (Markers.Count > 0 || episode) settings.Add(Opens("skip", "video.skipping", null));
        if (episode) settings.Add(new OverSwitch("player-autoplay", "video.autoplay", Preferences.AutoplayNext) { Data = Set("autoplay") });
        settings.Add(Opens("info", shows: null));
        new OverPanel(SettingsId, "video.settings", [.. settings]).Write(ref h);
        if (Episodes.Count > 0) new OverPanel(EpisodesId, "video.episodes").Write(ref h);

        new OverPanel("player-quality", "video.quality", Picks("quality", "video.quality", [.. Enum.GetValues<PlaybackQuality>().Select(quality => Pick(quality == Preferences.DeviceQuality, N((byte)quality), "video.quality." + quality.ToString().ToLowerInvariant()))])).Write(ref h);
        new OverPanel("player-speed", "video.speed", new Compose((ref Html h) => Speeds(ref h, speed))).Write(ref h);
        new OverPanel("player-audio", "video.sound", Picks("audio", "video.sound", [.. Sound.Select((track, index) => Of(texts, track, index, track.Key[1..], track.IsSelected))]), Offset("audio", "video.sound_later")).Write(ref h);

        if (Subtitles.Any())
        {
            var off = !Subtitles.Any(track => track.IsSelected);
            List<IComponent> lines = [Picks("subtitle", "video.subtitles", [Pick(off, "", "video.subtitles_off"), .. Subtitles.Select((track, index) => Of(texts, track, index, track.Key, track.IsSelected))])];
            if (Subtitles.Any(track => track.IsSupported))
            {
                lines.Add(Opens("second", shows: "subtitle2"));
                if (Subtitles.Any(track => track.IsStyled)) lines.Add(new OverSwitch("player-libass", "video.styled", true) { Data = Set("libass") });
                lines.Add(Offset("subtitle", "video.subtitles_later"));
            }
            new OverPanel("player-subtitles", "video.subtitles", [.. lines]).Write(ref h);
            new OverPanel("player-second", "video.second", Picks("subtitle2", "video.second", [Pick(true, "", "video.subtitles_off"), .. Subtitles.Select((track, index) => Of(texts, track, index, track.Key, false)),
                .. TranslateInto() is { } into ? new[] { new OverPick("translate") { Text = MediaCards.Fill(texts, "video.translate", TitleHead.Language(texts, into)), Data = Set("subtitle2") } } : []]), new Compose(Translating)).Write(ref h);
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

    private static void Speeds(ref Html h, string speed)
    {
        h.Open(Tag.P); h.Class("player__number"u8); h.Set(Shows, "speed"); h.Text(Shown(h.Texts, speed)); h.Close(Tag.P);
        h.Open(Tag.Input); h.Class("rng"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0.25"); h.Set(Attr.Max, "4"); h.Set(Attr.Step, "0.05"); h.Set(Attr.Value, speed); h.Set(Setting, "speed-range"); h.AttrT(Attr.AriaLabel, "video.speed"); h.Close(Tag.Input);
        h.Open(Tag.Div); h.Class("player__speeds"u8);
        foreach (var value in SpeedSteps) { h.Open(Tag.Button); h.Class("player__speed-point"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("speed"), value); h.Set(Attr.AriaPressed, value == speed ? "true" : "false"); h.Text(Shown(h.Texts, value)); h.Close(Tag.Button); }
        h.Close(Tag.Div);
    }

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
        h.Open(Tag.Button); h.Class("player__word"u8); h.Set(Attr.Type, "button"); h.Set(Act, "copy-info"); h.Flag(Attr.Hidden); h.T("video.info.copy"); h.Close(Tag.Button);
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

    private static void Key(ref Html h, string action, string text, string icon, string? opens = null, bool hidden = false, string? href = null, bool whenNone = false)
    {
        h.Open(Tag.Button); h.Class("player__key"u8); h.Set(Attr.Type, "button"); h.Set(Act, action); h.AttrT(Attr.AriaLabel, text); h.AttrT(Attr.Title, text);
        if (opens is not null) h.Set(Attr.PopoverTarget, opens);
        if (hidden) h.Flag(Attr.Hidden);
        if (href is not null) h.Set(Attr.Data("href"), href); else if (whenNone) h.Flag(Attr.Disabled);
        Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }

    private static void Toggle(ref Html h)
    {
        h.Open(Tag.Button); h.Class("player__key player__key--main"u8); h.Set(Attr.Type, "button"); h.Set(Act, "toggle"); h.AttrT(Attr.AriaLabel, "video.play");
        h.Set(Attr.Data("label-play"), h.Plain("video.play")); h.Set(Attr.Data("label-pause"), h.Plain("video.pause"));
        Icon.Write(ref h, "play", "player__to-play"); Icon.Write(ref h, Ic.Pause, "player__to-pause");
        h.Close(Tag.Button);
    }

    private static void Chip(ref Html h, string action, string text, string icon, string? opens, string? shows = null, bool? pressed = null, bool named = false)
    {
        h.Open(Tag.Button); h.Class("player__chip"u8); if (named) h.Class("player__chip--named"u8); h.Set(Attr.Type, "button"); h.Set(Act, action); h.AttrT(Attr.Title, text); h.AttrT(Attr.AriaLabel, text);
        if (pressed is { } on) h.Set(Attr.AriaPressed, on ? "true" : "false");
        if (opens is not null) h.Set(Attr.PopoverTarget, opens);
        Icon.Write(ref h, icon);
        h.Open(Tag.Span); if (shows is not null) h.Set(Shows, shows); h.T(text); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }

    private static void Word(ref Html h, string action, string text, bool main = false)
    {
        h.Open(Tag.Button); h.Class("player__word"u8); if (main) h.Class("player__word--main"u8); h.Set(Attr.Type, "button"); h.Set(Act, action); h.T(text); h.Close(Tag.Button);
    }

    // What the program finds a choice by: the name of what it sets, and for the one the server chose a mark of that.
    private static (string, string)[] Set(string setting) => [("setting", setting)];

    private static OverPick Pick(bool chosen, string value, string textKey) => new(value, textKey) { Chosen = chosen };

    private static OverPicks Picks(string setting, string label, IReadOnlyList<OverPick> picks) =>
        new("player-" + setting, label, [.. picks.Select(pick => pick with { Data = [.. pick.Data, ("setting", setting), .. pick.Chosen ? [("chosen", "true")] : Array.Empty<(string, string)>()] })]) { Data = [("choices", setting)] };

    // Sound or subtitles come a little later or earlier than the picture, by tenths of a second.
    private static OverStep Offset(string name, string text) => new(text, "0 ms", "video.earlier", "video.later")
    {
        ValueData = [("shows", name + "-offset")], LessData = [("action", name + "-offset"), ("by", "-100")], MoreData = [("action", name + "-offset"), ("by", "100")],
    };

    // ---- the words of the data ----

    private static OverPick Of(TextSet texts, PlaybackTrackV1 track, int index, string key, bool chosen)
    {
        var code = track.LanguageCode ?? track.Language;
        var channels = track.Channels switch { null => null, 1 => "Mono", 2 => "Stereo", 6 => "5.1", 8 => "7.1", { } n => MediaCards.Fill(texts, "video.channels", n) };
        var notes = new[] { track.Title, channels, track.IsForced ? MediaCards.Plain(texts, "video.forced") : null }.Where(note => !string.IsNullOrWhiteSpace(note)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        List<(string, string)> data = [];
        if (code is not null) data.Add(("language", code));
        if (track.IsStyled) data.Add(("styled", "true"));
        if (track.IsForced) data.Add(("forced", "true"));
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
