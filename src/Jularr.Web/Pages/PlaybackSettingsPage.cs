using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Settings area "Playback" (<c>/settings/playback</c>): the person's audio and subtitle languages, speed, autoplay and skip modes, one form, one save. It reads and saves the same data as the old Settings page
/// (<see cref="ReadPlaybackPreferencesV1"/>, <see cref="SavePlaybackPreferencesV1"/>) as the account the base admin maps to (<see cref="BaseSessionBridge"/>). Open to every signed-in role; the backend checks its own right.
/// With the Playback module off the page says so.
/// </summary>
[Page(Path, Permissions.Session, MaxBody = 4096), Budget(Trips = 4)]
public sealed class PlaybackSettingsPage(BaseSessionBridge bridge, ReadPlaybackPreferencesV1 read, SavePlaybackPreferencesV1 save) : Page
{
    public const string Path = "/settings/playback";

    // languages a person is likely to choose, each by its own name (as the old page)
    internal static readonly string[] Languages = ["en", "de", "fr", "es", "it", "pt", "nl", "pl", "sv", "da", "no", "fi", "cs", "hu", "ro", "tr", "el", "ru", "uk", "ar", "he", "hi", "th", "id", "ja", "ko", "zh"];
    private static readonly decimal[] Speeds = [0.25m, 0.5m, 0.75m, 1m, 1.25m, 1.5m, 1.75m, 2m, 3m, 4m];

    private PlaybackPreferencesV1? _preferences;
    private bool _off;

    /// <summary>The choices of a content language: the empty one first (named by <paramref name="emptyKey"/>, or none), the list, and the current value when it is not in the list.</summary>
    internal static Choice[] LanguageChoices(string? chosen, string? emptyKey) =>
    [
        .. emptyKey is null ? [] : new[] { new Choice("", emptyKey) },
        .. Languages.Concat(chosen is null || Languages.Contains(chosen) ? [] : [chosen]).Select(code => new Choice(code, "", Text: LanguageLabel.Name(code) ?? code)),
    ];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _preferences = await read.ExecuteAsync<PlaybackPreferencesV1>(new PlaybackPreferencesParametersV1(), c.Ct); }
        catch (SecurityException) { _off = true; }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var mode = Enum.TryParse<SubtitleMode>(form.Get("subtitle_mode"), out var m) && Enum.IsDefined(m) ? m : (SubtitleMode?)null;
        if (mode is null) wrong["subtitle_mode"] = "invalid";
        var intro = Enum.TryParse<SkipMode>(form.Get("intro"), out var i) && Enum.IsDefined(i) ? i : (SkipMode?)null;
        if (intro is null) wrong["intro"] = "invalid";
        var outro = Enum.TryParse<SkipMode>(form.Get("outro"), out var o) && Enum.IsDefined(o) ? o : (SkipMode?)null;
        if (outro is null) wrong["outro"] = "invalid";
        if (!decimal.TryParse(form.Get("speed"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var speed) || !Speeds.Contains(speed)) wrong["speed"] = "invalid";
        string? Language(string field)
        {
            var value = form.Get(field).Trim();
            if (value.Length > 12) wrong[field] = "invalid";
            return value.Length == 0 ? null : value;
        }

        var audio = Language("audio");
        var subtitles = Language("subtitles");
        var second = Language("subtitles2");
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var data = new SavePlaybackPreferencesDataV1(audio, subtitles, mode!.Value, speed, form.Get("autoplay") == "1", intro!.Value, outro!.Value, form.Get("previews") == "1", form.Get("screen") == "1", second);
        try { await save.ExecuteAsync<UpdateResult>(new PlaybackPreferencesParametersV1(), data, c.Ct); }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The settings could not be saved.", TextKey: "playback.err.save"));
        }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off")); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }

        return PageResult.Redirect(Path, "playback.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("playback.title").Layout("narrow stack");
        if (_off || _preferences is not { } p) { page.Add(new EmptyState(Ic.Video, "playback.off", "playback.off_text")); return; }
        var modes = Enum.GetValues<SubtitleMode>().Select(x => new Choice(((byte)x).ToString(CultureInfo.InvariantCulture), "playback.subtitle_mode." + x.ToString().ToLowerInvariant())).ToArray();
        var skips = Enum.GetValues<SkipMode>().Select(x => new Choice(((byte)x).ToString(CultureInfo.InvariantCulture), "playback.skip_mode." + x.ToString().ToLowerInvariant())).ToArray();
        var speeds = Speeds.Select(x => new Choice(x.ToString("0.00", CultureInfo.InvariantCulture), "", Text: x.ToString("0.##", CultureInfo.InvariantCulture) + "×")).ToArray();
        string Number(byte value) => value.ToString(CultureInfo.InvariantCulture);
        page.Add(new Card(null, new Form(Path,
            new FormSelect("audio", "playback.f.audio", Form, LanguageChoices(p.AudioLanguage, "playback.language.file"), p.AudioLanguage ?? "") { Dropdown = true },
            new FormSelect("subtitle_mode", "playback.f.subtitle_mode", Form, modes, Number((byte)p.SubtitleModeTypeId)) { Dropdown = true },
            new FormSelect("subtitles", "playback.f.subtitles", Form, LanguageChoices(p.SubtitleLanguage, "playback.language.profile"), p.SubtitleLanguage ?? "") { Dropdown = true },
            new FormSelect("subtitles2", "playback.f.subtitles2", Form, LanguageChoices(p.SecondSubtitleLanguage, "playback.language.none"), p.SecondSubtitleLanguage ?? "") { Dropdown = true },
            new FormSelect("speed", "playback.f.speed", Form, speeds, p.Speed.ToString("0.00", CultureInfo.InvariantCulture)) { Dropdown = true },
            new FormSwitch("autoplay", "playback.f.autoplay", Form, p.AutoplayNext),
            new FormSelect("intro", "playback.f.intro", Form, skips, Number((byte)p.IntroSkipModeTypeId)) { Dropdown = true },
            new FormSelect("outro", "playback.f.outro", Form, skips, Number((byte)p.OutroSkipModeTypeId)) { Dropdown = true },
            new FormSwitch("previews", "playback.f.previews", Form, p.AutoplayPreviews),
            new FormSwitch("screen", "playback.f.screen", Form, p.KeepScreenOn),
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)))));
    }
}
