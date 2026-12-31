using System.Globalization;
using System.Security;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Web.Components;

namespace Jularr.Web.Pages;

/// <summary>
/// The big player, at an address of its own: over the whole window, without the menu. The program of the bar (which plays on when the page changes by script, base's way for a bar of sound) fills it with the
/// person's queue, also after a reload or in a second tab. A link to a file (<c>?file=</c>, with <c>t</c> in seconds) starts it: a song is sent on to its album's queue (<c>?album=&amp;song=</c>), an audiobook is loaded by the program.
/// Without such a link the page reads nothing on the server.
/// </summary>
[Page(Path, Base.Service.Permissions.Session), Budget(Calls = 2, Trips = 10)]
public sealed class ListenPage(BaseSessionBridge bridge, ReadPlaybackItemV1 readItem, ReadAlbumSongsV1 readSongs) : JularrPage(bridge)
{
    public const string Path = "/listen";

    public static string AddressOf(long asset) => Path + "?file=" + asset.ToString(CultureInfo.InvariantCulture);

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Query("file"), out var id)) return;
        await Loading(c, async () =>
        {
            // a file that is not there or not this person's: the program says so
            try
            {
                var item = await readItem.ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(id), c.Ct);
                if (item.WorkUnitTypeId != WorkUnitType.Track) return;
                var songs = await readSongs.ExecuteAsync<BaseDataList<SongV1>>(new MusicAlbumParametersV1(item.WorkId), c.Ct);
                if (songs.FirstOrDefault(song => song.MediaAssetId == id) is { } song)
                    c.Redirect(Path + "?album=" + item.WorkId.ToString(CultureInfo.InvariantCulture) + "&song=" + song.WorkUnitId.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception e) when (e is KeyNotFoundException or SecurityException or UnauthorizedAccessException) { }
        });
    }

    public override void Define(PageBody page) => page.Title("listen.title").WithoutHead().Add(new ListenPlayer.Stage());
}
