using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Backend.Service.User.Profile.V1;

namespace Jularr.Web.Pages;

/// <summary>The people of a title in their groups: the cast as large round faces, the others as lines beside them. Every person leads to <see cref="PersonPage"/>.</summary>
internal static class TitlePeople
{
    /// <summary>One or two people are facts of the overview; from three on they have a tab.</summary>
    public static bool Has(TitleBody t) => t.Work.MediaTypeId is MediaType.Movie or MediaType.Series && t.Credits.Select(x => x.PersonId).Distinct().Count() >= 3;

    public static MediaPeople All(TitleBody t) => new(Groups(t));

    public static PeopleGroup[] Groups(TitleBody t)
    {
        PeopleGroup Of(string key, string icon, params PersonRole[] roles) => new(key, icon, [.. t.Credits.Where(x => roles.Contains(x.PersonRoleId)).DistinctBy(x => x.PersonId)
            .Select(x => new MediaCredit(x.Name, string.IsNullOrWhiteSpace(x.Credit) ? MediaCards.Plain(t.Texts, "title.role." + x.PersonRoleId.ToString().ToLowerInvariant()) : x.Credit, MediaCards.Image(x.ImageUrl, 500), PersonPage.AddressOf(x.PersonId, t.Href(TitleBody.People))))]);
        var studio = string.IsNullOrWhiteSpace(t.Work.Studio) ? new PeopleGroup("title.fact.studio", Ic.Film) : new PeopleGroup("title.fact.studio", Ic.Film, new MediaCredit(t.Work.Studio, MediaCards.Plain(t.Texts, "title.fact.studio")));
        return [.. new[]
        {
            Of("title.role.actor", Ic.Users, PersonRole.Actor, PersonRole.GuestStar), Of("title.role.director", Ic.Video, PersonRole.Director, PersonRole.Creator), Of("title.people.writing", Ic.Edit, PersonRole.Writer, PersonRole.Author, PersonRole.Translator),
            Of("title.role.illustrator", Ic.Palette, PersonRole.Illustrator), Of("title.role.composer", Ic.Music, PersonRole.Composer, PersonRole.Artist), Of("title.role.narrator", Ic.Mic, PersonRole.Narrator), Of("title.role.developer", Ic.Code, PersonRole.Developer), studio,
        }.Where(group => group.People.Length > 0)];
    }
}

/// <summary>A person: their picture, their name and every title of theirs the profile may see, as the library's cards. Reached from the people of a title. A music artist of the library has the artist's page (<see cref="TitleArtist"/>).</summary>
// a music artist takes the artist's read, the genres of the three newest albums, the most played songs and the follow
[Page(Start + "{id}", Base.Service.Permissions.Session), Budget(Calls = 12, Trips = 60, Kb = 320)]
public sealed class PersonPage(BaseSessionBridge bridge, ReadPersonV1 read, ReadPersonWorksV1 readWorks, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, TextCatalog catalog,
    ReadMusicArtistV1 readArtist, ReadWorkV1 readWork, ReadArtistTopSongsV1 readTop, ReadMusicFollowV1 readFollow) : Page
{
    public const string Start = "/person/";

    private PersonV1? _person;
    private IReadOnlyList<LibraryItemV1> _works = [];
    private ReadProfileResultV1? _profile;
    private TextSet _texts = TextSet.Empty;
    private string _back = MyLibraryPage.Path;
    private int _size;
    private ArtistView? _artist;

    /// <param name="from">The page the person comes from, for the way back; null: the library.</param>
    public static string AddressOf(long id, string? from = null) => Start + id.ToString(CultureInfo.InvariantCulture) + (from is null ? "" : "?from=" + Uri.EscapeDataString(from));

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) { c.Fail(Error.NotFound("person_not_found", "No such person.")); return; }
        _back = RequestChecks.LocalOrNull(c.Query("from")) ?? MyLibraryPage.Path;
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _size = await MediaSizes.OfAsync(c);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _person = await read.ExecuteAsync<PersonV1>(new PersonParametersV1(id), c.Ct);
            _works = [.. (await readWorks.ExecuteAsync<PageResult<LibraryItemV1>>(new ReadPersonWorksParametersV1(id, 1, 100), c.Ct)).Items.OrderByDescending(x => x.ReleaseYear)];
            _profile = await TitleShelf.ProfileAsync(authentication, readProfile, c.Ct);
            _artist = await ReadArtistAsync(c, id);
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("person_not_found", "No such person.")); }
        catch (SecurityException) { c.Fail(Error.NotFound("person_not_found", "No such person.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    // null when the library has no album of the person as artist: the page stays the person's
    private async ValueTask<ArtistView?> ReadArtistAsync(PageContext c, long id)
    {
        var parameters = new MusicArtistParametersV1(id);
        MusicArtistV1 music;
        try { music = await readArtist.ExecuteAsync<MusicArtistV1>(parameters, c.Ct); }
        catch (KeyNotFoundException) { return null; }
        var genres = new List<string>(6);
        foreach (var album in music.Albums.OrderByDescending(x => x.Year).Take(3))
            genres.AddRange(((await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(album.WorkId), c.Ct)).Genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        IReadOnlyList<SongV1> songs = await readTop.ExecuteAsync<BaseDataList<SongV1>>(parameters, c.Ct);
        // following leads to requests: both need the right to request
        var may = (await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).Permissions.Contains("profile.requests.update", StringComparer.Ordinal);
        var follow = may ? await readFollow.ExecuteAsync<MusicFollowV1>(parameters, c.Ct) : null;
        var albums = music.Albums.Select(x => x.WorkId).Concat(music.Missing.Select(x => x.WorkId).OfType<long>()).ToHashSet();
        return new ArtistView(music, _texts, _back, [.. GenreWords.Shown(_texts, genres.Distinct(StringComparer.OrdinalIgnoreCase)).Take(3)], songs,
            [.. _works.Where(x => !albums.Contains(x.Id))], _profile, _size, follow, may);
    }

    public override void Define(PageBody page)
    {
        if (_person is not { } person) { page.Title("person.title"); return; }
        if (_artist is { } artist) { page.TitleOf(person.Name); TitleArtist.Define(page, artist); return; }
        page.TitleOf(person.Name).Back(_back);
        // the name stands in the page: the one way back is the arrow before the heading (a phone: in its bar)
        page.HeadInPage(MediaCards.Plain(_texts, "person.title"));
        page.Add(new PersonHead(person.Name, MediaCards.Image(person.ImageUrl, 500), new Text(MediaCards.Fill(_texts, _works.Count == 1 ? "person.one_title" : "person.titles", _works.Count))));
        page.Add(FavoriteHearts.Script);
        page.Add(_works.Count == 0 ? new EmptyState(Ic.Film, "person.none") { Compact = true } : new MediaRow([.. _works.Select(x => TitleShelf.Card(x, _texts, _profile, AddressOf(person.Id)))]) { Wrap = true, Size = _size, EagerFirst = 8 });
    }
}
