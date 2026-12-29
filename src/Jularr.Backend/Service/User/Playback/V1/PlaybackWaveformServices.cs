using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // The peaks of one audio stream of the played file, one byte per 50 ms, for the wave behind the sync ruler. The same rights and the same way to the file as the
    // other playback reads; nothing is kept.
    [ServiceEndpoint("GET", "/api/v1/playback/assets/{mediaAssetId:long}/audio/{stream:int}/waveform")]
    public sealed class ReadPlaybackWaveformV1 : UserService<PlaybackWaveformParametersV1>
    {
        private readonly StorageAccess _storage;
        private readonly MediaTranscoder _transcoder;

        internal ReadPlaybackWaveformV1(StorageAccess storage, MediaTranscoder transcoder)
        {
            _storage = storage;
            _transcoder = transcoder;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackWaveformParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackWaveformParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var source = await PlaybackFontSources.FindAsync(sql => Context.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, CancellationToken), Parameters.MediaAssetId, Auth.ProfileId!.Value);
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    track."StreamIndex",
                    track."MediaTrackTypeId",
                    track."Codec"
                FROM
                    "MediaTracks" AS track
                WHERE
                    track."StoredFileId" = @StoredFileId
                    AND track."MediaTrackTypeId" = 2
                ORDER BY
                    track."StreamIndex";
                """;
            sql.Parameters.Add(new PlaybackSubtitleFileData(source.StoredFileId));
            var tracks = await Context.ReadSql.ReadListAsync<PlaybackSubtitleStreamData>(sql, CancellationToken);
            if (!tracks.Any(track => track.StreamIndex == Parameters.Stream))
            {
                throw new KeyNotFoundException("The audio track was not found.");
            }

            var mount = await Context.ReadStorageMountAsync(source.StorageMountId, CancellationToken);
            await Context.EndReadAsync(CancellationToken);
            using var input = _storage.Input(_storage.Open(mount), StoragePath.Combine(source.RootRelativePath, source.RelativePath));
            var peaks = await _transcoder.ReadPeaksAsync(input.Location, Parameters.Stream, TimeSpan.FromMilliseconds(Parameters.From), TimeSpan.FromMilliseconds(Parameters.Length), CancellationToken)
                ?? throw new ServiceUnavailableException("playback_conversion_unavailable");
            return new PlaybackStreamV1(new MemoryStream(peaks, false), "application/octet-stream");
        }
    }
}
