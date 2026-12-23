using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.MusicBrainz;
using Jularr.Integrations.Logic.MusicBrainz;
using Microsoft.AspNetCore.Http;

namespace Jularr.Backend.Service.User.Listening.V1
{
    // Following audio play series, per profile (docs/plans/audiobooks.md). Following only proposes; a proposed episode can be requested.
    internal static class AudioSeriesProvider
    {
        public static async Task<T> AskAsync<T>(Func<Task<T>> ask)
        {
            try
            {
                return await ask();
            }
            catch (MusicBrainzException exception)
            {
                throw exception.Failure switch
                {
                    MusicBrainzFailure.NotFound => new KeyNotFoundException("The series was not found."),
                    MusicBrainzFailure.RateLimited => new ServiceUnavailableException("metadata_rate_limited", exception),
                    _ => new ServiceUnavailableException("metadata_unavailable", exception)
                };
            }
        }
    }

    // The series MusicBrainz knows for the words. The person picks one, several carry nearly the same name.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/series-sources")]
    public sealed class SearchSeriesSourcesV1 : UserService<SeriesSourceParametersV1>
    {
        private readonly MusicBrainzClient _musicBrainz;

        internal SearchSeriesSourcesV1(MusicBrainzClient musicBrainz)
        {
            _musicBrainz = musicBrainz;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<SeriesSourceV1>>()];
        protected override ModuleRequirement GetInstanceModules(SeriesSourceParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SeriesSourceParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnRead()
        {
            await Context.EndReadAsync(CancellationToken);
            var found = await AudioSeriesProvider.AskAsync(() => _musicBrainz.SearchSeriesAsync(Parameters.Query, CancellationToken));
            return new BaseDataList<SeriesSourceV1>([.. found.Select(series => new SeriesSourceV1(series.Id, series.Name, series.Disambiguation))]);
        }
    }

    // Follows a series, or changes its switch. A series not stored yet is read first, so its name and entries are there at once.
    [ServiceEndpoint("PUT", "/api/v1/audiobooks/series-follows/{seriesId}")]
    public sealed class SaveSeriesFollowV1 : UserService<SeriesFollowParametersV1, SaveSeriesFollowDataV1>
    {
        private readonly MusicBrainzClient _musicBrainz;

        internal SaveSeriesFollowV1(MusicBrainzClient musicBrainz)
        {
            _musicBrainz = musicBrainz;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(SeriesFollowParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SeriesFollowParametersV1 parameters, Type resultType) => new("profile.requests.update");

        // MusicBrainz is asked before the transaction, and only for a series not stored yet.
        protected override async Task<object?> OnPrepareAsync()
        {
            var known = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement = """SELECT series."MusicBrainzId" FROM "AudioSeries" AS series WHERE series."MusicBrainzId" = @MusicBrainzId;""";
                sql.Parameters.Add(new AudioSeriesKeyData(Parameters.SeriesId));
                return ctx.ReadSql.ReadListAsync<AudioSeriesIdData>(sql, ct);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
            return known.Count > 0 ? null : await AudioSeriesProvider.AskAsync(() => _musicBrainz.ReadSeriesAsync(Parameters.SeriesId, CancellationToken));
        }

        protected override async Task<IServiceOutput> OnUpdate()
        {
            if (Prepared is MusicBrainzSeries read)
            {
                await Context.SaveAudioSeriesAsync(read, CancellationToken);
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AudioSeriesFollows" AS follow ("ProfileId", "SeriesId", "AccountId", "IsOwnerSession", "LoadsAtOnceSince")
                SELECT
                    @ProfileId,
                    series."Id",
                    @AccountId,
                    @IsOwnerSession,
                    CASE WHEN @LoadsAtOnce THEN now() END
                FROM
                    "AudioSeries" AS series
                WHERE
                    series."MusicBrainzId" = @MusicBrainzId
                ON CONFLICT ("ProfileId", "SeriesId") DO UPDATE SET
                    "AccountId" = excluded."AccountId",
                    "IsOwnerSession" = excluded."IsOwnerSession",
                    "LoadsAtOnceSince" = CASE WHEN @LoadsAtOnce THEN COALESCE(follow."LoadsAtOnceSince", now()) END;
                """;
            sql.Parameters.Add(new AudioSeriesFollowData(Auth.ProfileId!.Value, Parameters.SeriesId, Auth.AccountId!.Value, Auth.AccountRoleTypeId == AccountRoleType.Owner,
                Data.LoadsAtOnce));
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Ends following; the proposals of this series go with it. Not following is no error.
    [ServiceEndpoint("DELETE", "/api/v1/audiobooks/series-follows/{seriesId}")]
    public sealed class DeleteSeriesFollowV1 : UserService<SeriesFollowParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(SeriesFollowParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SeriesFollowParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "AudioSeriesFollows" AS follow
                USING
                    "AudioSeries" AS series
                WHERE
                    series."Id" = follow."SeriesId"
                    AND series."MusicBrainzId" = @MusicBrainzId
                    AND follow."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new AudioSeriesFollowData(Auth.ProfileId!.Value, Parameters.SeriesId, Auth.AccountId!.Value));
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // The series the profile follows, by name.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/series-follows")]
    public sealed class ReadSeriesFollowsV1 : UserService<SeriesPageParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<SeriesFollowV1>>()];
        protected override ModuleRequirement GetInstanceModules(SeriesPageParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SeriesPageParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(SeriesPageParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    series."MusicBrainzId" AS "SeriesId",
                    series."Name",
                    follow."LoadsAtOnceSince" IS NOT NULL AS "LoadsAtOnce",
                    follow."FollowedAt"
                FROM
                    "AudioSeriesFollows" AS follow
                    JOIN "AudioSeries" AS series ON series."Id" = follow."SeriesId"
                WHERE
                    follow."ProfileId" = @ProfileId
                ORDER BY
                    lower(series."Name"),
                    series."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<SeriesFollowV1>(sql, CancellationToken);
        }
    }

    // The profile's proposals, newest episode first, without what was put away.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/new-episodes")]
    public sealed class ReadNewEpisodesV1 : UserService<SeriesPageParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<NewEpisodeV1>>()];
        protected override ModuleRequirement GetInstanceModules(SeriesPageParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SeriesPageParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(SeriesPageParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    item."Id",
                    series."MusicBrainzId" AS "SeriesId",
                    series."Name" AS "SeriesName",
                    entry."Number",
                    entry."Title",
                    entry."FirstReleaseDate",
                    '/api/v1/audiobooks/new-episodes/' || item."Id" || '/cover' AS "CoverUrl",
                    item."ProposedAt",
                    {{AudioSeriesLogic.InLibrary("@ProfileId", "entry.\"ReleaseGroupId\"")}} AS "IsInLibrary",
                    {{AudioSeriesLogic.Requested("@ProfileId", "entry.\"ReleaseGroupId\"")}} AS "IsRequested"
                FROM
                    "AudioSeriesProposals" AS item
                    JOIN "AudioSeries" AS series ON series."Id" = item."SeriesId"
                    JOIN "AudioSeriesEntries" AS entry ON entry."SeriesId" = item."SeriesId" AND entry."ReleaseGroupId" = item."ReleaseGroupId"
                WHERE
                    item."ProfileId" = @ProfileId
                    AND item."DismissedAt" IS NULL
                ORDER BY
                    entry."FirstReleaseDate" DESC,
                    item."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<NewEpisodeV1>(sql, CancellationToken);
        }
    }

    // The Cover Art Archive's cover of a proposed episode, fetched by Jularr. Only of the profile's own proposals: the address is never the caller's.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/new-episodes/{id:long}/cover")]
    public sealed class ReadNewEpisodeCoverV1 : UserService<NewEpisodeParametersV1>
    {
        private readonly CoverStore _covers;
        private readonly IHttpContextAccessor _http;

        internal ReadNewEpisodeCoverV1(CoverStore covers, IHttpContextAccessor http)
        {
            _covers = covers;
            _http = http;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkCoverFileV1>()];
        protected override ModuleRequirement GetInstanceModules(NewEpisodeParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(NewEpisodeParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """SELECT item."ReleaseGroupId" AS "MusicBrainzId" FROM "AudioSeriesProposals" AS item WHERE item."Id" = @ProposalId AND item."ProfileId" = @ProfileId;""";
            sql.Parameters.Add(new AudioSeriesProposalKeyData(Auth.ProfileId!.Value, Parameters.Id));
            var episode = await Context.ReadSql.ReadOptionalAsync<AudioSeriesIdData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The episode was not found.");
            var settings = await Context.ReadCoverCacheSettingsAsync(CancellationToken);
            await Context.EndReadAsync(CancellationToken);
            var accepts = CoverPaths.Accepts(_http.HttpContext?.Request.Headers.Accept.ToString());
            var found = await _covers.ReadExternalAsync(MusicBrainzClient.CoverUrl(episode.MusicBrainzId), Parameters.W, accepts, settings.FormatId, settings.MaximumMegabytes > 0,
                CancellationToken, remembersMissing: true);
            Stream content = found.Path is { } path ? File.OpenRead(path) : new MemoryStream(found.Bytes!);
            return new WorkCoverFileV1(content, found.ContentType, found.ETag, found.LastModified, false, TimeSpan.FromDays(7));
        }
    }

    // Requests the episode's audiobook, as any request of the profile goes: its rights, limit and approval. Asked again, it is the same request.
    [ServiceEndpoint("POST", "/api/v1/audiobooks/new-episodes/{id:long}/request")]
    public sealed class RequestNewEpisodeV1 : UserService<NewEpisodeParametersV1, NoData>
    {
        private readonly AcquisitionSearchSignal _searchSignal;
        private bool _newlyApproved;

        internal RequestNewEpisodeV1(AcquisitionSearchSignal searchSignal)
        {
            _searchSignal = searchSignal;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CreateRequestResultV1>()];
        protected override ModuleRequirement GetInstanceModules(NewEpisodeParametersV1 parameters) => ModuleRequirement.All("Library", "Requests");
        protected override ServicePermission GetPermission(NewEpisodeParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var data = new AudioSeriesEpisodeRequestData(Auth.ProfileId!.Value, Parameters.Id, Auth.AccountId!.Value, Auth.AccountRoleTypeId == AccountRoleType.Owner);
            var (request, newlyApproved) = await Context.ExecuteBatchAsync((ctx, ct) => ctx.RequestEpisodeAsync(data, ct), CancellationToken);
            _newlyApproved = newlyApproved;
            return new CreateRequestResultV1(request.Id);
        }

        protected override void OnCommitted()
        {
            if (_newlyApproved) _searchSignal.RequestSearch();
        }
    }

    // Puts a proposal away for good.
    [ServiceEndpoint("DELETE", "/api/v1/audiobooks/new-episodes/{id:long}")]
    public sealed class DismissNewEpisodeV1 : UserService<NewEpisodeParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(NewEpisodeParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(NewEpisodeParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AudioSeriesProposals" AS item
                SET
                    "DismissedAt" = COALESCE(item."DismissedAt", now())
                WHERE
                    item."Id" = @ProposalId
                    AND item."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new AudioSeriesProposalKeyData(Auth.ProfileId!.Value, Parameters.Id));
            if (await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken) == 0)
            {
                throw new KeyNotFoundException("The episode was not found.");
            }

            return new UpdateResult(true);
        }
    }
}
