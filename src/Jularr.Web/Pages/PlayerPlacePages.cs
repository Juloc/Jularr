using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The address of the old player, which opened any file: it leads to where that file is now (a film to the player, music and audiobooks to the big player, a game to play, a book to the reader), for bookmarks, old notices and apps that were not
/// updated. A visitor signs in first and comes back; a file that is not there or not this person's is not found.
/// </summary>
[Page("/Player/{id}", Base.Service.Permissions.Session), Budget(Calls = 1, Trips = 6)]
public sealed class PlayerPlacePage(BaseSessionBridge bridge, ReadPlaybackItemV1 read) : JularrPage(bridge)
{
    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) { Missing(c); return; }
        await Loading(c, async () =>
        {
            try
            {
                var item = await read.ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(id), c.Ct);
                var number = id.ToString(CultureInfo.InvariantCulture);
                c.Redirect(item.MediaAssetTypeId switch
                {
                    MediaAssetType.Video => VideoPage.AddressOf(id),
                    MediaAssetType.Game => "/play/" + number,
                    MediaAssetType.Ebook or MediaAssetType.Comic => "/reader/" + number,
                    // the big player starts it: a song in the queue of its album, an audiobook by its file, from the second the old address named
                    _ => "/listen?file=" + number + (c.Request.HttpContext.Request.Query["t"] is [{ Length: > 0 } second, ..] ? "&t=" + Uri.EscapeDataString(second) : "")
                });
            }
            catch (Exception e) when (e is KeyNotFoundException or SecurityException or UnauthorizedAccessException) { Missing(c); }
        });
    }

    private static void Missing(PageContext c) => c.Fail(Error.NotFound("media_not_found", "No such file."));

    public override void Define(PageBody page) => page.Title("video.title");
}

/// <summary>
/// Where the reader stands while this host has none of its own: one friendly page that says so and leads back to the title, instead of an error for every "Read". In a process that also serves the old host its page answers first
/// (its address takes a number only, which is the closer match), so there nobody sees this one.
/// </summary>
[Page("/Read/{id}", Base.Service.Permissions.Session), Budget(Calls = 1, Trips = 6)]
public sealed class ReaderPlacePage(BaseSessionBridge bridge, ReadPlaybackItemV1 read) : JularrPage(bridge)
{
    private PlaybackItemV1? _item;

    public override async ValueTask Load(PageContext c)
    {
        // nothing of the title is told to somebody who may not see it: then the page says its one sentence and leads to the library
        if (!TitlePage.TryId(c.Route("id"), out var id)) return;
        await using var scope = await Bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return;
        try { _item = await read.ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(id), c.Ct); }
        catch (Exception e) when (e is KeyNotFoundException or SecurityException or UnauthorizedAccessException) { }
    }

    public override void Define(PageBody page)
    {
        if (_item is { } item) page.TitleOf(item.CanonicalTitle); else page.Title("title.title");
        page.Add(_item is { } known ? new EmptyState(Ic.Book, "player_place.reads", "player_place.text", TitlePage.AddressOf(known.WorkId), "player_place.back", Ic.Left)
            : new EmptyState(Ic.Book, "player_place.reads", "player_place.text", MyLibraryPage.Path, "player_place.library", Ic.Left));
    }
}
