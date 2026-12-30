using System.Globalization;
using System.Security;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Service.User.AniList.V1;
using Jularr.Backend.Service.User.Discover.V1;

namespace Jularr.Web.Pages;

/// <summary>Reads the lists of the person's own AniList account for the favourites.</summary>
public sealed class AniListFavorites(ReadAniListConnectionV1 connection, ReadAniListListsV1 counts, ReadAniListEntriesV1 entries, ReadDiscoverStoredV1 stored)
{
    /// <summary>The word of the address that shows one list.</summary>
    public const string Field = "anilist";

    private const int PageSize = 48;

    // as AniList names them; "watching again" stands only while it holds something
    private static readonly string[] Statuses = ["CURRENT", "PLANNING", "COMPLETED", "PAUSED", "DROPPED", "REPEATING"];

    public static bool IsStatus(string word) => Statuses.Contains(word);

    /// <summary>The counts and, with a status, one page of its entries; null without a connected account, the module or the right.</summary>
    public async Task<AniListShelf?> ReadAsync(string? status, int number, CancellationToken ct)
    {
        try
        {
            if (!(await connection.ExecuteAsync<AniListConnectionV1>(new AniListParametersV1(), ct)).IsConnected) return null;
            var counted = (await counts.ExecuteAsync<BaseDataList<AniListStatusCountV1>>(new AniListParametersV1(), ct)).ToDictionary(x => x.Status, x => x.Count);
            var shelf = new AniListShelf([.. Statuses.Where(x => x != "REPEATING" || counted.ContainsKey(x) || status == x).Select(x => (x, counted.GetValueOrDefault(x)))], status);
            if (status is null) return shelf;
            var page = (await entries.ExecuteAsync<Jularr.Backend.Data.PageResult<AniListEntryV1>>(new AniListEntriesParametersV1(status, number, PageSize), ct)).Items;
            var ids = page.Select(x => x.WorkId).OfType<long>().Distinct().ToArray();
            var titles = ids.Length == 0 ? [] : (await stored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(new ReadDiscoverStoredDataV1(includeDetails: true, workIds: ids), ct)).Items.ToDictionary(x => x.Id);
            return shelf with { Entries = [.. page.Select(x => (x, (LibraryItemV1?)(x.WorkId is { } work ? titles.GetValueOrDefault(work) : null)))], HasNext = page.Count == PageSize };
        }
        catch (SecurityException) { return null; }
    }
}

/// <summary>What stands of an AniList account on the favourites: how many in each list, and the shown list's entries with the title the library knows them as.</summary>
public sealed record AniListShelf((string Status, int Count)[] Counts, string? Status)
{
    private const string ListId = "anilist-titles";

    public IReadOnlyList<(AniListEntryV1 Entry, LibraryItemV1? Title)> Entries { get; init; } = [];
    public bool HasNext { get; init; }

    public IEnumerable<NavLink> Tabs(TextSet texts, string? current) => Counts.Select(x => new NavLink(FavoritesPageBase.Path + "?" + AniListFavorites.Field + "=" + x.Status, "favorites.lists", x.Status == current)
    {
        Text = MediaCards.Plain(texts, "favorites.anilist." + x.Status.ToLowerInvariant()) + " (" + x.Count.ToString(CultureInfo.InvariantCulture) + ")",
    });

    /// <summary>The entries as the cards of every list; one that is not in the library says so and leads to where it is added.</summary>
    public void Show(PageBody page, MediaListQuery query, TextSet texts, string? first, string? second)
    {
        if (Entries.Count == 0 && query.Number == 1)
        {
            page.Add(new EmptyState("heart", "favorites.anilist.empty", "favorites.anilist.empty-text"));
            return;
        }
        var missing = MediaCards.Plain(texts, "favorites.anilist.not-here");
        LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, first, second);
        // a title the library does not know is searched on Discover, where it is added
        string Href(AniListEntryV1 x) => x.WorkId is { } work ? MediaCards.DetailsHref(work) : DiscoverQuery.Route + (x.IsManga ? "/manga" : "/anime") + "?q=" + Uri.EscapeDataString(x.Title);
        string Kind(AniListEntryV1 x) => MediaCards.Plain(texts, "works.kind." + (x.IsManga ? "manga" : "anime"));
        string? When(AniListEntryV1 x) => x.IsInLibrary ? null : missing;

        if (query.List)
            page.Add(new MediaItemList([.. Entries.Select(e => e.Title is { } title
                ? MediaCards.Item(title, texts, true, MediaCards.DetailsHref(title.Id), Flags(title), FavoriteHearts.Of(title, query.Here), back: query.Here, when: When(e.Entry))
                : new MediaItem(e.Entry.Title, Href(e.Entry)) { Image = MediaCards.Image(e.Entry.CoverUrl, MediaCards.PosterWidth), Kind = Kind(e.Entry), When = When(e.Entry) })]) { ListId = ListId, Size = query.Size, EagerFirst = MediaListQuery.FirstSeen });
        else
            page.Add(new MediaRow([.. Entries.Select(e => e.Title is { } title
                ? MediaCards.Card(title, texts, true, MediaCards.DetailsHref(title.Id), Flags(title), FavoriteHearts.Of(title, query.Here), back: query.Here, when: When(e.Entry))
                : new MediaCard(e.Entry.Title, Href(e.Entry)) { Image = MediaCards.Image(e.Entry.CoverUrl, MediaCards.PosterWidth), Kind = Kind(e.Entry), KindAsIcon = true, KindIcon = MediaCards.KindIcon(e.Entry.IsManga ? MediaType.Book : MediaType.Series, e.Entry.IsManga ? MediaSubtype.Manga : MediaSubtype.Anime), When = When(e.Entry) })]) { Wrap = true, ListId = ListId, Size = query.Size, EagerFirst = MediaListQuery.FirstSeen });
        page.Add(new Pager(HasNext ? (query with { Number = query.Number + 1 }).Here : null) { Into = ListId });
        page.Add(FavoriteHearts.Script);
    }
}
