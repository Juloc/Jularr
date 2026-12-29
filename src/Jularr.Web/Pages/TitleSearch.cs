using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>
/// A search for a title at the catalogs as it stands now: the words and the kind of the address, each catalog with what it has answered and the found titles (and, for adding, the two switches of the account). A window and the
/// piece of it that is asked for again after every answer load the same thing. The first load begins the search (<see cref="MetadataSearchRuns"/>), which asks every kind on its own; nothing waits for it.
/// What the window is for comes from its page (<see cref="For"/>): where it is, and what the key of a found title does.
/// </summary>
public sealed class TitleSearch(BaseSessionBridge bridge, ReadMetadataSearchProvidersV1 readProviders, MetadataSearchRuns runs, SettingsStore settings, TextCatalog catalog)
{
    public const string Region = "hits";
    public const string MonitorKey = "jularr.add.monitor", SearchKey = "jularr.add.search";
    private const string StreamStart = "/api/live/metadata-search/";
    private const int WaitingRows = 6, MaxWords = 200;

    private static readonly string[] Kinds = [MetadataSearchRuns.AllKinds, "movie", "series", "anime", "manga", "lightnovel", "book", "music", "game"];

    private TextSet _texts = TextSet.Empty;
    private string _path = "", _partPath = "", _defaultWords = "";
    private string? _fixedKind;
    private Func<MetadataHit, HitKey> _key = null!;
    private Func<MetadataHit, bool> _shows = _ => true;

    /// <summary>The window this search is for. <paramref name="kind"/> fixes the kind, <paramref name="words"/> are searched while the address names none, <paramref name="shows"/> leaves out titles the window can do nothing with.</summary>
    public void For(string path, string partPath, Func<MetadataHit, HitKey> key, string? kind = null, string words = "", Func<MetadataHit, bool>? shows = null) =>
        (_path, _partPath, _key, _fixedKind, _defaultWords, _shows) = (path, partPath, key, kind, words, shows ?? (_ => true));

    public MetadataSearchState? State { get; private set; }
    public string Words { get; private set; } = "";
    public string Kind { get; private set; } = MetadataSearchRuns.AllKinds;

    /// <summary>The catalog whose titles alone are shown, or null.</summary>
    public string? From { get; private set; }

    public bool Monitor { get; private set; } = true;
    public bool SearchNow { get; private set; } = true;

    public string Address => AddressOf(_path, Words, Kind, From);

    private static string AddressOf(string path, string words, string kind, string? from) =>
        path + "?kind=" + kind + (words.Length > 0 ? "&q=" + Uri.EscapeDataString(words) : "") + (from is null ? "" : "&from=" + from);

    /// <summary>What went wrong, or null. <paramref name="again"/>: the search was asked for by hand, so a catalog that failed is asked anew.</summary>
    public async ValueTask<Error?> LoadAsync(PageContext c, bool again = false)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        Words = (c.Query("q") ?? "").Trim();
        if (Words.Length == 0) Words = _defaultWords;
        if (Words.Length > MaxWords) Words = Words[..MaxWords];
        Kind = _fixedKind ?? (c.Query("kind") is { } kind && Kinds.Contains(kind) ? kind : MetadataSearchRuns.AllKinds);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Error.Forbidden("no_account");
        // the service refuses a person who may not add titles, before anything is asked of a catalog
        var providers = await readProviders.ExecuteAsync<BaseDataList<ProviderDetailsV1>>(new SearchMetadataParametersV1(), c.Ct);
        if (Words.Length > 0) State = runs.Start(Kind, Words, [.. providers], again);
        // a press on a catalog that did not answer asks it again
        if (State is not null && c.Request.Method != "POST" && c.Query("retry") is { Length: > 0 } retry) State = runs.AskAgain(State.Id, retry) ?? State;
        From = c.Query("from") is { } from && State?.Providers.Any(provider => provider.Key == from) == true ? from : null;
        var kept = await settings.GetAllAsync(c.Caller!.UserId, c.Ct);
        (Monitor, SearchNow) = (kept.GetValueOrDefault(MonitorKey) != "false", kept.GetValueOrDefault(SearchKey) != "false");
        return null;
    }

    public IComponent Live() => new LiveRegion(Region, AddressOf(_partPath, Words, Kind, From), StreamStart + State!.Id, Content(null)) { Readings = true, Waiting = State.IsRunning };

    public IComponent Content(long? focus)
    {
        var state = State!;
        var found = state.Hits.Where(_shows).ToArray();
        var shown = found.Where(hit => From is null || hit.Question.ProviderKey == From).ToArray();
        var parts = new List<IComponent>(3) { new Chips("works.add.catalogs", [.. state.Providers.Select(provider => Catalog(provider, found.Count(hit => hit.Question.ProviderKey == provider.Key)))]) };
        if (shown.Length > 0) parts.Add(new MetadataHits(shown, TitleAddress, _key, _texts, focus).List());
        else if (!state.IsRunning) parts.Add(new EmptyState(Ic.Search, "works.add.none", "works.add.none_text"));
        parts.Add(new Muted(new Compose((ref Html h) => Standing(ref h, state, shown.Length))));
        return new El(Tag.Div, [.. parts]).Class("stack");
    }

    /// <summary>The address of one found title in this search.</summary>
    public string HitAddress(MetadataHit hit) => Address + "&hit=" + hit.Key.ToString(CultureInfo.InvariantCulture);

    // the title of a row leads to the title where it is here, else to what the catalog says of it
    private string TitleAddress(MetadataHit hit) => hit.WorkId is { } work ? WorkPage.Path + work.ToString(CultureInfo.InvariantCulture) : HitAddress(hit);

    public string KindWord(MetadataHit hit) => MediaCards.Plain(_texts, "works.kind." + hit.Question.Kind);

    public HitKey Key(MetadataHit hit) => _key(hit);

    // a catalog with how it stands: a ring while it is asked, then the number of its titles (a press shows only those), or why there are none
    private Chip Catalog(MetadataProviderAnswer provider, int count)
    {
        var name = MetadataHits.ProviderName(provider.Key);
        string Why(string key) => MediaCards.Plain(_texts, key).Replace("{name}", name, StringComparison.Ordinal);
        var on = From == provider.Key;
        var href = AddressOf(_path, Words, Kind, on ? null : provider.Key);
        return provider.Status switch
        {
            MetadataAnswerStatus.Asked => new Chip(href, null, on, name) { Waiting = true },
            MetadataAnswerStatus.Answered => new Chip(href, null, on, name, Ic.Check, Count: count),
            MetadataAnswerStatus.Failed => new Chip(Address + "&retry=" + provider.Key, null, false, Why("works.add.failed_catalog"), Ic.Refresh, Tone: "danger"),
            MetadataAnswerStatus.NotSetUp => new Chip(ProvidersPage.Path, null, false, Why("works.add.not_set_up"), Ic.Alert, Tone: "danger"),
            _ => new Chip(ProvidersPage.Path, null, false, Why("works.add.off"), Ic.Alert, Tone: "warn"),
        };
    }

    private void Standing(ref Html h, MetadataSearchState state, int shown)
    {
        static string Number(int n) => n.ToString(CultureInfo.CurrentCulture);
        var asked = state.Providers.Count(provider => provider.Status is not (MetadataAnswerStatus.NotSetUp or MetadataAnswerStatus.Off));
        if (state.IsRunning) h.T("works.add.asking", ("done", Number(asked - state.Providers.Count(provider => provider.Status == MetadataAnswerStatus.Asked))), ("catalogs", Number(asked)));
        else h.T("works.add.found", ("count", Number(shown)));
    }

    /// <summary>Opens the stream the window follows and lets the running searches speak on it.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var hub = endpoints.ServiceProvider.GetRequiredService<LiveHub>();
        endpoints.ServiceProvider.GetRequiredService<MetadataSearchRuns>().Changed += name => hub.PublishRegion(Topic(name), Region);
        endpoints.MapLiveStream(StreamStart + "{run}", WorkPage.Permission, call => Topic(call["run"]), [LiveValue.Check("run", MetadataSearchRuns.IsName)]);
    }

    private static string Topic(string name) => "metadata-search:" + name;
}
