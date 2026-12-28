using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Microsoft.AspNetCore.Http;

namespace Jularr.Web.Pages;

/// <summary>The cards of titles on a title's or a person's page: exactly the library's (<see cref="MediaCards.Card(LibraryItemV1, TextSet, bool, string, LanguageFlag[], MediaHeart, bool?, int?, string)"/>), with its heart, its tag, the kind's icon, the person's own flags and the key on the cover.</summary>
internal static class TitleShelf
{
    public static MediaCard Card(LibraryItemV1 x, TextSet texts, ReadProfileResultV1? profile, string back) =>
        MediaCards.Card(x, texts, true, MediaCards.DetailsHref(x.Id), MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, profile?.FirstContentLanguage, profile?.SecondContentLanguage), FavoriteHearts.Of(x, back), back: back);

    public static MediaItem Row(LibraryItemV1 x, TextSet texts, ReadProfileResultV1? profile, string back) =>
        MediaCards.Item(x, texts, true, MediaCards.DetailsHref(x.Id), MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, profile?.FirstContentLanguage, profile?.SecondContentLanguage), FavoriteHearts.Of(x, back),
            genres: x is DiscoverStoredItemV1 stored ? GenreWords.Of(stored.GenreIds) : null, back: back);

    /// <summary>The profile whose languages the flags show; null when there is none or no right to it.</summary>
    public static async Task<ReadProfileResultV1?> ProfileAsync(ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, CancellationToken ct)
    {
        try
        {
            return (await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: ct)).ProfileId is { } id ? await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), ct) : null;
        }
        catch (SecurityException) { return null; }
    }
}

/// <summary>
/// The titles like this one, a part of its own that base writes with the page (Deferred, decision 878): what the title's catalog recommends, else the most popular stored titles of the same kind and first genre, filled up with the most popular of the kind when those are few. The recommended ones are read again from the stored titles,
/// so every card says the same as in the library. A title with none of either says so.
/// </summary>
[Part(Route + "{id}", Base.Service.Permissions.Session), Budget(Calls = 8, Trips = 32, Kb = 120)]
public sealed class TitleSimilar(BaseSessionBridge bridge, IHttpContextAccessor request, ReadWorkV1 read, ReadWorkRecommendationsV1 readRecommended, ReadDiscoverStoredV1 readStored, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, TextCatalog catalog) : Part
{
    public const string Route = "/title-similar/";
    private const int Most = 40, Few = 14;

    private readonly List<LibraryItemV1> _titles = [];
    private ReadProfileResultV1? _profile;
    private TextSet _texts = TextSet.Empty;
    private string _back = "/";
    private int _size;
    private bool _list;
    private string _look = "a";

    /// <summary>The draft of the list that is shown, until one is chosen.</summary>
    public static string LookOf(string? asked) => asked is "b" or "c" ? asked : "a";
    public static string LookQuery(string look) => look == "a" ? "" : "&art=" + look;

    public static string AddressOf(long id) => Route + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The tab: the grid or the list, written with the page.</summary>
    public static Deferred Of(long id, bool list = false, string look = "a") => new(AddressOf(id) + (list ? "?view=list" + LookQuery(look) : ""), 560, 520) { Uses = ["c/MediaBack.js", "c/MediaRow.js", "c/MediaHeart.css"] };

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        _list = c.Query("view") == "list";
        _look = LookOf(c.Query("art"));
        _back = TitlePage.AddressOf(id) + "?tab=" + TitleBody.Similar + (_list ? "&view=list" + LookQuery(_look) : "");
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _size = await MediaSizes.OfAsync(c);      // as the person set the covers on Discover
        // written into the page, c.Request is base's own copy of the request; the services read the caller of the one that came in, so the session is entered there
        await using var scope = await bridge.EnterAsync(request.HttpContext ?? c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var title = new WorkParametersV1(id);
        try
        {
            var work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            if (DiscoverQuery.ScopeOf(work.MediaTypeId, work.MediaSubtypeId) is { } scopeName)
            {
                async Task<IReadOnlyList<DiscoverStoredItemV1>> Stored(ReadDiscoverStoredDataV1 asked) => (await readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(asked, c.Ct)).Items;
                try
                {
                    var ids = (await readRecommended.ExecuteAsync<BaseDataList<DiscoverItemV1>>(title, default(NoData), c.Ct)).Select(x => x.WorkId).Where(x => x > 0 && x != id).Distinct().Take(Most).ToArray();
                    if (ids.Length > 0) _titles.AddRange((await Stored(new ReadDiscoverStoredDataV1([scopeName], includeDetails: true, workIds: ids))).OrderBy(x => Array.IndexOf(ids, x.Id)));
                }
                // its catalog is not set up or does not answer: the stored titles do
                catch (Exception e) when (e is ServiceUnavailableException or DataValidationException) { }
                var seen = _titles.Select(x => x.Id).Append(id).ToHashSet();
                async Task Fill(ReadDiscoverStoredDataV1 asked) { foreach (var x in await Stored(asked)) if (_titles.Count < Most && seen.Add(x.Id)) _titles.Add(x); }
                var genres = GenreWords.Parse((work.Genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(word => !GenreWords.IsAdult(word)));
                if (_titles.Count < Few && genres.Length > 0) await Fill(new ReadDiscoverStoredDataV1([scopeName], genreIds: [genres[0]], discoverSortId: DiscoverSort.Popularity, includeDetails: true));
                if (_titles.Count < Few) await Fill(new ReadDiscoverStoredDataV1([scopeName], discoverSortId: DiscoverSort.Popularity, includeDetails: true));
            }
            if (_titles.Count > 0) _profile = await TitleShelf.ProfileAsync(authentication, readProfile, c.Ct);
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override IComponent Define() => _titles.Count == 0 ? new EmptyState(Ic.Spark, "title.similar_none") { Compact = true }
        : _list ? new El(Tag.Div, new MediaItemList([.. _titles.Select(x => TitleShelf.Row(x, _texts, _profile, _back))]) { Size = _size, EagerFirst = 8 }).Class("rows-look rows-" + _look)
        : new MediaRow([.. _titles.Select(x => TitleShelf.Card(x, _texts, _profile, _back))]) { Wrap = true, Size = _size, EagerFirst = 8 };
}
