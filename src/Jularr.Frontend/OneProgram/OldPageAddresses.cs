using System.Globalization;
using System.Security;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Web.Pages;

namespace Jularr.Frontend.OneProgram;

// The addresses of the old pages a person used lead to the new ones: a bookmark, a link in an old notice or e-mail, an app that was not updated. Only a
// read (GET, HEAD) that names no handler: what old pages and programs still read and post by a handler stays where it is. The answer is a permanent
// redirect that a browser asks again, so going back to the version before cannot end in a remembered loop.
public static class OldPageAddresses
{
    // Every old address with its new one; "{id}" is a number. What is not here keeps its old page: /Devices/Link, /Account/Sessions and
    // /Game/Files/{file} have no new one. /Player/{id} is not here because its new address depends on the file (PlayerAsync).
    private static readonly (string Old, Func<long, IQueryCollection, string?> New)[] Table =
    [
        ("/", Discover),
        ("/Discover", Discover),
        ("/Discover/Feed", (_, _) => "/discover"),
        ("/Library", Library),
        ("/Details/{id}", Details),
        ("/People/{id}", (id, _) => "/person/" + Number(id)),
        ("/Franchise/{id}", (id, _) => SeriesPage.AddressOf(id)),
        ("/Read/{id}", Read),
        ("/Game/{id}", (id, _) => "/play/" + Number(id)),
        ("/Games/Files", (_, q) => With("/games/files", ("page", Page(q, "pageNumber")))),
        ("/Requests", Requests),
        ("/Favorites", Favorites),
        ("/Watchlist", Favorites),
        ("/Collections", (_, _) => "/favorites"),
        ("/Collections/{id}", (id, _) => "/favorites?list=" + Number(id)),
        ("/Calendar", Calendar),
        ("/Statistics", (_, q) => With("/statistics", ("days", First(q, "days")))),
        ("/Settings", (_, _) => "/account"),
        ("/Notifications", (_, _) => "/notifications"),
        ("/Companion", (_, _) => "/settings/remote"),
        ("/Devices/Pair", (_, q) => With("/settings/devices", ("code", First(q, "code")))),
        ("/Account/Logout", (_, _) => "/account")
    ];

    // The media types as the old pages named them, and the word of the new addresses.
    private static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["movies"] = "filme", ["series"] = "serien", ["anime"] = "anime", ["manga"] = "manga", ["lightnovels"] = "lightnovels", ["books"] = "buecher", ["music"] = "musik", ["games"] = "spiele"
    };

    private static bool IsRead(HttpRequest request) => (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) && !request.Query.ContainsKey("handler");

    // Whether a read asks for an old address of the table, written as the old pages wrote it (with a capital, or "/"). Routing ignores letter case, so
    // "/Library" also matches the new "/library": such a request must not leave for base's pages before it is led on.
    public static bool Leads(HttpRequest request)
    {
        var path = request.Path.Value ?? "";
        return IsRead(request) && (path == "/" || path.Any(char.IsUpper)) && Target(path, request.Query) is { } target && !string.Equals(target.Split('?')[0], path, StringComparison.Ordinal);
    }

    public static void UseOldPageAddresses(this WebApplication app) => app.Use(async (context, next) =>
    {
        var request = context.Request;
        if (IsRead(request)
            && (Target(request.Path.Value ?? "", request.Query) ?? await PlayerAsync(context)) is { } target
            // never to the very address that was asked: should a new page be missing there, the old one answers instead of going round in circles
            && !string.Equals(target.Split('?')[0], request.Path.Value, StringComparison.Ordinal))
        {
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Redirect(request.PathBase + target, permanent: true);
            return;
        }

        await next(context);
    });

    // The new address of an old one; null when it is none of the table.
    public static string? Target(string path, IQueryCollection query)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (old, target) in Table)
        {
            if (Matches(old, parts, out var id))
            {
                return target(id, query);
            }
        }

        return null;
    }

    private static bool Matches(string pattern, string[] path, out long id)
    {
        id = 0;
        var wanted = pattern.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (wanted.Length != path.Length)
        {
            return false;
        }

        for (var i = 0; i < wanted.Length; i++)
        {
            if (wanted[i] == "{id}" ? !long.TryParse(path[i], NumberStyles.None, CultureInfo.InvariantCulture, out id) : !wanted[i].Equals(path[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    // The old player opened any file: a film in the video player, music and audiobooks in the bar, a book in the reader. A visitor is not asked about a
    // file here: the old page sends to the sign-in first and the address is asked again after it.
    private static async Task<string?> PlayerAsync(HttpContext context)
    {
        var parts = (context.Request.Path.Value ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (!Matches("/Player/{id}", parts, out var id) || context.User.Identity?.IsAuthenticated is not true)
        {
            return null;
        }

        var services = context.RequestServices;
        var ct = context.RequestAborted;
        try
        {
            var item = await services.GetRequiredService<ReadPlaybackItemV1>().ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(id), ct);
            switch (item.MediaAssetTypeId)
            {
                case MediaAssetType.Video: return "/watch/" + Number(id);
                case MediaAssetType.Game: return "/play/" + Number(id);
                case MediaAssetType.Ebook or MediaAssetType.Comic: return "/reader/" + Number(id);
            }

            // the big player starts it: a song in the queue of its album, an audiobook by its file
            return With("/listen", ("file", Number(id)), ("t", First(context.Request.Query, "t")));
        }
        // a file that is not there or not this person's: the old page says so
        catch (Exception exception) when (exception is KeyNotFoundException or SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Discover(long id, IQueryCollection query)
    {
        var list = (First(query, "feed") ?? First(query, "view"))?.ToLowerInvariant() switch
        {
            "trending" => "trend",
            "top" or "top100" => "top",
            "new" => "neu",
            _ => null
        };
        var sort = First(query, "sort")?.ToLowerInvariant() switch
        {
            "popularity" => "popular",
            "score" => "rating",
            "released" => "release",
            "title" => "name",
            _ => null
        };
        return With(Of("/discover", query), ("list", list), ("sort", sort), ("have", First(query, "availability") == "local" ? "da" : null), ("q", First(query, "q")), ("p", Page(query, "p")));
    }

    private static string Library(long id, IQueryCollection query)
    {
        var sort = First(query, "sort")?.ToLowerInvariant() switch { "title" => "title", "year" => "year", "progress" => "progress", _ => null };
        var mine = Many(query, "availability").Contains("MyRequests", StringComparer.OrdinalIgnoreCase);
        var progress = First(query, "progress")?.ToLowerInvariant() switch { "notstarted" => "neu", "inprogress" => "angefangen", "finished" => "fertig", _ => null };
        var rating = decimal.TryParse(First(query, "rating"), NumberStyles.Number, CultureInfo.InvariantCulture, out var from) && from is >= 1 and <= 10
            ? Number((int)from)
            : null;
        return With(Of("/library", query),
        [
            ("sort", sort), ("have", mine ? "mine" : null), .. Many(query, "genre").Select(value => ("genre", (string?)value)),
            .. Many(query, "audio").Select(value => ("ton", (string?)value)), .. Many(query, "subtitle").Select(value => ("sub", (string?)value)),
            .. Years(query), ("rmin", rating), ("progress", progress), ("q", First(query, "q")), ("p", Page(query, "p"))
        ]);
    }

    private static string Favorites(long id, IQueryCollection query)
    {
        var progress = First(query, "status")?.ToLowerInvariant() switch { "notstarted" => "neu", "progress" => "angefangen", "finished" => "fertig", _ => null };
        var sort = First(query, "sort")?.ToLowerInvariant() switch { "title" => "title", "year" => "year", "progress" => "progress", _ => null };
        var list = long.TryParse(First(query, "collection"), NumberStyles.None, CultureInfo.InvariantCulture, out var collection) ? Number(collection) : null;
        return With(Of("/favorites", query), [("list", list), ("sort", sort), .. Years(query), ("progress", progress), ("p", Page(query, "p"))]);
    }

    private static string Requests(long id, IQueryCollection query)
    {
        // the new page opens with what is open; what is there and everything are tabs of it
        var list = First(query, "state")?.ToLowerInvariant() switch { "available" => "done", "all" or "problems" or "history" => "all", _ => null };
        return With(Of("/requests", query), ("list", list), ("page", Page(query, "p")));
    }

    private static string Calendar(long id, IQueryCollection query)
    {
        var view = First(query, "view")?.ToLowerInvariant() is "month" or "week" or "day" ? First(query, "view")!.ToLowerInvariant() : null;
        var day = new[] { First(query, "day"), First(query, "date") }
            .FirstOrDefault(value => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
        return With(Of("/calendar", query), ("view", view), ("day", day));
    }

    private static string Details(long id, IQueryCollection query)
    {
        var season = int.TryParse(First(query, "season"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? Number(number) : null;
        var tab = First(query, "tab")?.ToLowerInvariant() switch
        {
            "episodes" or "volumes" => "units",
            "people" => "people",
            "similar" or "related" => "like",
            "anilist" => "anilist",
            null when season is not null => "units",
            _ => null
        };
        return With("/title/" + Number(id), ("tab", tab), ("season", season), ("view", First(query, "view") == "list" ? "list" : null));
    }

    // The original pages of a PDF are still the old reader's, so an address that asks for them stays.
    private static string? Read(long id, IQueryCollection query)
    {
        var view = First(query, "view")?.ToLowerInvariant();
        return view is "original" or "smartpages"
            ? null
            : With("/reader/" + Number(id), ("view", view == "smart" ? view : null), ("s", First(query, "s")), ("p", First(query, "p")), ("pg", First(query, "pg")), ("q", First(query, "q")));
    }

    // The path of a list: one chosen medium is a page of its own, none or several are every medium.
    private static string Of(string path, IQueryCollection query)
    {
        var chosen = Many(query, "type").Where(Kinds.ContainsKey).Select(type => Kinds[type]).Distinct().ToArray();
        return chosen is [var one] ? path + "/" + one : path;
    }

    private static (string, string?)[] Years(IQueryCollection query) => First(query, "year") switch
    {
        "2020" => [("yfrom", "2020")],
        "old" => [("yto", "2019")],
        _ => []
    };

    private static string? First(IQueryCollection query, string name) => query[name] is { Count: > 0 } values && values[0] is { Length: > 0 } value ? value : null;

    // a value that may be repeated or joined by commas
    private static IEnumerable<string> Many(IQueryCollection query, string name) =>
        query[name].SelectMany(value => (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    private static string? Page(IQueryCollection query, string name) =>
        int.TryParse(First(query, name), NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page > 1 ? Number(page) : null;

    private static string Number(long number) => number.ToString(CultureInfo.InvariantCulture);

    private static string With(string path, params (string Name, string? Value)[] parts)
    {
        var query = string.Join('&', parts.Where(part => part.Value is not null).Select(part => part.Name + "=" + Uri.EscapeDataString(part.Value!)));
        return query.Length == 0 ? path : path + "?" + query;
    }
}
