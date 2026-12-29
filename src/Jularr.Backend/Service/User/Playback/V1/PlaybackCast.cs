using System.Globalization;
using System.Security.Cryptography;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.DataProtection;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // A cast device cannot sign in. It gets an address that names one playback session of one profile, signed by the server and valid for a limited time.
    internal sealed class PlaybackCastTokens
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
        private readonly ITimeLimitedDataProtector _protector;

        public PlaybackCastTokens(IDataProtectionProvider protection)
        {
            _protector = protection.CreateProtector("Jularr.Playback.Cast.V1").ToTimeLimitedDataProtector();
        }

        public string Issue(Guid sessionId, long profileId) => _protector.Protect(sessionId.ToString("D") + "|" + profileId.ToString(CultureInfo.InvariantCulture), Lifetime);

        // An address that is forged, expired or from another installation names nothing.
        public (Guid SessionId, long ProfileId) Read(string token)
        {
            try
            {
                var parts = _protector.Unprotect(token).Split('|');
                if (parts.Length == 2 && Guid.TryParseExact(parts[0], "D", out var sessionId) && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var profileId))
                {
                    return (sessionId, profileId);
                }
            }
            catch (Exception exception) when (exception is CryptographicException or FormatException)
            {
            }

            throw new KeyNotFoundException("The cast address is unavailable.");
        }
    }

    [ServiceEndpoint("GET", "/api/v1/playback/sessions/{playbackSessionId:guid}/cast")]
    public sealed class ReadPlaybackCastV1 : UserService<PlaybackSessionParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;
        private readonly PlaybackCastTokens _tokens;

        internal ReadPlaybackCastV1(PlaybackTranscodes transcodes, PlaybackCastTokens tokens)
        {
            _transcodes = transcodes;
            _tokens = tokens;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackCastV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSessionParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSessionParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            // A conversion of the asking profile hands over its HLS address, a direct session the address of its file.
            var profileId = Auth.ProfileId!.Value;
            var name = "playlist.m3u8";
            if (_transcodes.Find(Parameters.PlaybackSessionId, profileId) is null)
            {
                var file = await PlaybackSessionFiles.ReadAsync(Context, Parameters.PlaybackSessionId, profileId, CancellationToken);
                if (file.PlaybackModeTypeId != PlaybackModeType.DirectPlay)
                {
                    throw new KeyNotFoundException("The playback session is not active.");
                }

                name = "stream";
            }

            return new PlaybackCastV1("/api/v1/cast/" + _tokens.Issue(Parameters.PlaybackSessionId, profileId) + "/" + name);
        }
    }

    // The file of a direct session, with byte ranges, for a player that cannot sign in.
    [ServiceEndpoint("GET", "/api/v1/cast/{castToken}/stream", RateLimit = ServiceApi.CastRateLimit)]
    public sealed class ReadCastStreamV1 : PublicService<CastPlaylistParametersV1>
    {
        private readonly StorageAccess _storage;
        private readonly PlaybackCastTokens _tokens;

        internal ReadCastStreamV1(StorageAccess storage, PlaybackCastTokens tokens)
        {
            _storage = storage;
            _tokens = tokens;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CastStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(CastPlaylistParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var (sessionId, profileId) = _tokens.Read(Parameters.CastToken);
            var file = await PlaybackSessionFiles.ReadAsync(Context, sessionId, profileId, CancellationToken);
            // The address of a conversion never opens the original file.
            if (file.PlaybackModeTypeId != PlaybackModeType.DirectPlay)
            {
                throw new KeyNotFoundException("The playback session is not active.");
            }

            var (content, contentType) = await PlaybackSessionFiles.OpenAsync(Context, _storage, file, CancellationToken);
            return new CastStreamV1(content, contentType);
        }
    }

    // The addresses of a cast device for a conversion: the playlist and its segments (relative to the playlist, under the same token).
    [ServiceEndpoint("GET", "/api/v1/cast/{castToken}/playlist.m3u8", RateLimit = ServiceApi.CastRateLimit)]
    public sealed class ReadCastPlaylistV1 : PublicService<CastPlaylistParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;
        private readonly PlaybackCastTokens _tokens;

        internal ReadCastPlaylistV1(PlaybackTranscodes transcodes, PlaybackCastTokens tokens)
        {
            _transcodes = transcodes;
            _tokens = tokens;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CastPlaylistV1>()];
        protected override ModuleRequirement GetInstanceModules(CastPlaylistParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");

        protected override Task<IServiceOutput> OnRead()
        {
            var (sessionId, profileId) = _tokens.Read(Parameters.CastToken);
            var source = _transcodes.Find(sessionId, profileId) ?? throw new KeyNotFoundException("The playback session is not active.");
            return Task.FromResult<IServiceOutput>(new CastPlaylistV1(PlaybackTranscodes.BuildPlaylist(source)));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/cast/{castToken}/segments/{index:int}.ts", RateLimit = ServiceApi.CastRateLimit)]
    public sealed class ReadCastSegmentV1 : PublicService<CastSegmentParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;
        private readonly PlaybackCastTokens _tokens;

        internal ReadCastSegmentV1(PlaybackTranscodes transcodes, PlaybackCastTokens tokens)
        {
            _transcodes = transcodes;
            _tokens = tokens;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CastSegmentV1>()];
        protected override ModuleRequirement GetInstanceModules(CastSegmentParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var (sessionId, profileId) = _tokens.Read(Parameters.CastToken);
            var path = await _transcodes.GetSegmentAsync(sessionId, profileId, Parameters.Index, CancellationToken);
            return new CastSegmentV1(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous));
        }
    }

    // The same two addresses for copied video in fragmented MP4.
    [ServiceEndpoint("GET", "/api/v1/cast/{castToken}/init.mp4", RateLimit = ServiceApi.CastRateLimit)]
    public sealed class ReadCastInitV1 : PublicService<CastPlaylistParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;
        private readonly PlaybackCastTokens _tokens;

        internal ReadCastInitV1(PlaybackTranscodes transcodes, PlaybackCastTokens tokens)
        {
            _transcodes = transcodes;
            _tokens = tokens;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CastStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(CastPlaylistParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var (sessionId, profileId) = _tokens.Read(Parameters.CastToken);
            var path = await _transcodes.GetInitAsync(sessionId, profileId, CancellationToken);
            return new CastStreamV1(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous), "video/mp4");
        }
    }

    [ServiceEndpoint("GET", "/api/v1/cast/{castToken}/segments/{index:int}.m4s", RateLimit = ServiceApi.CastRateLimit)]
    public sealed class ReadCastFragmentV1 : PublicService<CastSegmentParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;
        private readonly PlaybackCastTokens _tokens;

        internal ReadCastFragmentV1(PlaybackTranscodes transcodes, PlaybackCastTokens tokens)
        {
            _transcodes = transcodes;
            _tokens = tokens;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CastStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(CastSegmentParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var (sessionId, profileId) = _tokens.Read(Parameters.CastToken);
            var path = await _transcodes.GetFragmentAsync(sessionId, profileId, Parameters.Index, CancellationToken);
            return new CastStreamV1(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous), "video/mp4");
        }
    }

    // The text a cast device shows: a subtitle of the asset its signed session plays, as WebVTT.
    [ServiceEndpoint("GET", "/api/v1/cast/{castToken}/subtitles/{key}", RateLimit = ServiceApi.CastRateLimit)]
    public sealed class ReadCastSubtitleV1 : PublicService<CastSubtitleParametersV1>
    {
        private readonly StorageAccess _storage;
        private readonly PlaybackSubtitles _subtitles;
        private readonly PlaybackTranscodes _transcodes;
        private readonly PlaybackCastTokens _tokens;

        internal ReadCastSubtitleV1(StorageAccess storage, PlaybackSubtitles subtitles, PlaybackTranscodes transcodes, PlaybackCastTokens tokens)
        {
            _storage = storage;
            _subtitles = subtitles;
            _transcodes = transcodes;
            _tokens = tokens;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CastSubtitleV1>()];
        protected override ModuleRequirement GetInstanceModules(CastSubtitleParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Only a session that is still playing names its asset.
            var (sessionId, profileId) = _tokens.Read(Parameters.CastToken);
            _ = _transcodes.Find(sessionId, profileId) ?? throw new KeyNotFoundException("The playback session is not active.");
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    session."MediaAssetId"
                FROM
                    "PlaybackSessions" AS session
                WHERE
                    session."PublicId" = @PlaybackSessionId
                    AND session."ProfileId" = @ProfileId
                    AND session."EndedAt" IS NULL;
                """;
            sql.Parameters.Add(new PlaybackSessionLookupData(sessionId, profileId));
            var session = await Context.ReadSql.ReadRequiredAsync<PlaybackSessionAssetData>(sql, CancellationToken);
            var (text, _) = await PlaybackSubtitleSources.ReadAsync(Context, _storage, _subtitles, session.MediaAssetId, profileId, Parameters.Key, false, null, CancellationToken);
            return new CastSubtitleV1(text);
        }
    }
}
