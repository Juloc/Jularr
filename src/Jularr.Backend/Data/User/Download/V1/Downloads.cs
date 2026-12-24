using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Playback.V1;

namespace Jularr.Backend.Data.User.Download.V1
{
    // Everything a device needs to keep one film or episode: the file, its tracks, subtitles and marks, each with the route that serves it.
    public sealed class DownloadManifestV1(long mediaAssetId, long workId, string kind, string title, string? unitTitle, decimal? seasonNumber, decimal? episodeNumber,
        IReadOnlyList<DownloadVersionV1> versions, DownloadFileV1 file, IReadOnlyList<DownloadAudioV1> audio, IReadOnlyList<DownloadSubtitleV1> subtitles, string? fonts,
        IReadOnlyList<PlaybackMarkerV1> markers, IReadOnlyList<PlaybackChapterV1> chapters, string? posterRoute) : BaseResponse
    {
        public long MediaAssetId { get; } = mediaAssetId;
        public long WorkId { get; } = workId;

        // "film" or "episode".
        public string Kind { get; } = kind;
        public string Title { get; } = title;
        public string? UnitTitle { get; } = unitTitle;
        public decimal? SeasonNumber { get; } = seasonNumber;
        public decimal? EpisodeNumber { get; } = episodeNumber;
        public IReadOnlyList<DownloadVersionV1> Versions { get; } = versions;
        public DownloadFileV1 File { get; } = file;
        public IReadOnlyList<DownloadAudioV1> Audio { get; } = audio;
        public IReadOnlyList<DownloadSubtitleV1> Subtitles { get; } = subtitles;

        // The list of the file's own fonts when a styled subtitle needs them: read it first, then each font by its key.
        public string? Fonts { get; } = fonts;
        public IReadOnlyList<PlaybackMarkerV1> Markers { get; } = markers;
        public IReadOnlyList<PlaybackChapterV1> Chapters { get; } = chapters;
        public string? PosterRoute { get; } = posterRoute;
    }

    // A copy on offer. Only the original yet; a smaller one will follow with a state of its own and an estimated size.
    public sealed class DownloadVersionV1(string name, string state, long sizeBytes) : BaseResponse
    {
        public string Name { get; } = name;
        public string State { get; } = state;
        public long SizeBytes { get; } = sizeBytes;
    }

    public sealed class DownloadFileV1(string route, long sizeBytes, string container, string mime, int? width, int? height, long? durationMs, string? dynamicRange, string etag,
        string fingerprintAlgorithm, string fingerprint) : BaseResponse
    {
        public string Route { get; } = route;
        public long SizeBytes { get; } = sizeBytes;
        public string Container { get; } = container;
        public string Mime { get; } = mime;
        public int? Width { get; } = width;
        public int? Height { get; } = height;
        public long? DurationMs { get; } = durationMs;
        public string? DynamicRange { get; } = dynamicRange;
        public string Etag { get; } = etag;
        public string FingerprintAlgorithm { get; } = fingerprintAlgorithm;
        public string Fingerprint { get; } = fingerprint;
    }

    public sealed class DownloadAudioV1(int streamIndex, string? language, string? languageCode, string? title, int? channels, string? codec, bool isDefault) : BaseResponse
    {
        public int StreamIndex { get; } = streamIndex;
        public string? Language { get; } = language;
        public string? LanguageCode { get; } = languageCode;
        public string? Title { get; } = title;
        public int? Channels { get; } = channels;
        public string? Codec { get; } = codec;
        public bool IsDefault { get; } = isDefault;
    }

    public sealed class DownloadSubtitleV1(string key, string? language, string? languageCode, string? title, bool isForced, bool isDefault, string format, string route) : BaseResponse
    {
        public string Key { get; } = key;
        public string? Language { get; } = language;
        public string? LanguageCode { get; } = languageCode;
        public string? Title { get; } = title;
        public bool IsForced { get; } = isForced;
        public bool IsDefault { get; } = isDefault;

        // "vtt", "ass" or "pictures".
        public string Format { get; } = format;
        public string Route { get; } = route;
    }

    // The file's bytes: the response honours Range and If-Range against the entity tag.
    public sealed class DownloadContentV1(Stream content, string contentType, string etag) : BaseResponse, ITaggedFileOutput
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public Stream Content { get; } = content;

        [System.Text.Json.Serialization.JsonIgnore]
        public string ContentType { get; } = contentType;

        [System.Text.Json.Serialization.JsonIgnore]
        public string ETag { get; } = etag;
    }
}
