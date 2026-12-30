using System.Text.RegularExpressions;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Data.Usenet;
using Jularr.Integrations.Logic.Usenet;
using Jularr.Integrations.Logic.Storage;
using Microsoft.AspNetCore.DataProtection;

namespace Jularr.Backend.Service.Admin.Wanted.V1
{
    internal enum UsenetPassState : byte
    {
        Downloading,
        Completed,
        Failed,
        Waiting
    }

    internal sealed class UsenetPassResult
    {
        public UsenetPassResult(UsenetPassState state, int progressPercent, long sizeBytes, long remainingBytes, string? reasonKey = null, string? outputPath = null, bool progressed = true)
        {
            Progressed = progressed;
            State = state;
            ProgressPercent = progressPercent;
            SizeBytes = sizeBytes;
            RemainingBytes = remainingBytes;
            ReasonKey = reasonKey;
            OutputPath = outputPath;
        }

        public UsenetPassState State { get; }
        public int ProgressPercent { get; }
        public long SizeBytes { get; }
        public long RemainingBytes { get; }

        // Why a job failed or waits.
        public string? ReasonKey { get; }

        // The folder the import reads.
        public string? OutputPath { get; }

        // False when the pass got nothing new; the worker then rests.
        public bool Progressed { get; }
    }

    // Jularr's own Usenet downloads: NZB and progress live in staging; a pass downloads until its deadline, then repairs and unpacks.
    internal sealed partial class UsenetJob
    {
        public const string NzbName = "job.nzb";
        public const string ExternalId = "usenet";
        private const string UnreadableNzbKey = "usenet_nzb_unreadable";
        private const string StateName = "job.state";
        private const string RepairedName = "job.repaired";
        private const string UnpackedName = "job.unpacked";
        private const string FilesFolder = "files";
        private const string OutputFolder = "output";
        private readonly UsenetDownloader _downloader;
        private readonly ArchiveTools _tools;
        private readonly IDataProtector _protector;
        private readonly DownloadSpeeds _speeds;
        private readonly NetworkRoutes _routes;

        public UsenetJob(UsenetDownloader downloader, ArchiveTools tools, IDataProtectionProvider protection, DownloadSpeeds speeds, NetworkRoutes routes, DirectRouteWatch? watch = null)
        {
            _watch = watch;
            _routes = routes;
            _speeds = speeds;
            _downloader = downloader;
            _tools = tools;
            _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
        }

        private readonly DirectRouteWatch? _watch;

        [GeneratedRegex(@"\.part0*(\d+)\.rar$", RegexOptions.IgnoreCase)]
        private static partial Regex RarPart();

        public async Task<UsenetPassResult> RunAsync(LogicContext context, AcquisitionConnectionData server, string staging, DateTimeOffset until, CancellationToken ct,
            DownloadStoragePaths paths, long operationId, Func<DownloadStateType, long, long, Task>? report = null, CancellationToken finish = default)
        {
            var settings = paths.Settings;
            NzbContent content;
            await using (var nzb = File.OpenRead(Path.Combine(staging, NzbName)))
            {
                try
                {
                    content = NzbReader.Read(nzb);
                }
                catch (UsenetException exception) when (exception.Failure == UsenetFailure.InvalidResponse)
                {
                    // The same file would be read the same way again: the release is at fault, not the news server.
                    return new UsenetPassResult(UsenetPassState.Failed, 0, 0, 0, UnreadableNzbKey);
                }
            }

            var files = content.Files;

            // Check the NZB itself; indexer sizes are hints, not a trusted disk bound.
            // Unknown or overflowing sizes are not allowed to consume unbounded storage.
            var maximumJobBytes = settings.MaxJobBytes ?? long.MaxValue;
            var announced = 0L;
            foreach (var file in files)
            {
                foreach (var segment in file.Segments)
                {
                    // A part without its size is a fault of the NZB; waiting would not change it.
                    if (segment.Bytes <= 0)
                    {
                        return new UsenetPassResult(UsenetPassState.Failed, 0, 0, 0, UnreadableNzbKey);
                    }

                    if (maximumJobBytes <= 0 || segment.Bytes > maximumJobBytes - announced)
                    {
                        return new UsenetPassResult(UsenetPassState.Waiting, 0, 0, 0, "usenet_disk_budget", progressed: false);
                    }

                    announced += segment.Bytes;
                }
            }

            // Finished articles are remembered; a leading "!" marks a damaged one.
            var statePath = Path.Combine(staging, StateName);
            var state = File.Exists(statePath) ? await File.ReadAllLinesAsync(statePath, ct) : [];
            var finished = state.Select(line => line.TrimStart('!')).ToHashSet(StringComparer.Ordinal);
            var directory = Directory.CreateDirectory(Path.Combine(staging, FilesFolder)).FullName;
            maximumJobBytes = Math.Min(maximumJobBytes, paths.MaximumArticleBytes(directory));
            // The workspace's speed limit holds every job of the downloader back together; the pass tells the news server's figures.
            UsenetProgress progress;
            _speeds.Usenet.BytesPerSecond = settings.MaxBytesPerSecond ?? 0;
            var started = global::System.Diagnostics.Stopwatch.GetTimestamp();
            var kept = files.SelectMany(file => file.Segments).Where(segment => finished.Contains(segment.MessageId)).Sum(segment => segment.Bytes);
            using var reportGate = new SemaphoreSlim(1);
            var sampled = global::System.Diagnostics.Stopwatch.StartNew();
            if (report is not null) await report(kept < announced ? DownloadStateType.Downloading : DownloadStateType.Verifying, kept, announced);
            async Task ReportAsync(long received)
            {
                if (report is null || !await reportGate.WaitAsync(0, ct)) return;
                try
                {
                    if (sampled.Elapsed < TimeSpan.FromSeconds(1)) return;
                    await report(DownloadStateType.Downloading, Math.Min(announced, kept + received), announced);
                    sampled.Restart();
                }
                finally
                {
                    reportGate.Release();
                }
            }
            // A server that chose VPN is reached only through a lease on a verified tunnel, held for this pass; without one the job waits, never connects directly.
            VpnLease? lease;
            try
            {
                lease = await _routes.AcquireAsync(context, server.UseVpn, ct);
            }
            catch (TunnelUnavailableException exception)
            {
                return new UsenetPassResult(UsenetPassState.Waiting, 0, announced, 0, exception.ReasonKey, progressed: false);
            }

            using var _ = lease;
            // A pass that runs direct is watched: a switch of this server to VPN ends it at its next article (like a pause), and the next pass takes the tunnel or waits.
            using var watch = lease is null ? _watch?.Begin(server.Id, ct) : null;
            using var passEnd = CancellationTokenSource.CreateLinkedTokenSource(finish, watch?.Token ?? CancellationToken.None);
            try
            {
                progress = await _downloader.DownloadAsync(Server(server, lease), files, directory, finished, until, maximumJobBytes, ct, settings.FreeSpaceReserveBytes!.Value,
                    bytes => paths.ReserveWrite(operationId, directory, bytes), _speeds.Usenet.WaitAsync, ReportAsync, passEnd.Token);
            }
            catch (UsenetStorageBudgetException)
            {
                return new UsenetPassResult(UsenetPassState.Waiting, 0, announced, 0, "usenet_disk_budget", progressed: false);
            }
            catch (TunnelUnavailableException exception)
            {
                // The tunnel was lost during the pass: it ends, and nothing reconnects directly.
                return new UsenetPassResult(UsenetPassState.Waiting, 0, announced, 0, exception.ReasonKey, progressed: false);
            }

            _speeds.RecordServer(server.Id, progress.Sessions, progress.DownloadedBytes, global::System.Diagnostics.Stopwatch.GetElapsedTime(started), progress.Done.Count + progress.Damaged.Count, progress.Damaged.Count);
            await File.AppendAllLinesAsync(statePath, [.. progress.Done, .. progress.Damaged.Select(id => "!" + id)], ct);
            finished.UnionWith(progress.Done);
            finished.UnionWith(progress.Damaged);

            // Completion counts articles; announced sizes only show the progress.
            var size = files.Sum(file => file.Bytes);
            var open = files.SelectMany(file => file.Segments).Where(segment => !finished.Contains(segment.MessageId)).ToArray();
            if (open.Length > 0)
            {
                var remaining = open.Sum(segment => segment.Bytes);
                // Ended because the server now needs the VPN: what was fetched is kept, and nothing goes on directly.
                if (watch?.Switched == true)
                    return new UsenetPassResult(UsenetPassState.Waiting, size == 0 ? 0 : (int)Math.Clamp((size - remaining) * 100 / size, 0, 99), size, remaining, "vpn_unavailable",
                        progressed: progress.Done.Count + progress.Damaged.Count > 0);
                return new UsenetPassResult(UsenetPassState.Downloading, size == 0 ? 0 : (int)Math.Clamp((size - remaining) * 100 / size, 0, 99), size, remaining,
                    progressed: progress.Done.Count + progress.Damaged.Count > 0);
            }

            if (report is not null) await report(DownloadStateType.Verifying, size, size);

            // Damaged articles need the repair files; a finished step is not repeated.
            var damaged = state.Any(line => line.StartsWith('!')) || progress.Damaged.Count > 0;
            if (damaged && !File.Exists(Path.Combine(staging, RepairedName)))
            {
                var par2 = Directory.EnumerateFiles(directory, "*.par2").OrderBy(path => path.Length).FirstOrDefault();
                if (par2 is null)
                {
                    return new UsenetPassResult(UsenetPassState.Failed, 100, size, 0, "usenet_incomplete");
                }

                if (!_tools.CanRepair)
                {
                    return new UsenetPassResult(UsenetPassState.Waiting, 100, size, 0, "usenet_repair_missing", progressed: false);
                }

                if (report is not null) await report(DownloadStateType.Repairing, size, size);
                if (!await _tools.RepairAsync(par2, ct, () => paths.CheckCapacity()))
                {
                    return new UsenetPassResult(UsenetPassState.Failed, 100, size, 0, "usenet_repair_failed");
                }

                await File.WriteAllTextAsync(Path.Combine(staging, RepairedName), "", ct);
            }

            // Archives are unpacked from their first volume; plain releases are imported as they are.
            var output = Path.Combine(staging, OutputFolder);
            if (File.Exists(Path.Combine(staging, UnpackedName)))
            {
                return new UsenetPassResult(UsenetPassState.Completed, 100, size, 0, outputPath: output);
            }

            var archives = Directory.EnumerateFiles(directory).Where(IsFirstVolume).ToArray();
            if (archives.Length == 0)
            {
                return new UsenetPassResult(UsenetPassState.Completed, 100, size, 0, outputPath: directory);
            }

            if (!_tools.CanExtract)
            {
                return new UsenetPassResult(UsenetPassState.Waiting, 100, size, 0, "usenet_extractor_missing", progressed: false);
            }

            // Require space on the actual mounted download filesystem, not the VM root.
            // Keep extraction unopened when free space cannot be verified.
            long unpackBytes = 0;
            foreach (var archive in archives)
            {
                if (await _tools.ReadExtractionSizeAsync(archive, content.Password, ct) is not { } expanded || expanded > long.MaxValue - unpackBytes)
                {
                    return new UsenetPassResult(UsenetPassState.Failed, 100, size, 0, "usenet_extract_failed");
                }

                unpackBytes += expanded;
            }

            paths.CheckCapacity(unpackBytes);
            if (StorageFileSystem.AvailableFreeSpace(directory) is not { } available || unpackBytes > available - settings.FreeSpaceReserveBytes!.Value)
            {
                return new UsenetPassResult(UsenetPassState.Waiting, 100, size, 0, "usenet_disk_full", progressed: false);
            }

            Directory.CreateDirectory(output);

            if (report is not null) await report(DownloadStateType.Extracting, size, size);
            foreach (var archive in archives)
            {
                if (!await _tools.ExtractAsync(archive, output, content.Password, ct, () => paths.CheckCapacity()))
                {
                    return new UsenetPassResult(UsenetPassState.Failed, 100, size, 0, "usenet_extract_failed");
                }
            }

            await File.WriteAllTextAsync(Path.Combine(staging, UnpackedName), "", ct);
            return new UsenetPassResult(UsenetPassState.Completed, 100, size, 0, outputPath: output);
        }

        // The test goes the same way as the downloads: through a lease for a VPN server, and TunnelUnavailableException (vpn_unavailable) when there is none.
        public Task TestAsync(LogicContext context, AcquisitionConnectionData server, CancellationToken ct) =>
            TestAsync(server, token => _routes.AcquireAsync(context, server.UseVpn, token), ct);

        internal async Task TestAsync(AcquisitionConnectionData server, Func<CancellationToken, Task<VpnLease?>> acquire, CancellationToken ct)
        {
            using var lease = await acquire(ct);
            await _downloader.TestAsync(Server(server, lease), ct);
        }

        // Without a port a news server answers on 563 with SSL and on 119 without.
        internal UsenetServer Server(AcquisitionConnectionData connection, VpnLease? lease)
        {
            var tls = connection.UseSsl ?? true;
            return new UsenetServer(connection.Host!, connection.Port ?? (tls ? 563 : 119), tls, connection.Username,
                connection.ProtectedApiKey is null ? null : AcquisitionConnectionInput.Unprotect(_protector, connection.ProtectedApiKey), connection.MaxConnections ?? 8, lease is null ? null : lease.ConnectAsync);
        }

        private static bool IsFirstVolume(string path)
        {
            var name = Path.GetFileName(path);
            if (RarPart().Match(name) is { Success: true } part)
            {
                return part.Groups[1].Value == "1";
            }

            return name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".7z.001", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        }
    }
}
