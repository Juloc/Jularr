using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Instance;
using Jularr.Backend.Data.Logic.Instance;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Newznab;
using Jularr.Integrations.Data.Qbittorrent;
using Jularr.Integrations.Data.Sabnzbd;
using Jularr.Integrations.Data.Usenet;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Nyaa;
using Jularr.Integrations.Data.Nyaa;
using Jularr.Integrations.Logic.Qbittorrent;
using Jularr.Integrations.Logic.Sabnzbd;
using Jularr.Integrations.Logic.Torrent;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Data.Subtitles;
using Microsoft.AspNetCore.DataProtection;

namespace Jularr.Backend.Service.Admin.Acquisition.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/acquisition/connections")]
    public sealed class ReadAcquisitionConnectionsV1 : AdminService<ReadAcquisitionConnectionsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<AcquisitionConnectionDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadAcquisitionConnectionsParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(ReadAcquisitionConnectionsParametersV1 parameters, Type resultType) => new("acquisition.manage");
        protected override PageRequest GetPageRequest(ReadAcquisitionConnectionsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Indexers first, then download clients; a role keeps one kind.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    connection."Id",
                    connection."Name",
                    connection."AcquisitionConnectionTypeId",
                    connection."BaseUrl",
                    connection."Host",
                    connection."Port",
                    connection."UseSsl",
                    connection."ProtectedApiKey" IS NOT NULL AS "HasApiKey",
                    connection."IsEnabled",
                    connection."Priority",
                    connection."Categories",
                    connection."DownloadCategory",
                    connection."RemovesCompleted",
                    connection."RemovesFailed",
                    connection."RemotePath",
                    connection."LocalPath",
                    connection."IncompleteRemotePath",
                    connection."IncompleteLocalPath",
                    connection."DownloadStorageMountId",
                    connection."Username",
                    connection."MaxConnections",
                    connection."CheckedAt",
                    connection."LastErrorKey" AS "ErrorKey",
                    connection."Version",
                    connection."MediaTypeIds",
                    connection."SearchesAutomatically",
                    connection."ReadsFeed",
                    connection."UseVpn",
                    connection."SearchesInteractively",
                    connection."SearchIntervalHours",
                    connection."QueryLimit",
                    connection."GrabLimit",
                    CASE WHEN connection."CountedOn" = current_date THEN connection."QueryCount" ELSE 0 END AS "QueryCount",
                    CASE WHEN connection."CountedOn" = current_date THEN connection."GrabCount" ELSE 0 END AS "GrabCount",
                    connection."RetryAt",
                    COALESCE(connection."RetryAt" > now(), FALSE) AS "IsBackedOff",
                    type."AcquisitionConnectionRoleId"
                FROM
                    "AcquisitionConnections" AS connection
                    JOIN "AcquisitionConnectionTypes" AS type ON type."Id" = connection."AcquisitionConnectionTypeId"
                WHERE
                    (@AcquisitionConnectionRoleId::smallint IS NULL OR type."AcquisitionConnectionRoleId" = @AcquisitionConnectionRoleId)
                    AND (cardinality(@AcquisitionConnectionTypeIds::smallint[]) = 0 OR connection."AcquisitionConnectionTypeId" = ANY(@AcquisitionConnectionTypeIds::smallint[]))
                ORDER BY
                    connection."AcquisitionConnectionTypeId",
                    connection."Priority",
                    connection."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new AcquisitionConnectionRoleFilterData(Parameters.AcquisitionConnectionRoleId, Parameters.AcquisitionConnectionTypeIds));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<AcquisitionConnectionDetailsV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/acquisition/connections/{acquisitionConnectionId:long}")]
    public sealed class ReadAcquisitionConnectionV1 : AdminService<AcquisitionConnectionParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AcquisitionConnectionDetailsV1>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionConnectionParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionConnectionParametersV1 parameters, Type resultType) => new("acquisition.manage");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    connection."Id",
                    connection."Name",
                    connection."AcquisitionConnectionTypeId",
                    connection."BaseUrl",
                    connection."Host",
                    connection."Port",
                    connection."UseSsl",
                    connection."ProtectedApiKey" IS NOT NULL AS "HasApiKey",
                    connection."IsEnabled",
                    connection."Priority",
                    connection."Categories",
                    connection."DownloadCategory",
                    connection."RemovesCompleted",
                    connection."RemovesFailed",
                    connection."RemotePath",
                    connection."LocalPath",
                    connection."IncompleteRemotePath",
                    connection."IncompleteLocalPath",
                    connection."DownloadStorageMountId",
                    connection."Username",
                    connection."MaxConnections",
                    connection."CheckedAt",
                    connection."LastErrorKey" AS "ErrorKey",
                    connection."Version",
                    connection."MediaTypeIds",
                    connection."SearchesAutomatically",
                    connection."ReadsFeed",
                    connection."UseVpn",
                    connection."SearchesInteractively",
                    connection."SearchIntervalHours",
                    connection."QueryLimit",
                    connection."GrabLimit",
                    CASE WHEN connection."CountedOn" = current_date THEN connection."QueryCount" ELSE 0 END AS "QueryCount",
                    CASE WHEN connection."CountedOn" = current_date THEN connection."GrabCount" ELSE 0 END AS "GrabCount",
                    connection."RetryAt",
                    COALESCE(connection."RetryAt" > now(), FALSE) AS "IsBackedOff",
                    type."AcquisitionConnectionRoleId"
                FROM
                    "AcquisitionConnections" AS connection
                    JOIN "AcquisitionConnectionTypes" AS type ON type."Id" = connection."AcquisitionConnectionTypeId"
                WHERE
                    connection."Id" = @AcquisitionConnectionId;
                """;
            sql.Parameters.Add(Parameters);
            return await Context.ReadSql.ReadRequiredAsync<AcquisitionConnectionDetailsV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/acquisition/connections")]
    public sealed class CreateAcquisitionConnectionV1 : AdminService<CreateAcquisitionConnectionParametersV1, SaveAcquisitionConnectionDataV1>
    {
        private readonly IDataProtector _protector;
        private readonly SabnzbdClient _sabnzbd;
        private readonly QbittorrentClient _qbittorrent;

        internal CreateAcquisitionConnectionV1(IDataProtectionProvider protection, SabnzbdClient sabnzbd, QbittorrentClient qbittorrent)
        {
            _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
            _sabnzbd = sabnzbd;
            _qbittorrent = qbittorrent;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CreateAcquisitionConnectionResultV1>()];
        protected override ModuleRequirement GetInstanceModules(CreateAcquisitionConnectionParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(CreateAcquisitionConnectionParametersV1 parameters, Type resultType) => new("acquisition.manage");

        // The download client says where it writes before the transaction begins, once access and modules are checked.
        protected override async Task<object?> OnPrepareAsync()
        {
            if (!AcquisitionConnectionInput.AsksForFolder(Data))
            {
                return null;
            }

            await Context.ExecuteBatchAsync((_, _) => Task.FromResult(true), CancellationToken, SqlAccessMode.ReadOnly);
            return await AcquisitionConnectionInput.DiscoverCompleteFolderAsync(Data, null, _protector, _sabnzbd, _qbittorrent, CancellationToken);
        }

        protected override async Task<IServiceOutput> OnCreate()
        {
            // OpenSubtitles downloads need its account.
            if (Data.AcquisitionConnectionTypeId == AcquisitionConnectionType.OpenSubtitles && (Data.Username is null || Data.Password is null))
            {
                throw new DataValidationException(Data.Username is null ? nameof(SaveAcquisitionConnectionDataV1.Username) : nameof(SaveAcquisitionConnectionDataV1.Password), "required");
            }

            var data = AcquisitionConnectionInput.Create(null, Data, _protector, (string?)Prepared);
            return new CreateAcquisitionConnectionResultV1(await Context.CreateAcquisitionConnectionAsync(data, CancellationToken));
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/acquisition/connections/{acquisitionConnectionId:long}")]
    public sealed class UpdateAcquisitionConnectionV1 : AdminService<AcquisitionConnectionParametersV1, SaveAcquisitionConnectionDataV1>
    {
        private readonly IDataProtector _protector;
        private readonly SabnzbdClient _sabnzbd;
        private readonly QbittorrentClient _qbittorrent;

        internal UpdateAcquisitionConnectionV1(IDataProtectionProvider protection, SabnzbdClient sabnzbd, QbittorrentClient qbittorrent)
        {
            _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
            _sabnzbd = sabnzbd;
            _qbittorrent = qbittorrent;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionConnectionParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionConnectionParametersV1 parameters, Type resultType) => new("acquisition.manage");

        // The download client says where it writes before the transaction begins; the short read also checks access and modules.
        protected override async Task<object?> OnPrepareAsync()
        {
            if (!AcquisitionConnectionInput.AsksForFolder(Data))
            {
                return null;
            }

            // Only a download client that keeps its stored secret needs the previous protected one.
            AcquisitionConnectionData? stored = null;
            if (Data.AcquisitionConnectionTypeId == AcquisitionConnectionType.Sabnzbd && Data.ApiKey is null
                || Data.AcquisitionConnectionTypeId == AcquisitionConnectionType.Qbittorrent && Data.Password is null)
            {
                stored = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadSql.ReadRequiredAsync<AcquisitionConnectionData>(
                    AcquisitionConnectionLogic.ReadAcquisitionConnectionStatement(Parameters.AcquisitionConnectionId), ct), CancellationToken, SqlAccessMode.ReadOnly);
            }
            else
            {
                await Context.ExecuteBatchAsync((_, _) => Task.FromResult(true), CancellationToken, SqlAccessMode.ReadOnly);
            }

            return await AcquisitionConnectionInput.DiscoverCompleteFolderAsync(Data, stored, _protector, _sabnzbd, _qbittorrent, CancellationToken);
        }

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.UpdateAcquisitionConnectionAsync(AcquisitionConnectionInput.Create(Parameters.AcquisitionConnectionId, Data, _protector, (string?)Prepared), CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("DELETE", "/api/v1/admin/acquisition/connections/{acquisitionConnectionId:long}")]
    public sealed class DeleteAcquisitionConnectionV1 : AdminService<DeleteAcquisitionConnectionParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(DeleteAcquisitionConnectionParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(DeleteAcquisitionConnectionParametersV1 parameters, Type resultType) => new("acquisition.manage");

        protected override async Task<IServiceOutput> OnDelete()
        {
            // Release history keeps its rows without the connection.
            await Context.DeleteAcquisitionConnectionAsync(new AcquisitionConnectionParameters(Parameters.AcquisitionConnectionId, Parameters.Version), CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/acquisition/connections/{acquisitionConnectionId:long}/test")]
    public sealed class TestAcquisitionConnectionV1 : AdminService<AcquisitionConnectionParametersV1, NoData>
    {
        private readonly AcquisitionConnectionProbe _probe;
        private readonly TorrentJob _torrents;
        private readonly RoutedClients _routes;

        internal TestAcquisitionConnectionV1(AcquisitionConnectionProbe probe, TorrentJob torrents, RoutedClients routes)
        {
            _routes = routes;
            _probe = probe;
            _torrents = torrents;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AcquisitionConnectionTestV1>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionConnectionParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionConnectionParametersV1 parameters, Type resultType) => new("acquisition.manage");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var connection = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAcquisitionConnectionAsync(Parameters.AcquisitionConnectionId, ct), CancellationToken);

            // Keep remote I/O outside transactions. Jularr's own torrent engine is ready with its lock proven and a verified VPN tunnel.
            var (result, capabilities) = connection.AcquisitionConnectionTypeId == AcquisitionConnectionType.Torrent
                ? (await TestTorrentEngineAsync(), null)
                : await _probe.TestAsync(await _routes.ReadScopeAsync(Context, connection.UseVpn, CancellationToken), connection, CancellationToken);
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SaveAcquisitionConnectionCheckAsync(new AcquisitionConnectionCheckData(connection.Id, connection.Version, capabilities, result.ErrorKey), ct);
                return true;
            }, CancellationToken);
            return result;
        }

        private async Task<AcquisitionConnectionTestV1> TestTorrentEngineAsync()
        {
            var modules = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadModuleStatesAsync(new InstanceModuleParameters(["Torrent", "Vpn"]), ct), CancellationToken);
            if (modules.Count(module => module.IsEnabled) != 2) return new AcquisitionConnectionTestV1(false, "torrent_module_off", null, []);
            if (!await TorrentOutboundWire.VerifyLockAsync(CancellationToken)) return new AcquisitionConnectionTestV1(false, "torrent_lock_failed", null, []);
            try
            {
                using var lease = await _torrents.AcquireRouteAsync(Context, CancellationToken);
                return new AcquisitionConnectionTestV1(true, null, null, []);
            }
            catch (TunnelUnavailableException exception)
            {
                return new AcquisitionConnectionTestV1(false, exception.ReasonKey, null, []);
            }
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/acquisition/connections/{acquisitionConnectionId:long}/search")]
    public sealed class SearchAcquisitionConnectionV1 : AdminService<AcquisitionConnectionParametersV1, SearchAcquisitionConnectionDataV1>
    {
        private const int Limit = 25;
        private readonly NewznabClient _newznab;
        private readonly NyaaClient _nyaa;
        private readonly RoutedClients _routes;
        private readonly IDataProtector _protector;

        internal SearchAcquisitionConnectionV1(NewznabClient newznab, NyaaClient nyaa, RoutedClients routes, IDataProtectionProvider protection)
        {
            _routes = routes;
            _newznab = newznab;
            _nyaa = nyaa;
            _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<IndexerReleaseV1>>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionConnectionParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionConnectionParametersV1 parameters, Type resultType) => new("acquisition.manage");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // One free-text query of an indexer, counted like any other.
            var indexer = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAcquisitionConnectionAsync(Parameters.AcquisitionConnectionId, ct), CancellationToken);
            if (indexer.AcquisitionConnectionTypeId is not (AcquisitionConnectionType.Newznab or AcquisitionConnectionType.Nyaa))
                throw new DataValidationException(nameof(SearchAcquisitionConnectionDataV1.Query), "invalid_transition");

            if (!AcquisitionConnectionLogic.HasQueries(indexer, 0))
                throw new ServiceUnavailableException("acquisition_query_limit_reached");

            if (indexer.AcquisitionConnectionTypeId == AcquisitionConnectionType.Nyaa)
            {
                IReadOnlyList<NyaaEntry> nyaaItems;
                try
                {
                    using var route = await _routes.OpenAsync(Context, indexer.UseVpn, _nyaa, CancellationToken);
                    nyaaItems = await route.Client.SearchAsync(new Uri(indexer.HttpAddress.TrimEnd('/') + "/"),
                        Data.Query, NyaaClient.LiteratureCategories, CancellationToken);
                }
                catch (Exception exception) when (RoutedClients.TunnelLost(exception) is { } lost)
                {
                    // A tunnel that is not up is no fault of the indexer: its use is not recorded.
                    throw new ServiceUnavailableException(lost.ReasonKey);
                }
                catch (Exception exception) when (exception is NyaaException or HttpRequestException
                    || exception is TaskCanceledException && !CancellationToken.IsCancellationRequested)
                {
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.RecordIndexerUseAsync(new IndexerUseData(indexer.Id, 1, false), ct);
                        return true;
                    }, CancellationToken);
                    throw new ServiceUnavailableException("acquisition_unavailable");
                }

                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.RecordIndexerUseAsync(new IndexerUseData(indexer.Id, 1, true), ct);
                    return true;
                }, CancellationToken);
                return new BaseDataList<IndexerReleaseV1>([.. nyaaItems.Take(Limit).Select(item =>
                    new IndexerReleaseV1(TextLimit.Cut(item.Title, 1000)!, item.SizeBytes, item.Published.UtcDateTime))]);
            }

            IReadOnlyList<NewznabItem> items = [];
            string? failure = null;
            try
            {
                using var route = await _routes.OpenAsync(Context, indexer.UseVpn, _newznab, CancellationToken);
                items = await route.Client.SearchAsync(new NewznabConnection(indexer.HttpAddress, AcquisitionConnectionInput.IndexerKey(_protector, indexer.ProtectedApiKey)),
                    new NewznabQuery(NewznabSearchMode.Search, Data.Query, [], indexer.Categories, Limit), CancellationToken);
            }
            catch (Exception exception) when (RoutedClients.TunnelLost(exception) is { } lost)
            {
                throw new ServiceUnavailableException(lost.ReasonKey);
            }
            catch (NewznabException exception)
            {
                failure = AcquisitionConnectionInput.ErrorKey(exception.Failure);
            }

            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.RecordIndexerUseAsync(new IndexerUseData(indexer.Id, 1, failure is null), ct);
                return true;
            }, CancellationToken);
            return failure is not null
                ? throw new ServiceUnavailableException(failure)
                : new BaseDataList<IndexerReleaseV1>([.. items.Select(item => new IndexerReleaseV1(TextLimit.Cut(item.Title, 1000)!, item.SizeBytes, item.PublishedAt?.UtcDateTime))]);
        }
    }

    internal static class AcquisitionConnectionInput
    {
        public const string ProtectorPurpose = "Jularr.Acquisition.ApiKey.V1";

        // Existing explicit API mappings remain valid; the regular UI no longer asks for a remote path.
        public static bool AsksForFolder(SaveAcquisitionConnectionDataV1 data) => data.RemotePath is null && (data.DownloadStorageMountId is not null || data.LocalPath is not null)
            && data.AcquisitionConnectionTypeId is AcquisitionConnectionType.Qbittorrent or AcquisitionConnectionType.Sabnzbd;

        public static async Task<string?> DiscoverCompleteFolderAsync(SaveAcquisitionConnectionDataV1 data, AcquisitionConnectionData? stored,
            IDataProtector protector, SabnzbdClient sabnzbd, QbittorrentClient qbittorrent, CancellationToken ct)
        {
            if (!AsksForFolder(data)) return null;

            if (data.AcquisitionConnectionTypeId == AcquisitionConnectionType.Qbittorrent)
            {
                // The torrent client tells where it writes; Jularr reads the same folder through the storage.
                if (data.BaseUrl is null) throw new ServiceUnavailableException("acquisition_unavailable");
                try
                {
                    var path = await qbittorrent.GetDefaultSavePathAsync(new QbittorrentConnection(data.BaseUrl, data.Username,
                        data.Password ?? (stored is { AcquisitionConnectionTypeId: AcquisitionConnectionType.Qbittorrent, ProtectedPassword: { } secret }
                            ? Unprotect(protector, secret) : null)), ct);
                    if (path is null) throw new ServiceUnavailableException("acquisition_unavailable");
                    return path;
                }
                catch (Exception exception) when (exception is HttpRequestException or QbittorrentException or JsonException
                    || exception is TaskCanceledException && !ct.IsCancellationRequested)
                {
                    throw new ServiceUnavailableException("acquisition_unavailable");
                }
            }

            if (data.AcquisitionConnectionTypeId != AcquisitionConnectionType.Sabnzbd) return null;

            var key = data.ApiKey ?? (stored is { AcquisitionConnectionTypeId: AcquisitionConnectionType.Sabnzbd }
                ? Unprotect(protector, stored.ProtectedApiKey) : null);
            if (data.BaseUrl is null || key is null) throw new ServiceUnavailableException("acquisition_unavailable");
            try
            {
                return await sabnzbd.GetCompletedFolderAsync(new SabnzbdConnection(data.BaseUrl, key), data.DownloadCategory, ct);
            }
            catch (Exception exception) when (exception is SabnzbdException or JsonException)
            {
                throw new ServiceUnavailableException("acquisition_invalid_response");
            }
            catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new ServiceUnavailableException("acquisition_unavailable");
            }
        }

        public static AcquisitionConnectionSaveData Create(long? id, SaveAcquisitionConnectionDataV1 data, IDataProtector protector, string? detectedRemotePath = null)
        {
            // Protect before persistence.
            var apiKey = data.ApiKey is null ? null : protector.Protect(Encoding.UTF8.GetBytes(data.ApiKey));
            var password = data.AcquisitionConnectionTypeId is AcquisitionConnectionType.OpenSubtitles or AcquisitionConnectionType.Qbittorrent
                && data.Password is { } clear ? protector.Protect(Encoding.UTF8.GetBytes(clear)) : null;
            return new AcquisitionConnectionSaveData(id, data.Name, data.AcquisitionConnectionTypeId, data.BaseUrl, apiKey, data.IsEnabled, data.Priority,
                data.Categories, data.DownloadCategory, detectedRemotePath ?? data.RemotePath, data.LocalPath,
                data.AcquisitionConnectionTypeId is AcquisitionConnectionType.Opds or AcquisitionConnectionType.Usenet or AcquisitionConnectionType.OpenSubtitles
                    or AcquisitionConnectionType.Qbittorrent ? data.Username : null,
                data.AcquisitionConnectionTypeId == AcquisitionConnectionType.Usenet ? data.MaxConnections ?? 8 : null, password, data.MediaTypeIds,
                data.SearchesAutomatically, data.QueryLimit, data.GrabLimit, data.Host, data.Port, data.UseSsl, data.DownloadStorageMountId,
                data.AcquisitionConnectionTypeId != AcquisitionConnectionType.Sabnzbd || data.RemovesCompleted, data.IncompleteRemotePath, data.IncompleteLocalPath, data.RemovesFailed,
                data.AcquisitionConnectionTypeId != AcquisitionConnectionType.Newznab || data.ReadsFeed, data.SearchesInteractively, data.SearchIntervalHours);
        }

        // Keyless indexers send no key.
        public static string IndexerKey(IDataProtector protector, byte[]? protectedApiKey) => protectedApiKey is null ? "" : Unprotect(protector, protectedApiKey);

        public static string Unprotect(IDataProtector protector, byte[]? protectedApiKey)
        {
            if (protectedApiKey is null)
            {
                throw new ServiceUnavailableException("acquisition_unavailable");
            }

            byte[] clear;
            try
            {
                clear = protector.Unprotect(protectedApiKey);
            }
            catch (CryptographicException)
            {
                throw new ServiceUnavailableException("acquisition_unavailable");
            }

            try
            {
                return Encoding.UTF8.GetString(clear);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clear);
            }
        }

        public static string ErrorKey(NewznabFailure failure) => failure switch
        {
            NewznabFailure.AuthenticationFailed => "acquisition_authentication_failed",
            NewznabFailure.RateLimited => "acquisition_rate_limited",
            NewznabFailure.ParametersRejected or NewznabFailure.InvalidResponse => "acquisition_invalid_response",
            _ => "acquisition_unavailable"
        };
    }
}
