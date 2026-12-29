using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jularr.Integrations.Data.Browser;
using Jularr.Integrations.Logic.Common;

namespace Jularr.Integrations.Logic.Browser
{
    // The browser the image ships: a configured path wins, empty switches it off, unset finds it.
    internal sealed class BrowserOptions
    {
        public string? Path { get; set; }
        public string? RemoteAddress { get; set; }
        public string ProfilePath { get; set; } = "";
        public int Port { get; set; }
        public int PageTimeoutSeconds { get; set; } = 30;
        public int DownloadTimeoutSeconds { get; set; } = 600;

        // A download that has not begun this long after the file was opened (the source answered with a page) or has not grown this long ends.
        public int DownloadStartSeconds { get; set; } = 60;
        public int DownloadIdleSeconds { get; set; } = 120;
        public bool NoSandbox { get; set; }

        // Local HTTP test fixtures need access that production source navigation must not have.
        internal bool AllowPrivateAddressesForTests { get; set; }
    }

    // A real browser reads the pages and files a plain request cannot: the source answers with a browser check.
    // The browser is started without automation flags, so the source sees an ordinary browser and no captcha is solved.
    internal sealed partial class SourceBrowser : ISourceBrowser, IDisposable, IAsyncDisposable
    {
        // The source's own check needs an undisturbed page; reading it too often makes it fail.
        private const int PollMilliseconds = 3000;

        // The automatic work pauses between its reads; a person who wants the browser ends the pause (it ends the loop at its next look).
        private TaskCompletionSource _personWaiting = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private Task PollPauseAsync(CancellationToken ct) => Task.WhenAny(Task.Delay(PollMilliseconds, ct), _personWaiting.Task).Unwrap();
        private const int MaximumPageChars = 4 * 1024 * 1024;

        // The file in the profile that holds the port of the browser.
        private const string PortFile = "browser.port";

        private readonly BrowserOptions _options;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly string? _path;
        private readonly BrowserPackages? _packages;
        private BrowserEgressProxy? _egress;
        private readonly string _profile;
        private readonly string _downloads;
        private readonly List<SourceBrowserEvent> _events = [];
        private readonly Lock _eventsLock = new();
        private Process? _process;
        private VirtualDisplay? _display;
        private string? _displayMode;
        private DevToolsClient? _client;
        private bool _refused;
        private string? _version;
        private string? _lastUrl;
        private string? _lastOutcome;
        private string? _lastError;
        private DateTime? _lastAttemptAt;
        private readonly SourcePacing _pacing;
        private readonly TimeProvider _time;

        private readonly IBrowserRoute? _route;
        private readonly bool _second;

        // `route`: where this browser's connections leave the host (null: always directly). `profileFolder` gives a second browser its own profile beside the
        // first one's, so a browser behind a VPN never shares cookies or a running process with the direct one.
        public SourceBrowser(BrowserOptions options, BrowserPackages? packages = null, TimeProvider? time = null, IBrowserRoute? route = null, string? profileFolder = null)
        {
            _route = route;
            _second = profileFolder is not null;
            _options = options;
            _packages = packages;
            _path = ResolvePath(options.Path);
            // Managed Chrome owns its own profile and download cache under managed/.
            // Removing the module must never erase the pre-existing/manual browser profile.
            var profileRoot = packages is not null && options.Path is null && string.IsNullOrWhiteSpace(options.RemoteAddress)
                ? Path.Combine(options.ProfilePath, "managed")
                : options.ProfilePath;
            if (profileFolder is not null) profileRoot = Path.Combine(profileRoot, profileFolder);
            _profile = Path.Combine(profileRoot, "profile");
            _downloads = Path.Combine(profileRoot, "downloads");
            // The waits live beside the profile: they outlast a restart, and a new client starts without them.
            _time = time ?? TimeProvider.System;
            // Local test fixtures answer at once; the gap between pages is for real sources.
            _pacing = new SourcePacing(_time, Path.Combine(profileRoot, PacingFile), options.AllowPrivateAddressesForTests ? TimeSpan.Zero : null);
        }

        private const string PacingFile = "source-pacing.json";

        public DateTimeOffset? RetryAt(Uri? address = null) => _pacing.RetryAt(address);

        public void Refused(Uri address, TimeSpan? retryAfter)
        {
            var wait = _pacing.Refused(address, retryAfter);
            Note("waiting", $"{DiagnosticOrigin(address)} limits requests; asked again in {Minutes(wait)} min");
        }

        private static int Minutes(TimeSpan wait) => Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));

        // A source that refused the browser is not asked before its wait is over.
        private bool Waits(Uri address)
        {
            if (!_pacing.IsWaiting(address)) return false;
            _lastOutcome = "waiting";
            return true;
        }

        // The source's check stayed: it is asked again only after its wait, and the page stays for a person to finish the check.
        private void NoteRefused(Uri address)
        {
            var wait = _pacing.Refused(address);
            Note("refused", "the source refused this browser");
            Note("waiting", $"{DiagnosticOrigin(address)} is asked again in {Minutes(wait)} min");
        }

        // Pages of one source open no closer than a person would click.
        private async Task PaceAsync(Uri address, CancellationToken ct)
        {
            var wait = _pacing.Open(address);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, _time, ct);
        }

        private string? BrowserPath => _path ?? (_options.Path is null && string.IsNullOrWhiteSpace(_options.RemoteAddress)
            ? BrowserPackages.InstalledExecutable(_options.ProfilePath) : null);

        public bool IsAvailable => (_packages?.Enabled ?? true) && (BrowserPath is not null || !string.IsNullOrWhiteSpace(_options.RemoteAddress));

        public SourceBrowserStatus Status => new(BrowserPath, _options.RemoteAddress, _profile, _client is { IsOpen: true }, _version, _lastUrl, _lastOutcome, _lastError, _lastAttemptAt, Events.Count,
            _client is not { IsOpen: true } ? null : _displayMode, _pacing.RetryAt() is { } retry && retry > _time.GetUtcNow() ? retry.UtcDateTime : null);

        public IReadOnlyList<SourceBrowserEvent> Events
        {
            get
            {
                lock (_eventsLock)
                {
                    return [.. _events];
                }
            }
        }

        public async Task<SourceBrowserStatus> StartAsync(CancellationToken ct)
        {
            if (!IsAvailable) throw new SourceBrowserException("The browser module is disabled or Chrome is not installed.");
            await _gate.WaitAsync(ct);
            try
            {
                await StartBrowserAsync(ct);
                return Status;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task StopAsync()
        {
            await _gate.WaitAsync(CancellationToken.None);
            try
            {
                // Stop an earlier process after a host restart too, not just one started by this object.
                // Never shut down an external browser selected by RemoteAddress.
                if (string.IsNullOrWhiteSpace(_options.RemoteAddress))
                {
                    if (_client is not null) await CloseBrowserAsync(CancellationToken.None);
                    else await CloseRunningBrowserAsync(CancellationToken.None);
                    // Chrome flushes persistent cookies while closing; killing it immediately loses them.
                    if (_process is { } process)
                    {
                        try
                        {
                            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                        }
                        catch (TimeoutException)
                        {
                            // A stuck browser is terminated by CloseAsync below.
                        }
                    }
                }
                await CloseAsync();
                Note("stopped", "the browser is stopped");
            }
            finally
            {
                _gate.Release();
            }
        }

        // A new client: the profile and the state the source knows of the old one go.
        public async Task ResetAsync()
        {
            await _gate.WaitAsync(CancellationToken.None);
            try
            {
                var running = _client;
                if (running is not null)
                {
                    try
                    {
                        await running.SendAsync("Network.clearBrowserCookies", null, CancellationToken.None);
                    }
                    catch (Exception exception) when (exception is SourceBrowserException or OperationCanceledException or System.Text.Json.JsonException)
                    {
                        // The browser is gone; the profile goes with it.
                    }
                }

                // The browser that holds the profile goes with it.
                await CloseBrowserAsync(CancellationToken.None);
                await CloseRunningBrowserAsync(CancellationToken.None);
                await CloseAsync();
                await DeleteProfileAsync(CancellationToken.None);
                _pacing.Clear();

                Note("reset", "the browser begins as a new client");
            }
            finally
            {
                _gate.Release();
            }
        }

        // The profile goes with the browser; a browser that is still leaving holds it for a moment.
        private async Task DeleteProfileAsync(CancellationToken ct)
        {
            for (var attempt = 0; attempt < 10 && Directory.Exists(_profile); attempt++)
            {
                try
                {
                    Directory.Delete(_profile, true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(500, ct);
                }
            }
        }

        // The browser that holds the profile goes with it; a browser that runs elsewhere is told to quit.
        private async Task CloseBrowserAsync(CancellationToken ct)
        {
            var client = _client;
            if (client is null)
            {
                return;
            }

            try
            {
                await client.SendAsync("Browser.close", null, ct);
            }
            catch (Exception exception) when (exception is SourceBrowserException or OperationCanceledException or System.Text.Json.JsonException)
            {
                // The browser is already gone.
            }
        }

        // The browser that runs with this profile goes with it, even when an earlier run started it.
        private async Task CloseRunningBrowserAsync(CancellationToken ct)
        {
            try
            {
                var file = Path.Combine(_profile, PortFile);
                if (!File.Exists(file))
                {
                    return;
                }

                var text = (await File.ReadAllTextAsync(file, ct)).Trim();
                if (!int.TryParse(text, out var port) || port <= 0)
                {
                    return;
                }

                var address = new Uri($"http://127.0.0.1:{port}");
                var socket = await ReadPageSocketAsync(address, ct);
                await using var client = new DevToolsClient();
                await client.ConnectAsync(socket, ct);
                await client.SendAsync("Browser.close", null, ct);

                // The old browser writes its cookies while it leaves; the next one starts on the profile only after that, so the source's session stays.
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
                for (var look = 0; look < 20; look++)
                {
                    try
                    {
                        using var _ = await http.GetAsync(new Uri(address, "/json/version"), ct);
                    }
                    catch (HttpRequestException)
                    {
                        return;
                    }
                    catch (TaskCanceledException) when (!ct.IsCancellationRequested)
                    {
                        return;
                    }

                    await Task.Delay(250, ct);
                }
            }
            catch (Exception exception) when (exception is SourceBrowserException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException)
            {
                // The browser is already gone.
            }
        }

        public async Task<string?> ReadPageAsync(Uri uri, CancellationToken ct)
        {
            if (!IsAvailable)
            {
                return null;
            }

            if (!await IsSafeSourceAsync(uri, ct))
            {
                return null;
            }

            await _gate.WaitAsync(ct);
            try
            {
                if (HasManualControl || Waits(uri)) return null;
                await StartBrowserAsync(ct);
                await PaceAsync(uri, ct);
                _lastUrl = DiagnosticOrigin(uri);
                _lastAttemptAt = DateTime.UtcNow;
                Note("navigate", DiagnosticOrigin(uri));
                _refused = false;
                await _client!.SendAsync("Page.navigate", new { url = uri.AbsoluteUri }, ct);
                var page = await WaitForPageAsync(uri, ct);
                if (page is null)
                {
                    _lastOutcome = _refused ? "refused" : "no answer";
                    _lastError = _refused ? "the source refused this browser" : null;
                    // Keep the check page and its live session available for manual assistance.
                    if (_refused) NoteRefused(uri);
                    else Note(_lastOutcome, $"no answer for {DiagnosticOrigin(uri)}");
                    return null;
                }

                _lastOutcome = "read";
                _lastError = null;
                _pacing.Answered(uri);
                Note("read", $"{DiagnosticOrigin(uri)} ({page.Length} bytes)");
                return page;
            }
            catch (Exception exception) when (exception is SourceBrowserException or OperationCanceledException or System.Text.Json.JsonException)
            {
                _lastOutcome = "error";
                _lastError = exception.Message;
                Note("error", exception.Message);
                // A browser that cannot answer leaves the source as it was; the next attempt starts a new one. It is asked to close first,
                // so it keeps the source's cookies in the profile.
                await CloseBrowserAsync(CancellationToken.None);
                if (_process is { } process)
                {
                    try
                    {
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    catch (Exception wait) when (wait is TimeoutException or InvalidOperationException)
                    {
                        // A stuck browser is terminated by CloseAsync below.
                    }
                }

                await CloseAsync();
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        // Several addresses at the same time; the first that answers wins.
        public async Task<BrowserPage?> ReadPagesAsync(IReadOnlyList<Uri> addresses, CancellationToken ct)
        {
            if (!IsAvailable || addresses.Count == 0)
            {
                return null;
            }

            var safe = new List<Uri>();
            foreach (var address in addresses)
            {
                if (!_pacing.IsWaiting(address) && await IsSafeSourceAsync(address, ct))
                {
                    safe.Add(address);
                }
            }

            if (safe.Count == 0)
            {
                if (addresses.Any(_pacing.IsWaiting)) _lastOutcome = "waiting";
                return null;
            }

            await _gate.WaitAsync(ct);
            var opened = new List<OpenPage>();
            try
            {
                if (HasManualControl || Waits(safe[0])) return null;
                await StartBrowserAsync(ct);
                _lastAttemptAt = DateTime.UtcNow;
                var current = await _client!.EvaluateAsync("location.href", ct);
                var preferred = Uri.TryCreate(current, UriKind.Absolute, out var currentAddress)
                    ? safe.FindIndex(address => SameOrigin(currentAddress, address)) : -1;
                if (preferred > 0) (safe[0], safe[preferred]) = (safe[preferred], safe[0]);

                // One mirror per attempt, the one whose session the browser holds: the mirrors of a source share its check, and opening them
                // all at once asks the check several times. Another mirror is asked when this one fails without a check.
                for (var index = 0; index < safe.Count && opened.Count == 0; index++)
                {
                    if (index > 0 && _pacing.IsWaiting(safe[index])) break;
                    await PaceAsync(safe[index], ct);
                    if (await OpenPageAsync(safe[index], index == 0, ct) is { } page) opened.Add(page);
                }

                if (opened.Count == 0)
                {
                    _lastOutcome = "no answer";
                    return null;
                }

                var deadline = DateTime.UtcNow.AddSeconds(_options.PageTimeoutSeconds);
                Uri? checking = null;
                while (DateTime.UtcNow < deadline)
                {
                    // A person took the browser over; the search is left for later.
                    if (HasManualControl) return null;
                    foreach (var page in opened)
                    {
                        var state = await ReadStateAsync(page.Session, ct);
                        if (state is null || !string.Equals(Location(state.Href), Location(page.Address.AbsoluteUri), StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (state.Ready != "complete" || state.Html.Length == 0)
                        {
                            continue;
                        }

                        if (IsCheck(state.Html))
                        {
                            checking = page.Address;
                            continue;
                        }

                        _lastUrl = DiagnosticOrigin(page.Address);
                        _lastOutcome = "read";
                        _lastError = null;
                        _pacing.Answered(page.Address);
                        Note("read", $"{DiagnosticOrigin(page.Address)} ({state.Html.Length} bytes)");
                        return new BrowserPage(page.Address, state.Html);
                    }

                    await PollPauseAsync(ct);
                }

                // The page stayed on the source's check; the browser is not through it and the source waits before it is asked again.
                _lastOutcome = checking is null ? "no answer" : "refused";
                if (checking is not null) NoteRefused(checking);
                return null;
            }
            catch (Exception exception) when (exception is SourceBrowserException or JsonException)
            {
                _lastOutcome = "error";
                _lastError = exception.Message;
                Note("error", exception.Message);
                return null;
            }
            finally
            {
                try
                {
                    // An expired search token cannot close its temporary mirror tabs.
                    // Keep cleanup bounded and leave the primary page/session in place.
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    foreach (var page in opened)
                    {
                        if (page.Target is { } target) await ClosePageAsync(target, cleanup.Token);
                    }
                }
                finally
                {
                    _gate.Release();
                }
            }
        }

        // Keep the primary page's session; alternative addresses use temporary background pages.
        private async Task<OpenPage?> OpenPageAsync(Uri address, bool primary, CancellationToken ct)
        {
            string? target = null;
            try
            {
                string? session = null;
                if (!primary)
                {
                    (target, session) = await _client!.OpenPageAsync(ct);
                    await _client.SendAsync("Page.enable", null, ct, session);
                }
                else
                {
                    await _client!.SendAsync("Page.bringToFront", null, ct);
                }
                await _client!.SendAsync("Page.navigate", new { url = address.AbsoluteUri }, ct, session);
                return new OpenPage(target, session, address);
            }
            catch (Exception exception) when (exception is SourceBrowserException or OperationCanceledException or System.Text.Json.JsonException)
            {
                if (target is not null)
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await ClosePageAsync(target, cleanup.Token);
                }
                return null;
            }
        }

        private static bool SameOrigin(Uri first, Uri second) =>
            Uri.Compare(first, second, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;

        private async Task ClosePageAsync(string target, CancellationToken ct)
        {
            try
            {
                await _client!.ClosePageAsync(target, ct);
            }
            catch (Exception exception) when (exception is SourceBrowserException or OperationCanceledException)
            {
                // The page is gone anyway.
            }
        }

        public async Task SaveFileAsync(Uri file, string destination, long? maximumBytes, Func<long, IDisposable>? reserveWrite, CancellationToken ct, Func<long, long?, Task>? progress = null)
        {
            if (!IsAvailable)
            {
                throw new SourceBrowserException("No browser is configured.");
            }

            if (!await IsSafeSourceAsync(file, ct))
            {
                throw new SourceBrowserException("The browser cannot visit a private or insecure source.");
            }

            await _gate.WaitAsync(ct);
            try
            {
                if (HasManualControl) throw new SourceBrowserException("A person currently controls the source browser.");
                await StartBrowserAsync(ct);
                Directory.CreateDirectory(_downloads);
                foreach (var stale in Directory.GetFiles(_downloads))
                {
                    File.Delete(stale);
                }

                await _client!.SendAsync("Browser.setDownloadBehavior", new { behavior = "allowAndName", downloadPath = _downloads }, ct);
                await _client.SendAsync("Page.navigate", new { url = file.AbsoluteUri }, ct);
                var downloaded = await WaitForDownloadAsync(_downloads, TimeSpan.FromSeconds(_options.DownloadStartSeconds), TimeSpan.FromSeconds(_options.DownloadIdleSeconds),
                    TimeSpan.FromSeconds(_options.DownloadTimeoutSeconds), progress, TimeProvider.System, ct);
                try
                {
                    await using var source = new FileStream(downloaded, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    await DirectDownload.CopyAsync(source, destination, maximumBytes, reserveWrite, ct);
                }
                finally
                {
                    File.Delete(downloaded);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<bool> IsSafeSourceAsync(Uri uri, CancellationToken ct)
        {
            if (_options.AllowPrivateAddressesForTests)
            {
                return true;
            }

            try
            {
                await PublicNetwork.EnsurePublicHttpsAsync(uri, ct);
                return true;
            }
            catch (HttpRequestException)
            {
                Note("refused", "the source is not a public HTTPS address");
                return false;
            }
            catch (SocketException)
            {
                Note("refused", "the source address could not be resolved");
                return false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            Dispose();
        }

        public void Dispose()
        {
            _egress?.Dispose();
            _egress = null;
            var client = _client;
            _client = null;
            if (client is not null)
            {
                // The browser is gone; its answer is not waited for.
                _ = client.DisposeAsync();
            }

            if (_process is { } process)
            {
                try
                {
                    process.Kill(true);
                    process.WaitForExit(5000);
                }
                catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or SystemException)
                {
                    // The browser is already gone.
                }
            }

            _display?.Dispose();
            _display = null;
        }

        private async Task CloseAsync()
        {
            Interlocked.Exchange(ref _manualUntil, 0);
            _egress?.Dispose();
            _egress = null;
            var client = _client;
            _client = null;
            _refused = false;
            if (client is not null)
            {
                await client.DisposeAsync();
            }

            if (_process is not { } process)
            {
                // A browser elsewhere keeps its own profile.
                return;
            }

            try
            {
                process.Kill(true);
                process.WaitForExit(5000);
            }
            catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or SystemException)
            {
                // The browser is already gone.
            }

            // The display goes after the browser, which flushes its cookies while it still has one.
            _display?.Dispose();
            _display = null;
        }

        // Chrome's cache may grow while it runs; this caps it.
        private const long DiskCacheBytes = 100L * 1024 * 1024;

        // What Chrome only keeps to load pages faster. Cookies, local storage and logins stay, so a source keeps its session.
        private static readonly string[] CacheFolders =
        [
            "Default/Cache", "Default/Code Cache", "Default/GPUCache", "Default/DawnGraphiteCache", "Default/DawnWebGPUCache",
            "Default/Service Worker/CacheStorage", "GrShaderCache", "GraphiteDawnCache", "ShaderCache", "component_crx_cache",
        ];

        // Before the browser starts, its caches are emptied; a folder still in use stays for the next start.
        internal static void ClearCaches(string profile)
        {
            foreach (var folder in CacheFolders)
            {
                var path = Path.Combine(profile, folder);
                try
                {
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, true);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // It is emptied at the next start.
                }
            }
        }

        // Drops every open connection of the browser's proxy, so the next one is routed by what is set now. Whatever changes the route (the writer of
        // InstanceSettings.BrowserUseVpn) must call this in the same request: a tunnel that was opened directly lives for minutes and would otherwise
        // outlast the switch. The browser reconnects by itself; its pages are not closed.
        public async Task ResetConnectionsAsync()
        {
            _egress?.DropConnections();

            // A browser that runs elsewhere has no proxy of ours to drop: its client is closed, so the next use asks the route again (and fails when a VPN is required now).
            if (!string.IsNullOrWhiteSpace(_options.RemoteAddress) && Interlocked.Exchange(ref _client, null) is { } remote)
            {
                await remote.DisposeAsync();
            }
        }

        // The browser starts on the first use and keeps its profile, so the source's check is passed once.
        private async Task StartBrowserAsync(CancellationToken ct)
        {
            if (_client is { IsOpen: true })
            {
                // A browser that runs elsewhere is asked the route on every use, not only when it was connected: a VPN chosen since then ends its use.
                if (!string.IsNullOrWhiteSpace(_options.RemoteAddress) && _route is not null && await _route.RequiresVpnAsync(ct))
                {
                    var open = _client;
                    _client = null;
                    if (open is not null) await open.DisposeAsync();
                    throw new SourceBrowserException("A browser that runs elsewhere cannot be sent through the VPN.");
                }

                return;
            }

            // A connection that died (a cancelled send aborts the socket) is dropped, so the browser is reached again.
            if (_client is { } dead)
            {
                _client = null;
                await dead.DisposeAsync();
                Note("reconnect", "the browser connection was closed; it is connected again");
            }

            // A browser that already runs elsewhere is used as it is; its profile is its own. Its connections cannot be sent through a tunnel from here.
            if (!string.IsNullOrWhiteSpace(_options.RemoteAddress))
            {
                if (_route is not null && await _route.RequiresVpnAsync(ct))
                    throw new SourceBrowserException("A browser that runs elsewhere cannot be sent through the VPN.");
                await UseRemoteBrowserAsync(ct);
                return;
            }

            Directory.CreateDirectory(_profile);

            // A previous run cannot retain its loopback proxy after the host exits.
            // Close and restart it with a new public-only tunnel. Local test fixtures
            // deliberately keep their existing browser and do not enable interception.
            if (!_options.AllowPrivateAddressesForTests)
            {
                await CloseRunningBrowserAsync(ct);
            }
            else if (await UseRunningBrowserAsync(ct))
            {
                return;
            }

            // A lock of an earlier run on this machine would keep the browser from starting.
            foreach (var stale in Directory.GetFiles(_profile, "Singleton*"))
            {
                try
                {
                    File.Delete(stale);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // The lock stays; the browser tells us that it cannot start.
                }
            }

            ClearCaches(_profile);

            // A browser with a chosen port answers the source's check; one that picks its own does not.
            var port = _options.Port > 0 && !_second ? _options.Port : FreePort();
            var executable = BrowserPath ?? throw new SourceBrowserException("Chrome is not installed.");
            var arguments = $"--remote-debugging-port={port} --user-data-dir=\"{_profile}\" --disk-cache-size={DiskCacheBytes} --no-first-run --no-default-browser-check --window-size=1280,900 about:blank";
            if (!_options.AllowPrivateAddressesForTests)
            {
                _egress = new BrowserEgressProxy(_route);
                _egress.Start();
                arguments += $" --proxy-server=http://127.0.0.1:{_egress.Port} --proxy-bypass-list=\"<-loopback>\" --disable-quic --force-webrtc-ip-handling-policy=disable_non_proxied_udp";
            }
            if (_options.NoSandbox)
            {
                arguments += " --no-sandbox";
            }

            // A Linux host without a display gets a virtual one, so the source sees an ordinary browser.
            // Without Xvfb the browser runs headless; test fixtures keep the browser they name.
            var headless = _packages is not null && executable == _packages.ExecutablePath;
            if (OperatingSystem.IsLinux() && !_options.AllowPrivateAddressesForTests && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                _display ??= await VirtualDisplay.StartAsync(Executables.Resolve(null, "Xvfb"), "/tmp", Path.Combine(_profile, VirtualDisplay.RecordFile), ct);
                headless = _display is null;
                Note("display", _display is null ? "Xvfb is missing or did not start; the browser runs headless" : $"the browser draws on the virtual display {_display.Name}");
            }
            _displayMode = _display is not null ? "virtual" : headless ? "headless" : null;

            // A browser that does not open its port may have met the remains of an earlier one; it is tried again.
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                _process = Process.Start(LaunchInfo(executable, arguments, _display?.Name, headless));

                // No fixed wait: the first page is asked for every quarter second until the browser offers it (a cold start took 4.7 s, 4 of them waiting).
                try
                {
                    var socket = await ReadPageSocketAsync(new Uri($"http://127.0.0.1:{port}"), ct);
                    _client = new DevToolsClient();
                    await _client.ConnectAsync(socket, ct);
                    await _client.SendAsync("Page.enable", null, ct);
                    await RememberVersionAsync(ct);
                    await RememberPortAsync(port);
                    Note("started", $"the browser {_path} answers on port {port}");
                    return;
                }
                catch (SourceBrowserException)
                {
                    await CloseProcessAsync();
                    if (attempt < 3)
                    {
                        Note("retry", $"the browser did not answer on port {port}; it is started again");
                    }
                }
            }

            _egress?.Dispose();
            _egress = null;
            _display?.Dispose();
            _display = null;
            throw new SourceBrowserException("The browser did not open its debugging port.");
        }

        // The browser draws on the virtual display when there is one, else headless when asked.
        // A virtual display has no graphics card; SwiftShader renders WebGL in software as an ordinary browser offers it.
        internal static ProcessStartInfo LaunchInfo(string executable, string arguments, string? display, bool headless)
        {
            OutsideCalls.ThrowIfClosed();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, Arguments = headless ? arguments + " --headless=new --disable-gpu" : arguments };
            if (display is not null)
            {
                start.Arguments += " --enable-unsafe-swiftshader";
                start.Environment["DISPLAY"] = display;
            }

            return start;
        }

        // The browser that still runs with this profile answers on the port it was started with.
        private async Task<bool> UseRunningBrowserAsync(CancellationToken ct)
        {
            try
            {
                var file = Path.Combine(_profile, PortFile);
                if (!File.Exists(file))
                {
                    return false;
                }

                var text = (await File.ReadAllTextAsync(file, ct)).Trim();
                if (!int.TryParse(text, out var port) || port <= 0)
                {
                    return false;
                }

                var socket = await ReadPageSocketAsync(new Uri($"http://127.0.0.1:{port}"), ct);
                _client = new DevToolsClient();
                await _client.ConnectAsync(socket, ct);
                await _client.SendAsync("Page.enable", null, ct);
                await RememberVersionAsync(ct);
                Note("started", $"the browser that still runs with this profile answers on port {port}");
                return true;
            }
            catch (Exception exception) when (exception is SourceBrowserException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                // Nothing runs with this profile; a new browser is started.
                return false;
            }
        }

        // The port is written down; a browser that still runs is found after a crash.
        private async Task RememberPortAsync(int port)
        {
            try
            {
                await File.WriteAllTextAsync(Path.Combine(_profile, PortFile), port.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The port stays unknown; the next start tries a new browser.
            }
        }

        // The browser that runs elsewhere is used as it is; its profile is its own.
        private async Task UseRemoteBrowserAsync(CancellationToken ct)
        {
            var address = new Uri(_options.RemoteAddress!);
            var remote = await ReadPageSocketAsync(address, ct);
            _client = new DevToolsClient();
            await _client.ConnectAsync(remote, ct);
            await _client.SendAsync("Page.enable", null, ct);
            await RememberVersionAsync(ct);
            Note("started", $"the browser at {DiagnosticOrigin(address)} answers");
        }

        private async Task CloseProcessAsync()
        {
            if (_process is not { } process)
            {
                return;
            }

            try
            {
                process.Kill(true);
                process.WaitForExit(5000);
            }
            catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or SystemException)
            {
                // The browser is already gone.
            }
        }

        // The browser tells which one it is.
        private async Task RememberVersionAsync(CancellationToken ct)
        {
            try
            {
                var answer = await _client!.SendAsync("Browser.getVersion", null, ct);
                using var document = System.Text.Json.JsonDocument.Parse(answer);
                if (document.RootElement.TryGetProperty("result", out var result) && result.TryGetProperty("product", out var product))
                {
                    _version = product.GetString();
                }
            }
            catch (Exception exception) when (exception is SourceBrowserException or System.Text.Json.JsonException or OperationCanceledException)
            {
                // The version stays unknown.
            }
        }

        // A port of its own for the browser to answer on.
        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static async Task<string> ReadPageSocketAsync(Uri address, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    using var document = JsonDocument.Parse(await http.GetStringAsync(new Uri(address, "/json/list"), ct));
                    foreach (var target in document.RootElement.EnumerateArray())
                    {
                        if (target.GetProperty("type").GetString() == "page" && target.TryGetProperty("webSocketDebuggerUrl", out var socket))
                        {
                            return socket.GetString()!;
                        }
                    }
                }
                catch (Exception exception) when (exception is HttpRequestException or JsonException)
                {
                    // The browser is still starting.
                }

                await Task.Delay(250, ct);
            }

            throw new SourceBrowserException("The browser did not offer a page.");
        }

        // The page answers when it is the wanted one and its own check is done; a check it cannot pass answers nothing.
        private async Task<string?> WaitForPageAsync(Uri uri, CancellationToken ct)
        {
            var deadline = DateTime.UtcNow.AddSeconds(_options.PageTimeoutSeconds);
            while (DateTime.UtcNow < deadline)
            {
                if (HasManualControl) return null;
                var page = await ReadStateAsync(ct);
                if (page is null)
                {
                    await PollPauseAsync(ct);
                    continue;
                }

                if (page.Href.StartsWith("chrome-error://", StringComparison.Ordinal))
                {
                    return null;
                }

                if (string.Equals(Location(page.Href), Location(uri.AbsoluteUri), StringComparison.Ordinal))
                {
                    // A source that limits requests (429) refused the page as its check does; waiting longer on it changes nothing.
                    if (page.Status == 429)
                    {
                        _refused = true;
                        return null;
                    }

                    if (page.Ready == "complete" && page.Html.Length > 0)
                    {
                        if (!IsCheck(page.Html))
                        {
                            return page.Html;
                        }

                        _refused = true;
                    }
                }

                await PollPauseAsync(ct);
            }

            return null;
        }

        // One round trip tells the page's address, its state and its markup.
        private async Task<BrowserState?> ReadStateAsync(CancellationToken ct) => await ReadStateAsync(null, ct);

        private async Task<BrowserState?> ReadStateAsync(string? session, CancellationToken ct)
        {
            string answer;
            try
            {
                answer = await _client!.EvaluateAsync("JSON.stringify({href: location.href, ready: document.readyState, status: (performance.getEntriesByType('navigation')[0] || {}).responseStatus || 0, html: document.documentElement ? document.documentElement.outerHTML.slice(0, 4194305) : ''})", ct, session);
            }
            catch (Exception exception) when (exception is SourceBrowserException or OperationCanceledException)
            {
                return null;
            }

            if (answer.Length == 0)
            {
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(answer);
                var root = document.RootElement;
                var html = root.GetProperty("html").GetString() ?? "";
                return html.Length > MaximumPageChars ? null : new BrowserState(root.GetProperty("href").GetString() ?? "", root.GetProperty("ready").GetString() ?? "", html,
                    root.TryGetProperty("status", out var status) && status.TryGetInt32(out var code) ? code : 0);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // The file is complete when the browser drops its partial name. A download that has not begun within the start limit (the source showed a page
        // instead of a file), stops growing for the idle limit or runs past the total ends, so a stuck download never holds the one browser for long.
        // The bytes so far are reported every few seconds.
        internal static async Task<string> WaitForDownloadAsync(string folder, TimeSpan start, TimeSpan idle, TimeSpan total, Func<long, long?, Task>? progress, TimeProvider time,
            CancellationToken ct)
        {
            var began = time.GetTimestamp();
            long? grewAt = null;
            var size = -1L;
            var reportedAt = 0L;
            while (time.GetElapsedTime(began) < total)
            {
                var partial = 0L;
                var isPartial = false;
                foreach (var file in Directory.GetFiles(folder))
                {
                    if (!file.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase))
                    {
                        return file;
                    }

                    isPartial = true;
                    try
                    {
                        partial += new FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                        // The browser renamed or removed it meanwhile; the next look sees what it became.
                    }
                }

                if (isPartial && partial > size)
                {
                    size = partial;
                    grewAt = time.GetTimestamp();
                    if (progress is not null && (reportedAt == 0 || time.GetElapsedTime(reportedAt) >= DownloadReportEvery))
                    {
                        reportedAt = time.GetTimestamp();
                        await progress(size, null);
                    }
                }

                if (grewAt is null && time.GetElapsedTime(began) >= start)
                {
                    throw new SourceBrowserException("The browser did not start the download.");
                }

                if (grewAt is { } grew && time.GetElapsedTime(grew) >= idle)
                {
                    throw new SourceBrowserException("The browser download stopped.");
                }

                await Task.Delay(DownloadLook, time, ct);
            }

            throw new SourceBrowserException("The browser did not fetch the file.");
        }

        private static readonly TimeSpan DownloadLook = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan DownloadReportEvery = TimeSpan.FromSeconds(5);

        private static string Location(string address)
        {
            return Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Path) : address;
        }

        // A provider URL may carry a member key, signed file token or private search term.
        // Only the source origin belongs in administrator diagnostics and status responses.
        internal static string DiagnosticOrigin(Uri uri)
        {
            var host = uri.HostNameType == UriHostNameType.IPv6 ? "[" + uri.IdnHost + "]" : uri.IdnHost;
            return uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":" + uri.Port);
        }

        // What the browser did, for the administrator to see.
        private void Note(string kind, string message)
        {
            lock (_eventsLock)
            {
                _events.Add(new SourceBrowserEvent(DateTime.UtcNow, kind, message));
                if (_events.Count > 50)
                {
                    _events.RemoveRange(0, _events.Count - 50);
                }
            }
        }

        private static bool IsCheck(string html)
        {
            // The check page of the source carries its own title; a captcha widget means the browser did not get through.
            if (html.Contains("ddg-captcha", StringComparison.OrdinalIgnoreCase) || html.Contains("Just a moment", StringComparison.OrdinalIgnoreCase)
                || html.Contains("cf-challenge", StringComparison.OrdinalIgnoreCase) || html.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return Title().Match(html) is { Success: true } title && title.Groups[1].Value.Trim().Equals("ddos-guard", StringComparison.OrdinalIgnoreCase);
        }

        private static string? ResolvePath(string? configured)
        {
            if (configured is not null)
            {
                return configured.Length == 0 ? null : configured;
            }

            var found = Executables.Resolve(null, "chromium", "chromium-browser", "google-chrome", "chrome", "msedge");
            if (found is not null)
            {
                return found;
            }

            // Windows installs its browsers outside the PATH.
            var standard = OperatingSystem.IsWindows()
                ? new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
                : [];
            return standard.FirstOrDefault(File.Exists);
        }

        [GeneratedRegex("<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex Title();

        // What one page says about itself.
        private sealed record BrowserState(string Href, string Ready, string Html, int Status = 0);

        // The primary page has no temporary target or attached session to close.
        private sealed record OpenPage(string? Target, string? Session, Uri Address);
    }
}
