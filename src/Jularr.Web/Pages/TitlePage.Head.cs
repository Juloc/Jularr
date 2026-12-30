using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Provider;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

// the head of a title's page: what stands in it out of the data; its words' rules are in TitleHead
public sealed partial class TitlePage
{
    private MediaHero Hero(WorkDetailsV1 work)
    {
        var here = Href();
        var plex = _next is null && Uri.TryCreate(work.PlexUrl, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? work.PlexUrl : null;
        var main = _next is { } next ? TitleHead.Main(work, next, _texts) : plex is not null ? new LinkButton(plex, "title.plex", true) { IconName = "play", NewTab = true } : null;
        var (state, percent, count) = MediaCards.Availability(work.AvailabilityStateId, work.IsRequestable ? MediaStateType.NotRequested : null, work.AvailableUnits, work.MonitoredUnits);
        var game = work.MediaTypeId == MediaType.Game;
        var album = TitleAlbum.HeadKeys(work, _units, here);      // an album plays through the person's queue
        var trailer = work.TrailerKey is { Length: > 0 } key ? "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(key) : null;
        var going = work.ProgressStateId == ProgressStateType.InProgress;

        // one strong key; on a phone the trailer stands beside it unless one is in the middle of the title, so marking it moves nothing
        var early = album is null && trailer is not null && !going;
        IComponent[] second = album is { } music ? [music.Shuffle] : early ? [new LinkButton(trailer!, "title.trailer", ButtonKind.Neutral) { IconName = Ic.Film, NewTab = true }] : [];

        // a book whose recording was begun goes on with listening; reading is the second key
        if (_body!.IsBook && _body.Listening is { } listening)
        {
            main = new LinkButton(TitleAudiobook.Href(listening.MediaAssetId), "title.listen_on_plain", true) { IconName = Ic.Headphones };
            if (_body.Files.FirstOrDefault(x => x.IsAvailable && x.MediaAssetTypeId == MediaAssetType.Ebook) is { } text)
                second = [new LinkButton(ReaderPage.AddressOf(text.Id), "title.read", ButtonKind.Neutral) { IconName = Ic.Book }];
        }
        else if (_body.OnlyListens) main = new LinkButton(TitleAudiobook.Href(_body.Audiobooks[0].MediaAssetId), "title.listen", true) { IconName = Ic.Headphones };

        // the arrow of the strong key and of the one that asks folds out other ways to do the same
        MenuItem[] ways = [];
        var ask = Ask(work, state, main is null && album is null, here);
        // the place in the one file that is open now, not the progress of the whole title
        if (_next is { Started: true } begun && !game)
            ways = [MenuItem.Post("title.restart", TitleMarkPage.Door(work.Id), Ic.SkipBack, false, [.. TitleMarkPage.Fields(here, begun.UnitId, EpisodeWord.Seen), ("restart", begun.Href)])];
        var asks = new List<MenuItem>(2);
        if (ask is { Done: false, Href: null } or { Done: false, Main: true }) asks.Add(MenuItem.Link("title.request_with", TitleRequestWithPage.AddressOf(work.Id), Ic.Clipboard, dialog: true));
        else if (ask is { Done: true } && work.IsRequestPartial && HasOpenSeasons) asks.Add(MenuItem.Link("title.request_more", TitleRequestWithPage.AddressOf(work.Id), Ic.Plus, dialog: true));
        if (IsAsked(work)) asks.Add(MenuItem.Post("title.withdraw", TitleRequest.UndoAddress(work.Id, work.RequestId!.Value, here), Ic.X));
        // only what is looked for can be searched: the server refuses every other title
        if (_admin && work.IsWanted && state is (MediaAvailability.Partial or MediaAvailability.Searching or MediaAvailability.Requested or MediaAvailability.Missing)) asks.Add(MenuItem.Post("title.search", WorkActions.SearchStart(work.Id) + "0", Ic.Search, false, ("back", here)));
        var direct = new List<MenuItem>(3);
        if (trailer is not null && !early) direct.Add(MenuItem.Link("title.trailer", trailer, Ic.Film) with { NewTab = true });
        if (!game && (_next is not null || Count > 0))
        {
            var done = work.ProgressStateId == ProgressStateType.Finished;
            var word = Word(work);
            var many = _seasons.Count > 0 || _units.Count > 0;
            direct.Add(MenuItem.Post(done ? EpisodeSeen.TextKey(word, undo: true) : (many ? "title.all_" : "title.one_") + word.ToString().ToLowerInvariant(), TitleMarkPage.Door(work.Id), done ? Ic.X : many ? Ic.CheckAll : Ic.Check, false,
                [.. TitleMarkPage.Fields(here, null, word), (EpisodeSeen.Field, done ? "false" : "true")]));
        }
        if (ask is null) direct.AddRange(asks);
        if (_body!.Tab == TitleBody.Similar && _body.MayRelate) direct.Add(MenuItem.Link("title.related.add", TitleRelated.AddAddress(work.Id), Ic.Plus, dialog: true));
        if (_admin) direct.Add(MenuItem.Link("title.manage", WorkPage.Path + work.Id.ToString(CultureInfo.InvariantCulture), Ic.Sliders));      // always the last one
        // the artists of an album are links of their own
        MediaTag[] artists = work.MediaTypeId == MediaType.Music ? [.. _body!.Artists.Select(x => new MediaTag(x.Name, Href: TitleAlbum.ArtistHref(x.PersonId, here)))] : [];
        return new MediaHero(work.CanonicalTitle, TitleHead.Synopsis(work.Overview))
        {
            Look = MediaHeroLook.Wide,
            Image = MediaCards.Image(work.BackdropUrl ?? _body!.ArtistPicture), Sources = MediaCards.Sources(work.BackdropUrl, MediaCards.BannerWidth), Poster = MediaCards.Image(work.PosterUrl, MediaCards.PosterWidth), PosterSources = MediaCards.Sources(work.PosterUrl, MediaCards.PosterWidth),
            Byline = artists.Length > 0 ? null : TitleHead.Byline(work, _credits, _texts), SquarePoster = work.MediaTypeId == MediaType.Music || _body!.OnlyListens, PosterSign = MediaCards.KindIcon(work.MediaTypeId, work.MediaSubtypeId), Heart = FavoriteHearts.Of(work.Id, work.IsWatchlisted, here),
            Tags = [.. artists, .. TitleHead.Tags(work, Count, _texts)], Availability = ask is { Done: true } && state is MediaAvailability.Requested or MediaAvailability.Searching ? MediaAvailability.None : state, AvailabilityPercent = percent, AvailabilityCount = count, Sync = Sync(),
            Progress = TitleHead.Progress(work, _seasons, _next, _texts, _next is not null || Count > 0),
            Primary = album is null ? main : null, PrimaryPost = album?.Play, PrimaryWays = ways, Ask = ask is null ? null : ask with { Ways = [.. asks] }, Actions = second, MenuItems = [.. direct], MenuUnfolds = true, SwapParts = [TitleUnits.HeadPart, TitleUnits.ListPart],
        };
    }

    /// <summary>The person has asked for the title and it is still on its way.</summary>
    internal static bool IsAsked(WorkDetailsV1 work) => work is { RequestId: not null, RequestStatusTypeId: >= AcquisitionRequestStatusType.Open and <= AcquisitionRequestStatusType.Importing };

    /// <summary>There are seasons that are neither here nor looked for nor asked for.</summary>
    private bool HasOpenSeasons => _seasons.Any(x => x.SeasonNumber > 0 && x.OpenCount > 0);

    /// <summary>Single seasons and episodes of the series can be asked for.</summary>
    internal static bool MayAskParts(WorkDetailsV1 work) => work.MediaTypeId == MediaType.Series && (work.IsRequestable || IsAsked(work) && work.IsRequestPartial);

    /// <summary>The words of a title that is looked for now, as on its cards.</summary>
    private const string Searching = "media.state.searching";

    // what is asked for is looked for as soon as it was allowed, until something of it is on its way
    private static string Asked(WorkDetailsV1 work) => work is { IsWanted: true, RequestStatusTypeId: AcquisitionRequestStatusType.Approved or AcquisitionRequestStatusType.Searching } ? Searching : "title.requested";

    // the title itself, or what is missing of it; after the click the key stays and says so, as long as the request runs
    private MediaAsk? Ask(WorkDetailsV1 work, MediaAvailability state, bool alone, string here)
    {
        var asked = IsAsked(work);
        // some of the series is here because only that was asked for: what else there is of it is chosen first
        var more = !alone && work.IsWanted && HasOpenSeasons;
        if (!asked && (!work.IsRequestable || state == MediaAvailability.Have && !more)) return null;
        if (!asked && more) return new MediaAsk("title.request_more", "title.requested", false) { Href = TitleRequestWithPage.AddressOf(work.Id) };
        return new MediaAsk(alone ? "title.request" : "title.request_missing", Asked(work), asked)
        {
            Main = alone, Searching = Asked(work) == Searching,
            // a game is asked for one of its platforms, a book as e-book, audiobook or both: the dialog has them
            Href = work.MediaTypeId == MediaType.Game ? TitleGameRequestPage.AddressOf(work.Id) : _body!.IsBook ? TitleBookRequestPage.AddressOf(work.Id) : null, Post = new MediaPost(TitleRequest.Door(work.Id), TitleRequest.Fields(here)),
        };
    }

    // the quiet sign of the head: said only of a title that is on the person's list and has something to compare
    private MediaSync? Sync()
    {
        if (_body!.Known.AniList is not { IsOnList: true, SyncStateId: not null } entry) return null;
        var ok = entry is { SyncStateId: AniListSyncStateType.Synchronized, SyncProblemId: null };
        var hint = !ok ? MediaCards.Plain(_texts, TitleAniList.Word(entry)) : entry.SyncedAt is { } at ? MediaCards.Fill(_texts, "title.sync.last", Stamp(at)) : MediaCards.Plain(_texts, "title.anilist.in_step");
        return new MediaSync(ok, MediaCards.Plain(_texts, ok ? "title.sync.ok" : "title.sync.off"), hint, Href(AniList));
    }

    private string Stamp(DateTime at)
    {
        Span<char> buffer = stackalloc char[Format.BufferSize];
        return new string(buffer[..Format.Stamp(buffer, new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)), DateTimeOffset.UtcNow, _zone, _texts.Format)]);
    }
}
