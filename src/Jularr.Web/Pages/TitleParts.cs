using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Request.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>
/// The one post door of a title's marks: seen, read or heard for the title or one unit (<c>unit</c>), "up to here" (<see cref="EpisodeSeen"/>'s field), not seen, and "from the start" (<c>restart</c>, which forgets the place in one file and opens it).
/// Every mark comes back with an undo that takes back exactly what it finished and returns the place the person was at.
/// </summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 2048, PostOnly = true), Budget(Calls = 3, Trips = 12)]
public sealed class TitleMarkPage(BaseSessionBridge bridge, MarkWorkV1 mark, UndoWorkMarkV1 undo, UpdateWorkProgressV1 update) : Page
{
    private const string Start = TitlePage.Path, End = "/mark";

    // a hint's link stays under 400 characters in all (the cookie), so a longer address is dropped
    private const int MaxBack = 200;

    public static string Door(long workId) => Start + workId.ToString(CultureInfo.InvariantCulture) + End;

    public static IEnumerable<(string Name, string Value)> Fields(string back, long? unit, EpisodeWord word)
    {
        yield return ("back", back);
        if (unit is { } id) yield return ("unit", id.ToString(CultureInfo.InvariantCulture));
        if (word != EpisodeWord.Seen) yield return ("word", word == EpisodeWord.Read ? "read" : "heard");
    }

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return PageResult.Fail(Error.NotFound("title_not_found", "No such title."));
        // the undo of the hint posts no fields: then the address has them
        string? Sent(string name) => form.Get(name) is { Length: > 0 } field ? field : c.Query(name);
        long? Whole(string name) => long.TryParse(Sent(name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
        var back = RequestChecks.LocalOrNull(Sent("back")) is { Length: <= MaxBack } local ? local : TitlePage.AddressOf(id);
        var unit = Whole("unit");
        var word = Sent("word") is "read" or "heard" ? Sent("word")! : "seen";
        var title = new WorkParametersV1(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (Whole("undo") is { } ticks)
            {
                if (ticks > DateTime.MaxValue.Ticks) return PageResult.Fail(Error.Invalid("invalid", "The mark could not be read."));
                await undo.ExecuteAsync<UpdateResult>(title, new UndoWorkMarkDataV1(new DateTime(ticks, DateTimeKind.Utc), c.Query("had") == "1", unit, Whole("at"),
                    decimal.TryParse(c.Query("read"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var share) ? share : null), c.Ct);
                return PageResult.Redirect(back, "title.hint.undone");
            }
            if (form.Get("restart") is { Length: > 0 } play)
            {
                // only a player of this host, and only the place in this one file is forgotten
                if (!IsPlayer(play)) return PageResult.Fail(Error.Invalid("invalid", "The file could not be opened."));
                await update.ExecuteAsync<UpdateResult>(title, new UpdateWorkProgressDataV1(ProgressAction.Unwatched, unit), c.Ct);
                return PageResult.Redirect(play);
            }
            if (Sent(EpisodeSeen.Field) is not ("true" or "upto" or "false")) return PageResult.Fail(Error.Invalid("invalid", "The mark could not be read."));
            var again = Door(id) + "?" + (unit is { } u ? "unit=" + u.ToString(CultureInfo.InvariantCulture) + "&" : "");
            var after = "&word=" + word + "&back=" + Uri.EscapeDataString(back);
            if (Sent(EpisodeSeen.Field) == "false")
            {
                await update.ExecuteAsync<UpdateResult>(title, new UpdateWorkProgressDataV1(ProgressAction.Unwatched, unit), c.Ct);
                return PageResult.Redirect(back, "title.hint.un" + word, null, new HintAction(again + EpisodeSeen.Field + "=true" + after, "title.hint.undo", Post: true));
            }
            var upTo = Sent(EpisodeSeen.Field) == "upto";
            var made = await mark.ExecuteAsync<WorkMarkV1>(title, new MarkWorkDataV1(unit, upTo && unit is not null), c.Ct);
            var number = CultureInfo.InvariantCulture;
            var takeBack = Door(id) + "?undo=" + made.MarkedAt.Ticks.ToString(number) + (made.HadStarted ? "&had=1" : "") + (made.StartedUnitId is { } was ? "&unit=" + was.ToString(number) : "")
                + (made.StartedPositionMs is > 0 and { } at ? "&at=" + at.ToString(number) : "") + (made.StartedProgression is { } read ? "&read=" + read.ToString("0.####", number) : "") + "&back=" + Uri.EscapeDataString(back);
            return PageResult.Redirect(back, "title.hint." + word + (upTo ? "_upto" : ""), null, new HintAction(takeBack, "title.hint.undo", Post: true));
        }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("invalid", "The mark could not be read.")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
    }

    private static bool IsPlayer(string address) => (address.StartsWith("/Player/", StringComparison.Ordinal) || address.StartsWith("/Read/", StringComparison.Ordinal))
        && address[(address.LastIndexOf('/') + 1)..] is { Length: > 0 and < 20 } id && id.All(char.IsAsciiDigit);

    public override void Define(PageBody page) { }
}

/// <summary>One episode, volume, chapter or track: what it is about, play or read, and its marks. A sheet over the title's page on a phone (its tiles lead here), a page of its own without script.</summary>
[Page(Start + "{id}/unit/{unit}", Base.Service.Permissions.Session), Budget(Calls = 2, Trips = 6)]
public sealed class TitleUnitPage(BaseSessionBridge bridge, ReadWorkEpisodesV1 readEpisodes, ReadWorkUnitsV1 readUnits, TextCatalog catalog) : Page
{
    private const string Start = TitlePage.Path;

    private long _id;
    private string _back = "/";
    private TextSet _texts = TextSet.Empty;
    private EpisodeCard? _card;
    private long _unit;
    private string? _summary, _facts;
    private bool _done, _markable, _reads;
    private EpisodeWord _word;

    public static string AddressOf(long work, long unit) => Start + work.ToString(CultureInfo.InvariantCulture) + "/unit/" + unit.ToString(CultureInfo.InvariantCulture);

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id) || !TitlePage.TryId(c.Route("unit"), out _unit)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        _back = RequestChecks.LocalOrNull(c.Query("back")) ?? TitlePage.AddressOf(_id);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var on = new TitleUnitContext(_id, _back, null, null, false);
        try
        {
            if (c.QueryInt("season") is { } season and >= 0)
            {
                if ((await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(_id, season), c.Ct)).FirstOrDefault(x => x.Id == _unit) is { } episode)
                    (_card, _summary, _done, _word) = (TitleUnits.Episode(episode, on, _texts, Day, false), TitleHead.Synopsis(episode.Overview), episode.IsCompleted, EpisodeWord.Seen);
            }
            else if ((await readUnits.ExecuteAsync<BaseDataList<WorkUnitItemV1>>(new WorkParametersV1(_id), c.Ct)).FirstOrDefault(x => x.Id == _unit) is { } unit)
                (_card, _summary, _done, _word) = (TitleUnits.Unit(unit, on, _texts, Day, false), TitleHead.Synopsis(unit.Overview), unit.IsCompleted, TitleUnits.Word(unit.WorkUnitTypeId));
        }
        catch (KeyNotFoundException) { /* the same answer as an unknown unit */ }
        catch (SecurityException) { /* the Library module is off or the right is missing: the title is not there for this person */ }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return; }
        if (_card is null) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        _facts = string.Join(" \u00b7 ", new[] { _card.Facts, _card.Aired }.OfType<string>());
        _markable = _card.SeenPost is not null;
        _reads = _card.PlayHref?.StartsWith("/Read/", StringComparison.Ordinal) == true;
    }

    private string Day(DateOnly day) => TitlePage.Day(_texts, day);

    public override void Define(PageBody page)
    {
        if (_card is not { } card) { page.Title("title.title"); return; }
        page.TitleOf(card.FullName);
        var fields = TitleMarkPage.Fields(_back, _unit, _word).ToArray();
        PostButton Mark(string key, string value, string icon) => new(TitleMarkPage.Door(_id), key) { Kind = ButtonKind.Neutral, Mini = false, IconName = icon, Fields = fields, Name = EpisodeSeen.Field, Value = value };
        var body = new List<IComponent>();
        if (_facts is { Length: > 0 }) body.Add(new El(Tag.P, new Text(_facts)).Class("hint"));
        body.Add(new El(Tag.P, _summary is { Length: > 0 } about ? new Text(about) : new Compose((ref Html h) => h.T("title.unit.no_summary"))));
        var acts = new List<IComponent>();
        if (card.PlayHref is { } play) acts.Add(new LinkButton(play, _reads ? "title.read" : "title.play", true) { IconName = _reads ? Ic.Book : "play" });
        if (_markable && _done) acts.Add(Mark(EpisodeSeen.TextKey(_word, undo: true), "false", Ic.X));
        else if (_markable)
        {
            acts.Add(Mark(EpisodeSeen.TextKey(_word), "true", Ic.Check));
            if (_word != EpisodeWord.Heard) acts.Add(Mark("media.episode.up_to", "upto", Ic.CheckCircle));
        }
        if (acts.Count > 0) body.Add(new El(Tag.Div, [.. acts]).Class("cluster"));
        page.AddDialog(new DialogCard("title.unit.name", _back, [new El(Tag.Div, [.. body]).Class("stack")], [], []) { TitleValues = [("name", card.FullName)] });
    }
}

/// <summary>
/// The titles like this one, right after the page (base's Deferred): what the title's catalog recommends, else the most popular stored titles of the same kind and first genre, filled up with the most popular of the kind when those are few. <c>?all=1</c> gives them as a grid (the tab), else one row. A title with none of either says so in the tab; under the facts nothing stands then.
/// </summary>
[Part(Route + "{id}", Base.Service.Permissions.Session), Budget(Calls = 5, Trips = 15, Kb = 90)]
public sealed class TitleSimilar(BaseSessionBridge bridge, ReadWorkV1 read, ReadWorkRecommendationsV1 readRecommended, ReadDiscoverStoredV1 readStored, TextCatalog catalog) : Part
{
    public const string Route = "/title-similar/";
    private const int Most = 14, MostInGrid = 28, Few = 7;

    private readonly List<MediaCard> _cards = [];
    private bool _all;

    public static string AddressOf(long id, bool all = false) => Route + id.ToString(CultureInfo.InvariantCulture) + (all ? "?all=1" : "");

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        var texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var title = new WorkParametersV1(id);
        _all = c.Query("all") == "1";
        var most = _all ? MostInGrid : Most;
        try
        {
            try
            {
                foreach (var x in (await readRecommended.ExecuteAsync<BaseDataList<DiscoverItemV1>>(title, default(NoData), c.Ct)).Take(most)) _cards.Add(MediaCards.Card(x, texts));
            }
            // its catalog is not set up or does not answer: the stored titles do
            catch (Exception e) when (e is ServiceUnavailableException or DataValidationException) { }
            if (_cards.Count > 0) return;
            var work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            var genres = GenreWords.Parse((work.Genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(word => !GenreWords.IsAdult(word)));
            if (DiscoverQuery.ScopeOf(work.MediaTypeId, work.MediaSubtypeId) is not { } scopeName) return;
            var seen = new HashSet<long> { id };
            async Task Fill(ReadDiscoverStoredDataV1 asked)
            {
                foreach (var x in (await readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(asked, c.Ct)).Items)
                    if (_cards.Count < most && seen.Add(x.Id)) _cards.Add(MediaCards.Card(x, texts, false, MediaCards.DetailsHref(x.Id), []));
            }
            if (genres.Length > 0) await Fill(new ReadDiscoverStoredDataV1([scopeName], genreIds: [genres[0]], discoverSortId: DiscoverSort.Popularity));
            if (_cards.Count < Few) await Fill(new ReadDiscoverStoredDataV1([scopeName], discoverSortId: DiscoverSort.Popularity));
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override IComponent Define() => _cards.Count == 0 && !_all ? new El(Tag.Div) : _cards.Count > 0 ? new MediaRow([.. _cards]) { TitleKey = _all ? null : "title.similar", Wrap = _all } : new EmptyState(Ic.Spark, "title.similar_none") { Compact = true };
}

/// <summary>The request of a game: for which of its platforms (base's dialog over the title's page). Every other title is requested by its button at once (<see cref="TitleRequest"/>).</summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 2048), Budget(Calls = 3, Trips = 40)]
public sealed class TitleGameRequestPage(BaseSessionBridge bridge, ReadWorkPlatformsV1 readPlatforms, ReadAuthenticationV1 authentication, CreateRequestV1 create) : Page
{
    private const string Start = TitlePage.Path, End = "/platform";
    private const string PlatformField = "platform";

    private long _id;
    private IReadOnlyList<GamePlatformV1> _platforms = [];

    public static string AddressOf(long id) => Start + id.ToString(CultureInfo.InvariantCulture) + End;

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _platforms = await readPlatforms.ExecuteAsync<BaseDataList<GamePlatformV1>>(new WorkParametersV1(_id), c.Ct); }
        catch (Exception e) when (e is KeyNotFoundException or SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return PageResult.Fail(Error.NotFound("title_not_found", "No such title."));
        if (!TitlePage.TryId(form.Get(PlatformField), out var platform))
            return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { [PlatformField] = "required" }));
        var back = TitlePage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.UiLocaleId is not { } locale) return PageResult.Fail(Error.Forbidden("no_account"));
            var made = await create.ExecuteAsync<CreateRequestResultV1>(new CreateRequestParametersV1(id), new CreateRequestDataV1(locale, platform), c.Ct);
            return PageResult.Redirect(back, "request.sent", null, new HintAction(TitleRequest.UndoAddress(id, made.Id, back), "request.undo", Post: true));
        }
        catch (DataValidationException e) when (e.Code is "request_limit" or "request_media_blocked") { return PageResult.Redirect(back, "request.refused." + e.Code); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("invalid", "The request could not be read.")); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (SecurityException) { return PageResult.Redirect(back, "request.refused.off"); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        var form = Form;
        // a game whose catalog names no platform cannot be asked for
        if (_platforms.Count == 0) { page.Title("title.request").AddDialog(new DialogCard("title.request", TitlePage.AddressOf(_id), [new El(Tag.P, new Compose((ref Html h) => h.T("title.platform_none")))], [], [])); return; }
        page.Title("title.request").AddDialog(new FormDialog<object>("title.request", AddressOf(_id), TitlePage.AddressOf(_id), new object(), _ =>
        [
            new FormSelect(PlatformField, "title.platform", form, [.. _platforms.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name))]),
        ]) { SubmitKey = "title.request", SubmitIcon = Ic.Plus });
    }
}
