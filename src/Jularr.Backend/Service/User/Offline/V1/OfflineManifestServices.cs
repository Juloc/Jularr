using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Offline;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Offline.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Nas;

namespace Jularr.Backend.Service.User.Offline.V1
{
    // What a device needs to keep this film or episode. It only reads: nothing is converted, extracted or started.
    [SentByItself]
    [ExecutesOnGet]
    [ServiceEndpoint("GET", "/api/v1/offline/media/{mediaAssetId:long}/manifest")]
    public sealed class ReadOfflineManifestV1 : OfflineService
    {
        private const int MaximumTracks = 64;
        private const int MaximumChapters = 1000;
        private readonly PlaybackSubtitles _subtitles;

        internal ReadOfflineManifestV1(StorageAccess storage, WakeOnLanClient wake, WorkSignals signals, PlaybackSubtitles subtitles) : base(storage, wake, signals)
        {
            _subtitles = subtitles;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<OfflineManifestV1>()];

        protected override async Task<IServiceOutput> OnExecute()
        {
            var assetId = Parameters.MediaAssetId;
            var profileId = Auth.ProfileId!.Value;
            var (source, rows, markers, chapters) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var source = await OfflineSources.FindAsync(ctx, assetId, profileId, ct);
                var rows = await PlaybackTrackSources.ReadRowsAsync(ctx, assetId, profileId, ct);
                var markers = await PlaybackMarkerSources.ReadMarkersAsync(ctx, assetId, profileId, ct);
                var chapters = await PlaybackMarkerSources.ReadChaptersAsync(ctx, assetId, profileId, ct);
                return (source, rows, markers, chapters);
            }, CancellationToken, SqlAccessMode.ReadOnly);

            // The file itself is only looked at with no transaction open.
            var (_, _, content, etag) = await OpenAsync(OfflineSources.Place(source));
            await using var opened = content;
            var fingerprint = await OfflineFingerprint.ComputeAsync(content, CancellationToken);

            var asset = "/api/v1/playback/assets/" + assetId.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
            var (container, contentType) = LibraryFileTypes.GetStream(source.RelativePath);
            var subtitles = Subtitles(rows, asset);
            var file = new OfflineFileV1("/api/v1/offline/media/" + assetId.ToString(global::System.Globalization.CultureInfo.InvariantCulture) + "/content", content.Length, container, contentType,
                source.VideoCodec, source.BitDepth, source.Width, source.Height, source.DurationMs, source.DynamicRange, etag, OfflineFingerprint.Algorithm, fingerprint);
            var audio = rows.Where(row => row.MediaTrackTypeId == MediaTrackType.Audio).Take(MaximumTracks)
                .Select(row => new OfflineAudioV1(row.StreamIndex!.Value, row.Language, LanguageCodes.ToTwoLetter(row.Language), row.Title, row.Channels, row.Codec, row.IsDefault)).ToList();
            return new OfflineManifestV1(source.MediaAssetId, source.WorkId, source.MediaTypeId == MediaType.Movie ? "film" : "episode", source.Title, source.UnitTitle,
                source.SeasonNumber, source.EpisodeNumber, [new OfflineVersionV1("original", "ready", content.Length)], file, audio, subtitles,
                HasFonts(source.RelativePath, subtitles) ? asset + "/fonts" : null, markers, [.. chapters.Take(MaximumChapters)], Poster(source));
        }

        // Only a Matroska file carries fonts of its own, and only a styled subtitle draws with them.
        private static bool HasFonts(string relativePath, List<OfflineSubtitleV1> subtitles) =>
            Path.GetExtension(relativePath).Equals(".mkv", StringComparison.OrdinalIgnoreCase) && subtitles.Any(track => track.Format == "ass");

        // The subtitles the player could show, each with the route that gives the whole track.
        private List<OfflineSubtitleV1> Subtitles(IReadOnlyList<PlaybackTrackRowData> rows, string asset) =>
            [.. rows.Where(row => row.MediaTrackTypeId == MediaTrackType.Subtitle)
                .Select(row => (Row: row, Track: PlaybackTrackSources.Describe(row, _subtitles.CanConvert)))
                .Where(item => item.Track.IsSupported || item.Track.IsPicture && _subtitles.CanConvert)
                .Take(MaximumTracks)
                .Select(item =>
                {
                    var format = item.Track.IsPicture ? "pictures" : item.Track.IsStyled ? "ass" : "vtt";
                    var route = asset + "/subtitles/" + item.Track.Key + (format == "pictures" ? "/pictures" : format == "ass" ? "?styled=true" : "");
                    return new OfflineSubtitleV1(item.Track.Key, item.Track.Language, item.Track.LanguageCode, item.Track.Title, item.Track.IsForced, item.Row.IsDefault, format, route);
                })];

        private static string? Poster(OfflineSourceData source) =>
            source.PosterUrl is not { } url ? null
            : CoverPaths.IsLocal(url) ? url
            : Integrations.Logic.Media.CoverClient.IsProviderAddress(url) ? CoverPaths.External(url, CoverPaths.ExternalWidths[^2])
            : null;
    }
}
