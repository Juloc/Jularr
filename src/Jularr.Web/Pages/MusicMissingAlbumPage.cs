using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// An album the library lacks (<c>/music/artists/{id}/missing/{release}</c>): its cover, title and year with "Request". The post makes the title Jularr keeps for it and requests that one, then goes back to the artist.
/// </summary>
// the artist to show the album; on the post: the title, who asks, the request
[Budget(Calls = 4, Trips = 48)]
[Page(MusicArtistPage.Path + "{id}/missing/{release}", Permissions.Session, MaxBody = 1024)]
public sealed class MusicMissingAlbumPage(BaseSessionBridge bridge, ReadMusicArtistV1 readArtist, OpenMissingAlbumV1 open, ReadAuthenticationV1 authentication, CreateRequestV1 create,
    WithdrawRequestV1 withdraw) : Page
{
    private long _artist;
    private MusicArtistReleaseV1? _release;
    private bool _off;

    public static string Of(long artistId, string releaseGroupId) =>
        MusicArtistPage.Path + artistId.ToString(CultureInfo.InvariantCulture) + "/missing/" + Uri.EscapeDataString(releaseGroupId);

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out _artist) || _artist <= 0) { c.Fail(NotFound()); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var artist = await readArtist.ExecuteAsync<MusicArtistV1>(new MusicArtistParametersV1(_artist), c.Ct);
            _release = artist.Missing.FirstOrDefault(release => release.ReleaseGroupId == c.Route("release"));
            if (_release is null) c.Fail(NotFound());
        }
        catch (KeyNotFoundException) { c.Fail(NotFound()); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var artist) || artist <= 0 || c.Route("release") is not { Length: > 0 } release)
            return PageResult.Fail(NotFound());
        long work;
        await using (var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct))
        {
            if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
            try { work = (await open.ExecuteAsync<MusicAlbumWorkV1>(new MusicMissingAlbumParametersV1(artist, release), default(NoData), c.Ct)).WorkId; }
            catch (KeyNotFoundException) { return PageResult.Fail(NotFound()); }
            catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_access")); }
            catch (SecurityException) { return PageResult.Redirect(MusicArtistPage.Path + artist.ToString(CultureInfo.InvariantCulture), "request.refused.off"); }
        }
        return await TitleRequest.RunAsync(c, form, work, bridge, authentication, create, withdraw);
    }

    private static Error NotFound() => Error.NotFound("album_not_found", "No such album.");

    public override void Define(PageBody page)
    {
        if (_off) { page.Title("music.title"); page.Add(new EmptyState(Ic.Alert, "music.off", "music.off_text")); return; }
        if (_release is not { } release) { page.Title("music.title"); return; }
        page.TitleOf(release.Title);
        page.WithoutHead();
        var back = MusicArtistPage.Path + _artist.ToString(CultureInfo.InvariantCulture);
        page.Add(new Compose((ref Html h) =>
        {
            h.Use("music.css");
            var action = Of(_artist, release.ReleaseGroupId);
            IComponent ask = new Compose((ref Html w) => PostButton.Write(ref w, action, "music.request", ButtonKind.Primary, Ic.Plus, false, TitleRequest.Fields(back)));
            new CoverHead(MusicPage.Art(release.CoverUrl), release.Title)
            {
                BackHref = back,
                Tags = release.FirstReleaseDate is { Length: >= 4 } date ? [date[..4]] : [],
                Actions = [ask],
            }.Write(ref h);
        }));
    }
}
