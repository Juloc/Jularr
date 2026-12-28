using System.Globalization;
using System.Text.Json;
using Base.Ui;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The markup of the play page: the kit's parts, and around them only the layout of <c>Assets/game-play.css</c>. The script finds what it needs by the <c>data-</c> attributes, and takes every word it
/// shows from them.
/// </summary>
internal sealed class GamePlayView(GameV1 game, WorkDetailsV1 work, GameSystem system, IReadOnlyList<GameSaveEntryV1> saves, Guid person, string token, long? startState) : IComponent
{
    private static readonly Attr Asset = Attr.Data("asset"), Person = Attr.Data("person"), Token = Attr.Data("token"), Core = Attr.Data("core"), File = Attr.Data("file"),
        Ratio = Attr.Data("ratio"), Root = Attr.Data("game-play"), Stage = Attr.Data("stage"), Screen = Attr.Data("screen"), Status = Attr.Data("status"),
        Act = Attr.Data("act"), Entry = Attr.Data("entry"), Notice = Attr.Data("notice"), Saves = Attr.Data("saves"), Pad = Attr.Data("pad"), Connected = Attr.Data("connected"),
        SaveName = Attr.Data("save-name"), PlayDialog = Attr.Data("play-dialog"), Toast = Attr.Data("toast"), Word = Attr.Data("word"), Volume = Attr.Data("volume"),
        Touch = Attr.Data("touch"), Pause = Attr.Data("pause"), SheetSaves = Attr.Data("sheet-saves"), SheetSound = Attr.Data("sheet-sound"),
        StartState = Attr.Data("start-state"), SizeName = Attr.Data("size-name"), Size = Attr.Data("size"), Buttons = Attr.Data("buttons"), Words = Attr.Data("words"), Rows = Attr.Data("rows"), Note = Attr.Data("note");

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private string Doors => "/play/" + N(game.MediaAssetId);

    public void Write(ref Html h)
    {
        h.Use("game-play.css");
        h.Use("game-play.js");
        h.Use("kit.js");
        h.Use("c/Menu.js");

        h.Open(Tag.Div); h.Class("play"u8); h.Flag(Root);
        h.Set(Asset, N(game.MediaAssetId)); h.Set(Person, person.ToString("N")); h.Set(Token, token);
        h.Set(Core, game.Emulator!); h.Set(File, game.FileName);
        h.Set(Ratio, N(system.Width) + " / " + N(system.Height));
        if (startState is { } start) h.Set(StartState, N(start));
        WriteMain(ref h);
        WriteSide(ref h);
        WriteDialogs(ref h);
        WriteControlsDialog(ref h);
        WriteToasts(ref h);
        h.Close(Tag.Div);
    }

    private void WriteMain(ref Html h)
    {
        h.Open(Tag.Div); h.Class("play-main"u8);

        h.Open(Tag.Div); h.Class("play-head"u8);
        // the way back and the name for the full screen of a phone or a tablet; with a mouse the page's own first row has both (game-play.css).
        // Back to where the person came from, else to the game's page (decision 1061 of base)
        new LinkButton(TitlePage.AddressOf(game.WorkId), "common.back", ButtonKind.Outline) { IconName = Ic.Left, Back = true }.Write(ref h);
        h.Open(Tag.Div); h.Class("play-name"u8); h.Set(Attr.AriaHidden, "true"); h.Text(game.Title); h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("play-sub"u8);
        h.Text(system.Name);
        if (work.ReleaseYear is { } year) { h.Text(" · "); h.Text(N(year)); }
        if (game.PlayedMs >= 60_000)
        {
            var time = TimeSpan.FromMilliseconds(game.PlayedMs);
            h.Text(" · ");
            if (time.TotalHours >= 1) h.T("game.play.played", ("h", (int)Math.Min(int.MaxValue, (long)time.TotalHours)), ("m", time.Minutes));
            else h.T("game.play.played_minutes", ("m", time.Minutes));
        }
        h.Close(Tag.Span);
        // a phone has no bar below the game: this opens the pause sheet
        h.Open(Tag.Span); h.Class("play-menu"u8); h.Set(Act, "menu");
        new Button("game.play.pause", ButtonKind.Quiet) { IconName = Ic.Pause, Disabled = true }.Write(ref h);
        h.Close(Tag.Span);
        h.Close(Tag.Div);

        Banner(ref h, "unsent", Base.Ui.Notice.Warn("game.play.unsent"));
        Banner(ref h, "failed", Base.Ui.Notice.Danger("game.play.failed"));

        h.Open(Tag.Div); h.Class("play-stage"u8); h.Flag(Stage);
        h.Open(Tag.Div); h.Class("play-screen"u8); h.Flag(Screen); h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("play-status"u8); h.Flag(Status); h.Set(Attr.Role, "status"); h.T("game.play.loading"); h.Close(Tag.P);
        h.Close(Tag.Div);

        // the touch buttons of a phone; the script fills it
        h.Open(Tag.Div); h.Class("play-touch"u8); h.Flag(Touch); h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("play-bar"u8);
        Control(ref h, "pause", "game.play.pause", Ic.Pause, ButtonKind.Primary);
        Control(ref h, "resume", "game.play.resume", "play", ButtonKind.Primary, hidden: true);
        Control(ref h, "save", "game.play.save", Ic.Disk, ButtonKind.Outline);
        Control(ref h, "faster", "game.play.faster", Ic.Bolt, ButtonKind.Outline);
        h.Open(Tag.Label); h.Class("play-sound"u8);
        Icon.Write(ref h, Ic.Volume);
        h.Open(Tag.Input); h.Class("rng"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "100"); h.Set(Attr.Value, "70"); h.AttrT(Attr.AriaLabel, "game.play.volume"); h.Flag(Volume);
        h.Close(Tag.Label);
        Control(ref h, "fullscreen", "game.play.fullscreen", Ic.External, ButtonKind.Outline);
        h.Close(Tag.Div);

        h.Close(Tag.Div);
    }

    private static void Banner(ref Html h, string name, IComponent notice)
    {
        h.Open(Tag.Div); h.Set(Notice, name); h.Flag(Attr.Hidden);
        notice.Write(ref h);
        h.Close(Tag.Div);
    }

    private static void Control(ref Html h, string act, string labelKey, string icon, ButtonKind kind, bool hidden = false)
    {
        h.Open(Tag.Span); h.Set(Act, act); if (hidden) h.Flag(Attr.Hidden);
        new Button(labelKey, kind) { IconName = icon, Disabled = act != "fullscreen" }.Write(ref h);
        h.Close(Tag.Span);
    }

    private void WriteSide(ref Html h)
    {
        h.Open(Tag.Aside); h.Class("play-side"u8);
        var about = new Compose((ref Html w) =>
        {
            w.Open(Tag.Div); w.Class("play-about"u8);
            new Avatar(game.Title) { Size = AvatarSize.Head, Square = true, Image = work.PosterUrl is { } url && url.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? url : null }.Write(ref w);
            w.Open(Tag.Div);
            w.Open(Tag.B); w.Text(game.Title); w.Close(Tag.B);
            if (work.Genres is { Length: > 0 } genres) { w.Open(Tag.Span); w.Text(genres); w.Close(Tag.Span); }
            if (GamePlayPage.RegionOf(game.FileName) is { } region) { w.Open(Tag.Span); w.T("game.play.version", "region", region); w.Close(Tag.Span); }
            w.Close(Tag.Div);
            w.Close(Tag.Div);
        });
        new Card(null, about).Write(ref h);

        h.Open(Tag.Div); h.Flag(Saves);
        new Card(null, new Compose((ref Html w) => { Heading(ref w, "game.play.saves"); WriteSaves(ref w); })).Write(ref h);
        h.Close(Tag.Div);

        new Card(null, new Compose((ref Html w) => { Heading(ref w, "game.play.controls"); WriteControls(ref w); })).Write(ref h);
        h.Close(Tag.Aside);
    }

    // the card's heading stands inside it, as in the approved picture
    private static void Heading(ref Html h, string key)
    {
        h.Open(Tag.H2); h.T(key); h.Close(Tag.H2);
    }

    private void WriteSaves(ref Html h)
    {
        var states = saves.Where(entry => entry.GameSaveTypeId == GameSaveType.State).ToList();
        var versions = saves.Where(entry => entry.GameSaveTypeId == GameSaveType.Memory && !entry.IsCurrent).ToList();
        if (states.Count == 0) { h.Open(Tag.P); h.Class("play-none"u8); h.T("game.play.no_saves"); h.Close(Tag.P); }
        foreach (var state in states)
        {
            var id = N(state.Id);
            h.Open(Tag.Div); h.Class("play-slot"u8);
            if (state.HasPicture)
            {
                h.Open(Tag.Img); h.Class("play-thumb"u8); h.Set(Attr.Src, Doors + "/saves/entries/" + id + "/picture?r=" + N(state.Revision)); h.Set(Attr.Alt, "");
            }
            else { h.Open(Tag.Span); h.Class("play-thumb"u8); Icon.Write(ref h, Ic.Disk); h.Close(Tag.Span); }

            h.Open(Tag.Div); h.Class("play-slot-text"u8);
            h.Open(Tag.B);
            if (state.IsAutomatic) h.T("game.play.automatic"); else if (state.Name is { Length: > 0 } name) h.Text(name); else h.T("game.play.state");
            h.Close(Tag.B);
            h.Open(Tag.Span); h.Stamp(Utc(state.UpdatedAt)); h.Close(Tag.Span);
            h.Close(Tag.Div);

            h.Open(Tag.Span); h.Set(Act, "load"); h.Set(Entry, id);
            Button.Outline("game.play.load").Write(ref h);
            h.Close(Tag.Span);
            if (!state.IsAutomatic)
            {
                var address = Doors + "/saves/entries/" + id;
                h.Open(Tag.Span); h.Set(Entry, id); h.Set(SaveName, state.Name ?? "");
                new Menu("game.play.more",
                    MenuItem.Post("game.play.rename", address + "/name", Ic.Edit, false, ("act", "rename")),
                    MenuItem.Post("game.play.delete", address, Ic.Trash, true, ("act", "delete"))).Write(ref h);
                h.Close(Tag.Span);
            }
            h.Close(Tag.Div);
        }

        if (versions.Count == 0) return;
        h.Open(Tag.Details); h.Class("play-versions"u8);
        h.Open(Tag.Summary); Icon.Write(ref h, Ic.Down); h.T("game.play.versions"); h.Close(Tag.Summary);
        foreach (var version in versions)
        {
            h.Open(Tag.Div); h.Class("play-slot"u8);
            h.Open(Tag.Div); h.Class("play-slot-text"u8); h.Open(Tag.Span); h.Stamp(Utc(version.UpdatedAt)); h.Close(Tag.Span); h.Close(Tag.Div);
            h.Open(Tag.Span); h.Set(Act, "restore"); h.Set(Entry, N(version.Id));
            Button.Outline("game.play.restore").Write(ref h);
            h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Details);
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private void WriteControls(ref Html h)
    {
        h.Open(Tag.P); h.Class("play-pad"u8); h.Flag(Pad); h.Set(Connected, h.Plain("game.play.pad_connected"));
        h.Open(Tag.I); h.Close(Tag.I);
        h.Open(Tag.Span); h.T("game.play.pad_none"); h.Close(Tag.Span);
        h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("play-keys"u8);
        foreach (var control in system.Controls)
        {
            h.Open(Tag.Span); if (control.LabelKey is { } label) h.T(label); else h.Text(control.Label!); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("play-key"u8); h.Set(Buttons, string.Join(',', control.Buttons)); if (control.KeysKey is { } keys) h.T(keys); else h.Text(control.Keys!); h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("play-change"u8); h.Set(Act, "keys");
        new Button("game.play.change_keys", ButtonKind.Outline) { Disabled = true }.Write(ref h);
        h.Close(Tag.Span);
    }

    // The script's words: the dialog's rows and fields are its own, because they depend on the gamepad in the person's hand.
    private static readonly (string Name, string Key)[] ControlWords =
    [
        ("keyboard", "game.play.keyboard"), ("gamepad", "game.play.gamepad"), ("press", "game.play.press"), ("refused", "game.play.key_refused"), ("failed", "game.play.save_failed"),
        ("arrows", "game.play.arrows"), ("fire", "game.play.fire"), ("up", "game.play.up"), ("down", "game.play.down"), ("left", "game.play.left"), ("right", "game.play.right"),
        ("padUp", "game.play.pad_up"), ("padDown", "game.play.pad_down"), ("padLeft", "game.play.pad_left"), ("padRight", "game.play.pad_right"), ("view", "game.play.pad_view"),
        ("menu", "game.play.pad_menu"), ("button", "game.play.pad_button"), ("leftStick", "game.play.left_stick"), ("rightStick", "game.play.right_stick"),
        ("space", "game.play.key_space"), ("ctrl", "game.play.key_ctrl"), ("backspace", "game.play.key_backspace"), ("insert", "game.play.key_insert"), ("delete", "game.play.key_delete"),
        ("home", "game.play.key_home"), ("end", "game.play.key_end"), ("pageUp", "game.play.key_page_up"), ("pageDown", "game.play.key_page_down")
    ];

    private void WriteControlsDialog(ref Html h)
    {
        var words = new Dictionary<string, string>(ControlWords.Length);
        foreach (var (name, key) in ControlWords) words[name] = h.Plain(key);

        h.Open(Tag.Dialog); h.Class("sheet"u8); h.Class("blocking"u8); h.Class("play-controls"u8); h.Set(PlayDialog, "controls"); h.Set(Words, JsonSerializer.Serialize(words));
        h.Set(Attr.AriaLabelledBy, "play-controls-title");
        h.Open(Tag.Div); h.Class("sheet-head"u8);
        h.Open(Tag.Div);
        h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, "play-controls-title"); h.T("game.play.keys"); h.Close(Tag.H2);
        h.Open(Tag.P); h.Class("play-sub"u8); h.T("game.play.keys_for", "system", system.Name); h.Close(Tag.P);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8);
        h.Open(Tag.Div); h.Class("play-map"u8); h.Flag(Rows); h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("play-note"u8); h.Flag(Note); h.Set(Attr.Role, "status"); h.Close(Tag.P);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-foot"u8);
        h.Open(Tag.Span); h.Set(Act, "controls-reset"); new Button("game.play.reset", ButtonKind.Outline) { IconName = Ic.Refresh }.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Set(Act, "controls-done"); new Button("game.play.done", ButtonKind.Primary).Write(ref h); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Dialog);
    }

    private static void WriteDialogs(ref Html h)
    {
        Dialog(ref h, "conflict", "game.play.conflict_title", "game.play.conflict_text", null, ("other", "game.play.conflict_other", ButtonKind.Outline), ("mine", "game.play.conflict_mine", ButtonKind.Primary));
        Dialog(ref h, "rename", "game.play.rename", null, "game.play.name", ("cancel", "common.cancel", ButtonKind.Quiet), ("ok", "common.save", ButtonKind.Primary));
        Dialog(ref h, "delete", "game.play.delete_title", "game.play.delete_text", null, ("cancel", "common.cancel", ButtonKind.Quiet), ("ok", "game.play.delete", ButtonKind.Danger));
        Dialog(ref h, "restart", "game.play.restart_title", "game.play.restart_text", null, ("cancel", "common.cancel", ButtonKind.Quiet), ("ok", "game.play.restart", ButtonKind.Primary));
        WritePauseSheet(ref h);
        WriteSizeSheet(ref h);
    }

    // The small sheet of a phone behind "Tasten": the buttons behind it change at once.
    private static void WriteSizeSheet(ref Html h)
    {
        h.Open(Tag.Dialog); h.Class("sheet"u8); h.Class("blocking"u8); h.Class("play-size"u8); h.Set(PlayDialog, "size"); h.Set(Attr.AriaLabelledBy, "play-size-title");
        h.Open(Tag.Div); h.Class("sheet-head"u8); h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, "play-size-title"); h.T("game.play.keys"); h.Close(Tag.H2); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8);
        h.Open(Tag.P); h.Class("play-sub"u8); h.Set(Attr.Id, "play-size-label"); h.T("game.play.size"); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("play-sizes"u8); h.Set(Attr.Role, "group"); h.Set(Attr.AriaLabelledBy, "play-size-label");
        foreach (var (size, key) in new[] { ("small", "game.play.size_small"), ("medium", "game.play.size_medium"), ("large", "game.play.size_large") })
        {
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Set(Size, size); h.T(key); h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("play-go"u8); h.Set(Act, "pad-keys"); h.Flag(Attr.Hidden);
        new Button("game.play.pad_keys", ButtonKind.Outline).Write(ref h);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("play-go"u8); h.Set(Act, "size-done");
        new Button("game.play.done", ButtonKind.Primary).Write(ref h);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Dialog);
    }

    // The pause sheet of a phone. The saves and the sound are the ones written above for a computer: the script moves them in here.
    private static void WritePauseSheet(ref Html h)
    {
        h.Open(Tag.Dialog); h.Class("sheet"u8); h.Class("blocking"u8); h.Class("size-s"u8); h.Class("play-pause"u8); h.Flag(Pause); h.Set(Attr.AriaLabelledBy, "play-pause-title");
        h.Open(Tag.Div); h.Class("sheet-head"u8);
        h.Open(Tag.Span); h.Class("play-sheet-back"u8); h.Set(Act, "sheet-back");
        new Button("common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true }.Write(ref h);
        h.Close(Tag.Span);
        h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, "play-pause-title");
        h.Open(Tag.Span); h.Class("play-title-paused"u8); h.T("game.play.pause"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("play-title-all"u8); h.T("game.play.all_saves"); h.Close(Tag.Span);
        h.Close(Tag.H2);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("sheet-body"u8);
        h.Open(Tag.Span); h.Class("play-go"u8); h.Set(Act, "continue");
        new Button("game.play.continue", ButtonKind.Primary) { IconName = "play" }.Write(ref h);
        h.Close(Tag.Span);
        h.Open(Tag.Div); h.Flag(SheetSaves); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("play-two"u8);
        h.Open(Tag.Span); h.Set(Act, "save"); new Button("game.play.save", ButtonKind.Outline) { IconName = Ic.Disk }.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Set(Act, "all"); new Button("game.play.all_saves", ButtonKind.Outline) { IconName = Ic.List }.Write(ref h); h.Close(Tag.Span);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("play-rows"u8);
        h.Open(Tag.Label); h.Class("play-row"u8); h.Flag(SheetSound);
        Icon.Write(ref h, Ic.Volume);
        h.Open(Tag.Span); h.T("game.play.sound"); h.Close(Tag.Span);
        h.Close(Tag.Label);
        // the size of the touch buttons; the script writes the one of this device at the end
        h.Open(Tag.Button); h.Class("play-row"u8); h.Set(Attr.Type, "button"); h.Set(Act, "size");
        Icon.Write(ref h, Ic.Sliders);
        h.Open(Tag.Span); h.T("game.play.keys"); h.Close(Tag.Span);
        h.Open(Tag.Em); h.Flag(SizeName); h.T("game.play.size_medium"); h.Close(Tag.Em);
        h.Close(Tag.Button);
        Row(ref h, "restart", "game.play.restart", Ic.Refresh);
        Row(ref h, "end", "game.play.end", Ic.Logout);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Dialog);
    }

    private static void Row(ref Html h, string act, string labelKey, string icon)
    {
        h.Open(Tag.Button); h.Class("play-row"u8); h.Set(Attr.Type, "button"); h.Set(Act, act);
        Icon.Write(ref h, icon);
        h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }

    private static void Dialog(ref Html h, string name, string titleKey, string? textKey, string? inputKey, params (string Value, string Key, ButtonKind Kind)[] buttons)
    {
        var title = "play-" + name + "-title";
        h.Open(Tag.Dialog); h.Class("sheet"u8); h.Class("blocking"u8); h.Class("size-s"u8); h.Set(PlayDialog, name); h.Set(Attr.AriaLabelledBy, title);
        h.Open(Tag.Div); h.Class("sheet-head"u8); h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, title); h.T(titleKey); h.Close(Tag.H2); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8);
        if (textKey is not null) { h.Open(Tag.P); h.T(textKey); h.Close(Tag.P); }
        if (inputKey is not null)
        {
            h.Open(Tag.Label); h.Class("field"u8);
            h.Open(Tag.Span); h.Class("field-label"u8); h.T(inputKey); h.Close(Tag.Span);
            h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "text"); h.Set(Attr.Maxlength, "80");
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-foot"u8); h.Open(Tag.Div); h.Class("sheet-foot-end"u8);
        foreach (var button in buttons)
        {
            h.Open(Tag.Span); h.Set(Act, button.Value);
            new Button(button.Key, button.Kind).Write(ref h);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div); h.Close(Tag.Div);
        h.Close(Tag.Dialog);
    }

    private static void WriteToasts(ref Html h)
    {
        h.Open(Tag.Div); h.Class("toasts"u8); h.Flag(Attr.Hidden); h.Flag(Toast);
        foreach (var (word, key, tone) in new[] { ("saved", "game.play.saved", "ok"), ("save-failed", "game.play.save_failed", "danger"), ("too-large", "game.play.too_large", "danger"),
            ("limit", "game.play.limit", "danger"), ("load-failed", "game.play.load_failed", "danger") })
        {
            h.Open(Tag.Div); h.Class("toast"u8); h.Class(tone); h.Set(Word, word); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden);
            h.Open(Tag.Span); h.Class("toast-text"u8); h.T(key); h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
