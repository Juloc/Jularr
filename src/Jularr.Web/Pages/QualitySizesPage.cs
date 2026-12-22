using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The Quality sizes tab of Quality profiles (<c>/admin/profiles/sizes</c>): per quality the smallest and largest size a release may have (a <see cref="FormRange"/>) and the size to prefer, as the old page shows them: films and series in
/// megabytes per minute, books in megabytes per volume. The top of the range means no limit. One form, one save for all three media types: every row goes through <see cref="SaveQualityDefinitionsV1"/> (read with
/// <see cref="ReadQualityDefinitionsV1"/>) as the account the base admin maps to (<see cref="BaseSessionBridge"/>); a failed save shows every typed value again with the wrong fields named and saves nothing. How releases are scored is not touched.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 65536), Budget(Trips = 8)]
public sealed class QualitySizesPage(BaseSessionBridge bridge, ReadQualityDefinitionsV1 read, SaveQualityDefinitionsV1 save) : Page
{
    public const string Path = ProfileViews.Sizes;

    // films (also anime films) and series (also anime series) count per minute, books per volume
    private static readonly (MediaType Type, string Name)[] Types = [(MediaType.Movie, "movie"), (MediaType.Series, "series"), (MediaType.Book, "book")];
    private static readonly Dictionary<string, string> BookKinds = new(StringComparer.OrdinalIgnoreCase) { ["Ebook"] = "sizes.book.ebook", ["Illustrated"] = "sizes.book.illustrated", ["Manga"] = "sizes.book.manga" };

    private readonly Dictionary<MediaType, List<QualityDefinitionV1>> _rows = [];
    private bool _off;

    private async Task<List<QualityDefinitionV1>> ReadAsync(MediaType type, CancellationToken ct)
    {
        var rows = await read.ExecuteAsync<BaseDataList<QualityDefinitionV1>>(new QualityDefinitionsParametersV1(type), ct);
        return [.. rows.OrderBy(row => Rank(type, row.Quality)).ThenBy(row => row.Quality, StringComparer.Ordinal)];
    }

    // video qualities best first as the profiles list them; the kinds of books as they come
    private static int Rank(MediaType type, string quality)
    {
        var index = ProfileQualities.For(type, null).ToList().FindIndex(item => item.Equals(quality, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    // the top of a track: a thousand megabytes (Sonarr's), or above the largest size kept
    private static int Limit(IEnumerable<QualityDefinitionV1> rows) =>
        (int)Math.Max(1000m, Math.Ceiling(rows.Select(row => Math.Max(row.MinimumMbPerMinute, Math.Max(row.PreferredMbPerMinute ?? 0, row.MaximumMbPerMinute ?? 0))).DefaultIfEmpty(0).Max()) + 1);

    private static string Name(string type, int index, string part) => type + "-" + index.ToString(CultureInfo.InvariantCulture) + "-" + part;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { foreach (var (type, _) in Types) _rows[type] = await ReadAsync(type, c.Ct); }
        catch (SecurityException) { _off = true; }
    }

    // a number of the post: empty is none, a comma counts as the decimal mark; null with ok false when it is not a number
    private static (decimal? Value, bool Ok) Number(string text)
    {
        text = text.Trim().Replace(',', '.');
        if (text.Length == 0) return (null, true);
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 1_000_000 ? (value, true) : (null, false);
    }

    // a value that shows as the rounded figure of the stored one stays the stored one (the range works in whole numbers)
    private static decimal? Keep(decimal? posted, decimal? stored) => posted is { } p && stored is { } s && p == Math.Round(s) ? s : posted;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var wrong = new Dictionary<string, string>();
        var saves = new List<(MediaType Type, List<QualityDefinitionV1> Rows)>();
        try
        {
            foreach (var (type, key) in Types)
            {
                var current = await ReadAsync(type, c.Ct);
                if (current.Count == 0) continue;
                var limit = Limit(current);
                var books = type == MediaType.Book;
                var rows = new List<QualityDefinitionV1>();
                for (var i = 0; i < current.Count; i++)
                {
                    var old = current[i];
                    if (form.Get(Name(key, i, "q")) != old.Quality || !long.TryParse(form.Get(Name(key, i, "v")), NumberStyles.None, CultureInfo.InvariantCulture, out var version))
                        return PageResult.Again(new Error(ErrorKind.Invalid, "changed", "The sizes changed meanwhile.", TextKey: "sizes.err.changed"));
                    var (min, minOk) = Number(form.Get(Name(key, i, "min")));
                    var (max, maxOk) = Number(form.Get(Name(key, i, "max")));
                    var (preferred, preferredOk) = books ? (old.PreferredMbPerMinute, true) : Number(form.Get(Name(key, i, "pref")));
                    if (!minOk || min is null) { wrong[Name(key, i, "min")] = "invalid"; continue; }
                    if (!maxOk) { wrong[Name(key, i, "max")] = "invalid"; continue; }
                    if (!preferredOk) { wrong[Name(key, i, "pref")] = "invalid"; continue; }
                    var low = Keep(min, old.MinimumMbPerMinute) ?? 0;
                    max = max is { } m && m >= limit ? null : Keep(max, old.MaximumMbPerMinute);
                    if (!books) preferred = Keep(preferred, old.PreferredMbPerMinute);
                    if (max is { } top && low > top) wrong[Name(key, i, "max")] = "sizes_order";
                    else if (preferred is { } p && (p < low || (max is { } high && p > high))) wrong[Name(key, i, "pref")] = "sizes_preferred";
                    rows.Add(new QualityDefinitionV1(old.Quality, low, preferred, max, version));
                }

                saves.Add((type, rows));
            }

            if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
            foreach (var (type, rows) in saves)
                await save.ExecuteAsync<UpdateResult>(new QualityDefinitionsParametersV1(type), new SaveQualityDefinitionsDataV1(new(rows)), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The sizes could not be saved.", TextKey: "sizes.err.save"));
        }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("forbidden")); }

        return PageResult.Redirect(Path, "sizes.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("profiles.title");
        page.Add(ProfileViews.Tabs(ProfileViews.Sizes));
        if (_off || _rows.Values.All(rows => rows.Count == 0)) { page.Add(new Muted(new Say("sizes.off"))); return; }
        var children = new List<IComponent>();
        var first = true;
        foreach (var (type, key) in Types)
        {
            var rows = _rows[type];
            if (rows.Count == 0) continue;
            var books = type == MediaType.Book;
            var limit = Limit(rows);
            var body = new List<IComponent>
            {
                new Muted(new Say(books ? "sizes.info_book" : "sizes.info", ("limit", limit.ToString(CultureInfo.InvariantCulture))))
            };
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var quality = books && BookKinds.TryGetValue(row.Quality, out var kind) ? (IComponent)new T(kind) : new Text(row.Quality);
                body.Add(new HiddenField(Name(key, i, "q"), row.Quality));
                body.Add(new HiddenField(Name(key, i, "v"), row.Version.ToString(CultureInfo.InvariantCulture)));
                body.Add(new El(Tag.Strong, quality));
                body.Add(new FormRange(Name(key, i, "min"), Name(key, i, "max"), books ? "sizes.f.range_book" : "sizes.f.range", Form, 0, limit,
                    (int)Math.Round(row.MinimumMbPerMinute), row.MaximumMbPerMinute is { } max ? Math.Min(limit, (int)Math.Round(max)) : limit));
                if (!books)
                    body.Add(new FormControl(Name(key, i, "pref"), "sizes.f.preferred", Form, ControlKind.Number, 0, row.PreferredMbPerMinute?.ToString("0.##", CultureInfo.InvariantCulture) ?? "")
                        .Range("0", limit.ToString(CultureInfo.InvariantCulture)).Hint("sizes.f.preferred_hint"));
            }

            // a failed save opens every card, so no wrong field stays hidden
            children.Add(new FoldCard("sizes.group." + key, [.. body]) { Open = first || Form.Entered });
            first = false;
        }

        children.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)));
        page.Add(new Form(Path, [.. children]));
    }
}
