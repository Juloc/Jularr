using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.Public.Localization.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.Public.Localization.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The request with wishes (#1205): the language, the quality when the person's rule offers one, the platform of a game, the form of a book. The key beside it asks at once with what is usual (<see cref="TitleRequest"/>); this dialog
/// starts with the same values, so sending it unchanged is the same request.
/// </summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 8192), Budget(Calls = 9, Trips = 40)]
public sealed class TitleRequestWithPage(BaseSessionBridge bridge, ReadWorkV1 read, ReadWorkPlatformsV1 readPlatforms, ReadUiLocalesV1 readLocales, ReadRequestProfilesV1 readProfiles, ReadWorkSeasonsV1 readSeasons, ReadAuthenticationV1 authentication, CreateRequestV1 create, TextCatalog catalog) : Page
{
    private const string Start = TitlePage.Path, End = "/request-with", Language = "language", Quality = "quality", Platform = "platform", Want = "want", Extent = "extent", Whole = "whole", Parts = "parts", Units = "units";

    private long _id, _locale;
    private string _title = "";
    private bool _isGame, _isBook;
    private IReadOnlyList<UiLocaleDetailsV1> _locales = [];
    private IReadOnlyList<RequestProfileOptionV1> _profiles = [];
    private IReadOnlyList<GamePlatformV1> _platforms = [];
    private IReadOnlyList<WorkSeasonV1> _seasons = [];
    private bool _more;
    private TextSet _texts = TextSet.Empty;

    public static string AddressOf(long id) => Start + id.ToString(CultureInfo.InvariantCulture) + End;

    private static string Word(BookWantType want) => want.ToString().ToLowerInvariant();

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var work = await read.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(_id), c.Ct);
            (_title, _isGame, _isBook) = (work.CanonicalTitle, work.MediaTypeId == MediaType.Game, work.MediaTypeId == MediaType.Book);
            _locale = (await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).UiLocaleId ?? 0;
            _locales = await readLocales.ExecuteAsync<BaseDataList<UiLocaleDetailsV1>>(cancellationToken: c.Ct);
            _profiles = await readProfiles.ExecuteAsync<BaseDataList<RequestProfileOptionV1>>(new CreateRequestParametersV1(_id), c.Ct);
            if (work.MediaTypeId == MediaType.Series)
            {
                // only seasons a request brings something of: the others are here, looked for or asked for
                _seasons = [.. (await readSeasons.ExecuteAsync<BaseDataList<WorkSeasonV1>>(new WorkParametersV1(_id), c.Ct)).Where(x => x.OpenCount > 0)];
                _more = work.IsRequestPartial || work.IsWanted && work.AvailableUnits > 0;
            }
            if (_isGame) _platforms = await readPlatforms.ExecuteAsync<BaseDataList<GamePlatformV1>>(new WorkParametersV1(_id), c.Ct);
        }
        catch (Exception e) when (e is KeyNotFoundException or SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return PageResult.Fail(Error.NotFound("title_not_found", "No such title."));
        if (!TitlePage.TryId(form.Get(Language), out var locale)) return Again(Language);
        long? quality = TitlePage.TryId(form.Get(Quality), out var profile) ? profile : null;      // empty: the usual one
        long? platform = TitlePage.TryId(form.Get(Platform), out var chosen) ? chosen : null;
        BookWantType? want = Enum.GetValues<BookWantType>().Cast<BookWantType?>().FirstOrDefault(x => Word(x!.Value) == form.Get(Want));
        long[] units = form.Get(Extent) == Parts ? [.. form.GetAll(Units).Select(x => TitlePage.TryId(x, out var unit) ? unit : 0).Where(x => x > 0)] : [];
        if (form.Get(Extent) == Parts && units.Length == 0) return Again(Units);
        var back = TitlePage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var made = await create.ExecuteAsync<CreateRequestResultV1>(new CreateRequestParametersV1(id), new CreateRequestDataV1(locale, platform, quality, want, units), c.Ct);
            return PageResult.Redirect(back, "request.sent", null, new HintAction(TitleRequest.UndoAddress(id, made.Id, back), "request.undo", Post: true));
        }
        catch (DataValidationException e) when (e.Code is "request_limit" or "request_media_blocked") { return PageResult.Redirect(back, "request.refused." + e.Code); }
        catch (DataValidationException e) when (e.Field == nameof(CreateRequestDataV1.GamePlatformId)) { return Again(Platform); }
        catch (DataValidationException e) when (e.Field == nameof(CreateRequestDataV1.AcquisitionProfileId)) { return Again(Quality); }
        catch (DataValidationException) { return PageResult.Redirect(back, "title.hint.request_none"); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (SecurityException) { return PageResult.Redirect(back, "request.refused.off"); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
    }

    private static PageResult Again(string field) => PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { [field] = "required" }));

    private CheckRow Row(WorkSeasonV1 season) => new(Id(season.Id), null, _seasons.Count == 1,
        season.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : MediaCards.Fill(_texts, "title.season", season.SeasonNumber),
        MediaCards.Fill(_texts, season.OpenCount == 1 ? "title.request_episode" : "title.request_episodes", season.OpenCount));

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    public override void Define(PageBody page)
    {
        var form = Form;
        // a game whose catalog names no platform cannot be asked for
        if (_isGame && _platforms.Count == 0) { page.Title("title.request_with").AddDialog(new DialogCard("title.request_with", TitlePage.AddressOf(_id), [new El(Tag.P, new Compose((ref Html h) => h.T("title.platform_none")))], [], [])); return; }
        var fields = new List<IComponent>(5) { new El(Tag.P, new Text(_title)).Class("hint") };
        if (_isBook) fields.Add(new FormSegmented(Want, "title.book_want", form, [new Choice(Word(BookWantType.Ebook), "title.format.ebook", Ic.Book), new Choice(Word(BookWantType.Audiobook), "title.format.audiobook", Ic.Headphones), new Choice(Word(BookWantType.Both), "title.book_want.both")], Word(BookWantType.Ebook)));
        if (_seasons.Count > 0)
        {
            fields.Add(new FormSegmented(Extent, "title.request_extent", form, [new Choice(Whole, "title.request_whole", Ic.Layers), new Choice(Parts, "title.request_parts", Ic.CheckAll)], _more ? Parts : Whole));
            fields.Add(new ShownWhen(form, Extent, [Whole], new Hint("title.request_whole_text")));
            fields.Add(new ShownWhen(form, Extent, [Parts], new SeasonPick(new CheckList(Units, "title.request_seasons", form, [.. _seasons.Select(Row)])), new Hint("title.request_parts_text")));
        }
        if (_platforms.Count > 0) fields.Add(new FormSelect(Platform, "title.platform", form, [.. _platforms.Select(x => new Choice(Id(x.Id), "", Text: x.Name))]) { Dropdown = true });
        fields.Add(new FormSelect(Language, "title.request_language", form, [.. _locales.Select(x => new Choice(Id(x.Id), "", Text: x.Name))], Id(_locale)) { Dropdown = true });
        if (_profiles.Count > 0) fields.Add(new FormSelect(Quality, "title.request_quality", form, [new Choice("", "title.request_quality.usual"), .. _profiles.Select(x => new Choice(Id(x.Id), "", Text: x.Name))], "") { Dropdown = true });
        page.Title("title.request_with").AddDialog(new FormDialog<object>("title.request_with", AddressOf(_id), TitlePage.AddressOf(_id), new object(), _ => [.. fields]) { SubmitKey = "title.request", SubmitIcon = Ic.Plus });
    }
}

/// <summary>The seasons to choose from side by side, as many as the dialog has the room for: a long series has dozens.</summary>
internal sealed class SeasonPick(CheckList seasons) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("title-page.css");
        h.Open(Tag.Div); h.Class("season-pick"u8);
        seasons.Write(ref h);
        h.Close(Tag.Div);
    }
}

internal sealed class Hint(string key) : IComponent
{
    public void Write(ref Html h) { h.Open(Tag.P); h.Class("hint"u8); h.T(key); h.Close(Tag.P); }
}
