using System.Net;
using System.Text;
using Jularr.Integrations.Data.Browser;
using Jularr.Integrations.Logic.Browser;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // The browser reads what a plain request cannot; it needs a browser of its own.
    [TestClass]
    public sealed class SourceBrowserTests
    {
        [TestMethod]
        [DataRow("https://annas-archive.gl/", "https://annas-archive.pk/slow_download/abc/0/0", false, true)]
        [DataRow("https://annas-archive.gl/slow_download/abc/0/0", "https://annas-archive.pk/slow_download/abc/0/0", true, true)]
        [DataRow("https://annas-archive.gl/slow_download/abc/0/0", "https://annas-archive.pk/search?q=abc", true, false)]
        [DataRow("https://annas-archive.gl/slow_download/abc/0/0", "https://annas-archive.pk/slow_download/other/0/0", true, false)]
        [DataRow("https://annas-archive.gl/", "https://annas-archive.pk.evil.test/", false, false)]
        [DataRow("https://annas-archive.gl/", "https://annas-archive.pk:444/", false, false)]
        [DataRow("https://annas-archive.gl/", "https://user:secret@annas-archive.pk/", false, false)]
        [DataRow("https://annas-archive.gl/", "http://annas-archive.pk/", false, false)]
        [DataRow("https://source.test/", "https://other.test/", false, false)]
        public void Assistance_ResumesOnlyTheIntendedPageWithinTheTrustedSource(string address, string current, bool opensPage, bool resumes)
        {
            Assert.AreEqual(resumes, SourceBrowser.CanResumeManualPage(new Uri(address), new Uri(current), opensPage));
        }

        [TestMethod]
        public void Caches_AreEmptiedBeforeTheBrowserStarts_ButCookiesAndStorageStay()
        {
            using var directory = new TemporaryDirectory();
            var profile = directory.Path;
            string[] kept = ["Default/Cookies", "Default/Local Storage/leveldb/000001.log", "Default/Service Worker/Database/CURRENT", "Local State"];
            string[] removed = ["Default/Cache/Cache_Data/data_0", "Default/Code Cache/js/index", "Default/GPUCache/data_1", "Default/Service Worker/CacheStorage/abc/index", "GrShaderCache/data_0"];
            foreach (var file in kept.Concat(removed))
            {
                var path = Path.Combine(profile, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "x");
            }

            SourceBrowser.ClearCaches(profile);

            foreach (var file in kept)
            {
                Assert.IsTrue(File.Exists(Path.Combine(profile, file)), file);
            }

            Assert.IsFalse(Directory.Exists(Path.Combine(profile, "Default/Cache")));
            Assert.IsFalse(Directory.Exists(Path.Combine(profile, "Default/Code Cache")));
            Assert.IsFalse(Directory.Exists(Path.Combine(profile, "Default/GPUCache")));
            Assert.IsFalse(Directory.Exists(Path.Combine(profile, "Default/Service Worker/CacheStorage")));
            Assert.IsFalse(Directory.Exists(Path.Combine(profile, "GrShaderCache")));
            SourceBrowser.ClearCaches(Path.Combine(profile, "missing"));
        }

        [TestMethod]
        [DataRow("CONNECT 127.0.0.1:443 HTTP/1.1\\r\\nHost: 127.0.0.1\\r\\n\\r\\n")]
        [DataRow("CONNECT 169.254.169.254:443 HTTP/1.1\\r\\nHost: 169.254.169.254\\r\\n\\r\\n")]
        [DataRow("CONNECT localhost:443 HTTP/1.1\\r\\nHost: localhost\\r\\n\\r\\n")]
        [DataRow("CONNECT [::1]:443 HTTP/1.1\\r\\nHost: [::1]\\r\\n\\r\\n")]
        [DataRow("CONNECT 127.0.0.1:80 HTTP/1.1\\r\\nHost: 127.0.0.1\\r\\n\\r\\n")]
        [DataRow("GET http://localhost/ HTTP/1.1\\r\\nHost: localhost\\r\\n\\r\\n")]
        public async Task EgressProxy_RefusesPrivateHostsAndUnencryptedRequests(string raw)
        {
            using var proxy = new BrowserEgressProxy();
            proxy.Start();
            using var client = new System.Net.Sockets.TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, proxy.Port);
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes(raw.Replace("\\r", "\r").Replace("\\n", "\n")));
            using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var answer = new byte[512];
            var size = await stream.ReadAsync(answer, ct.Token);
            StringAssert.Contains(Encoding.ASCII.GetString(answer, 0, size), "403 Forbidden");
        }

        [TestMethod]
        public void EgressProxy_AcceptsOnlyHttpsConnectOn443()
        {
            Assert.IsTrue(BrowserEgressProxy.TryConnectAddress("CONNECT example.org:443 HTTP/1.1\\r\\nHost: example.org\\r\\n\\r\\n".Replace("\\r", "\r").Replace("\\n", "\n"), out var host));
            Assert.AreEqual("example.org", host);
            Assert.IsFalse(BrowserEgressProxy.TryConnectAddress("CONNECT example.org:80 HTTP/1.1", out _));
            Assert.IsFalse(BrowserEgressProxy.TryConnectAddress("GET https://example.org/ HTTP/1.1", out _));
        }

        [TestMethod]
        public async Task ManagedBrowser_RefreshCanBeQueuedAndCancelledByUninstall()
        {
            using var folder = new TemporaryDirectory();
            var packages = new BrowserPackages(new BrowserOptions { ProfilePath = folder.Path });
            packages.RequestRefresh(repair: false);
            Assert.AreEqual("queued", packages.State);
            packages.RequestRefresh(repair: true);
            Assert.AreEqual("queued", packages.State);
            await packages.RemoveAsync(CancellationToken.None);
            Assert.AreEqual("disabled", packages.State);
            Assert.IsTrue(packages.CanRetryInstall);
        }

        [TestMethod]
        public void ManagedBrowser_ExternalRuntimeCannotBeManaged()
        {
            using var folder = new TemporaryDirectory();
            Assert.IsTrue(new BrowserPackages(new BrowserOptions { ProfilePath = folder.Path }).OwnsRuntime);
            Assert.IsFalse(new BrowserPackages(new BrowserOptions { ProfilePath = folder.Path, Path = "/usr/bin/chromium" }).OwnsRuntime);
            Assert.IsFalse(new BrowserPackages(new BrowserOptions { ProfilePath = folder.Path,
                RemoteAddress = "http://127.0.0.1:9222" }).OwnsRuntime);
        }

        [TestMethod]
        [DataRow(":99", false, false)]
        [DataRow(null, true, true)]
        [DataRow(null, false, false)]
        public void Browser_LaunchUsesTheVirtualDisplayOrHeadless(string? display, bool headless, bool expectsHeadless)
        {
            var start = SourceBrowser.LaunchInfo("chrome", "--remote-debugging-port=9222 about:blank", display, headless);
            Assert.AreEqual(expectsHeadless, start.Arguments.Contains("--headless=new --disable-gpu", StringComparison.Ordinal));
            Assert.AreEqual(display is not null, start.Arguments.Contains("--enable-unsafe-swiftshader", StringComparison.Ordinal));
            StringAssert.StartsWith(start.Arguments, "--remote-debugging-port=9222 about:blank");
            Assert.AreEqual(display ?? Environment.GetEnvironmentVariable("DISPLAY"), start.Environment.TryGetValue("DISPLAY", out var value) ? value : null);
        }

        [TestMethod]
        public async Task VirtualDisplay_TakesTheFirstFreeNumber_AndLeavesNothingBehind()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Inconclusive("The virtual display is Linux only.");
                return;
            }

            using var folder = new TemporaryDirectory();
            var server = FakeDisplayServer(folder.Path);
            var record = Path.Combine(folder.Path, VirtualDisplay.RecordFile);

            // A live server holds 99; a crashed one left its lock and socket on 100 and 101, the second with a number another process took since.
            using var live = System.Diagnostics.Process.Start(server, ":99");
            for (var wait = 0; wait < 50 && !File.Exists(Path.Combine(folder.Path, ".X11-unix", "X99")); wait++) await Task.Delay(100);
            await File.WriteAllTextAsync(Path.Combine(folder.Path, ".X100-lock"), $"{await DeadProcessIdAsync(),10}\n");
            await File.WriteAllTextAsync(Path.Combine(folder.Path, ".X11-unix", "X100"), "");
            await File.WriteAllTextAsync(Path.Combine(folder.Path, ".X101-lock"), $"{Environment.ProcessId,10}\n");

            var display = await VirtualDisplay.StartAsync(server, folder.Path, record, CancellationToken.None);
            Assert.IsNotNull(display);
            Assert.AreEqual(":100", display.Name);
            var id = int.Parse((await File.ReadAllTextAsync(record)).Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
            StringAssert.Contains(await File.ReadAllTextAsync(Path.Combine(folder.Path, ".X100-lock")), id.ToString(System.Globalization.CultureInfo.InvariantCulture));

            // The lock of a process that is no display server is stale as well.
            using (var second = await VirtualDisplay.StartAsync(server, folder.Path, Path.Combine(folder.Path, "second.display"), CancellationToken.None))
            {
                Assert.AreEqual(":101", second?.Name);
            }

            display.Dispose();
            Assert.IsFalse(Directory.Exists($"/proc/{id}"));
            Assert.IsFalse(File.Exists(Path.Combine(folder.Path, ".X100-lock")));
            Assert.IsFalse(File.Exists(Path.Combine(folder.Path, ".X11-unix", "X100")));
            Assert.IsFalse(File.Exists(Path.Combine(folder.Path, ".X101-lock")));
            Assert.IsFalse(File.Exists(record));
            Assert.IsTrue(File.Exists(Path.Combine(folder.Path, ".X99-lock")));
            live.Kill(true);
        }

        [TestMethod]
        public async Task VirtualDisplay_ServerOfACrashedRun_IsStoppedAndItsNumberTakenAgain()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Inconclusive("The virtual display is Linux only.");
                return;
            }

            using var folder = new TemporaryDirectory();
            var server = FakeDisplayServer(folder.Path);
            var record = Path.Combine(folder.Path, VirtualDisplay.RecordFile);

            // The host ended without closing the display it started.
            using var earlier = System.Diagnostics.Process.Start(server, ":99");
            for (var wait = 0; wait < 50 && !File.Exists(Path.Combine(folder.Path, ".X11-unix", "X99")); wait++) await Task.Delay(100);
            await File.WriteAllTextAsync(record, $"99 {earlier.Id}");

            using var display = await VirtualDisplay.StartAsync(server, folder.Path, record, CancellationToken.None);
            Assert.IsTrue(earlier.HasExited);
            Assert.IsNotNull(display);
            Assert.AreEqual(":99", display.Name);
            Assert.AreNotEqual($"99 {earlier.Id}", await File.ReadAllTextAsync(record));
        }

        [TestMethod]
        public async Task VirtualDisplay_WithoutAWorkingXvfb_IsNone()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Inconclusive("The virtual display is Linux only.");
                return;
            }

            using var folder = new TemporaryDirectory();
            var record = Path.Combine(folder.Path, VirtualDisplay.RecordFile);
            var failing = Path.Combine(folder.Path, "Xvfb");
            await File.WriteAllTextAsync(failing, "#!/bin/sh\nexit 1\n");
            File.SetUnixFileMode(failing, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            Assert.IsNull(await VirtualDisplay.StartAsync(null, folder.Path, record, CancellationToken.None));
            Assert.IsNull(await VirtualDisplay.StartAsync(Path.Combine(folder.Path, "missing", "Xvfb"), folder.Path, record, CancellationToken.None));
            Assert.IsNull(await VirtualDisplay.StartAsync(failing, folder.Path, record, CancellationToken.None));
            Assert.IsFalse(File.Exists(record));
        }

        // A stand-in for Xvfb that takes its lock and socket below the given root like the real server does in /tmp.
        [System.Runtime.Versioning.SupportedOSPlatform("linux")]
        private static string FakeDisplayServer(string root)
        {
            var bin = Directory.CreateDirectory(Path.Combine(root, "bin")).FullName;
            var server = Path.Combine(bin, "Xvfb");
            File.WriteAllText(server, "#!/bin/sh\nroot=\"$(dirname \"$0\")/..\"\nn=\"${1#:}\"\nmkdir -p \"$root/.X11-unix\"\nprintf '%10d\\n' $$ > \"$root/.X$n-lock\"\n: > \"$root/.X11-unix/X$n\"\nwhile :; do sleep 1; done\n");
            File.SetUnixFileMode(server, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return server;
        }

        private static async Task<int> DeadProcessIdAsync()
        {
            using var process = System.Diagnostics.Process.Start("true");
            await process.WaitForExitAsync();
            return process.Id;
        }

        [TestMethod]
        public async Task ManagedBrowser_FailedUpdateKeepsPreviousPackageAvailable()
        {
            if (!OperatingSystem.IsLinux()) return;
            using var folder = new TemporaryDirectory();
            var packages = new BrowserPackages(new BrowserOptions { ProfilePath = folder.Path },
                _ => Task.FromException<string>(new HttpRequestException("Test-only metadata outage.")));
            Directory.CreateDirectory(Path.GetDirectoryName(packages.ExecutablePath)!);
            await File.WriteAllBytesAsync(packages.ExecutablePath, [1, 2, 3]);
            var marker = Path.Combine(folder.Path, "managed", "current", ".jularr-version");
            await File.WriteAllTextAsync(marker, "156.0.8078.47");
            packages.RequestRefresh(repair: false);

            await Assert.ThrowsExactlyAsync<HttpRequestException>(() => packages.InstallAsync(CancellationToken.None));
            Assert.AreEqual("failed", packages.State);
            Assert.IsFalse(packages.CanRetryInstall);
            Assert.IsTrue(packages.IsInstalled);
            Assert.IsTrue(File.Exists(packages.ExecutablePath));
            Assert.AreEqual("156.0.8078.47", packages.InstalledVersion);
        }

        [TestMethod]
        public void ManagedBrowser_SizeScanCannotFollowSymlinksToUnrelatedFiles()
        {
            if (!OperatingSystem.IsLinux()) return;
            using var folder = new TemporaryDirectory();
            var managed = Path.Combine(folder.Path, "managed");
            var outside = Path.Combine(folder.Path, "outside");
            Directory.CreateDirectory(managed);
            Directory.CreateDirectory(outside);
            File.WriteAllBytes(Path.Combine(managed, "owned.dat"), new byte[7]);
            File.WriteAllBytes(Path.Combine(outside, "foreign.dat"), new byte[29]);
            Directory.CreateSymbolicLink(Path.Combine(managed, "foreign"), outside);
            var packages = new BrowserPackages(new BrowserOptions { ProfilePath = folder.Path });
            Assert.AreEqual(7L, packages.ManagedSizeBytes);
        }

        [TestMethod]
        [DataRow("https://user:password@annas-archive.gl/search?q=private-title&key=member-secret", "https://annas-archive.gl")]
        [DataRow("https://files.example.org:8443/signed/book-secret.epub?token=download-secret", "https://files.example.org:8443")]
        [DataRow("https://[::1]:9222/json/list?auth=private-secret", "https://[::1]:9222")]
        public void BrowserDiagnostics_KeepOnlyPublicOrigin(string address, string expected)
        {
            var safe = SourceBrowser.DiagnosticOrigin(new Uri(address));
            Assert.AreEqual(expected, safe);
            Assert.IsFalse(safe.Contains("secret", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(safe.Contains("@", StringComparison.Ordinal));
            Assert.IsFalse(safe.Contains("?", StringComparison.Ordinal));
        }

        [TestMethod]
        public async Task ManagedBrowser_FailedInstallBacksOffAndTurningOffClearsRetry()
        {
            var packages = new BrowserPackages(new BrowserOptions { ProfilePath = Path.Combine("relative", "nonexistent-root") });
            await Assert.ThrowsExactlyAsync<PlatformNotSupportedException>(() => packages.InstallAsync(CancellationToken.None));
            Assert.AreEqual("failed", packages.State);
            Assert.IsFalse(packages.CanRetryInstall);
            await packages.RemoveAsync(CancellationToken.None);
            Assert.AreEqual("disabled", packages.State);
            Assert.IsTrue(packages.CanRetryInstall);
        }

        [TestMethod]
        public async Task ManagedBrowser_RemovesAbandonedStagingWithoutTouchingOtherFolders()
        {
            using var folder = new TemporaryDirectory();
            var managed = Path.Combine(folder.Path, "managed", "staging");
            var unrelated = Path.Combine(folder.Path, "library");
            var previousProfile = Path.Combine(folder.Path, "profile");
            Directory.CreateDirectory(managed);
            Directory.CreateDirectory(unrelated);
            Directory.CreateDirectory(previousProfile);
            await File.WriteAllTextAsync(Path.Combine(managed, "stale.part"), "incomplete");
            await File.WriteAllTextAsync(Path.Combine(unrelated, "keep.epub"), "keep");
            await File.WriteAllTextAsync(Path.Combine(previousProfile, "manual.cookie"), "keep");
            var packages = new BrowserPackages(new BrowserOptions { ProfilePath = folder.Path });

            Assert.IsTrue(packages.HasManagedData);
            await packages.RemoveAsync(CancellationToken.None);
            Assert.IsFalse(packages.HasManagedData);
            Assert.IsTrue(File.Exists(Path.Combine(unrelated, "keep.epub")));
            Assert.IsTrue(File.Exists(Path.Combine(previousProfile, "manual.cookie")));
        }

        // After a refusal the source waits 1, 2, 5, 15, 30, then 60 minutes; a longer Retry-After wins. A source that let a page through keeps its count
        // for a while, so refusing every other page still makes it wait longer each time; after a quiet while it starts anew.
        [TestMethod]
        public void Pacing_WaitsLongerAfterEachRefusal()
        {
            var clock = new PacingClock();
            var pacing = new SourcePacing(clock);
            var pk = new Uri("https://annas-archive.pk/slow_download/abc/0/0");
            var gl = new Uri("https://annas-archive.gl/search?q=x");
            int[] minutes = [1, 2, 5, 15, 30, 60, 60];
            foreach (var expected in minutes)
            {
                Assert.AreEqual(TimeSpan.FromMinutes(expected), pacing.Refused(pk));
                Assert.IsTrue(pacing.IsWaiting(gl), "The mirrors of a source share its wait.");
                Assert.IsFalse(pacing.IsWaiting(new Uri("https://other.example/")));
                clock.Now = pacing.RetryAt(pk)!.Value;
                Assert.IsFalse(pacing.IsWaiting(pk));
                Assert.IsNotNull(pacing.RetryAt(pk), "A wait that is over stays known until the source answers.");
            }

            pacing.Answered(gl);
            Assert.IsNull(pacing.RetryAt(pk));
            Assert.AreEqual(TimeSpan.FromMinutes(60), pacing.Refused(pk), "One answer does not start the schedule anew.");
            Assert.AreEqual(TimeSpan.FromHours(2), pacing.Refused(pk, TimeSpan.FromHours(2)), "A longer Retry-After wins.");
            clock.Now += SourcePacing.Forget + TimeSpan.FromHours(2);
            Assert.AreEqual(TimeSpan.FromMinutes(1), pacing.Refused(pk));
            pacing.Clear();
            Assert.IsFalse(pacing.IsWaiting(pk), "A person who operated the browser lets the source be asked at once.");
        }

        // One page of a source at a time, at least the gap apart; the gap is the source's, not the mirror's.
        [TestMethod]
        public void Pacing_OpensPagesOfASourceAGapApart()
        {
            var clock = new PacingClock();
            var pacing = new SourcePacing(clock);
            Assert.AreEqual(TimeSpan.Zero, pacing.Open(new Uri("https://annas-archive.gl/")));
            Assert.AreEqual(SourcePacing.Gap, pacing.Open(new Uri("https://annas-archive.pk/")));
            Assert.AreEqual(SourcePacing.Gap * 2, pacing.Open(new Uri("https://annas-archive.gd/")));
            Assert.AreEqual(TimeSpan.Zero, pacing.Open(new Uri("https://other.example/")));
            clock.Now += SourcePacing.Gap * 3;
            Assert.AreEqual(TimeSpan.Zero, pacing.Open(new Uri("https://annas-archive.gl/")));
        }

        // A source that refused the browser is not asked again before its wait is over, after a restart too: however often the queue asks,
        // the browser neither starts nor opens a page.
        [TestMethod]
        public async Task Browser_AWaitingSourceGetsNoPageLoads_AcrossARestart()
        {
            using var folder = new TemporaryDirectory();
            var clock = new PacingClock { Now = DateTimeOffset.UtcNow };
            new SourcePacing(clock, Path.Combine(folder.Path, "source-pacing.json")).Refused(new Uri("https://annas-archive.gl/search?q=x"));

            var options = new BrowserOptions { Path = Path.Combine(folder.Path, "no-such-browser"), ProfilePath = folder.Path, AllowPrivateAddressesForTests = true };
            using var source = new SourceBrowser(options, time: clock);
            Assert.IsTrue(source.IsAvailable);
            for (var attempt = 0; attempt < 20; attempt++)
            {
                Assert.IsNull(await source.ReadPageAsync(new Uri("https://annas-archive.pk/slow_download/abc/0/" + attempt), default));
                Assert.IsNull(await source.ReadPagesAsync([new Uri("https://annas-archive.gl/search?q=x"), new Uri("https://annas-archive.gd/search?q=x")], default));
            }

            Assert.IsFalse(source.Events.Any(item => item.Kind is "navigate" or "started" or "error"), string.Join(", ", source.Events.Select(item => item.Kind)));
            Assert.AreEqual("waiting", source.Status.LastOutcome);
            Assert.AreEqual(clock.Now.AddMinutes(1).UtcDateTime, source.Status.NextTryAt);

            // A person operated the browser, or it begins as a new client: the source may be asked at once.
            await source.ResetAsync();
            Assert.IsNull(source.Status.NextTryAt);
            Assert.IsNull(new SourcePacing(clock, Path.Combine(folder.Path, "source-pacing.json")).RetryAt());
        }

        // The session the browser got through the check with stays in its profile: after a restart of Jularr the source is not asked to check again.
        [TestMethod]
        public async Task Browser_KeepsTheSourcesSessionAcrossARestart()
        {
            var executable = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(executable)) Assert.Inconclusive("JULARR_BROWSER names no browser.");
            using var folder = new TemporaryDirectory();
            using var server = new CheckPage { CheckCookie = "passed=yes; Max-Age=3600; path=/" };
            var options = new BrowserOptions { Path = executable, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true };
            await using (var first = new SourceBrowser(options))
            {
                StringAssert.Contains(await first.ReadPageAsync(server.Address, default), "The page behind the check");
                await first.StopAsync();
            }

            Assert.AreEqual(1, server.Checks);
            await using var second = new SourceBrowser(options);
            StringAssert.Contains(await second.ReadPageAsync(new Uri(server.Address, "/next"), default), "The page behind the check");
            Assert.AreEqual(1, server.Checks, "The restarted browser came back with its session and met no new check.");
            await second.StopAsync();
        }

        private sealed class PacingClock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
            public override DateTimeOffset GetUtcNow() => Now;
        }

        [TestMethod]
        public async Task Browser_ReadsAPageBehindACheckAndFetchesItsFile()
        {
            var browser = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(browser))
            {
                Assert.Inconclusive("JULARR_BROWSER names no browser.");
            }

            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var source = new SourceBrowser(new BrowserOptions { Path = browser, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });
            Assert.IsTrue(source.IsAvailable);

            // The page answers a browser that passed its own check.
            var page = await source.ReadPageAsync(server.Address, CancellationToken.None);
            Assert.IsNotNull(page);
            StringAssert.Contains(page, "The page behind the check");

            // The file of that page is fetched the same way.
            var destination = Path.Combine(folder.Path, "book.epub");
            await source.SaveFileAsync(new Uri(server.Address, "/book.epub"), destination, null, null, CancellationToken.None);
            Assert.AreEqual("the book", await File.ReadAllTextAsync(destination));

            // Subsequent search and download pages keep the same browser and its source cookie.
            var search = await source.ReadPagesAsync([new Uri(server.Address, "/search?q=next")], default);
            Assert.IsNotNull(search);
            StringAssert.Contains(server.LastCookie ?? "", "passed");
            Assert.IsNotNull(await source.ReadPageAsync(new Uri(server.Address, "/slow_download/next/0/0"), default));
            StringAssert.Contains(server.LastCookie ?? "", "passed");
            Assert.AreEqual(1, source.Events.Count(item => item.Kind == "started"));
        }

        [TestMethod]
        public async Task Browser_UnfinishedCheckKeepsItsLivePageForManualAssistance()
        {
            var executable = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(executable)) Assert.Inconclusive("JULARR_BROWSER names no browser.");
            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var source = new SourceBrowser(new BrowserOptions { Path = executable, ProfilePath = folder.Path, PageTimeoutSeconds = 4, AllowPrivateAddressesForTests = true });
            Assert.IsNull(await source.ReadPageAsync(new Uri(server.Address, "/needs-person"), default));
            Assert.AreEqual("refused", source.Status.LastOutcome);
            Assert.IsTrue(source.Status.IsRunning);

            // Opening assistance at the source root must retain the actual check page and browser process.
            await source.BeginManualAsync(server.Address, DateTimeOffset.UtcNow.AddMinutes(2), default);
            var frame = await source.CaptureManualAsync(DateTimeOffset.UtcNow.AddMinutes(2), default);
            Assert.IsTrue(frame.Length > 500 && frame[0] == 0xff && frame[1] == 0xd8);
            Assert.AreEqual(1, source.Events.Count(item => item.Kind == "started"));
            await source.EndManualAsync(default);
            await source.StopAsync();
        }

        [TestMethod]
        public async Task Browser_UsesARunningBrowser()
        {
            var browser = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(browser))
            {
                Assert.Inconclusive("JULARR_BROWSER names no browser.");
            }

            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            var port = FreePort();
            var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(browser)
            {
                UseShellExecute = false,
                Arguments = $"--remote-debugging-port={port} --user-data-dir=\"{Path.Combine(folder.Path, "profile")}\" --no-first-run --no-default-browser-check about:blank"
            }) ?? throw new InvalidOperationException("The browser did not start.");

            try
            {
                // The browser that already runs is used as it is; its profile is its own.
                using var source = new SourceBrowser(new BrowserOptions { RemoteAddress = $"http://127.0.0.1:{port}", ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });
                Assert.IsTrue(source.IsAvailable);
                var page = await source.ReadPageAsync(server.Address, CancellationToken.None);
                Assert.IsNotNull(page);
                StringAssert.Contains(page, "The page behind the check");
            }
            finally
            {
                process.Kill(true);
                process.WaitForExit(5000);
            }
        }

        [TestMethod]
        public async Task Browser_UsesTheBrowserThatStillRunsWithItsProfile()
        {
            var browser = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(browser))
            {
                Assert.Inconclusive("JULARR_BROWSER names no browser.");
            }

            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var first = new SourceBrowser(new BrowserOptions { Path = browser, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });
            var page = await first.ReadPageAsync(server.Address, CancellationToken.None);
            Assert.IsNotNull(page);

            // A browser that still runs with this profile is used as it is; a second one is not started.
            using var second = new SourceBrowser(new BrowserOptions { Path = browser, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });
            var again = await second.ReadPageAsync(server.Address, CancellationToken.None);
            Assert.IsNotNull(again);
            StringAssert.Contains(again, "The page behind the check");
        }

        [TestMethod]
        public async Task Browser_ResetEndsTheBrowserThatHoldsTheProfile()
        {
            var browser = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(browser))
            {
                Assert.Inconclusive("JULARR_BROWSER names no browser.");
            }

            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var first = new SourceBrowser(new BrowserOptions { Path = browser, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });
            var page = await first.ReadPageAsync(server.Address, CancellationToken.None);
            Assert.IsNotNull(page);

            // A browser that runs with the profile is used as it is; the reset ends it, so a new one can start.
            using var second = new SourceBrowser(new BrowserOptions { Path = browser, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });
            await second.ResetAsync();
            Assert.IsFalse(Directory.Exists(Path.Combine(folder.Path, "profile")));

            using var third = new SourceBrowser(new BrowserOptions { Path = browser, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });
            var again = await third.ReadPageAsync(server.Address, CancellationToken.None);
            Assert.IsNotNull(again);
            StringAssert.Contains(again, "The page behind the check");
        }

        [TestMethod]
        [Timeout(60_000)]
        public async Task Browser_CancelledMirrorSearch_ClosesOnlyTemporaryTabs_AndReleasesTheBrowser()
        {
            var executable = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(executable)) Assert.Inconclusive("JULARR_BROWSER names no browser.");
            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            var port = FreePort();
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                Arguments = $"--headless=new --remote-debugging-port={port} --user-data-dir=\"{Path.Combine(folder.Path, "profile")}\" --no-first-run --no-default-browser-check about:blank"
            }) ?? throw new InvalidOperationException("The isolated browser did not start.");
            try
            {
                await using var source = new SourceBrowser(new BrowserOptions { RemoteAddress = $"http://127.0.0.1:{port}", ProfilePath = folder.Path, PageTimeoutSeconds = 30, AllowPrivateAddressesForTests = true });
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
                while (true)
                {
                    try { using var ready = await http.GetAsync("/json/version", limit.Token); ready.EnsureSuccessStatusCode(); break; }
                    catch (HttpRequestException) { await Task.Delay(50, limit.Token); }
                }
                await source.StartAsync(limit.Token);
                async Task<string[]> TabsAsync(string? title = null)
                {
                    using var tabs = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("/json/list", limit.Token));
                    return tabs.RootElement.EnumerateArray().Where(tab => tab.GetProperty("type").GetString() == "page")
                        .Where(tab => title is null || tab.GetProperty("title").GetString() == title)
                        .Select(tab => tab.GetProperty("id").GetString()!).ToArray();
                }

                var primary = (await TabsAsync()).Single();
                using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
                var reading = source.ReadPagesAsync([new Uri(server.Address, "/needs-person?mirror=1"), new Uri(server.Address, "/needs-person?mirror=2")], cancelled.Token);
                // One mirror per attempt: the source's check is asked once, in the primary page.
                while ((await TabsAsync("DDoS-Guard")).Length < 1) await Task.Delay(50, limit.Token);
                Assert.AreEqual(1, (await TabsAsync()).Length, "The second mirror is not opened beside the first.");
                cancelled.Cancel();
                await Assert.ThrowsAsync<OperationCanceledException>(async () => { await reading; });
                var remaining = await TabsAsync();
                var closingStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                while (remaining.Length > 1 && System.Diagnostics.Stopwatch.GetElapsedTime(closingStarted) < TimeSpan.FromSeconds(5))
                {
                    await Task.Delay(50, limit.Token);
                    remaining = await TabsAsync();
                }
                CollectionAssert.AreEqual(new[] { primary }, remaining, "Cancellation must close the temporary mirror tab and retain the primary session; remaining tabs: " + remaining.Length);
                Assert.IsNotNull(await source.ReadPagesAsync([new Uri(server.Address, "/session")], limit.Token), "The browser gate must be available for the next search.");
            }
            finally
            {
                // Chrome's crash reporter retains profile files if its parent is killed on Windows.
                // Close only this test's browser normally before falling back to terminating it.
                if (!process.HasExited)
                {
                    try
                    {
                        using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        using var http = new HttpClient();
                        using var version = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json/version", closing.Token));
                        await using var client = new DevToolsClient();
                        await client.ConnectAsync(version.RootElement.GetProperty("webSocketDebuggerUrl").GetString()!, closing.Token);
                        try { await client.SendAsync("Browser.close", null, closing.Token); }
                        catch (Exception exception) when (exception is SourceBrowserException or OperationCanceledException) { }
                        await process.WaitForExitAsync(closing.Token);
                    }
                    catch (Exception exception) when (exception is HttpRequestException or SourceBrowserException or OperationCanceledException or System.Text.Json.JsonException)
                    {
                        if (!process.HasExited) process.Kill(true);
                    }
                }
                await process.WaitForExitAsync();
            }
        }

        [TestMethod]
        public async Task Browser_ReadsTheFirstOfSeveralMirrors()
        {
            var browser = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(browser))
            {
                Assert.Inconclusive("JULARR_BROWSER names no browser.");
            }

            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var source = new SourceBrowser(new BrowserOptions { Path = browser, ProfilePath = folder.Path, PageTimeoutSeconds = 60, AllowPrivateAddressesForTests = true });

            // One mirror per attempt: the first one answers.
            var page = await source.ReadPagesAsync([server.Address, new Uri(server.Address, "/other")], CancellationToken.None);
            Assert.IsNotNull(page);
            StringAssert.Contains(page.Html, "The page behind the check");
        }

        [TestMethod]
        public async Task Browser_PrivateNavigationIsRejectedBeforeConnecting()
        {
            using var folder = new TemporaryDirectory();
            using var source = new SourceBrowser(new BrowserOptions
            {
                Path = "",
                RemoteAddress = "http://127.0.0.1:1",
                ProfilePath = folder.Path
            });

            Assert.IsNull(await source.ReadPageAsync(new Uri("https://127.0.0.1/private"), CancellationToken.None));
            Assert.IsNull(await source.ReadPagesAsync([new Uri("https://10.0.0.2/private")], CancellationToken.None));
            await Assert.ThrowsExactlyAsync<Integrations.Data.Browser.SourceBrowserException>(() =>
                source.SaveFileAsync(new Uri("https://192.168.1.2/file.epub"), Path.Combine(folder.Path, "book.epub"), null, null, CancellationToken.None));
        }

        [TestMethod]
        public async Task Browser_WithoutABinaryAnswersNothing()
        {
            using var folder = new TemporaryDirectory();
            using var source = new SourceBrowser(new BrowserOptions { Path = "", ProfilePath = folder.Path });
            Assert.IsFalse(source.IsAvailable);
            Assert.IsNull(await source.ReadPageAsync(new Uri("https://annas.example.test/"), CancellationToken.None));
            await Assert.ThrowsExactlyAsync<Integrations.Data.Browser.SourceBrowserException>(() =>
                source.SaveFileAsync(new Uri("https://annas.example.test/book.epub"), Path.Combine(folder.Path, "book.epub"), null, null, CancellationToken.None));
        }

        [TestMethod]
        public async Task Browser_ManualControlsPauseAutomationAndKeepCookiesUntilExplicitReset()
        {
            var executable = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(executable)) Assert.Inconclusive("JULARR_BROWSER names no browser.");
            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var browser = new SourceBrowser(new BrowserOptions { Path = executable, ProfilePath = folder.Path, AllowPrivateAddressesForTests = true, PageTimeoutSeconds = 10 });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var ct = timeout.Token;
            var address = new Uri(server.Address, "/manual");
            var view = await browser.BeginManualAsync(address, DateTimeOffset.UtcNow.AddMinutes(2), ct);
            Assert.IsTrue(view.Width > 0 && view.Height > 0);
            await server.ManualPageReady.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            var frame = await browser.CaptureManualAsync(DateTimeOffset.UtcNow.AddMinutes(2), ct);
            Assert.IsTrue(frame.Length > 500 && frame[0] == 0xff && frame[1] == 0xd8, "The view must return JPEG bytes.");
            Assert.IsNull(await browser.ReadPageAsync(address, ct));
            Assert.IsNull(await browser.ReadPagesAsync([address], ct));
            await Assert.ThrowsExactlyAsync<Jularr.Integrations.Data.Browser.SourceBrowserException>(() =>
                browser.SaveFileAsync(new Uri(server.Address, "/book.epub"), Path.Combine(folder.Path, "book.epub"), null, null, ct));
            await Input("down", 60, 60);
            await Input("up", 60, 60);
            await Input("text", text: "manual fixture");
            await Input("key", key: "Tab");
            await Input("key", key: "Enter");
            Assert.AreEqual("manual fixture", await server.ManualInput.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));
            await browser.EndManualAsync(ct);
            Assert.IsFalse(browser.HasManualControl);
            await browser.ReadPageAsync(address, ct);
            StringAssert.Contains(server.LastCookie ?? "", "assisted=yes");
            await browser.StopAsync();
            await browser.ReadPageAsync(address, ct);
            StringAssert.Contains(server.LastCookie ?? "", "assisted=yes");
            await browser.ResetAsync();
            await browser.ReadPageAsync(address, ct);
            Assert.IsFalse(server.LastCookie?.Contains("assisted=yes", StringComparison.Ordinal) == true);
            await browser.StopAsync();

            Task Input(string action, int x = 0, int y = 0, string? key = null, string? text = null) =>
                browser.InputManualAsync(action, x, y, 0, key, text, DateTimeOffset.UtcNow.AddMinutes(2), ct);
        }

        [TestMethod]
        public async Task Browser_ManualViewOpensAtOnceWhileTheSourcePageStillLoads()
        {
            var executable = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(executable)) Assert.Inconclusive("JULARR_BROWSER names no browser.");
            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var browser = new SourceBrowser(new BrowserOptions { Path = executable, ProfilePath = folder.Path, AllowPrivateAddressesForTests = true, PageTimeoutSeconds = 10 });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var ct = timeout.Token;

            // Start the browser first, so only the page load is measured.
            await browser.StartAsync(ct);
            var started = DateTime.UtcNow;
            var view = await browser.BeginManualAsync(new Uri(server.Address, "/slow"), DateTimeOffset.UtcNow.AddMinutes(2), ct);
            Assert.IsTrue(DateTime.UtcNow - started < TimeSpan.FromSeconds(5), "The view opens without waiting for the page.");
            Assert.IsTrue(view.Width > 0 && view.Height > 0);
            Assert.IsTrue(browser.HasManualControl);
            var frame = await browser.CaptureManualAsync(DateTimeOffset.UtcNow.AddMinutes(2), ct);
            Assert.IsTrue(frame.Length > 0);
            Assert.IsTrue(DateTime.UtcNow - started < TimeSpan.FromSeconds(5), "The picture of the loading page does not wait for it either.");
            await browser.EndManualAsync(ct);
            await browser.StopAsync();
        }

        [TestMethod]
        public async Task Browser_ManualAndAutomaticReadsKeepPrimaryPageSessionAndResumeItsPage()
        {
            var executable = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(executable)) Assert.Inconclusive("JULARR_BROWSER names no browser.");
            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var browser = new SourceBrowser(new BrowserOptions { Path = executable, ProfilePath = folder.Path, AllowPrivateAddressesForTests = true, PageTimeoutSeconds = 10 });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var ct = timeout.Token;
            await browser.BeginManualAsync(new Uri(server.Address, "/manual"), DateTimeOffset.UtcNow.AddMinutes(2), ct);
            await server.ManualPageReady.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await browser.CaptureManualAsync(DateTimeOffset.UtcNow.AddMinutes(2), ct);
            await Input("down", 60, 60);
            await Input("up", 60, 60);
            await Input("text", text: "page session");
            await Input("key", key: "Tab");
            await Input("key", key: "Enter");
            Assert.AreEqual("page session", await server.ManualInput.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));
            await browser.EndManualAsync(ct);

            var page = await browser.ReadPagesAsync([new Uri(server.Address, "/session")], ct);
            Assert.IsNotNull(page);
            StringAssert.Contains(page.Html, "Primary page session: page session");

            // Reopening the configured source keeps the current page and its form.
            await browser.BeginManualAsync(server.Address, DateTimeOffset.UtcNow.AddMinutes(2), ct);
            await browser.CaptureManualAsync(DateTimeOffset.UtcNow.AddMinutes(2), ct);
            await Input("down", 60, 60);
            await Input("up", 60, 60);
            await Input("key", key: "End");
            await Input("text", text: " resumed");
            await Input("key", key: "Tab");
            await Input("key", key: "Enter");
            Assert.AreEqual("page session resumed", await server.SecondManualInput.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));

            // A different configured origin starts its own page session.
            using var other = new CheckPage();
            await browser.BeginManualAsync(new Uri(other.Address, "/manual"), DateTimeOffset.UtcNow.AddMinutes(2), ct);
            await other.ManualPageReady.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await browser.CaptureManualAsync(DateTimeOffset.UtcNow.AddMinutes(2), ct);
            await Input("down", 60, 60);
            await Input("up", 60, 60);
            await Input("text", text: "other source");
            await Input("key", key: "Tab");
            await Input("key", key: "Enter");
            Assert.AreEqual("other source", await other.ManualInput.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));
            await browser.StopAsync();

            Task Input(string action, int x = 0, int y = 0, string? key = null, string? text = null) =>
                browser.InputManualAsync(action, x, y, 0, key, text, DateTimeOffset.UtcNow.AddMinutes(2), ct);
        }

        [TestMethod]
        public async Task Browser_DownloadAssistanceLeavesAnUnrelatedSearchPageForItsExactTarget()
        {
            var executable = Environment.GetEnvironmentVariable("JULARR_BROWSER");
            if (string.IsNullOrWhiteSpace(executable)) Assert.Inconclusive("JULARR_BROWSER names no browser.");
            using var folder = new TemporaryDirectory();
            using var server = new CheckPage();
            using var browser = new SourceBrowser(new BrowserOptions { Path = executable, ProfilePath = folder.Path, AllowPrivateAddressesForTests = true, PageTimeoutSeconds = 10 });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.IsNotNull(await browser.ReadPageAsync(new Uri(server.Address, "/session"), timeout.Token));
            var target = new Uri(server.Address, "/manual?download=two");
            await browser.BeginManualAsync(target, DateTimeOffset.UtcNow.AddMinutes(2), timeout.Token, opensPage: true);
            Assert.AreEqual(target, await server.ManualPageOpened.Task.WaitAsync(TimeSpan.FromSeconds(5), timeout.Token));
            await browser.EndManualAsync(timeout.Token);
        }

        private static int FreePort()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        // A page that asks a browser to come back, like the sources behind a browser check do.
        private sealed class CheckPage : IDisposable
        {
            private readonly HttpListener _listener = new();
            private readonly Task _serving;

            public CheckPage()
            {
                var port = FreePort();
                Address = new Uri($"http://127.0.0.1:{port}/");
                _listener.Prefixes.Add(Address.ToString());
                _listener.Start();
                _serving = Task.Run(ServeAsync);
            }

            public Uri Address { get; }
            public string? LastCookie { get; private set; }

            // The cookie the check leaves, and how often the check was shown.
            public string CheckCookie { get; init; } = "passed";
            public int Checks { get; private set; }
            public TaskCompletionSource<string> ManualInput { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<string> SecondManualInput { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<Uri> ManualPageOpened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<bool> ManualPageReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Dispose()
            {
                _listener.Stop();
                _listener.Close();
                _serving.Wait(TimeSpan.FromSeconds(5));
            }

            private async Task ServeAsync()
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await _listener.GetContextAsync();
                    }
                    catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                    {
                        return;
                    }

                    LastCookie = context.Request.Headers["Cookie"];
                    if (context.Request.Url!.AbsolutePath == "/slow")
                    {
                        // A source that takes long to answer: the view must not wait for it.
                        await Task.Delay(TimeSpan.FromSeconds(8));
                        context.Response.StatusCode = 204;
                        context.Response.Close();
                        continue;
                    }

                    if (context.Request.Url!.AbsolutePath == "/manual") ManualPageOpened.TrySetResult(context.Request.Url);
                    if (context.Request.Url!.AbsolutePath is "/manual" or "/accepted" or "/session" or "/needs-person")
                    {
                        if (context.Request.Url.AbsolutePath == "/accepted")
                        {
                            var accepted = context.Request.QueryString["v"] ?? "";
                            if (!ManualInput.TrySetResult(accepted)) SecondManualInput.TrySetResult(accepted);
                        }
                        var title = context.Request.Url.AbsolutePath == "/needs-person" ? "DDoS-Guard" : "Manual browser fixture";
                        var bytes = Encoding.UTF8.GetBytes("""
                            <html><head><title>Manual browser fixture</title></head><body style="margin:0">
                            <input id="entry" style="position:absolute;left:40px;top:40px;width:250px;height:40px">
                            <button style="position:absolute;left:40px;top:120px;width:250px;height:40px" onclick="sessionStorage.setItem('assisted',document.getElementById('entry').value);document.cookie='assisted=yes; Max-Age=3600; SameSite=Lax';fetch('/accepted?v='+encodeURIComponent(document.getElementById('entry').value))">Accept fixture</button>
                            <p id="proof" style="position:absolute;top:220px"></p>
                            <script>document.getElementById('entry').value=sessionStorage.getItem('assisted')||'';document.getElementById('proof').textContent='Primary page session: '+(sessionStorage.getItem('assisted')||'');fetch('/ready');</script>
                            </body></html>
                            """.Replace("Manual browser fixture", title, StringComparison.Ordinal));
                        context.Response.ContentType = "text/html";
                        context.Response.ContentLength64 = bytes.Length;
                        await context.Response.OutputStream.WriteAsync(bytes);
                    }
                    else if (context.Request.Url.AbsolutePath == "/ready")
                    {
                        ManualPageReady.TrySetResult(true);
                        context.Response.StatusCode = 204;
                    }
                    else if (context.Request.Url.AbsolutePath == "/book.epub")
                    {
                        var bytes = Encoding.UTF8.GetBytes("the book");
                        context.Response.AddHeader("Content-Disposition", "attachment; filename=\"book.epub\"");
                        context.Response.ContentType = "application/epub+zip";
                        context.Response.ContentLength64 = bytes.Length;
                        await context.Response.OutputStream.WriteAsync(bytes);
                    }
                    else if (context.Request.Cookies["passed"] is not null)
                    {
                        var page = Encoding.UTF8.GetBytes("<html><body><p>The page behind the check</p></body></html>");
                        context.Response.ContentType = "text/html";
                        context.Response.ContentLength64 = page.Length;
                        await context.Response.OutputStream.WriteAsync(page);
                    }
                    else
                    {
                        Checks++;
                        var check = Encoding.UTF8.GetBytes("<html><head><title>DDoS-Guard</title></head><body>Checking your browser<script>document.cookie='" + CheckCookie + "';location.reload();</script></body></html>");
                        context.Response.StatusCode = 403;
                        context.Response.ContentType = "text/html";
                        context.Response.ContentLength64 = check.Length;
                        await context.Response.OutputStream.WriteAsync(check);
                    }

                    context.Response.Close();
                }
            }

        }
    }
}
