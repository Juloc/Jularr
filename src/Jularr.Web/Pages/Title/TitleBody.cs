using System.Globalization;
using System.Security;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.AniList.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Game.V1;
using Jularr.Backend.Service.User.Listening.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>What <see cref="TitlePage"/> has read for its head and gives on to the panels under it.</summary>
internal sealed record TitleKnown(WorkDetailsV1 Work, IReadOnlyList<WorkSeasonV1> Seasons, IReadOnlyList<WorkEpisodeV1> Episodes, IReadOnlyList<WorkUnitItemV1> Units, IReadOnlyList<WorkCreditV1> Credits, IReadOnlyList<WorkAvailabilityV1> Files, TitleNext? Next, WorkAniListV1? AniList, WorkAniListV1? AniListShown);

/// <summary>
/// What stands under the head of a title: which tabs its kind has (the overview first and open first) and what each shows. <see cref="ReadAsync"/> reads only what the open tab needs. The episodes of a series are the page's own (<see cref="TitlePage"/>); everything else is one file per subject:
/// <see cref="TitleOverview"/>, <see cref="TitlePeople"/>, <see cref="TitleSimilar"/>, <see cref="TitleAniList"/>, <see cref="TitleVolumes"/> (manga, light novels), <see cref="TitleBook"/>, <see cref="TitleAudiobook"/> (its recordings), <see cref="TitleFilm"/>, <see cref="TitleAlbum"/>, <see cref="TitleGame"/>.
/// </summary>
internal sealed class TitleBody
{
    public const string Over = "over", Units = "units", People = "people", Similar = "like", AniList = "anilist", Series = "series", Saves = "saves";

    private const string Volume = "band", Listen = "hoeren";
    public const string SongWord = "song";

    public required TitleKnown Known { get; init; }
    public required TextSet Texts { get; init; }

    /// <summary>The list the person came from; it travels through every link.</summary>
    public string? From { get; init; }
    public bool Admin { get; init; }
    public bool List { get; init; }

    /// <summary>The volume that is open (its number; -1: none on purpose).</summary>
    public decimal? OpenVolume { get; init; }
    /// <summary>The chapters of the recording are shown in the place of the text's.</summary>
    public bool Listens { get; init; }
    /// <summary>The song of a record the person came to see (<c>?song=</c>): its row is marked.</summary>
    public long? Song { get; init; }
    public string Tab { get; private set; } = Over;

    /// <summary>How large the covers of a row of titles are: as the person set them on Discover.</summary>
    public int Size { get; private init; }

    public WorkLanguagesV1? Languages { get; private set; }
    public IReadOnlyList<WorkEditionV1> BookEditions { get; private set; } = [];
    public IReadOnlyList<WorkAvailabilityV1> Files { get; private set; } = [];
    public IReadOnlyList<AudiobookV1> Audiobooks { get; private set; } = [];
    /// <summary>The recording with its own chapters: the chosen edition's, else the first that is here.</summary>
    public AudiobookDetailV1? Recording { get; private set; }
    public IReadOnlyList<SongV1> Songs { get; private set; } = [];
    public IReadOnlyList<LibraryItemV1> SeriesTitles { get; private set; } = [];
    public IReadOnlyList<(WorkAvailabilityV1 File, GameSaveEntryV1 Save)> GameSaves { get; private set; } = [];
    /// <summary>What a game's own page knows of each platform that plays here: its file's name (the region stands in it) and the play time.</summary>
    public IReadOnlyDictionary<long, GameV1> Games { get; private set; } = new Dictionary<long, GameV1>();
    public ReadProfileResultV1? Profile { get; private set; }
    /// <summary>What belongs to the title (sequel, source, adaptation...), on the tab of similar titles; not what the tab of the series shows.</summary>
    public IReadOnlyList<RelatedTitle> Related { get; private set; } = [];
    /// <summary>The person may link and unlink titles.</summary>
    public bool MayRelate { get; private set; }
    /// <summary>The entry the open tab is about: the season's that is shown.</summary>
    public TitleAniListState? AniListState { get; private set; }

    public WorkDetailsV1 Work => Known.Work;
    public IReadOnlyList<WorkCreditV1> Credits => Known.Credits;

    /// <summary>A book that is read volume by volume: a manga, a light novel, or any book that has volumes of its own.</summary>
    public bool IsVolumes => IsVolumeWork(Work, Known.Units);
    public bool IsBook => Work.MediaTypeId == MediaType.Book && !IsVolumes;

    /// <summary>A book that is only here to listen to: its cover is the recording's square one.</summary>
    public bool OnlyListens => IsBook && Audiobooks.Count > 0 && Files.Where(x => x.IsAvailable).All(x => x.MediaAssetTypeId == MediaAssetType.Audio);

    /// <summary>The recording to go on with: of those begun the one heard last (the list comes in that order).</summary>
    public AudiobookV1? Listening => Audiobooks.FirstOrDefault(x => x.PositionMs is > 0 && !x.IsCompleted);

    private static bool IsVolumeWork(WorkDetailsV1 work, IReadOnlyList<WorkUnitItemV1> units) => work.MediaTypeId == MediaType.Book && (work.MediaSubtypeId is MediaSubtype.Manga or MediaSubtype.LightNovel || units.Any(x => x.WorkUnitTypeId == WorkUnitType.Volume));

    public static bool HasAniList(WorkDetailsV1 work) => work.AniListId is not null || work.MediaSubtypeId is not null;

    /// <summary>The tabs that make sense for this title, in the order they stand: the overview first.</summary>
    public IEnumerable<(string Key, string Text)> Tabs()
    {
        string Word(string key) => MediaCards.Plain(Texts, key);
        yield return (Over, Word("title.tab.over"));
        if (Known.Seasons.Count > 0) yield return (Units, Word("title.tab.episodes"));
        else if (IsVolumes && Known.Units.Count > 0) yield return (Units, Word(Known.Units.Any(x => x.WorkUnitTypeId == WorkUnitType.Volume) ? "title.tab.volumes" : "title.tab.chapters"));
        if (IsBook && Work.FranchiseId is not null) yield return (Series, Word("title.tab.series"));
        if (TitlePeople.Has(this)) yield return (People, Word("title.people"));
        if (Work.MediaTypeId == MediaType.Game && Known.Files.Any(x => x.IsEmulated)) yield return (Saves, Word("title.tab.saves"));
        yield return (Similar, Word("title.similar"));
        if (HasAniList(Work)) yield return (AniList, "AniList");
    }

    public WorkCreditV1? Artist => Credits.FirstOrDefault(x => x.PersonRoleId == PersonRole.Artist);

    /// <summary>Everybody an album is by.</summary>
    public IEnumerable<WorkCreditV1> Artists => Credits.Where(x => x.PersonRoleId == PersonRole.Artist).DistinctBy(x => x.PersonId);

    /// <summary>The artist's own picture (the music pages'), else the one the person has; null when neither.</summary>
    public string? ArtistPicture { get; private set; }

    /// <summary>The address of the page with another choice; only what differs from the page as it opens stands in it.</summary>
    public string Href(string? tab = null, decimal? volume = null, bool? list = null, bool? listen = null)
    {
        var query = new List<string>(5); var number = CultureInfo.InvariantCulture;
        if ((tab ?? Tab) != Over) query.Add("tab=" + (tab ?? Tab));
        if ((volume ?? (tab is null ? OpenVolume : null)) is { } open) query.Add(Volume + "=" + open.ToString("0.###", number));
        if (list ?? List) query.Add("view=list");
        if (listen ?? (tab is null && Listens)) query.Add(Listen + "=1");
        if (tab is null && Tab == AniList && AniListState?.Entry.MediaId is { } entry && entry != Known.AniList?.MediaId) query.Add(TitleAniList.Which + "=" + entry.ToString(number));
        if (From is not null) query.Add("from=" + Uri.EscapeDataString(From));
        return TitlePage.AddressOf(Work.Id) + (query.Count == 0 ? "" : "?" + string.Join('&', query));
    }

    public string Day(DateOnly day) => TitlePage.Day(Texts, day);

    public static async Task<TitleBody> ReadAsync(PageContext c, TitleKnown known, TextSet texts, string? from, bool admin)
    {
        var number = CultureInfo.InvariantCulture;
        var body = new TitleBody
        {
            Size = await MediaSizes.OfAsync(c),
            Known = known, Texts = texts, From = from, Admin = admin, List = c.Query("view") == "list", Listens = c.Query(Listen) == "1", Song = long.TryParse(c.Query(SongWord), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var song) ? song : null,
            OpenVolume = decimal.TryParse(c.Query(Volume), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, number, out var volume) ? volume : null,
        };
        if (known.AniListShown is { } entry)
        {
            body.AniListState = TitleAniListState.Of(entry);
        }
        body.Tab = c.Query("tab") is { } asked && body.Tabs().Any(tab => tab.Key == asked) ? asked : Over;
        if (body.Tab == AniList && body.AniListState is { Here.Gone: false } place)
            body.AniListState = place with { CanUndo = await TitleAniListState.WasAsync(c, known.Work.Id, place.Entry.MediaId) is not null, IsPreview = PreviewMode.IsOn(c.Request.HttpContext.RequestServices.GetRequiredService<IConfiguration>()) };
        await body.ReadTabAsync(c);
        if (known.Work.MediaTypeId == MediaType.Music && body.Artist is { } artist)
        {
            body.ArtistPicture = artist.ImageUrl;
            // the music pages' picture only when this host can show it, else the person's stays
            try { if ((await c.Request.HttpContext.RequestServices.GetRequiredService<ReadMusicArtistHeadV1>().ExecuteAsync<MusicArtistHeadV1>(new MusicArtistParametersV1(artist.PersonId), c.Ct)).PictureUrl is { } own && MediaCards.Image(own) is not null) body.ArtistPicture = own; }
            catch (SecurityException) { }
            catch (KeyNotFoundException) { }
        }
        return body;
    }

    private async Task ReadTabAsync(PageContext c)
    {
        var services = c.Request.HttpContext.RequestServices;
        T Of<T>() where T : notnull => services.GetRequiredService<T>();
        var title = new WorkParametersV1(Work.Id);
        // a module that is off or a right that is missing leaves its block out, it never takes the page away
        async Task Try(Func<Task> read) { try { await read(); } catch (SecurityException) { } catch (KeyNotFoundException) { } }
        async Task ReadFiles() => Files = Known.Files.Count > 0 && Work.MediaTypeId != MediaType.Book ? Known.Files : [.. (await Of<ReadWorkAvailabilityV1>().ExecuteAsync<PageResult<WorkAvailabilityV1>>(new ReadWorkAvailabilityParametersV1(Work.Id, 1, 100), c.Ct)).Items];
        async Task ReadSeries()
        {
            if (Work.FranchiseId is not { } series) return;
            await Try(async () => SeriesTitles = [.. (await Of<ReadFranchiseWorksV1>().ExecuteAsync<PageResult<LibraryItemV1>>(new FranchiseWorksParametersV1(series), c.Ct)).Items]);
            Profile = await TitleShelf.ProfileAsync(Of<ReadAuthenticationV1>(), Of<ReadProfileV1>(), c.Ct);
        }
        async Task ReadRelated()
        {
            var who = await Of<ReadAuthenticationV1>().ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            MayRelate = who.Permissions.Contains(TitleRelated.Permission, StringComparer.Ordinal);
            await Try(async () =>
            {
                IReadOnlyList<WorkRelationV1> found = await Of<ReadWorkRelationsV1>().ExecuteAsync<BaseDataList<WorkRelationV1>>(title, c.Ct);
                // the tab of the series shows its titles already
                if (found.Count > 0 && IsBook && Work.FranchiseId is { } series)
                {
                    var shown = (await Of<ReadFranchiseWorksV1>().ExecuteAsync<PageResult<LibraryItemV1>>(new FranchiseWorksParametersV1(series), c.Ct)).Items.Select(x => x.Id).ToHashSet();
                    found = [.. found.Where(x => !shown.Contains(x.RelatedWorkId))];
                }
                if (found.Count == 0) return;
                var ids = found.Select(x => x.RelatedWorkId).Distinct().Take(MediaListQuery.PageSize).ToArray();
                var cards = (await Of<ReadDiscoverStoredV1>().ExecuteAsync<PageResult<DiscoverStoredItemV1>>(new ReadDiscoverStoredDataV1(includeDetails: true, workIds: ids), c.Ct)).Items.ToDictionary(x => x.Id);
                Related = [.. found.Select(x => new RelatedTitle(x, cards.GetValueOrDefault(x.RelatedWorkId)))];
                Profile = await TitleShelf.ProfileAsync(Of<ReadAuthenticationV1>(), Of<ReadProfileV1>(), c.Ct);
            });
        }
        // a game is here for a few platforms: one read of each, no more than eight
        async Task ReadSaves()
        {
            var saves = new List<(WorkAvailabilityV1, GameSaveEntryV1)>(); var games = new Dictionary<long, GameV1>();
            foreach (var file in Files.Where(x => x.IsEmulated).Take(8))
                await Try(async () =>
                {
                    games[file.Id] = await Of<ReadGameV1>().ExecuteAsync<GameV1>(new GameParametersV1(file.Id), c.Ct);
                    saves.AddRange((await Of<ReadGameSaveEntriesV1>().ExecuteAsync<BaseDataList<GameSaveEntryV1>>(new GameParametersV1(file.Id), c.Ct)).Select(x => (file, x)));
                });
            (GameSaves, Games) = (saves, games);
        }
        // the head goes on with a recording whichever tab is open
        if (IsBook)
        {
            await ReadFiles();
            await Try(async () => Audiobooks = await Of<ReadWorkAudiobooksV1>().ExecuteAsync<BaseDataList<AudiobookV1>>(title, c.Ct));
        }
        switch (Tab)
        {
            case Over:
                Languages = await Of<ReadWorkLanguagesV1>().ExecuteAsync<WorkLanguagesV1>(title, c.Ct);
                if (IsBook || Work.MediaTypeId is MediaType.Movie or MediaType.Game) { BookEditions = await Of<ReadWorkEditionsV1>().ExecuteAsync<BaseDataList<WorkEditionV1>>(title, c.Ct); if (!IsBook) await ReadFiles(); }
                if (IsBook) await Try(async () =>
                {
                    if ((Listening ?? Audiobooks.FirstOrDefault()) is { } recording) Recording = await Of<ReadAudiobookV1>().ExecuteAsync<AudiobookDetailV1>(new MediaAssetParametersV1(recording.MediaAssetId), c.Ct);
                });
                if (Work.MediaTypeId == MediaType.Music) await Try(async () => Songs = await Of<ReadAlbumSongsV1>().ExecuteAsync<BaseDataList<SongV1>>(new MusicAlbumParametersV1(Work.Id), c.Ct));
                if (Work.MediaTypeId == MediaType.Game) await ReadSaves();
                break;
            case Series: await ReadSeries(); break;
            case Similar: await ReadRelated(); break;
            case Saves:
                await ReadFiles();
                await ReadSaves();
                break;
        }
    }

    /// <summary>What the open tab shows; the episodes of a series are not here (<see cref="TitlePage"/> has them).</summary>
    public IComponent[] Show() => Tab switch
    {
        Units => TitleVolumes.Shelf(this),
        People => [TitlePeople.All(this)],
        Similar => [new EpisodeHead(null, new Capsule("title.view", new NavLink(Href(list: false), "title.view.tiles", !List, "grid"), new NavLink(Href(list: true), "title.view.list", List, Ic.List)) { IconsOnly = true }) { Sizer = new MediaSizer(Size) { SaveTo = MediaSizePage.Path } },
            .. MayRelate ? new IComponent[] { new El(Tag.Div, new LinkButton(TitleRelated.AddAddress(Work.Id), "title.related.add", ButtonKind.Neutral) { IconName = Ic.Plus, Dialog = true }) } : [],
            .. Related.Count > 0 ? new[] { TitleRelated.Row(Work.Id, Related, Texts, Profile, Href(), List, Size, MayRelate) } : [], TitleSimilar.Of(Work.Id, List, Related.Count > 0)],
        AniList => TitleAniList.Show(this),
        Series => [Shelf(SeriesTitles)],
        Saves => TitleGame.Saves(this),
        _ => Work.MediaTypeId switch
        {
            MediaType.Music => TitleAlbum.Overview(this),
            MediaType.Game => TitleGame.Overview(this),
            _ => IsBook ? TitleBook.Overview(this) : TitleOverview.Show(this),
        },
    };

    private MediaRow Shelf(IReadOnlyList<LibraryItemV1> titles) => new([.. titles.Select(x => TitleShelf.Card(x, Texts, Profile, Href()))]) { Wrap = true, Size = Size, EagerFirst = 8 };
}
