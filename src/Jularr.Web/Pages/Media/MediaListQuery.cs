using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Web.Pages;

/// <summary>
/// What the address of a list of media asks for: the medium (<see cref="Kind"/> null is every medium mixed), search, sort, view, page, filter and the fields of the page's own it keeps (<see cref="Extra"/>).
/// Every address it writes keeps the rest; a change of search, sort, view or filter starts at the first page.
/// </summary>
public sealed record MediaListQuery(string BasePath, LibraryKind? Kind, string Search, LibrarySortType Sort, bool List, int Size, int Number, MediaFilter Filter)
{
    public const int PageSize = 50;

    /// <summary>The sizes a person may choose where a page offers it (<see cref="Per"/>).</summary>
    public static readonly int[] PageSizes = [25, PageSize, 100];

    /// <summary>How many pictures at the top of a list are fetched at once; the others when they come into view.</summary>
    public const int FirstSeen = 8;

    // the service refuses an offset above PageRequest.MaximumOffset
    private static int LastNumber(int per) => (int)(Jularr.Backend.Data.PageRequest.MaximumOffset / per);

    private static readonly (LibrarySortType Sort, string Word)[] Sorts =
        [(LibrarySortType.RecentlyAdded, "added"), (LibrarySortType.Title, "title"), (LibrarySortType.Year, "year"), (LibrarySortType.Progress, "progress")];

    public (string Name, string Value)[] Extra { get; init; } = [];

    /// <summary>How many titles come at once: <see cref="PageSize"/>, or what the address asks for (<c>per</c>, one of <see cref="PageSizes"/>) on a page that offers it.</summary>
    public int Per { get; init; } = PageSize;

    /// <param name="keep">The names of the page's own fields that every address keeps.</param>
    /// <param name="sizes">The page lets the person choose how many titles come at once (<see cref="Per"/>).</param>
    /// <param name="size">The size of the cards and rows (<see cref="MediaSizes"/>); it is not part of an address.</param>
    public static MediaListQuery Read(PageContext c, string basePath, LibraryKind? kind, MediaFilterParts parts, int size, bool hereIsDefault = false, bool sizes = false, params string[] keep)
    {
        var per = sizes && c.QueryInt("per") is { } asked && PageSizes.Contains(asked) ? asked : PageSize;
        var search = new string([.. (c.Query("q") ?? "").Where(ch => !char.IsControl(ch))]).Trim();
        var sort = Sorts.FirstOrDefault(x => x.Word == c.Query("sort")).Sort;
        return new(basePath, kind, search.Length > 200 ? search[..200] : search, sort == default ? LibrarySortType.RecentlyAdded : sort,
            c.Query("view") == "liste", size, Math.Clamp(c.QueryInt("p") ?? 1, 1, LastNumber(per)), MediaFilter.Read(c, parts, hereIsDefault))
        {
            Per = per, Extra = [.. keep.SelectMany(name => c.QueryAll(name).Select(value => (name, value)))],
        };
    }

    public string Path => Kind is null ? BasePath : BasePath + "/" + Kind.Key;

    public bool HasNext(int count) => count == Per && Number < LastNumber(Per);

    private IEnumerable<(string Name, string Value)> Pairs(bool search = true, bool filter = true)
    {
        foreach (var pair in Extra) yield return pair;
        if (Sort != LibrarySortType.RecentlyAdded) yield return ("sort", Sorts.First(x => x.Sort == Sort).Word);
        if (List) yield return ("view", "liste");
        if (Per != PageSize) yield return ("per", Per.ToString(CultureInfo.InvariantCulture));
        if (search && Search.Length > 0) yield return ("q", Search);
        if (filter) foreach (var pair in Filter.Pairs()) yield return pair;
    }

    /// <summary>The hidden fields of the bar's form: the search field sends its own.</summary>
    public (string Name, string Value)[] Keep => [.. Pairs(search: false)];

    /// <summary>The hidden fields of the filter sheet's form: everything but the filter it sends itself.</summary>
    public (string Name, string Value)[] SheetKeep => [.. Pairs(filter: false)];

    private static string Join(string path, IEnumerable<(string Name, string Value)> pairs)
    {
        var query = string.Join('&', pairs.Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value)));
        return query.Length == 0 ? path : path + "?" + query;
    }

    public string Href => Join(Path, Pairs());

    /// <summary>This page of the list, for a door that leads back to it.</summary>
    public string Here => Number > 1 ? Join(Path, Paged(Number)) : Href;

    /// <summary>The same list without search and filter.</summary>
    public string ResetHref => (this with { Search = "", Filter = Filter.Cleared, Number = 1 }).Href;

    public string FilterHref(MediaFilter filter) => (this with { Filter = filter, Number = 1 }).Href;

    public string SortHref(LibrarySortType sort) => (this with { Sort = sort, Number = 1 }).Href;

    public string ViewHref(bool list) => (this with { List = list, Number = 1 }).Href;

    public static IEnumerable<(LibrarySortType Sort, string Word)> SortFields => Sorts;

    /// <summary>"Page 2 of 4" and its sheet for a list of <paramref name="total"/> titles.</summary>
    public ListPages Pages(int total) => new(Number, Per, total, (page, per) => (this with { Number = page, Per = per }).Here) { Sizes = PageSizes, PageField = "p", Path = Path, Keep = [.. Pairs()] };

    private IEnumerable<(string, string)> Paged(int number) => Pairs().Append(("p", number.ToString(CultureInfo.InvariantCulture)));

    /// <summary>The next titles: the page's own address (without script) and the part at <paramref name="route"/> that adds them to the list <paramref name="listId"/> in place; the part gets the medium as <c>kind</c>.</summary>
    public Pager Next(int count, string route, string listId) => new(HasNext(count) ? Join(Path, Paged(Number + 1)) : null)
    {
        Part = HasNext(count) ? Join(route, Kind is null ? Paged(Number + 1) : Paged(Number + 1).Prepend(("kind", Kind.Key))) : null,
        Into = listId,
    };
}
