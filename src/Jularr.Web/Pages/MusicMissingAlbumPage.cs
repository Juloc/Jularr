using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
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
    private string _name = "";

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
            _name = artist.Artist.Name;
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
            // the base's cover head with a link as its second line (stopgap: base CoverHead with a linked Sub)
            var cover = MusicPage.Art(release.CoverUrl);
            h.Open(Tag.Div); h.Class("cover-head"u8);
            new CoverBackdrop(cover).Write(ref h);
            h.Open(Tag.Div); h.Class("cover-head-back"u8); new BackLink(back).Write(ref h); h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("cover-head-picture"u8);
            if (cover is not null) { h.Open(Tag.Img); h.Set(Attr.Src, cover); h.Set(Attr.Alt, ""); h.Close(Tag.Img); }
            h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("cover-head-names"u8);
            h.Open(Tag.H1); h.Class("cover-head-title"u8); h.Text(release.Title); h.Close(Tag.H1);
            h.Open(Tag.P); h.Class("cover-head-sub"u8); h.Open(Tag.A); h.Class("music-head-link"u8); h.Set(Attr.Href, back); h.Text(_name); h.Close(Tag.A); h.Close(Tag.P);
            h.Close(Tag.Div);
            h.Open(Tag.Ul); h.Class("cover-head-tags"u8);
            h.Open(Tag.Li); h.T("music.kind." + (release.AlbumKindId ?? AlbumKind.Album).ToString().ToLowerInvariant()); h.Close(Tag.Li);
            if (release.FirstReleaseDate is { Length: >= 4 } date) { h.Open(Tag.Li); h.Text(date[..4]); h.Close(Tag.Li); }
            h.Close(Tag.Ul);
            h.Open(Tag.Div); h.Class("cover-head-actions"u8);
            new Form(Of(_artist, release.ReleaseGroupId),
            [
                .. TitleRequest.Fields(back).Select(field => new HiddenField(field.Name, field.Value)),
                new Button("music.request", ButtonKind.Primary) { IconName = Ic.Plus, Size = ButtonSize.Large },
            ]).Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }));
    }
}
