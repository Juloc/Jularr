using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Library.V1;
using Microsoft.AspNetCore.Http;
using ReadWorkV1 = Jularr.Backend.Service.User.Media.V1.ReadWorkV1;
using UserWork = Jularr.Backend.Data.User.Media.V1.WorkParametersV1;
using AdminWork = Jularr.Backend.Data.Admin.Media.V1.WorkParametersV1;

namespace Jularr.Web.Pages;

/// <summary>One title that belongs to another, with what it is to it; <see cref="Title"/> is its card's data as everywhere, null when the stored titles do not hold it.</summary>
public sealed record RelatedTitle(WorkRelationV1 Relation, LibraryItemV1? Title);

/// <summary>"Belongs to it" on the tab of similar titles: the sequel, the source, the adaptation and so on, each as the card every page shows with its word; with the right to curate, a way to add and to remove one.</summary>
public static class TitleRelated
{
    public const string Permission = "media.manual.update";

    public static string KindKey(WorkRelationType kind) => "title.related.kind." + kind.ToString().ToLowerInvariant();

    public static string AddAddress(long work) => TitleRelationPage.Start + work.ToString(CultureInfo.InvariantCulture);

    private static MenuItem? Remove(long work, WorkRelationV1 relation) => relation.WorkRelationId is { } id
        ? MenuItem.Link("title.related.remove", TitleRelationRemovePage.AddressOf(work, id), Ic.Trash, danger: true, dialog: true) : null;

    public static IComponent Row(long work, IReadOnlyList<RelatedTitle> titles, TextSet texts, Jularr.Backend.Data.User.Profile.V1.ReadProfileResultV1? profile, string back, bool list, int size, bool mayRemove)
    {
        // an adaptation on screen has its own word
        string Word(RelatedTitle x) => MediaCards.Plain(texts, x.Relation is { WorkRelationTypeId: WorkRelationType.Adaptation, MediaTypeId: MediaType.Movie or MediaType.Series } ? "title.related.kind.film" : KindKey(x.Relation.WorkRelationTypeId));
        LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, profile?.FirstContentLanguage, profile?.SecondContentLanguage);
        MenuItem? Line(RelatedTitle x) => mayRemove ? Remove(work, x.Relation) : null;
        return list
            ? new MediaItemList([.. titles.Select(x => x.Title is { } title
                ? MediaCards.Item(title, texts, true, MediaCards.DetailsHref(title.Id), Flags(title), FavoriteHearts.Of(title, back), back: back, when: Word(x), line: Line(x))
                : new MediaItem(x.Relation.Title, MediaCards.DetailsHref(x.Relation.RelatedWorkId)) { When = Word(x), MenuItems = Line(x) is { } line ? [line] : null })]) { TitleKey = "title.related", Size = size }
            : new MediaRow([.. titles.Select(x => x.Title is { } title
                ? MediaCards.Card(title, texts, true, MediaCards.DetailsHref(title.Id), Flags(title), FavoriteHearts.Of(title, back), back: back, when: Word(x), line: Line(x))
                : new MediaCard(x.Relation.Title, MediaCards.DetailsHref(x.Relation.RelatedWorkId)) { When = Word(x), MenuItems = Line(x) is { } line ? [line] : null })]) { TitleKey = "title.related", Size = size };
    }
}

/// <summary>
/// The window that links a title to another of the library (<c>/title-relation/{id}</c>): the words are searched in the library, the kind of relation is chosen and a press on a title links it. Only with the right to curate titles.
/// </summary>
[Page(Start + "{id}", Base.Service.Permissions.Session, MaxBody = 1024), Budget(Calls = 6, Trips = 24)]
public sealed class TitleRelationPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadWorkV1 read, ReadLibraryV1 library, CreateWorkRelationV1 create, TextCatalog catalog) : JularrPage(bridge)
{
    public const string Start = "/title-relation/";

    private const int Most = 20, MaxWords = 200;

    private long _id;
    private string _words = "";
    private IReadOnlyList<PickRow> _rows = [];

    private string Back => TitlePage.AddressOf(_id) + "?tab=" + TitleBody.Similar;

    private Refusals Refused => new() { Missing = Error.NotFound("title_not_found", "No such title."), Off = Error.Forbidden("module_off", "Not allowed."), SignedOut = true };

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id)) { c.Fail(Refused.Missing!); return; }
        _words = new string([.. (c.Query("q") ?? "").Where(x => !char.IsControl(x)).Take(MaxWords)]).Trim();
        var texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        await Loading(c, async () =>
        {
            if (!(await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).Permissions.Contains(TitleRelated.Permission, StringComparer.Ordinal)) { c.Fail(Error.Forbidden("not_yours", "Not allowed.")); return; }
            await read.ExecuteAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>(new UserWork(_id), c.Ct);
            if (_words.Length == 0) return;
            var found = (await library.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new ReadLibraryParametersV1(null, _words, pageSize: Most + 1), c.Ct)).Items;
            _rows = [.. found.Where(x => x.Id != _id).Take(Most).Select(x =>
            {
                var cover = MediaCards.Image(x.PosterUrl, 250);
                return new PickRow(x.Id.ToString(CultureInfo.InvariantCulture), x.Title)
                {
                    Sign = cover is null ? CoverThumb.Without(MediaCards.KindIcon(x.MediaTypeId, x.MediaSubtypeId)) : new CoverThumb(cover),
                    Sub = string.Join(" · ", new[] { MediaCards.KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), x.ReleaseYear?.ToString(CultureInfo.InvariantCulture) }.OfType<string>()),
                };
            })];
        }, Refused);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id)) return PageResult.Fail(Refused.Missing!);
        if (!TitlePage.TryId(form.Get("work"), out var other) || !Enum.TryParse<WorkRelationType>(form.Get("kind"), out var kind) || !Enum.IsDefined(kind)) return Unreadable();
        return await Posting(c, async () =>
        {
            try { await create.ExecuteAsync<UpdateResult>(new AdminWork(_id), new CreateWorkRelationDataV1(kind, other), c.Ct); }
            catch (DataValidationException) { return PageResult.Problem(Back, "title.related.not-added"); }
            return PageResult.Redirect(Back, "title.related.added");
        }, Refused);
    }

    public override void Define(PageBody page)
    {
        var words = new FormControl("q", "title.related.search", FormState.Empty, ControlKind.Search, MaxWords, _words).LabelHidden();
        words.Autofocus();
        var line = new El(Tag.Div, new El(Tag.Div, words).Class("g"), new Button("title.related.find", ButtonKind.Primary) { IconName = Ic.Search }).Class("row");
        var parts = new List<IComponent> { new Form(TitleRelated.AddAddress(_id), line) { Get = true, Layout = "stack" } };
        if (_rows.Count > 0)
        {
            parts.Add(new Form(TitleRelated.AddAddress(_id),
                new FormSelect("kind", "title.related.kind", FormState.Empty, [.. Enum.GetValues<WorkRelationType>().Select(x => new Choice(x.ToString(), TitleRelated.KindKey(x)))], nameof(WorkRelationType.Sequel)) { Dropdown = true, Search = false },
                new PickList("work", _rows) { TitleKey = "title.related.add", Search = false }) { Layout = "stack" });
        }
        else if (_words.Length > 0) parts.Add(new Muted("title.related.none-found"));
        page.Title("title.related.add").AddDialog(new DialogCard("title.related.add", Back, [.. parts], [], [], 's'));
    }
}

/// <summary>The question before a relation goes; one a catalog named stays hidden afterwards.</summary>
[Page(TitleRelationPage.Start + "{id}/{relation}/delete", Base.Service.Permissions.Session, MaxBody = 1024), Budget(Calls = 4, Trips = 24)]
public sealed class TitleRelationRemovePage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, Jularr.Backend.Service.User.Media.V1.ReadWorkRelationsV1 relations, DeleteWorkRelationV1 delete) : JularrPage(bridge)
{
    private long _id, _relation;
    private string _name = "";

    public static string AddressOf(long work, long relation) => TitleRelationPage.Start + work.ToString(CultureInfo.InvariantCulture) + "/" + relation.ToString(CultureInfo.InvariantCulture) + "/delete";

    private string Back => TitlePage.AddressOf(_id) + "?tab=" + TitleBody.Similar;

    private static Refusals Refused => new() { Missing = Error.NotFound("relation_not_found", "No such relation."), Off = Error.Forbidden("module_off", "Not allowed."), SignedOut = true };

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id) || !TitlePage.TryId(c.Route("relation"), out _relation)) { c.Fail(Refused.Missing!); return; }
        await Loading(c, async () =>
        {
            if (!(await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).Permissions.Contains(TitleRelated.Permission, StringComparer.Ordinal)) { c.Fail(Error.Forbidden("not_yours", "Not allowed.")); return; }
            IReadOnlyList<WorkRelationV1> found = await relations.ExecuteAsync<BaseDataList<WorkRelationV1>>(new UserWork(_id), c.Ct);
            if (found.FirstOrDefault(x => x.WorkRelationId == _relation) is { } relation) _name = relation.Title;
            else c.Fail(Refused.Missing!);
        }, Refused);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id) || !TitlePage.TryId(c.Route("relation"), out _relation)) return PageResult.Fail(Refused.Missing!);
        return await Posting(c, async () =>
        {
            await delete.ExecuteAsync<UpdateResult>(new WorkRelationParametersV1(_id, _relation), default(NoData), c.Ct);
            return PageResult.Redirect(Back, "title.related.removed");
        }, Refused);
    }

    public override void Define(PageBody page) => page.Title("title.related.remove").AddDialog(
        new ConfirmDialog("title.related.remove-named", [new Muted("title.related.remove-text")], "title.related.remove", AddressOf(_id, _relation), Back, icon: Ic.Trash, problem: Form.Problem) { TitleValues = [("name", _name)] });
}
