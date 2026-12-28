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
    // how many lines of "More" stand as keys of their own where the head has the room; they are the first ones of the menu
    private int _direct;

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
                second = [new LinkButton("/Read/" + text.Id.ToString(CultureInfo.InvariantCulture), "title.read", ButtonKind.Neutral) { IconName = Ic.Book }];
        }
        else if (_body.OnlyListens) main = new LinkButton(TitleAudiobook.Href(_body.Audiobooks[0].MediaAssetId), "title.listen", true) { IconName = Ic.Headphones };

        // everything else is a line of "More"; first what a wide head has as the arrow of a key: another way to do what the key does
        var more = new List<MenuItem>(8);
        var arrows = new List<IComponent>(2);
        var ask = Ask(work, state, main is null && album is null, here);
        // the place in the one file that is open now, not the progress of the whole title
        if (_next is { Started: true } begun && !game)
        {
            more.Add(MenuItem.Post("title.restart", TitleMarkPage.Door(work.Id), Ic.SkipBack, false, [.. TitleMarkPage.Fields(here, begun.UnitId, EpisodeWord.Seen), ("restart", begun.Href)]));
            arrows.Add(new KeyArrow([more[^1]], ofAsk: false));
        }
        var asks = new List<MenuItem>(2);
        if (ask is { Done: false }) asks.Add(MenuItem.Link("title.request_with", TitleRequestWithPage.AddressOf(work.Id), Ic.Clipboard, dialog: true));
        if (IsAsked(work)) asks.Add(MenuItem.Post("title.withdraw", TitleRequest.UndoAddress(work.Id, work.RequestId!.Value, here), Ic.X));
        // only what is looked for can be searched: the server refuses every other title
        if (_admin && work.IsWanted && state is (MediaAvailability.Partial or MediaAvailability.Searching or MediaAvailability.Requested or MediaAvailability.Missing)) asks.Add(MenuItem.Post("title.search", WorkActions.SearchStart(work.Id) + "0", Ic.Search, false, ("back", here)));
        if (ask is not null && asks.Count > 0)
        {
            more.AddRange(asks);
            arrows.Add(new KeyArrow([.. asks], ofAsk: !ask.Main));
        }
        var ways = more.Count;
        if (trailer is not null && !early) more.Add(MenuItem.Link("title.trailer", trailer, Ic.Film) with { NewTab = true });
        if (!game && (_next is not null || Count > 0))
        {
            var done = work.ProgressStateId == ProgressStateType.Finished;
            var word = Word(work);
            var many = _seasons.Count > 0 || _units.Count > 0;
            more.Add(MenuItem.Post(done ? EpisodeSeen.TextKey(word, undo: true) : (many ? "title.all_" : "title.one_") + word.ToString().ToLowerInvariant(), TitleMarkPage.Door(work.Id), done ? Ic.X : many ? Ic.CheckAll : Ic.Check, false,
                [.. TitleMarkPage.Fields(here, null, word), (EpisodeSeen.Field, done ? "false" : "true")]));
        }
        _direct = more.Count;
        if (ask is null) more.AddRange(asks);

        IComponent[] keys = [.. arrows, new DirectKeys([.. more.Take(_direct).Skip(ways).Select(Key)]), new DirectKeys([.. more.Skip(_direct).Select(Key)], "rest")];
        // the way to the administration is the last key and the last line
        if (_admin)
        {
            more.Add(MenuItem.Link("title.manage", WorkPage.Path + work.Id.ToString(CultureInfo.InvariantCulture), Ic.Sliders));
            keys = [.. keys, new DirectKeys([Key(more[^1])], "manage")];
        }
        return new MediaHero(work.CanonicalTitle, TitleHead.Synopsis(work.Overview))
        {
            Look = MediaHeroLook.Wide,
            Image = MediaCards.Image(work.BackdropUrl ?? _body!.ArtistPicture), Sources = MediaCards.Sources(work.BackdropUrl, MediaCards.BannerWidth), Poster = MediaCards.Image(work.PosterUrl, MediaCards.PosterWidth), PosterSources = MediaCards.Sources(work.PosterUrl, MediaCards.PosterWidth),
            Byline = TitleHead.Byline(work, _credits, _texts), SquarePoster = work.MediaTypeId == MediaType.Music || _body!.OnlyListens, Heart = FavoriteHearts.Of(work.Id, work.IsWatchlisted, here),
            Tags = [.. TitleHead.Tags(work, Count, _texts)], Availability = state, AvailabilityPercent = percent, AvailabilityCount = count, Sync = Sync(),
            Progress = TitleHead.Progress(work, _seasons, _next, _texts, _next is not null || Count > 0),
            Primary = album is null ? main : null, PrimaryPost = album?.Play, Actions = [.. second, .. keys], Ask = ask, MenuItems = [.. more], SwapParts = [TitleUnits.HeadPart, TitleUnits.ListPart],
        };
    }

    // a line of the menu as a key
    private static IComponent Key(MenuItem line) => line.Kind == MenuKind.Link ? new LinkButton(line.Target!, line.TextKey!, ButtonKind.Neutral) { IconName = line.IconName, NewTab = line.NewTab, Dialog = line.Dialog }
        : new PostButton(line.Target!, line.TextKey!) { Kind = ButtonKind.Neutral, IconName = line.IconName, Fields = line.Fields ?? [] };

    /// <summary>The person has asked for the title and it is still on its way.</summary>
    private static bool IsAsked(WorkDetailsV1 work) => work is { RequestId: not null, RequestStatusTypeId: >= AcquisitionRequestStatusType.Open and <= AcquisitionRequestStatusType.Importing };

    // the title itself, or what is missing of it; after the click the key stays and says so, as long as the request runs
    private MediaAsk? Ask(WorkDetailsV1 work, MediaAvailability state, bool alone, string here)
    {
        var asked = IsAsked(work);
        if (!asked && (!work.IsRequestable || state == MediaAvailability.Have)) return null;
        return new MediaAsk(alone ? "title.request" : "title.request_missing", "title.requested", asked)
        {
            Main = alone,
            // a game is asked for one of its platforms, a book as e-book, audiobook or both: the dialog has them
            Href = work.MediaTypeId == MediaType.Game ? TitleGameRequestPage.AddressOf(work.Id) : _body!.IsBook ? TitleBookRequestPage.AddressOf(work.Id) : null, Post = new MediaPost(TitleRequest.Door(work.Id), TitleRequest.Fields(here)),
        };
    }

    // the quiet sign of the head: said only of a title that is on the person's list and has something to compare
    private MediaSync? Sync()
    {
        if (_body!.AniListState is not { } place) return null;
        // DRAFT: what the person changed on the AniList tab is kept there, so the head reads it from the same place
        if (!place.Changed && place.Entry is not { IsOnList: true, SyncStateId: not null }) return null;
        var entry = place.Entry;
        var ok = place.Changed ? !place.Here.Differs(place.There).Any() : entry is { SyncStateId: AniListSyncStateType.Synchronized, SyncProblemId: null };
        var hint = ok ? place.MetAt is { } at ? MediaCards.Fill(_texts, "title.sync.last", Stamp(at.UtcDateTime)) : MediaCards.Plain(_texts, "title.anilist.in_step") : MediaCards.Plain(_texts, place.Changed ? "title.anilist.ahead_here" : AniListWord(entry));
        return new MediaSync(ok, MediaCards.Plain(_texts, ok ? "title.sync.ok" : "title.sync.off"), hint, Href(AniList));
    }

    /// <summary>The sentence on how the two stand to each other: the problem that keeps them apart, else who is ahead.</summary>
    private static string AniListWord(WorkAniListV1 entry) => entry.SyncProblemId switch
    {
        AniListSyncProblemType.SignInNeeded => "title.anilist.sign_in", AniListSyncProblemType.Unreachable => "title.anilist.unreachable", AniListSyncProblemType.SendingOff => "title.anilist.sending_off", AniListSyncProblemType.SendFailed => "title.anilist.send_failed",
        _ => entry.SyncStateId switch { AniListSyncStateType.LocalAhead => "title.anilist.ahead_here", AniListSyncStateType.AniListAhead => "title.anilist.ahead_there", AniListSyncStateType.Synchronized => "title.anilist.in_step", _ => "title.anilist.nothing_here" },
    };

    private string Stamp(DateTime at)
    {
        Span<char> buffer = stackalloc char[Format.BufferSize];
        return new string(buffer[..Format.Stamp(buffer, new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)), DateTimeOffset.UtcNow, _zone, _texts.Format)]);
    }
}
