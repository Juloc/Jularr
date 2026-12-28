using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Instance.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Instance.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Web.Pages;

/// <summary>Where the episodes stand while a video runs: in a panel over the picture, beside it, or under it.</summary>
public enum VideoForm { Panel, Beside, Under }

/// <summary>
/// The player of a film or an episode: the whole window is the picture, and everything one can choose lies over it. The server writes all of it; the program (<c>Modules/Player</c>, built by the old host) plays, and finds what it needs by the
/// <c>data-</c> attributes and the classes <c>player__…</c>. Music and audiobooks play in the bar of the frame, so their files lead to their title.
/// </summary>
// the mapped account and the capabilities, the file with its tracks, chapters and stretches, the person's preferences, the title and the season's episodes
[Page(Path, Permissions.Session), Budget(Calls = 8, Trips = 20)]
public sealed class VideoPage(BaseSessionBridge bridge, ReadPlaybackItemV1 readItem, ReadPlaybackTracksV1 readTracks, ReadPlaybackPreferencesV1 readPreferences, ReadPlaybackMarkersV1 readMarkers,
    ReadPlaybackChaptersV1 readChapters, ReadWorkV1 readWork, ReadWorkEpisodesV1 readEpisodes, ReadInstanceCapabilitiesV1 readCapabilities, IClientFiles? files = null) : Page
{
    public const string Path = "/watch/{mediaAssetId:long}";

    private VideoView? _view;
    private string? _title;
    private bool _off;

    public static string AddressOf(long asset, VideoForm form = VideoForm.Panel) =>
        "/watch/" + asset.ToString(CultureInfo.InvariantCulture) + (form == VideoForm.Panel ? "" : "?form=" + Word(form));

    internal static string Word(VideoForm form) => form switch { VideoForm.Beside => "b", VideoForm.Under => "c", _ => "a" };

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("mediaAssetId"), out var id)) { c.Fail(Error.NotFound("media_not_found", "No such file.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var asset = new MediaAssetParametersV1(id);
            var item = await readItem.ExecuteAsync<PlaybackItemV1>(asset, c.Ct);
            if (item.MediaAssetTypeId != MediaAssetType.Video) { c.Redirect(TitlePage.AddressOf(item.WorkId)); return; }
            _title = item.CanonicalTitle;
            if (files is null) return;
            var can = await readCapabilities.ExecuteAsync<InstanceCapabilitiesDetailsV1>(new ReadInstanceCapabilitiesParametersV1(), c.Ct);
            IReadOnlyList<WorkEpisodeV1> episodes = item is { WorkUnitTypeId: WorkUnitType.Episode, ParentUnitNumber: { } season }
                ? [.. await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(item.WorkId, (int)season), c.Ct)] : [];
            _view = new VideoView(files.Url("Modules/Player/video.entry.ts"))
            {
                Form = c.Query("form") switch { "b" => VideoForm.Beside, "c" => VideoForm.Under, _ => VideoForm.Panel },
                Item = item,
                Work = await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(item.WorkId), c.Ct),
                Tracks = [.. await readTracks.ExecuteAsync<BaseDataList<PlaybackTrackV1>>(asset, c.Ct)],
                Markers = [.. await readMarkers.ExecuteAsync<BaseDataList<PlaybackMarkerV1>>(asset, c.Ct)],
                Chapters = [.. await readChapters.ExecuteAsync<BaseDataList<PlaybackChapterV1>>(asset, c.Ct)],
                Preferences = await readPreferences.ExecuteAsync<PlaybackPreferencesV1>(new PlaybackPreferencesParametersV1(), c.Ct),
                Episodes = [.. episodes.Where(episode => episode.MediaAssetId is not null)],
                Previews = can.Modules.Contains("Trickplay", StringComparer.Ordinal),
                Translates = can.Modules.Contains("Translation", StringComparer.Ordinal),
            };
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("media_not_found", "No such file.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
        catch (SecurityException) { _off = true; }
    }

    public override void Define(PageBody page)
    {
        if (_title is { } title) page.TitleOf(title); else page.Title("video.title");
        if (_view is not { } view) { page.Add(new EmptyState(Ic.Film, _off ? "video.off" : "player_place.plays", _off ? "video.off_text" : "player_place.text")); return; }
        page.Alone("dark").Streams();
        page.Add(view);
    }
}
