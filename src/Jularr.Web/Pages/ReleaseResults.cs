using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// One release as the results part shows it, whatever found it: a free search of the sources or a title's manual search. <see cref="Id"/> names the release for the post doors; the backend looks it up again, nothing
/// else of the row is trusted by a door. <see cref="WorkTitle"/> is the wanted title the name was recognised as; without one a grab only downloads.
/// </summary>
public sealed record ReleaseRow(string Id, string Title, string Source, ReleaseProtocol Protocol, long? SizeBytes, DateTime? PublishedAt, string? QualityKey, IReadOnlyList<string> Languages, string? WorkTitle)
{
    public int? Seeders { get; init; }
    public int? Leechers { get; init; }
    public int? Grabs { get; init; }
    public string? InfoUrl { get; init; }
    public string? Group { get; init; }

    /// <summary>The volumes of a book release ("3" or "1–12") and whether it holds the whole series.</summary>
    public string? Volumes { get; init; }
    public bool IsComplete { get; init; }

    /// <summary>The languages it only has subtitles in.</summary>
    public IReadOnlyList<string> Subtitles { get; init; } = [];

    /// <summary>The size is out of what its quality usually has.</summary>
    public ReleaseSizeMark? SizeMark { get; init; }

    /// <summary>What the profile says; null where nobody judged the release.</summary>
    public ReleaseDecisionType? Decision { get; init; }

    /// <summary>The points of the profile and where they come from, one line each; null where nobody judged the release.</summary>
    public int? Score { get; init; }
    public IReadOnlyList<ReleaseScorePointV1> Points { get; init; } = [];

    /// <summary>Why the profile refuses the release or wants a person to look first (the end of a text key <c>release.reason.</c>) with what it saw; null: it fits.</summary>
    public string? Reason { get; init; }
    public string? ReasonValue { get; init; }

    public bool IsRefused => Decision == ReleaseDecisionType.Rejected;

    /// <summary>How long it takes at the usual pace; null where nobody can say (a torrent depends on who shares it).</summary>
    public TimeSpan? Takes { get; init; }
    public bool IsBest { get; init; }
    public bool IsFastest { get; init; }

    public static ReleaseRow From(IndexerSearchReleaseV1 release, IndexerReleaseWorkV1? work) => new(release.ReleaseId, release.Title, release.IndexerName, release.ReleaseProtocolId, release.SizeBytes, release.PublishedAt,
        release.QualityKey, Codes(release.Languages), work?.WantedItemId is null ? null : work.Title)
    {
        Seeders = release.ReleaseProtocolId == ReleaseProtocol.Torrent ? release.Seeders : null, Leechers = release.ReleaseProtocolId == ReleaseProtocol.Torrent ? release.Leechers : null, Grabs = release.Grabs,
        InfoUrl = release.InfoUrl is { } url && IsWeb(url) ? url : null,
    };

    /// <summary>The releases of a title's manual search in the profile's order, with the best and the one that would be there first marked. They always have a title, so a grab imports; peers and grabs are not known to that search.</summary>
    public static IReadOnlyList<ReleaseRow> From(IReadOnlyList<WantedReleaseCandidateV1> releases, long? usenetBytesPerSecond, string workTitle)
    {
        TimeSpan? Takes(WantedReleaseCandidateV1 release) => release is { ReleaseProtocolId: ReleaseProtocol.Usenet, SizeBytes: { } size } && usenetBytesPerSecond is > 0 and var pace ? TimeSpan.FromSeconds((double)size / pace) : null;
        var allowed = releases.Where(release => release.ReleaseDecisionTypeId != ReleaseDecisionType.Rejected).ToArray();
        var fastest = allowed.Where(release => Takes(release) is not null).MinBy(release => Takes(release));
        return [.. releases.Select(release => new ReleaseRow(release.CandidateId, release.Title, release.ConnectionName, release.ReleaseProtocolId, release.SizeBytes, release.PublishedAt, release.QualityKey, Codes(release.Languages), workTitle)
        {
            Score = release.Score, Points = release.ScorePoints, Takes = Takes(release), IsBest = allowed.Length > 0 && release == allowed[0], IsFastest = release == fastest,
            Group = release.ReleaseGroup, Volumes = VolumesOf(release), IsComplete = release.IsComplete, Subtitles = [.. Codes(release.SubtitleLanguages.Where(code => code != "*")).Except(Codes(release.Languages))],
            SizeMark = release.ReleaseSizeMarkId, Decision = release.ReleaseDecisionTypeId,
            Reason = release.ReleaseDecisionTypeId == ReleaseDecisionType.Eligible ? null : release.ReasonCode, ReasonValue = release.ReasonValue,
        })];
    }

    private static string? VolumesOf(WantedReleaseCandidateV1 release) => release.VolumeStart is not { } start ? null
        : release.VolumeEnd is { } end && end != start ? start.ToString(CultureInfo.CurrentCulture) + "–" + end.ToString(CultureInfo.CurrentCulture) : start.ToString(CultureInfo.CurrentCulture);

    private static string[] Codes(IEnumerable<string> languages) => [.. languages.Select(language => LanguageLabel.TwoLetter(language) ?? language).Where(language => language.Length > 0).Distinct()];

    private static bool IsWeb(string url) => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The filters over found releases, kept in the address and applied to the rows the server holds (nothing is asked again): words of the name, qualities, languages, a source, a protocol, how old and how big, what the profile says, and the order.
/// </summary>
public sealed record ReleaseFilter(string Words, string[] Qualities, string[] Languages, string? Source, ReleaseProtocol? Protocol, int? Days, int? Size, ReleaseDecisionType? Decision, string Sort)
{
    public const string SourceField = "source", Best = "best", Fast = "fast", Small = "small", Large = "large", New = "new";

    private static readonly int[] Ages = [1, 7, 30, 90, 365];

    // the sizes to choose from, in bytes: from (inclusive) to (exclusive)
    private static readonly (long From, long To)[] Sizes = [(0, 100_000_000), (100_000_000, 1_000_000_000), (1_000_000_000, 5_000_000_000), (5_000_000_000, 20_000_000_000), (20_000_000_000, long.MaxValue)];

    public static ReleaseFilter Of(PageContext c) => new((c.Query("q") ?? "").Trim() is var words && words.Length > 200 ? words[..200] : words, c.QueryAll("quality"), c.QueryAll("lang"),
        c.Query(SourceField) is { Length: > 0 } source ? source : null, Enum.TryParse<ReleaseProtocol>(c.Query("kind"), true, out var kind) && Enum.IsDefined(kind) ? kind : null, c.QueryInt("age") is { } days && Ages.Contains(days) ? days : null,
        c.QueryInt("size") is { } size && size >= 0 && size < Sizes.Length ? size : null, Enum.TryParse<ReleaseDecisionType>(c.Query("says"), true, out var decision) && Enum.IsDefined(decision) ? decision : null,
        OrderOf(c.Query("order")));

    private static string OrderOf(string? text) => text is Fast or Small or Large or New ? text : Best;

    public ReleaseRow[] Apply(IReadOnlyList<ReleaseRow> rows)
    {
        var words = Words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = rows.Where(row => words.All(word => row.Title.Contains(word, StringComparison.OrdinalIgnoreCase)) && (Qualities.Length == 0 || Qualities.Contains(row.QualityKey))
            && (Languages.Length == 0 || row.Languages.Any(Languages.Contains)) && (Source is null || row.Source == Source) && (Protocol is null || row.Protocol == Protocol) 
            && (Days is not { } days || row.PublishedAt is { } at && at > DateTime.UtcNow.AddDays(-days)) && (Size is not { } size || row.SizeBytes is { } bytes && bytes >= Sizes[size].From && bytes < Sizes[size].To)
            && (Decision is null || row.Decision == Decision));
        // what the profile refuses stands at the end in every order
        var sorted = found.OrderBy(row => row.IsRefused);
        return [.. Sort switch
        {
            Fast => sorted.ThenBy(row => row.Takes ?? TimeSpan.MaxValue),
            Small => sorted.ThenBy(row => row.SizeBytes ?? long.MaxValue),
            Large => sorted.ThenByDescending(row => row.SizeBytes ?? -1),
            New => sorted.ThenByDescending(row => row.PublishedAt ?? DateTime.MinValue),
            _ => sorted,
        }];
    }

    /// <summary>The filters as the query of an address ("?quality=…"), empty when none is set.</summary>
    public string Query()
    {
        var pairs = new List<(string Name, string Value)>();
        if (Words.Length > 0) pairs.Add(("q", Words));
        pairs.AddRange(Qualities.Select(value => ("quality", value)));
        pairs.AddRange(Languages.Select(value => ("lang", value)));
        if (Source is { } source) pairs.Add((SourceField, source));
        if (Protocol is { } protocol) pairs.Add(("kind", protocol.ToString().ToLowerInvariant()));
        if (Days is { } days) pairs.Add(("age", days.ToString(CultureInfo.InvariantCulture)));
        if (Size is { } size) pairs.Add(("size", size.ToString(CultureInfo.InvariantCulture)));
        if (Decision is { } decision) pairs.Add(("says", decision.ToString().ToLowerInvariant()));
        if (Sort != Best) pairs.Add(("order", Sort));
        return pairs.Count == 0 ? "" : "?" + string.Join('&', pairs.Select(pair => pair.Name + "=" + Uri.EscapeDataString(pair.Value)));
    }

    /// <summary>The filters of a bar, with the choices the found releases have (and what is chosen, which stays when a search begins again). What only a judged release has (does it fit, which is best) is left out of a free search.</summary>
    public FilterItem[] Items(IReadOnlyList<ReleaseRow> rows, TextSet texts, bool judged)
    {
        Choice[] orders = [new(Best, judged ? "release.order.best" : "release.order.found"), .. judged ? [new Choice(Fast, "release.order.fast")] : Array.Empty<Choice>(), new(Small, "release.order.small"), new(Large, "release.order.large"), new(New, "release.order.new")];
        return
        [
            FilterItem.Multi("quality", "release.filter.quality", Choices(rows.Select(row => row.QualityKey), Qualities, static key => key), Qualities).Sign(Ic.Sliders),
            FilterItem.Multi("lang", "release.filter.language", Choices(rows.SelectMany(row => row.Languages), Languages, code => texts.Has("langname." + code) ? MediaCards.Plain(texts, "langname." + code) : code), Languages).Sign(Ic.Volume),
            FilterItem.Select("kind", "release.filter.kind", [new("", "release.kind.all"), .. Enum.GetValues<ReleaseProtocol>().Select(kind => new Choice(kind.ToString().ToLowerInvariant(), "release.kind." + kind.ToString().ToLowerInvariant()))],
                Protocol?.ToString().ToLowerInvariant() ?? "").Sign(Ic.Download),
            .. judged ? [FilterItem.Select("says", "release.filter.decision", [new("", "release.decision.all"), .. Enum.GetValues<ReleaseDecisionType>().Select(says => new Choice(says.ToString().ToLowerInvariant(), "release.decision." + says.ToString().ToLowerInvariant()))],
                Decision?.ToString().ToLowerInvariant() ?? "").Sign(Ic.Check)] : Array.Empty<FilterItem>(),
            FilterItem.Select("age", "release.filter.age", [new("", "release.age.all"), .. Ages.Select(days => new Choice(days.ToString(CultureInfo.InvariantCulture), "release.age." + days.ToString(CultureInfo.InvariantCulture)))],
                Days?.ToString(CultureInfo.InvariantCulture) ?? "").Sign(Ic.Clock),
            FilterItem.Select("size", "release.filter.size", [new("", "release.size.all"), .. Enumerable.Range(0, Sizes.Length).Select(size => new Choice(size.ToString(CultureInfo.InvariantCulture), "release.size." + size.ToString(CultureInfo.InvariantCulture)))],
                Size?.ToString(CultureInfo.InvariantCulture) ?? "").Sign(Ic.Disk),
            FilterItem.Select("order", "release.filter.order", orders, Sort, Best).Sign(Ic.Sort),
        ];
    }

    private static Choice[] Choices(IEnumerable<string?> found, string[] chosen, Func<string, string> name) =>
        [.. found.Concat(chosen).OfType<string>().Where(value => value.Length > 0).Distinct().OrderBy(name, StringComparer.CurrentCultureIgnoreCase).Select(value => new Choice(value, "", Text: name(value)))];
}

/// <summary>
/// The results part shared by the Search page and a title's manual search: the same columns (which ones there are depends only on whether the profile judges the releases, so nothing moves while they arrive), under the name what else is known of it, the same words for what the profile says, and the same grab. A release of a wanted title is sent to the queue
/// or started at once; one without a title is only downloaded; one the profile refuses says why and is taken on purpose, after a question. The page that uses it owns the post door (<paramref name="path"/>): it reads the field <c>do</c> and the
/// id, and decides again on the server what a release gets.
/// </summary>
public sealed class ReleaseResults(IReadOnlyList<ReleaseRow> rows, string path, string next, TextSet texts, bool judged)
{
    public const string QueueAction = "grab", StartAction = "start", TakeAction = "take";

    /// <summary>Whether a text is a name the backend gives a release: 32 lower-case hex characters.</summary>
    public static bool IsId(string text) => text.Length == 32 && text.All(x => x is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    public TableSelection<ReleaseRow> Selection() => new(next, "id", static (ref Html h, ReleaseRow r) => h.Set(Attr.Value, r.Id), new BulkAction("release.grab_chosen", QueueAction, Ic.Download));

    public Table<ReleaseRow> Table(IComponent head, IComponent? foot, TableSelection<ReleaseRow>? selection = null, int waiting = 0) => new([.. rows], [.. Columns()], "search.empty")
    {
        Explorer = true, Key = "release-results", Selection = selection, Head = head, KeepHeadWhenEmpty = true, ShowActionsOnPhone = true, TwoWordActions = true, Foot = foot, Waiting = waiting,
        Empty = new EmptyState(Ic.Search, "search.empty", "search.empty_text"), Actions = Actions,
    };

    private void Actions(ref Html h, ReleaseRow r)
    {
        const string field = TableSelection<ReleaseRow>.ActionField;
        if (r.IsRefused) { RowAction.Post(ref h, path + "?id=", r.Id, "", "release.take", Ic.Download, RowKind.Main, field, TakeAction, next, "release.take_ask"); return; }
        RowAction.Post(ref h, path + "?id=", r.Id, "", r.WorkTitle is null ? "release.only_load" : "release.queue", Ic.Download, RowKind.Main, field, QueueAction, next);
        if (r.WorkTitle is not null) RowAction.Post(ref h, path + "?id=", r.Id, "", "release.start", Ic.Bolt, RowKind.Main, field, StartAction, next);
    }

    private IEnumerable<Column<ReleaseRow>> Columns()
    {
        static string Number(int n) => n.ToString(CultureInfo.CurrentCulture);
        yield return new("search.col.release", Name) { Wrap = true, KeepWide = true };
        if (!judged) yield return new("search.col.work", static (ref Html h, ReleaseRow r) => h.Text(r.WorkTitle ?? "–")) { Width = ColumnWidth.Medium, From = ColumnFrom.L, PhoneHide = true };
        yield return new("search.col.size", SizeOf) { Width = ColumnWidth.Narrow, End = true };
        if (judged) yield return new("release.col.takes", static (ref Html h, ReleaseRow r) =>
        {
            if (r.Takes is { } time) h.Text(Fmt.Duration(ref h, time)); else h.Text("–");
        }) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.L, Priority = ColumnPriority.Low, PhoneHide = true };
        yield return new("search.col.quality", static (ref Html h, ReleaseRow r) => h.Text(r.QualityKey ?? "–")) { Width = ColumnWidth.Narrow, From = ColumnFrom.M };
        if (!judged) yield return new("search.col.source", static (ref Html h, ReleaseRow r) => h.Text(r.Source)) { Width = ColumnWidth.Narrow, From = ColumnFrom.M, PhoneHide = true };
        yield return new("search.col.age", static (ref Html h, ReleaseRow r) =>
        {
            if (r.PublishedAt is { } at) h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); else h.Text("–");
        }) { Width = ColumnWidth.Narrow, From = ColumnFrom.L };
        if (judged) yield return new("release.col.score", Score) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.Xl, PhoneHide = true };      // the name of a release keeps the room: the points only where there is plenty
        else yield return new("search.col.peers", static (ref Html h, ReleaseRow r) => h.Text(r.Seeders is { } seeders ? Number(seeders) + " / " + Number(r.Leechers ?? 0) : r.Grabs is { } grabs ? h.Plain("search.col.grabs") + " " + Number(grabs) : "–"))
            { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.L, PhoneHide = true };
    }

    // the name, under it what the profile says of it (the best and the fastest wear a badge, a refused one says why in red), what else is known, and why a person should look first
    private void Name(ref Html h, ReleaseRow r)
    {
        if (r.InfoUrl is { } url) { h.Open(Tag.A); h.Set(Attr.Href, url); h.NewTab(); new AddressText(r.Title).Write(ref h); h.Close(Tag.A); } else new AddressText(r.Title).Write(ref h);
        h.Open(Tag.Br);
        new Muted(new Compose((ref Html m) =>
        {
            if (r.IsRefused) { new LateText(null, ReasonOf(r)).Write(ref m); m.Text(" · "); }
            if (r.IsBest) { Badge.Ok("release.best").Write(ref m); m.Gap(); }
            if (r.IsFastest) { Badge.Info("release.fastest").Write(ref m); m.Gap(); }
            if (r.Languages.Count + r.Subtitles.Count > 0)
            {
                new LanguageFlags([.. r.Languages.Take(3).Select(language => new LanguageFlag(language, true)), .. r.Subtitles.Take(2).Select(language => new LanguageFlag(language, false))]).Write(ref m);
                m.Gap();
            }

            if (judged) m.Text(r.Source + " · ");
            m.T("release.kind." + r.Protocol.ToString().ToLowerInvariant());
            if (r.Group is { } group) m.Text(" · " + group);
            if (r.Volumes is { } volumes) { m.Text(" · "); m.T("release.volumes", ("volumes", volumes)); }
            if (r.IsComplete) { m.Text(" · "); m.T("release.complete"); }
            if (r.Reason is not null && !r.IsRefused) m.Text(" · " + ReasonOf(r));
        })) { Inline = true }.Write(ref h);
    }

    private string ReasonOf(ReleaseRow r)
    {
        var key = "release.reason." + (r.Reason ?? "").ToLowerInvariant();
        return (texts.Has(key) ? MediaCards.Plain(texts, key) : r.Reason) + (r.ReasonValue is { } value ? " · " + value : "");
    }

    // a size out of the usual is marked, not silent
    private static void SizeOf(ref Html h, ReleaseRow r)
    {
        h.Text(r.SizeBytes is { } size ? Fmt.Bytes(ref h, size) : "–");
        if (r.SizeMark is not (ReleaseSizeMark.AboveMaximum or ReleaseSizeMark.BelowMinimum)) return;
        h.Gap();
        Badge.Wait(r.SizeMark == ReleaseSizeMark.AboveMaximum ? "release.size.above" : "release.size.below").Write(ref h);
    }

    // the points, with every rule that gave some on hover
    private void Score(ref Html h, ReleaseRow r)
    {
        if (r.Score is not { } score) { h.Text("–"); return; }
        h.Open(Tag.Span);
        if (r.Points.Count > 0) h.Set(Attr.Title, string.Join('\n', r.Points.Select(Line)));
        h.Text(Number(score)); h.Close(Tag.Span);

        static string Number(int n) => n.ToString(CultureInfo.CurrentCulture);
        string Line(ReleaseScorePointV1 point)
        {
            var key = "release.points." + point.Code.ToLowerInvariant();
            var words = texts.Has(key) ? MediaCards.Plain(texts, key) : point.Code;
            words = words.Contains("{value}", StringComparison.Ordinal) ? words.Replace("{value}", point.Value) : point.Value is { } value ? words + " " + value : words;
            return words + ": " + point.Points.ToString("+0;-0;0", CultureInfo.CurrentCulture);
        }
    }
}
