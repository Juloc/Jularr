using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Collection.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Collection.V1;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Microsoft.Extensions.Caching.Memory;

namespace Jularr.Web.Pages;

/// <summary>The services the favourites read with, as one dependency of the pages and of the part that adds the next titles.</summary>
public sealed class FavoriteReads(BaseSessionBridge bridge, ReadWatchlistV1 watchlist, ReadWatchlistCountV1 count, ReadCollectionsV1 collections, ReadCollectionWorksV1 collectionWorks, ReadAuthenticationV1 authentication,
    ReadProfileV1 profile, ReadLibraryFilterOptionsV1 options, AniListFavorites aniList)
{
    public const MediaFilterParts Parts = MediaFilterParts.All;

    /// <summary>The address of a favourites list: every page's words, the collection (<c>list</c>) and the select mode (<c>sel</c>).</summary>
    public static MediaListQuery Query(PageContext c, LibraryKind? kind, int size) => MediaListQuery.Read(c, FavoritesPageBase.Path, kind, Parts, size, sizes: true, keep: ["list", "sel", AniListFavorites.Field]);

    /// <summary>The titles of one page. <paramref name="whole"/>: also the choices of the filter and how many there are.</summary>
    public async Task<(FavoriteTitles? Titles, Error? Failed)> ReadAsync(PageContext c, MediaListQuery query, bool whole)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return (null, Error.Forbidden("no_account"));
        try
        {
            var status = FavoritesPageBase.Word(query, AniListFavorites.Field);
            if (status is not null && !AniListFavorites.IsStatus(status)) return (null, Error.NotFound("list_not_found", "No such list."));
            // the lists of a connected account stand beside the collections; one of them shows instead of the favourites
            var linked = await aniList.ReadAsync(status, query.Number, c.Ct);
            IReadOnlyList<CollectionV1>? lists = null;
            try { lists = [.. await collections.ExecuteAsync<BaseDataList<CollectionV1>>(new CollectionsParametersV1(), c.Ct)]; }
            catch (SecurityException) { /* the module Collections is off: no lists */ }
            if (linked?.Status is not null)
            {
                var shownIn = new FavoriteTitles([], lists, null) { AniList = linked };
                return (await WithLanguagesAsync(shownIn, linked.Entries.Count > 0, c.Ct), null);
            }
            var wanted = FavoritesPageBase.Word(query, "list");
            if (wanted == FavoritesPageBase.New) return lists is null ? (null, NoCollection) : (new FavoriteTitles([], lists, null), null);
            CollectionV1? shown = null;
            if (wanted is not null)
            {
                shown = long.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? lists?.FirstOrDefault(x => x.Id == id) : null;
                if (shown is null) return (null, NoCollection);
            }
            var f = query.Filter;
            var (types, subtypes) = MediaPages.Filter(query.Kind);
            var search = query.Search.Length > 0 ? query.Search : null;
            var wish = new ReadWatchlistParametersV1(query.Number, query.Per, types, subtypes, f.YearFrom, f.YearTo, f.ProgressStateId, query.Sort, search, f.StoredGenres, f.StoredNotGenres, f.Sound, f.Subtitles, f.MinimumRating,
                includeDetails: true, f.AvailabilityTypeIds);
            var titles = shown is null
                ? await watchlist.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(wish, c.Ct)
                : await collectionWorks.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new CollectionWorksParametersV1(shown.Id, query.Number, query.Per, types, subtypes, f.YearFrom, f.YearTo, f.ProgressStateId, query.Sort, search,
                    f.StoredGenres, f.StoredNotGenres, f.Sound, f.Subtitles, f.MinimumRating, includeDetails: true, f.AvailabilityTypeIds), c.Ct);
            var read = await WithLanguagesAsync(new FavoriteTitles(titles.Items, lists, shown) { AniList = linked }, titles.Items.Count > 0, c.Ct);
            if (!whole) return (read, null);
            // the choices are those of the medium: what is here and what was asked for
            read = read with { Choices = await options.ExecuteAsync<LibraryFilterOptionsV1>(new ReadLibraryParametersV1(types, mediaSubtypeIds: subtypes), c.Ct) };
            // how many there are: counted for the favourites, known of a collection as long as nothing narrows it
            int? total = shown is null ? (await count.ExecuteAsync<WatchlistCountV1>(wish, c.Ct)).Total : query.Kind is null && search is null && f.Count == 0 ? shown.WorkCount : null;
            return (read with { Total = total }, null);
        }
        catch (SecurityException) { return (FavoriteTitles.Off, null); }
        catch (UnauthorizedAccessException) { return (null, Error.Forbidden("no_account")); }
    }

    // the person's own languages for the flags of the cards
    private async Task<FavoriteTitles> WithLanguagesAsync(FavoriteTitles read, bool wanted, CancellationToken ct)
    {
        var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: ct);
        if (who.ProfileId is not { } profileId || !wanted) return read;
        try
        {
            var own = await profile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(profileId), ct);
            return read with { FirstLanguage = own.FirstContentLanguage, SecondLanguage = own.SecondContentLanguage };
        }
        catch (SecurityException) { return read; }     // no right to the profile: no language flags
    }

    private static Error NoCollection => Error.NotFound("collection_not_found", "No such collection.");
}

/// <summary>What was read for a favourites page: the titles, the person's collections (null: the module is off) and the one shown.</summary>
public sealed record FavoriteTitles(IReadOnlyList<LibraryItemV1> Items, IReadOnlyList<CollectionV1>? Collections, CollectionV1? Shown)
{
    /// <summary>The module Library is off.</summary>
    public static readonly FavoriteTitles Off = new([], null, null) { IsOff = true };

    public bool IsOff { get; private init; }
    /// <summary>The lists of the person's AniList account; null while none is connected or the module is off.</summary>
    public AniListShelf? AniList { get; init; }
    public string? FirstLanguage { get; init; }
    public string? SecondLanguage { get; init; }
    public int? Total { get; init; }
    public LibraryFilterOptionsV1 Choices { get; init; } = new([], [], []);

    private LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, FirstLanguage, SecondLanguage);

    private static MediaHeart? Heart(LibraryItemV1 x, MediaListQuery query, bool selecting) => selecting ? null : FavoriteHearts.Of(x, query.Here);

    public MediaCard[] Cards(TextSet texts, MediaListQuery query, bool selecting) => [.. Items.Select(x =>
        MediaCards.Card(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), Flags(x), Heart(x, query, selecting), selecting ? false : null, back: query.Here))];

    public MediaItem[] Rows(TextSet texts, MediaListQuery query, bool selecting) => [.. Items.Select(x =>
        MediaCards.Item(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), Flags(x), Heart(x, query, selecting), back: query.Here, selected: selecting ? false : null))];

    /// <summary>The titles as entries of a list that is there already (the next page).</summary>
    public IComponent[] Entries(TextSet texts, MediaListQuery query, bool selecting) =>
        [.. (query.List ? (IEnumerable<IComponent>)Rows(texts, query, selecting) : Cards(texts, query, selecting)).Select(x => new El(Tag.Li, x))];
}

/// <summary>
/// The shared part of the favourites pages: the person's favourites as one mixed grid (<see cref="FavoritesPage"/>, <c>/favorites</c>) or of one medium (<see cref="FavoritesKindPage"/>, <c>/favorites/{kind}</c>, the word of a <see cref="LibraryKind"/>;
/// an unknown one is 404). Search, filter, order, view, size and page are those of every list of media (<see cref="MediaListQuery"/>, <see cref="MediaFilter"/>, base's <see cref="MediaListBar"/>); the next titles are added in place
/// (<see cref="FavoritesRows"/>), "Page 2 of 4" leads to another place of the list. The bar's tabs are the person's collections: <c>?list=&lt;id&gt;</c> shows one (an unknown or foreign one is 404; a smart one is read-only), <c>?list=new</c> creates one and
/// <c>&amp;rename=1</c> renames it; the page posts these forms to itself. <c>?sel=1</c> puts check boxes on the titles: the ticked ones (at most <see cref="MaxSelected"/>) go into a collection or are taken out of the favourites, inside a collection out of that
/// collection; taking out offers an undo (<see cref="FavoriteUndoPage"/>). The heart of a title takes it out and stays where it is, so a second press puts it back; the right click has the steps for the one title (<see cref="TitleMenu"/>).
/// </summary>
public abstract class FavoritesPageBase(BaseSessionBridge bridge, FavoriteReads reads, CreateCollectionV1 create, UpdateCollectionV1 update, AddCollectionWorkV1 addWork, RemoveCollectionWorkV1 removeWork, UpdateWatchlistV1 watchlist,
    IMemoryCache undo, TextCatalog catalog) : JularrPage(bridge)
{
    public const string Path = "/favorites";
    public const int MaxSelected = 200;
    internal const string New = "new";
    private const string SheetId = "filter", FormId = "fav-sel";

    private MediaListQuery _query = null!;
    private FavoriteTitles _titles = FavoriteTitles.Off;
    private TextSet _texts = TextSet.Empty;
    private int _year;
    private bool _creating, _renaming, _selecting;
    private long[]? _choosing;     // the ticked titles while the person picks the collection

    /// <summary>A word of the page's own in the address (<c>list</c>, <c>sel</c>).</summary>
    internal static string? Word(MediaListQuery query, string name) => query.Extra.FirstOrDefault(x => x.Name == name).Value;

    /// <summary>The same list in or out of the select mode, at its first page.</summary>
    internal static MediaListQuery Selecting(MediaListQuery query, bool on) => query with { Number = 1, Extra = [.. query.Extra.Where(x => x.Name != "sel"), .. on ? [("sel", "1")] : Array.Empty<(string, string)>()] };

    /// <summary>The address of the favourites or of one collection, without search, filter and order.</summary>
    public static string Address(LibraryKind? kind, long? collection = null) => Path + (kind is null ? "" : "/" + kind.Key) + (collection is { } id ? "?list=" + id.ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>Whether an address is one of the favourites' lists, and which collection it shows.</summary>
    internal static bool IsAddress(string address, out long? collection)
    {
        collection = null;
        var at = address.IndexOf('?');
        var path = at < 0 ? address : address[..at];
        if (path != Path && !(path.StartsWith(Path + "/", StringComparison.Ordinal) && LibraryKind.TryRead(path[(Path.Length + 1)..], out _))) return false;
        if (at >= 0 && long.TryParse(Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(address[at..])["list"], NumberStyles.None, CultureInfo.InvariantCulture, out var id)) collection = id;
        return true;
    }

    // the other list with this one's order and view
    private MediaListQuery Of(string? list) => _query with { Number = 1, Search = "", Filter = _query.Filter.Cleared, Extra = list is null ? [] : [("list", list)] };

    public override async ValueTask Load(PageContext c)
    {
        if (await Read(c) is { } failed) c.Fail(failed);
        else if (_query.Filter.HasSliderEnds) c.Redirect(_query.Href);
    }

    // the data of a visit, and what a post checks before it writes anything
    private async Task<Error?> Read(PageContext c)
    {
        LibraryKind? kind = null;
        if (c.Route("kind") is { } word && !LibraryKind.TryRead(word, out kind)) return Error.NotFound("favorites_kind_not_found", "No such kind.");
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _year = DateTime.UtcNow.Year;
        _query = FavoriteReads.Query(c, kind, await MediaSizes.OfAsync(c));
        var (titles, failed) = await reads.ReadAsync(c, _query, whole: true);
        if (titles is null) return failed;
        _titles = titles;
        _creating = Word(_query, "list") == New && !titles.IsOff;
        _renaming = titles.Shown is { IsSmart: false } && c.Query("rename") == "1";
        _selecting = titles.Shown is not { IsSmart: true } && titles.AniList?.Status is null && Word(_query, "sel") == "1";
        return null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (await Read(c) is { } failed) return PageResult.Fail(failed);
        if (_titles.IsOff) return PageResult.Fail(Error.Forbidden("module_off", "The library is off."));
        var step = form.Get("do");
        var shown = _titles.Shown;
        long[] ids = [];
        if (step is "set" or "add" or "remove")
        {
            if (step == "remove" && shown is { IsSmart: true }) return PageResult.Fail(Error.Forbidden("read_only", "A smart collection is read-only."));
            var sent = form.GetAll("id");
            if (sent.Count > MaxSelected) return PageResult.Again(new Error(ErrorKind.Invalid, "too_many", "Too many titles.", TextKey: "favorites.err.too_many"));
            ids = [.. sent.Select(x => long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Distinct()];
            if (ids.Any(x => x <= 0)) return Unreadable();
        }
        // where a step on the ticked titles goes back to
        var back = Selecting(_query, false).Href;
        return await Posting(c, async () =>
        {
            try
            {
                switch (step)
                {
                    case "set" or "add" or "remove" when ids.Length == 0:
                        return PageResult.Redirect(back);
                    case "set" when _titles.Collections is not null:
                        _choosing = ids;
                        return PageResult.Render();
                    case "add" when _titles.Collections is { } own:
                        _choosing = ids;     // a name that is refused shows the form again
                        var name = form.Get("name").Trim();
                        var target = name.Length > 0
                            ? (await create.ExecuteAsync<CreateCollectionResultV1>(new CollectionsParametersV1(), new CreateCollectionDataV1(name, false), c.Ct)).Id
                            : own.FirstOrDefault(x => !x.IsSmart && x.Id.ToString(CultureInfo.InvariantCulture) == form.Get("collection"))?.Id;
                        if (target is not { } into) return PageResult.Fail(Error.NotFound("collection_not_found", "No such collection."));
                        foreach (var id in ids) await addWork.ExecuteAsync<UpdateResult>(new CollectionWorkParametersV1(into, id), default(NoData), c.Ct);
                        return PageResult.Redirect(back, "favorites.collection.added", null, new HintAction(Address(_query.Kind, into), "favorites.collection.show"));
                    case "remove":
                        foreach (var id in ids)
                        {
                            if (shown is not null) await removeWork.ExecuteAsync<UpdateResult>(new CollectionWorkParametersV1(shown.Id, id), default(NoData), c.Ct);
                            else await watchlist.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), new UpdateWatchlistDataV1(false), c.Ct);
                        }
                        return PageResult.Redirect(back, shown is null ? "favorites.removed" : "favorites.collection.removed", null, FavoriteUndoPage.Keep(undo, c.Caller!.UserId, new(shown?.Id, ids, back)));
                    case "create" when _creating:
                        var made = await create.ExecuteAsync<CreateCollectionResultV1>(new CollectionsParametersV1(), new CreateCollectionDataV1(form.Get("name"), false), c.Ct);
                        return PageResult.Redirect(Address(_query.Kind, made.Id), "favorites.collection.created");
                    // never a smart one: a rename without its filters would empty them
                    case "rename" when shown is { IsSmart: false }:
                        if (Version(form) is not { } version) break;
                        await update.ExecuteAsync<UpdateResult>(new CollectionParametersV1(shown.Id), new UpdateCollectionDataV1(form.Get("name"), version), c.Ct);
                        return PageResult.Redirect(Address(_query.Kind, shown.Id), "favorites.collection.renamed");
                }
            }
            catch (DataValidationException e)
            {
                if (string.Equals(e.Field, "Name", StringComparison.OrdinalIgnoreCase))
                    return PageResult.ShowAgain(new Error(ErrorKind.Invalid, e.Code, "The name was not accepted.", new Dictionary<string, string> { ["name"] = e.Code }));
                return PageResult.Again(new Error(ErrorKind.Invalid, e.Code, "The collection was not saved.", TextKey: e.Code == "outdated_version" ? "favorites.err.outdated_version" : "err.failed"));
            }
            catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off", "Collections are off.")); }
            catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
            catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("not_found", "No such title or collection.")); }
            return Unreadable();
        });
    }

    public override void Define(PageBody page)
    {
        var kind = _query.Kind;
        var shown = _titles.Shown;
        var own = shown is { IsSmart: false } ? shown : null;
        if (_creating) { NameForm(page, "favorites.collection.new", "create", Of(New).Href, "favorites.collection.create", "", Of(null).Href); return; }
        if (_renaming && own is not null)
        {
            NameForm(page, "favorites.collection.rename", "rename", Address(kind, own.Id) + "&rename=1", "favorites.collection.save", own.Name, Address(kind, own.Id), ("version", own.Version.ToString(CultureInfo.InvariantCulture)));
            return;
        }
        if (_choosing is { } chosen) { ChooseForm(page, chosen); return; }

        MediaPages.Head(page, "favorites.title", Path, kind, _texts, k => _titles.AniList?.Status is null ? (_query with { Kind = k, Number = 1 }).Href : Address(k));
        if (_titles.IsOff) { page.Add(new EmptyState("heart", "favorites.off", "favorites.off_text")); return; }
        var pages = _titles.Total is { } total ? _query.Pages(total) : null;
        AddActions(page, own, pages);

        // the person's collections are the tabs of the bar; a new one is an action of the page
        var linked = _titles.AniList;
        var status = linked?.Status;
        NavLink[] lists = _titles.Collections is { Count: > 0 } || linked is not null
            ? [new NavLink(Of(null).Href, "favorites.all", shown is null && status is null), .. (_titles.Collections ?? []).Select(x => new NavLink(Of(x.Id.ToString(CultureInfo.InvariantCulture)).Href, "favorites.lists", x.Id == shown?.Id) { Text = x.Name }),
                .. linked?.Tabs(_texts, status) ?? []] : [];
        page.Add(new MediaListBar(_query.Path, "favorites.lists", lists)
        {
            // an AniList list has no search, filter or order: a search leads back to the favourites
            Query = _query.Search.Length > 0 && status is null ? _query.Search : null, Keep = [.. _query.Keep.Where(x => status is null || x.Name != AniListFavorites.Field)],
            FilterHref = status is null ? FilterSheet.Opener(SheetId) : null, FilterCount = _query.Filter.Count,
            SortFields = status is null ? [.. MediaListQuery.SortFields.Select(f => new MediaSortField("mylibrary.sort." + f.Word, _query.SortHref(f.Sort), f.Sort == _query.Sort))] : [],
            View = new MediaView(_query.List ? MediaViewMode.List : MediaViewMode.Tiles, _query.Size, _query.ViewHref(false), _query.ViewHref(true)) { SaveTo = MediaSizePage.Path },
        });
        if (status is not null)
        {
            linked!.Show(page, _query, _texts, _titles.FirstLanguage, _titles.SecondLanguage);
            return;
        }
        var choices = _titles.Choices;
        page.Add(new FilterSheet(SheetId, "mediafilter.title", _query.Path)
        {
            Keep = _query.SheetKeep, ResetHref = _query.FilterHref(_query.Filter.Cleared),
            Sections = _query.Filter.Sections(_texts, GenreWords.Order(_texts, choices.Genres), choices.AudioLanguages, choices.SubtitleLanguages, [_titles.FirstLanguage, _titles.SecondLanguage], _year, _query.FilterHref),
        });
        var chips = _query.Filter.Chips(_texts, _query.FilterHref);
        if (chips.Length > 0) page.Add(new Chips("mediafilter.set", chips));

        var titles = _titles.Items;
        if (titles.Count == 0)
        {
            page.Add(_query.Filter.Count > 0 || _query.Search.Length > 0
                ? new EmptyState("heart", "favorites.no_match", "favorites.no_match_text", _query.ResetHref, "favorites.filter.reset", Ic.Refresh)
                : shown is not null
                ? new EmptyState(Ic.Folder, "favorites.collection.empty", "favorites.collection.empty_text", Address(kind), "favorites.collection.to_all", "heart")
                : new EmptyState("heart", "favorites.empty", "favorites.empty_text", "/discover", "favorites.discover", Ic.Search));
            return;
        }
        IComponent list = _query.List
            ? new MediaItemList(_titles.Rows(_texts, _query, _selecting)) { ListId = FavoritesRows.ListId, Size = _query.Size, EagerFirst = MediaListQuery.FirstSeen }
            : new MediaRow(_titles.Cards(_texts, _query, _selecting)) { Wrap = true, ListId = FavoritesRows.ListId, Size = _query.Size, EagerFirst = MediaListQuery.FirstSeen };
        var next = _query.Next(titles.Count, FavoritesRows.Route, FavoritesRows.ListId);
        if (_selecting)
            // without a script there is no selection bar: then the form has the buttons itself; the next titles come into the same form
            page.Add(new Base.Ui.Form(_query.Href, list, next, new El(Tag.Noscript, [.. Steps(null, shown is not null)])) { Id = FormId, Layout = "" });
        else page.Add(list).Add(next).Add(FavoriteHearts.Script);
        if (pages is not null) page.Add(pages);
    }

    // the page's actions stand in the pill of a computer and in the phone's bar, never loose in the content; while selecting the pill counts the ticked titles
    private void AddActions(PageBody page, CollectionV1? own, ListPages? pages)
    {
        var actions = new List<IComponent>();
        if (_selecting) actions.Add(new LinkButton(Selecting(_query, false).Href, "favorites.select.done", ButtonKind.Quiet) { IconName = Ic.X });
        else
        {
            if (_titles.Items.Count > 0 && _titles.Shown is not { IsSmart: true }) actions.Add(new LinkButton(Selecting(_query, true).Href, "favorites.select", ButtonKind.Quiet) { IconName = Ic.Check });
            if (_titles.Collections is not null) actions.Add(new LinkButton(Of(New).Href, "favorites.collection.new", ButtonKind.Quiet) { IconName = Ic.Plus });
            if (own is not null)
            {
                actions.Add(new LinkButton(Address(_query.Kind, own.Id) + "&rename=1", "favorites.collection.rename", ButtonKind.Quiet) { IconName = Ic.Edit });
                actions.Add(new LinkButton(FavoriteCollectionDeletePage.Door(own.Id), "favorites.collection.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
            }
        }
        if (pages is { IsNeeded: true } && _titles.Items.Count > 0) actions.Add(pages.Action);
        if (actions.Count > 0)
            page.Add(new ActionBar(null, null, [.. actions])
            {
                Pill = true, SelectionForm = _selecting ? FormId : null, SelectionActions = _selecting ? [.. Steps(FormId, _titles.Shown is not null)] : null,
            });
    }

    // the steps on the ticked titles; in a collection the title only leaves the collection and stays a favourite, so no heart there
    private IEnumerable<IComponent> Steps(string? form, bool inCollection)
    {
        if (_titles.Collections is not null) yield return new Button("favorites.select.to_collection", ButtonKind.Tonal) { IconName = Ic.Folder, FormId = form, Name = "do", Value = "set" };
        yield return new Button("favorites.select.remove", ButtonKind.Danger) { IconName = inCollection ? Ic.Minus : "heart", FormId = form, Name = "do", Value = "remove" };
    }

    private void NameForm(PageBody page, string titleKey, string step, string action, string button, string start, string cancel, params (string Name, string Value)[] fields) =>
        page.Title(titleKey).Back(cancel).Place(LibraryKind.PlaceOf(Path, _query.Kind)).Layout("narrow stack").Add(new Base.Ui.Form(action, [new HiddenField("do", step), .. fields.Select(x => (IComponent)new HiddenField(x.Name, x.Value)),
            new FormControl("name", "favorites.collection.name", Form, maxLength: 200, start: start).Required(),
            new Button(button, ButtonKind.Primary), new LinkButton(cancel, "common.cancel", ButtonKind.Quiet)]) { Id = "fav-name" });

    // one of the person's collections, or the name of a new one
    private void ChooseForm(PageBody page, long[] chosen)
    {
        var form = Selecting(_query, true).Href;
        Choice[] targets = [.. (_titles.Collections ?? []).Where(x => !x.IsSmart && x.Id != _titles.Shown?.Id).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name))];
        var parts = new List<IComponent> { new HiddenField("do", "add") };
        parts.AddRange(chosen.Select(x => new HiddenField("id", x.ToString(CultureInfo.InvariantCulture))));
        if (targets.Length > 0) parts.Add(new FormSelect("collection", "favorites.collection.pick", Form, targets) { Dropdown = true });
        var name = new FormControl("name", targets.Length > 0 ? "favorites.collection.or_new" : "favorites.collection.name", Form, maxLength: 200);
        parts.Add(targets.Length > 0 ? name.Hint("favorites.collection.or_new_hint") : name.Required());
        parts.Add(new Button("favorites.collection.add", ButtonKind.Primary));
        parts.Add(new LinkButton(form, "common.cancel", ButtonKind.Quiet));
        page.Title("favorites.select.to_collection").Back(form).Place(LibraryKind.PlaceOf(Path, _query.Kind)).Layout("narrow stack").Add(new Base.Ui.Form(form, [.. parts]) { Id = "fav-choose" });
    }
}

/// <summary>The favourites of every medium in one mixed grid.</summary>
[Page(Path, Permissions.Session, MaxBody = 16384), Budget(Calls = 12, Trips = 34, Kb = 300)]
public sealed class FavoritesPage(BaseSessionBridge bridge, FavoriteReads reads, CreateCollectionV1 create, UpdateCollectionV1 update, AddCollectionWorkV1 add, RemoveCollectionWorkV1 remove, UpdateWatchlistV1 watchlist, IMemoryCache undo, TextCatalog catalog)
    : FavoritesPageBase(bridge, reads, create, update, add, remove, watchlist, undo, catalog);

/// <summary>The favourites of one medium (<c>/favorites/filme</c>, <c>/favorites/anime</c>; see <see cref="LibraryKind"/>).</summary>
[Page(Path + "/{kind}", Permissions.Session, MaxBody = 16384), Budget(Calls = 12, Trips = 34, Kb = 300)]
public sealed class FavoritesKindPage(BaseSessionBridge bridge, FavoriteReads reads, CreateCollectionV1 create, UpdateCollectionV1 update, AddCollectionWorkV1 add, RemoveCollectionWorkV1 remove, UpdateWatchlistV1 watchlist, IMemoryCache undo, TextCatalog catalog)
    : FavoritesPageBase(bridge, reads, create, update, add, remove, watchlist, undo, catalog);

/// <summary>The next titles of the favourites or of a collection for base's Pager: one list with the entries (with their check boxes in the select mode) and, while more may come, the next pager.</summary>
[Part(Route, Permissions.Session), Budget(Calls = 6, Trips = 20, Kb = 250)]
public sealed class FavoritesRows(FavoriteReads reads, TextCatalog catalog) : Part
{
    public const string Route = "/favorites-rows";
    public const string ListId = "favorite-titles";

    private MediaListQuery _query = null!;
    private FavoriteTitles _titles = FavoriteTitles.Off;
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _query = FavoriteReads.Query(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), MediaView.SizeOf(c));
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        var (titles, failed) = await reads.ReadAsync(c, _query, whole: false);
        if (titles is null) c.Fail(failed!); else _titles = titles;
    }

    public override IComponent Define() =>
        new El(Tag.Ul, [.. _titles.Entries(_texts, _query, FavoritesPageBase.Word(_query, "sel") == "1" && _titles.Shown is not { IsSmart: true }), _query.Next(_titles.Items.Count, Route, ListId)]).Class(_query.List ? "media-items" : "media-list");
}

/// <summary>
/// The post door of the heart: puts a title into the person's favourites or takes it out (<c>liked</c> of the form, else of the query, which is how the undo of the toast posts), then back to the page it came from (<c>back</c>, a path of this server, else
/// <see cref="FavoritesPageBase.Path"/>) with "Removed from favourites" and an undo, or "Added to favourites"; without a toast for the script of <see cref="FavoriteHearts"/> (<c>quiet=1</c>).
/// </summary>
[Page(Start + "{id}", Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Trips = 4)]
public sealed class FavoriteHeartPage(BaseSessionBridge bridge, UpdateWatchlistV1 update) : JularrPostPage(bridge)
{
    public const string Start = FavoritesPageBase.Path + "/heart/";

    // a hint's link stays under 400 characters in all (the cookie), so a long address is dropped for the list
    private const int MaxBack = 200;

    public static string Door(long id) => Start + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Where the person goes back to: a path of this server, else the favourites.</summary>
    public static string Back(string? back) => RequestChecks.LocalOrNull(back) is { Length: <= MaxBack } local ? local : FavoritesPageBase.Path;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (Id(c) is not { } id) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        // the undo of the toast posts no fields (a field not sent is empty): then both come from the address
        string Sent(string name) => form.Get(name) is { Length: > 0 } value ? value : c.Query(name) ?? "";
        var liked = Sent(MediaHeart.Field) == "true";
        var back = Back(Sent("back"));
        return await Posting(c, async () =>
        {
            try { await update.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), new UpdateWatchlistDataV1(liked), c.Ct); }
            catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
            catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
            // the script of the hearts shows the new state itself: no toast is kept for the next page
            if (form.Get("quiet") == "1") return PageResult.Redirect(back);
            if (liked) return PageResult.Redirect(back, "favorites.added");
            return PageResult.Redirect(back, "favorites.removed", null, new HintAction(Door(id) + "?liked=true&back=" + Uri.EscapeDataString(back), "favorites.undo", Post: true));
        });
    }
}

/// <summary>
/// The undo of taking several titles out at once (their ids do not fit into the toast's cookie, so they are kept in memory for ten minutes under a token of the person): a post puts them back into the favourites or the collection and leads to the list they came from.
/// A token that is gone, foreign or used says so and changes nothing.
/// </summary>
[Page(Start + "{token}", Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Trips = 4)]
public sealed class FavoriteUndoPage(BaseSessionBridge bridge, UpdateWatchlistV1 watchlist, AddCollectionWorkV1 addWork, IMemoryCache undo) : JularrPostPage(bridge)
{
    private const string Start = FavoritesPageBase.Path + "/undo/";

    /// <summary>What was taken out: from a collection, or (null) from the favourites, and the list the person was on.</summary>
    internal sealed record Taken(long? Collection, long[] Ids, string Back);

    private static string Key(Guid user, string token) => "favorites.undo." + user.ToString("N") + "." + token;

    internal static HintAction Keep(IMemoryCache undo, Guid user, Taken taken)
    {
        var token = Guid.NewGuid().ToString("N");
        undo.Set(Key(user, token), taken, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10), Size = 1 });
        return new HintAction(Start + token, "favorites.undo", Post: true);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var key = Key(c.Caller!.UserId, c.Route("token") ?? "");
        if (!undo.TryGetValue<Taken>(key, out var taken) || taken is null) return PageResult.Redirect(FavoritesPageBase.Path, "favorites.undo_late");
        undo.Remove(key);
        return await Posting(c, async () =>
        {
            try
            {
                // the last of the list first, so the titles come back in the order they had
                foreach (var id in taken.Ids.Reverse())
                {
                    if (taken.Collection is { } from) await addWork.ExecuteAsync<UpdateResult>(new CollectionWorkParametersV1(from, id), default(NoData), c.Ct);
                    else await watchlist.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), new UpdateWatchlistDataV1(true), c.Ct);
                }
            }
            catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
            catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
            catch (KeyNotFoundException) { return PageResult.Redirect(FavoritesPageBase.Path, "favorites.undo_late"); }     // the collection is gone
            return PageResult.Redirect(taken.Back, "favorites.undone");
        });
    }
}

/// <summary>The question before a collection is deleted (its titles stay favourites), then the delete itself. A smart, foreign or unknown collection is 404.</summary>
[Page(FavoritesPageBase.Path + "/collections/{id}/delete", Permissions.Session, MaxBody = 1024), Budget(Trips = 4)]
public sealed class FavoriteCollectionDeletePage(BaseSessionBridge bridge, ReadCollectionsV1 read, DeleteCollectionV1 delete) : JularrPage(bridge)
{
    private CollectionV1? _collection;

    public static string Door(long id) => FavoritesPageBase.Path + "/collections/" + id.ToString(CultureInfo.InvariantCulture) + "/delete";

    public override async ValueTask Load(PageContext c)
    {
        if (await Find(c) is { } failed) c.Fail(failed);
    }

    private async Task<Error?> Find(PageContext c)
    {
        await using var scope = await Bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Error.Forbidden("no_account");
        try
        {
            if (long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                _collection = (await read.ExecuteAsync<BaseDataList<CollectionV1>>(new CollectionsParametersV1(), c.Ct)).FirstOrDefault(x => x.Id == id && !x.IsSmart);
        }
        catch (SecurityException) { return Error.Forbidden("module_off", "Collections are off."); }
        return _collection is null ? Error.NotFound("collection_not_found", "No such collection.") : null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (await Find(c) is { } failed) return PageResult.Fail(failed);
        return await Posting(c, async () =>
        {
            try { await delete.ExecuteAsync<UpdateResult>(new CollectionParametersV1(_collection!.Id), default(NoData), c.Ct); }
            catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("collection_not_found", "No such collection.")); }
            return PageResult.Onward(FavoritesPageBase.Path, "favorites.collection.deleted");      // the page the person came from was the collection; it is gone, and the favourites are the place above it
        });
    }

    public override void Define(PageBody page)
    {
        var back = FavoritesPageBase.Address(null, _collection!.Id);
        page.Title("favorites.collection.delete").Back(back);
        page.Add(new Confirm("favorites.collection.delete", "favorites.collection.delete_text", "name", _collection.Name, "favorites.collection.delete", Door(_collection.Id), back) { IconName = Ic.Trash });
    }
}
