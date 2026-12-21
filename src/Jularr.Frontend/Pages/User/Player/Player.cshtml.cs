using Jularr.Backend.Service.Core;
using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace Jularr.Frontend.Pages.User.Player
{
    public sealed class PlayerModel(ReadPlaybackItemV1 read, ReadPlaybackTracksV1 readTracks, ReadPlaybackPreferencesV1 readPreferences, ReadPlaybackMarkersV1 readMarkers, ReadPlaybackChaptersV1 readChapters,
        ReadWorkV1 readWork, ReadWorkEpisodesV1 readEpisodes, ReadWorkCreditsV1 readCredits, IAntiforgery antiforgery, FrontendAssets assets, UiText texts) : JularrPage
    {
        // The next episode starts after this many seconds unless the viewer stops it; an album's next track follows at once.
        private const int EpisodeCountdownSeconds = 10;

        private PlaybackPreferencesV1? _preferences;
        private PlaybackItemV1? _item;
        private IReadOnlyList<PlaybackTrackV1> _tracks = [];
        private IReadOnlyList<PlaybackMarkerV1> _markers = [];
        private IReadOnlyList<PlaybackChapterV1> _chapters = [];
        private WorkDetailsV1? _work;
        private IReadOnlyList<WorkEpisodeV1> _episodes = [];
        private IReadOnlyList<WorkCreditV1> _credits = [];

        [BindProperty(SupportsGet = true)]
        public long Id { get; set; }

        protected override void Define(Page page)
        {
            page.Title("player.title");
            page.Asset("Modules/Player/player.entry.ts");
            page.Shell = false;
            page.IsPlayer = true;

            // The plan is requested with the browser's capabilities.
            if (_item is { } item)
            {
                var asset = item.MediaAssetId.ToString(CultureInfo.InvariantCulture);
                var context = MediaUnitLabel.Format(texts, item.WorkUnitTypeId, item.UnitNumber, item.ParentUnitNumber, item.UnitTitle);

                // A song shows its own title with the artist and album beneath, and the album's cover where a picture would be.
                var audio = item.MediaAssetTypeId == MediaAssetType.Audio ? new PlayerAudio(_work?.PosterUrl, string.Join(" · ", new[] { Artists(), item.CanonicalTitle }.Where(part => !string.IsNullOrWhiteSpace(part)))) : null;
                var title = audio is not null && !string.IsNullOrWhiteSpace(item.UnitTitle) ? item.UnitTitle : item.CanonicalTitle;
                var source = new PlayerSource(title, audio is null ? context : audio.Subtitle, "/Details/" + item.WorkId.ToString(CultureInfo.InvariantCulture), "/api/v1/playback/assets/" + asset + "/sessions",
                    "/api/v1/playback/sessions/", antiforgery.GetAndStoreTokens(HttpContext).RequestToken ?? "", null,
                    [.. _tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Audio).Select(Track)],
                    [.. _tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Subtitle).Select(Track)],
                    "/api/v1/playback/assets/" + asset + "/subtitles/",
                    item.PreviousMediaAssetId is { } previous ? "/Player/" + previous.ToString(CultureInfo.InvariantCulture) : null,
                    item.NextMediaAssetId is { } next ? "/Player/" + next.ToString(CultureInfo.InvariantCulture) : null,
                    texts.CanPreviewSeeking() ? "/api/v1/playback/assets/" + asset + "/trickplay" : null,
                    _preferences is { } preferences ? new PlayerPreferences(preferences.Speed, preferences.AutoplayNext,
                        item.WorkUnitTypeId == WorkUnitType.Episode ? EpisodeCountdownSeconds : 0, preferences.DeviceQuality.ToString(), "/api/v1/playback/preferences/speed",
                        preferences.IntroSkipModeTypeId.ToString(), preferences.OutroSkipModeTypeId.ToString(), preferences.SecondSubtitleLanguage,
                        texts.CanTranslateSubtitles() ? "/api/v1/playback/assets/" + asset + "/subtitle-translations" : null, preferences.ProfileLanguage) : null,
                    [.. _markers.Select(marker => new PlayerMarker(marker.MediaMarkerKindTypeId.ToString(), marker.StartMs / 1000d, marker.EndMs / 1000d))],
                    [.. _chapters.Select(chapter => new PlayerChapter(chapter.Title, chapter.StartMs / 1000d))],
                    "/Player/" + asset, audio);
                var player = new UiPlayer(source, assets);
                if (_work is { } work && audio is null)
                {
                    var panes = new List<IUiComponent>();
                    var tabs = new List<NavigationTab>();
                    if (_episodes.Count > 0)
                    {
                        tabs.Add(new("details.episodes", "#player-episodes", true));
                        panes.Add(new Div(_episodes.Select(episode => (IUiComponent)new EpisodeCard(assets,
                            MediaUnitLabel.Format(texts, WorkUnitType.Episode, episode.Number, episode.SeasonNumber, null) ?? "",
                            episode.Title, episode.ImageUrl, episode.RuntimeMinutes, "media.state." + episode.MediaStateTypeId,
                            episode.MediaAssetId is { } episodeAsset ? "/Player/" + episodeAsset.ToString(CultureInfo.InvariantCulture) : null)
                            .Progress(episode.IsCompleted ? episode.DurationMs : episode.ResumePositionMs, episode.DurationMs)
                            .Compact(episode.MediaAssetId == item.MediaAssetId)).ToArray()).Class("player__episodes").Attribute("id", "player-episodes"));
                    }
                    tabs.Add(new("media.details", "#player-details", _episodes.Count == 0));
                    var details = new Div(new H2(new ValueText(work.CanonicalTitle)), new P(new ValueText(work.Overview ?? "")),
                        new A(new Text("media.details")).Class("button").Attribute("href", source.BackHref).Attribute("data-action", "details")).Attribute("id", "player-details");
                    if (_episodes.Count > 0) details.Attribute("hidden", "hidden");
                    panes.Add(details);
                    player.Sidebar(new Div(new Div(new NavigationTabs(tabs, "nav.tabs")).Attribute("data-player-tabs", ""), new Div([.. panes])));
                    player.About(About(work, item, context));
                }
                page.Content.Add(player);
            }
            else if (FormError is not null)
            {
                page.Content.Add(new P(new Text(FormError.ResourceKey)).Class("player__status").Attribute("role", "alert"));
            }
        }

        // The screen of a phone held upright, under the small picture: the title, the episode or season line, a short summary and the episodes that follow (tapping one plays it).
        private IUiComponent About(WorkDetailsV1 work, PlaybackItemV1 item, string? context)
        {
            var index = _episodes.ToList().FindIndex(episode => episode.MediaAssetId == item.MediaAssetId);
            var summary = (index >= 0 ? _episodes[index].Overview : null) ?? work.Overview;
            var parts = new List<IUiComponent> { new H2(new ValueText(work.CanonicalTitle)).Class("player__about-title") };
            if (!string.IsNullOrWhiteSpace(context)) parts.Add(new P(new ValueText(context)).Class("player__about-context"));
            if (!string.IsNullOrWhiteSpace(summary)) parts.Add(new P(new ValueText(summary)).Class("player__about-summary"));
            var next = index < 0 ? [] : _episodes.Skip(index + 1).Where(episode => episode.MediaAssetId is not null).Take(10).ToArray();
            if (next.Length > 0)
            {
                parts.Add(new H3(new Text("player.upNext")).Class("player__about-heading"));
                parts.Add(new Div([.. next.Select(episode => (IUiComponent)new EpisodeCard(assets, MediaUnitLabel.Format(texts, WorkUnitType.Episode, episode.Number, episode.SeasonNumber, null) ?? "",
                    episode.Title, episode.ImageUrl, episode.RuntimeMinutes, "media.state." + episode.MediaStateTypeId, "/Player/" + episode.MediaAssetId!.Value.ToString(CultureInfo.InvariantCulture))
                    .Progress(episode.IsCompleted ? episode.DurationMs : episode.ResumePositionMs, episode.DurationMs).Compact())]).Class("player__upnext"));
            }

            return new Div([.. parts]);
        }

        public async Task<IActionResult> OnGetAsync()
        {
            await LoadDataAsync();
            PreparePage();
            return Page();
        }

        // What a cast device queues: this item and the ones that follow it by the player's own next rule, each with its label and the tracks the device can show.
        public async Task<IActionResult> OnGetQueueAsync(int count = 3)
        {
            var queue = new List<object>();
            long? assetId = Id;
            for (var index = 0; assetId is { } current && index <= Math.Clamp(count, 0, 6); index++)
            {
                var item = await read.ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(current), HttpContext.RequestAborted);
                var tracks = await readTracks.ExecuteAsync<BaseDataList<PlaybackTrackV1>>(new MediaAssetParametersV1(current), HttpContext.RequestAborted);
                var audio = tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Audio && track.IsSupported).Select((track, position) => (Track: track, Described: Track(track, position)));
                var subtitles = tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Subtitle && track.IsSupported).Select((track, position) => Track(track, position));
                queue.Add(new
                {
                    assetId = item.MediaAssetId,
                    title = item.CanonicalTitle,
                    context = MediaUnitLabel.Format(texts, item.WorkUnitTypeId, item.UnitNumber, item.ParentUnitNumber, item.UnitTitle) ?? "",
                    audio = audio.Select(pair => new { key = pair.Described.Key, label = pair.Described.Label, language = pair.Described.Language, selected = pair.Described.IsSelected }),
                    subtitles = subtitles.Select(track => new { key = track.Key, label = track.Label, language = track.Language, forced = track.IsForced, selected = track.IsSelected })
                });
                assetId = item.NextMediaAssetId;
            }

            return new JsonResult(queue);
        }

        protected override async Task LoadDataAsync()
        {
            _item = await read.ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(Id), HttpContext.RequestAborted);
            _tracks = await readTracks.ExecuteAsync<BaseDataList<PlaybackTrackV1>>(new MediaAssetParametersV1(Id), HttpContext.RequestAborted);
            _preferences = await readPreferences.ExecuteAsync<PlaybackPreferencesV1>(new PlaybackPreferencesParametersV1(), HttpContext.RequestAborted);
            _markers = await readMarkers.ExecuteAsync<BaseDataList<PlaybackMarkerV1>>(new MediaAssetParametersV1(Id), HttpContext.RequestAborted);
            _chapters = await readChapters.ExecuteAsync<BaseDataList<PlaybackChapterV1>>(new MediaAssetParametersV1(Id), HttpContext.RequestAborted);
            if (_item is { } item && texts.Can("profile.media.read", "Library"))
            {
                _work = await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(item.WorkId), HttpContext.RequestAborted);
                if (item.MediaAssetTypeId == MediaAssetType.Audio)
                {
                    _credits = await readCredits.ExecuteAsync<BaseDataList<WorkCreditV1>>(new WorkParametersV1(item.WorkId), HttpContext.RequestAborted);
                }
                if (item.ParentUnitNumber is { } season && item.WorkUnitTypeId == WorkUnitType.Episode)
                {
                    _episodes = await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(item.WorkId, (int)season), HttpContext.RequestAborted);
                }
            }
        }

        // The album's artists as the provider credited them.
        private string Artists() => string.Join(", ", _credits.Where(credit => credit.PersonRoleId == PersonRole.Artist).Select(credit => credit.Name).Distinct());

        // Language, then the track's own title and channel layout.
        private PlayerTrack Track(PlaybackTrackV1 track, int index)
        {
            var parts = new List<string> { LanguageLabel.Name(track.Language) ?? texts["player.track.unknown"] + " " + (index + 1).ToString(CultureInfo.InvariantCulture) };
            if (!string.IsNullOrWhiteSpace(track.Title)) parts.Add(track.Title);
            if (track.Channels is { } channels)
            {
                parts.Add(channels switch
                {
                    1 => texts["player.channels.mono"], 2 => texts["player.channels.stereo"], 6 => "5.1", 8 => "7.1",
                    _ => string.Format(CultureInfo.InvariantCulture, texts["player.channels.count"], channels)
                });
            }
            if (track.IsForced) parts.Add(texts["player.subtitles.forced"]);
            var key = track.MediaTrackTypeId == MediaTrackType.Audio ? track.Key[1..] : track.Key;
            return new PlayerTrack(key, string.Join(" · ", parts.Distinct(StringComparer.OrdinalIgnoreCase)), track.LanguageCode ?? track.Language, track.IsSelected, track.IsSupported, track.IsStyled, track.IsForced);
        }
    }
}
