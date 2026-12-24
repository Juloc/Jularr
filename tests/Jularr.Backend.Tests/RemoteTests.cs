using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.Public.Device.V1;
using Jularr.Backend.Data.User.Device.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class RemoteTests
    {
        private const string Tvs = "/api/v1/remote/tvs";

        [TestMethod]
        public async Task Commands_KeepTheirOrder_AreHandedOutOnce_AndTheSameIdIsOneCommand()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (_, tvToken) = await PrepareAsync(host, storage.Path);

            // A paired TV that never asked is listed, but closed.
            var closed = (await ListAsync(host)).Single();
            Assert.IsFalse(closed.IsOpen);
            Assert.IsTrue(closed.IsAllowed);

            Assert.AreEqual(0, (await NextAsync(host, tvToken)).Commands.Count);
            var tv = (await ListAsync(host)).Single();
            Assert.AreEqual("Living room", tv.Name);
            Assert.IsTrue(tv.IsOpen);
            Assert.IsFalse(tv.HasPlayer);

            var first = new RemoteCommandDataV1(Guid.NewGuid(), "key", key: "up");
            await QueueAsync(host, tv.Id, first);
            await QueueAsync(host, tv.Id, new RemoteCommandDataV1(Guid.NewGuid(), "seek", positionMs: 5_000));
            await QueueAsync(host, tv.Id, first);
            await QueueAsync(host, tv.Id, new RemoteCommandDataV1(Guid.NewGuid(), "text", text: "dune"));
            await QueueAsync(host, tv.Id, new RemoteCommandDataV1(Guid.NewGuid(), "subtitle"));

            var taken = (await NextAsync(host, tvToken)).Commands;
            CollectionAssert.AreEqual(new[] { "key", "seek", "text", "subtitle" }, taken.Select(command => command.Type).ToArray());
            Assert.AreEqual(first.Id, taken[0].Id);
            Assert.AreEqual("up", taken[0].Key);
            Assert.AreEqual(5_000L, taken[1].PositionMs);
            Assert.AreEqual("dune", taken[2].Text);
            Assert.IsNull(taken[3].TrackKey);
            Assert.AreEqual(0, (await NextAsync(host, tvToken)).Commands.Count);

            // A repeat after the delivery is still the same command.
            await QueueAsync(host, tv.Id, first);
            Assert.AreEqual(0, (await NextAsync(host, tvToken)).Commands.Count);

            // An expired command is never handed out.
            await QueueAsync(host, tv.Id, new RemoteCommandDataV1(Guid.NewGuid(), "play"));
            await host.Fixture.RunSqlAsync("UPDATE \"PlaybackRemoteCommands\" SET \"ExpiresAt\" = now() - interval '1 second'");
            Assert.AreEqual(0, (await NextAsync(host, tvToken)).Commands.Count);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackRemoteCommands\""));

            // At most fifty wait.
            for (var index = 0; index < 50; index++) await QueueAsync(host, tv.Id, new RemoteCommandDataV1(Guid.NewGuid(), "pause"));
            await RefusedAsync(host, tv.Id, new RemoteCommandDataV1(Guid.NewGuid(), "pause"), "remote_queue_full");
        }

        [TestMethod]
        public async Task WaitingCalls_AnswerWhenSomethingArrives()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, tvToken) = await PrepareAsync(host, storage.Path);
            await NextAsync(host, tvToken);
            var tvId = (await ListAsync(host)).Single().Id;

            var watch = Stopwatch.StartNew();
            var waiting = NextAsync(host, tvToken, waitSeconds: 25);
            await Task.Delay(500);
            Assert.IsFalse(waiting.IsCompleted);
            await QueueAsync(host, tvId, new RemoteCommandDataV1(Guid.NewGuid(), "play"));
            Assert.AreEqual("play", (await waiting).Commands.Single().Type);

            // "Play on TV" of the old endpoint arrives in the same call.
            waiting = NextAsync(host, tvToken, waitSeconds: 25);
            await Task.Delay(500);
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/tvs/" + tvId + "/launches", new StartTvLaunchDataV1(assetId));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            var launch = (await waiting).Launch!;
            Assert.AreEqual((await started.Content.ReadFromJsonAsync<TvLaunchV1>())!.Id, launch.Id);
            Assert.AreEqual(assetId, launch.MediaAssetId);
            Assert.IsNull((await NextAsync(host, tvToken)).Launch);

            // The phone waits for the next revision of the state.
            var none = await StateAsync(host, tvId);
            Assert.AreEqual(0L, none.Revision);
            Assert.IsNull(none.Screen);
            var changed = StateAsync(host, tvId, "?after=0&waitSeconds=25");
            await Task.Delay(500);
            Assert.IsFalse(changed.IsCompleted);
            await ReportAsync(host, tvToken, Player("Dune"));
            var state = await changed;
            Assert.AreEqual(1L, state.Revision);
            Assert.AreEqual("player", state.Screen);
            Assert.AreEqual("Dune", state.Title);
            Assert.AreEqual("ja", state.AudioTracks.Single().Language);
            Assert.AreEqual("du", state.TextInput!.Value);
            Assert.IsNotNull(state.ReportedAt);
            Assert.IsTrue((await ListAsync(host)).Single().HasPlayer);
            Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(20), "A waiting call waited for its full time.");

            // Unchanged: the same revision after the wait.
            Assert.AreEqual(1L, (await StateAsync(host, tvId, "?after=1&waitSeconds=1")).Revision);
        }

        [TestMethod]
        public async Task ClosedOrSwitchedOffTv_QueuesNothing_AndRevokedOrExpiredSessionsAreRefused()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (_, tvToken) = await PrepareAsync(host, storage.Path);
            var tvId = (await ListAsync(host)).Single().Id;

            await RefusedAsync(host, tvId, new RemoteCommandDataV1(Guid.NewGuid(), "play"), "remote_tv_closed");
            await NextAsync(host, tvToken);
            await host.Fixture.RunSqlAsync("UPDATE \"PlaybackRemoteTvs\" SET \"PolledAt\" = now() - interval '1 minute'");
            await RefusedAsync(host, tvId, new RemoteCommandDataV1(Guid.NewGuid(), "play"), "remote_tv_closed");

            // Switched off in the TV's settings: what waits is dropped and nothing new is taken.
            await NextAsync(host, tvToken);
            await QueueAsync(host, tvId, new RemoteCommandDataV1(Guid.NewGuid(), "play"));
            Assert.AreEqual(0, (await NextAsync(host, tvToken, isAllowed: false)).Commands.Count);
            Assert.IsFalse((await ListAsync(host)).Single().IsAllowed);
            await RefusedAsync(host, tvId, new RemoteCommandDataV1(Guid.NewGuid(), "play"), "remote_tv_not_allowed");
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackRemoteCommands\""));

            // A phone that signed out after sending: its command never reaches the TV.
            await NextAsync(host, tvToken);
            await QueueAsync(host, tvId, new RemoteCommandDataV1(Guid.NewGuid(), "play"));
            await host.Fixture.RunSqlAsync("UPDATE \"AccountSessions\" SET \"RevokedAt\" = now() WHERE \"DevicePlatform\" IS NULL AND \"RevokedAt\" IS NULL");
            Assert.AreEqual(0, (await NextAsync(host, tvToken)).Commands.Count);
            using var revoked = await host.SendAsync(HttpMethod.Get, Tvs);
            Assert.AreEqual(HttpStatusCode.Unauthorized, revoked.StatusCode);

            // A TV session that expires while it waits is noticed by the next look and ends the wait.
            var waiting = host.SendAsAppAsync(HttpMethod.Post, "/api/v1/remote/next", tvToken, new RemoteNextDataV1(true, 25));
            await Task.Delay(500);
            await host.Fixture.RunSqlAsync("UPDATE \"AccountSessions\" SET \"CreatedAt\" = now() - interval '2 days', \"ExpiresAt\" = now() - interval '1 second' WHERE \"DevicePlatform\" = 'AndroidTV'");
            using var ended = await waiting;
            Assert.AreEqual(HttpStatusCode.Unauthorized, ended.StatusCode);

            // Afterwards its token takes and reports nothing (a write without a valid token is refused like any foreign post).
            using var next = await host.SendAsAppAsync(HttpMethod.Post, "/api/v1/remote/next", tvToken, new RemoteNextDataV1(true, 0));
            Assert.IsFalse(next.IsSuccessStatusCode);
            using var report = await host.SendAsAppAsync(HttpMethod.Put, "/api/v1/remote/state", tvToken, Player("x"));
            Assert.IsFalse(report.IsSuccessStatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackRemoteTvs\" WHERE \"State\" IS NOT NULL"));
        }

        [TestMethod]
        public async Task AnotherAccount_NeitherSeesNorSteersTheTv()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (_, tvToken) = await PrepareAsync(host, storage.Path);
            await NextAsync(host, tvToken);
            var tvId = (await ListAsync(host)).Single().Id;

            await host.Fixture.RunSqlAsync("INSERT INTO \"AccountPasswords\" (\"AccountId\", \"PasswordHash\") SELECT 42, \"PasswordHash\" FROM \"AccountPasswords\" WHERE \"AccountId\" = 41");
            var email = (string)(await host.ScalarAsync("SELECT \"Email\" FROM \"Accounts\" WHERE \"Id\" = 42"))!;
            host.Cookies.Clear();
            using var anonymous = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1(email, "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());

            Assert.AreEqual(0, (await ListAsync(host)).Count);
            using var steer = await host.SendAsync(HttpMethod.Post, Tvs + "/" + tvId + "/commands", new RemoteCommandDataV1(Guid.NewGuid(), "play"));
            Assert.AreEqual(HttpStatusCode.NotFound, steer.StatusCode, await steer.Content.ReadAsStringAsync());
            using var read = await host.SendAsync(HttpMethod.Get, Tvs + "/" + tvId + "/state");
            Assert.AreEqual(HttpStatusCode.NotFound, read.StatusCode, await read.Content.ReadAsStringAsync());
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackRemoteCommands\""));
        }

        [TestMethod]
        public async Task InvalidRequestsAreRefused_AndOnlyTheTvTakesAndReports()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (_, tvToken) = await PrepareAsync(host, storage.Path);
            await NextAsync(host, tvToken);
            var tvId = (await ListAsync(host)).Single().Id;

            foreach (var invalid in new[]
            {
                new RemoteCommandDataV1(Guid.NewGuid(), "shutdown"),
                new RemoteCommandDataV1(Guid.NewGuid(), "key", key: "power"),
                new RemoteCommandDataV1(Guid.NewGuid(), "seek"),
                new RemoteCommandDataV1(Guid.NewGuid(), "audio"),
                new RemoteCommandDataV1(Guid.NewGuid(), "text", text: new string('a', 201)),
                new RemoteCommandDataV1(Guid.Empty, "play")
            })
            {
                using var refused = await host.SendAsync(HttpMethod.Post, Tvs + "/" + tvId + "/commands", invalid);
                Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, invalid.Type);
            }

            using var tooLong = await host.SendAsAppAsync(HttpMethod.Post, "/api/v1/remote/next", tvToken, new RemoteNextDataV1(true, 26));
            Assert.AreEqual(HttpStatusCode.BadRequest, tooLong.StatusCode);
            using var tooLongState = await host.SendAsync(HttpMethod.Get, Tvs + "/" + tvId + "/state?waitSeconds=26");
            Assert.AreEqual(HttpStatusCode.BadRequest, tooLongState.StatusCode);
            using var browserNext = await host.SendAsync(HttpMethod.Post, "/api/v1/remote/next", new RemoteNextDataV1(true, 0));
            Assert.AreEqual(HttpStatusCode.Forbidden, browserNext.StatusCode);
            using var browserReport = await host.SendAsync(HttpMethod.Put, "/api/v1/remote/state", Player("x"));
            Assert.AreEqual(HttpStatusCode.Forbidden, browserReport.StatusCode);
        }

        [TestMethod]
        public async Task WhatAppsAskByThemselves_IsNoUse_WhatAPersonDoesIs()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var clock = new MovingTime();
            var activity = new UserActivity(clock);
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, services: services => services.AddSingleton(activity));
            var (_, tvToken) = await PrepareAsync(host, storage.Path);
            bool Used() => activity.IsUsedWithin(TimeSpan.FromMinutes(5));

            // The TV waits, reports and is listed for hours: the jobs that wait while Jularr is used go on.
            clock.Now += TimeSpan.FromHours(1);
            await NextAsync(host, tvToken);
            Assert.IsFalse(Used(), "The TV's waiting call alone held the background jobs up.");
            await ReportAsync(host, tvToken, Player("Dune"));
            var tvId = (await ListAsync(host)).Single().Id;
            await StateAsync(host, tvId);
            using var oldLaunch = await host.SendAsAppAsync(HttpMethod.Post, "/api/v1/playback/launches/next", tvToken);
            Assert.AreEqual(HttpStatusCode.OK, oldLaunch.StatusCode, await oldLaunch.Content.ReadAsStringAsync());
            using var part = await host.SendAsync(HttpMethod.Get, "/Admin/Ai?handler=Activity");
            Assert.AreEqual(HttpStatusCode.OK, part.StatusCode);
            Assert.IsFalse(Used());

            // A person opens a page or presses a button.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Ai");
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode);
            Assert.IsTrue(Used());
            clock.Now += TimeSpan.FromHours(1);
            await QueueAsync(host, tvId, new RemoteCommandDataV1(Guid.NewGuid(), "play"));
            Assert.IsTrue(Used());

            var marked = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(endpoint => endpoint.Metadata.GetMetadata<SentByItselfAttribute>() is { Handlers.Length: 0 })
                .Select(endpoint => endpoint.RoutePattern.RawText).ToList();
            CollectionAssert.Contains(marked, "/api/v1/playback/launches/next");
            CollectionAssert.Contains(marked, "/api/v1/remote/next");
            CollectionAssert.DoesNotContain(marked, "/api/v1/playback/sessions/{playbackSessionId:guid}");
            CollectionAssert.DoesNotContain(marked, "/api/v1/remote/tvs/{tvId:guid}/commands");
        }

        [TestMethod]
        public async Task APausedPlayersReports_AreNoUse_PlayingAndSeekingAre()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var clock = new MovingTime();
            var activity = new UserActivity(clock);
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: services => services.AddSingleton(activity));
            var (assetId, _) = await PlaybackTests.CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            var plan = await PlaybackTests.StartAsync(host, assetId);
            async Task<bool> ReportedAsUseAsync(long positionMs, bool isStarted = false)
            {
                clock.Now += TimeSpan.FromHours(1);
                using var response = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId,
                    new UpdatePlaybackDataV1(positionMs, 60_000, false, false, isStarted));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return activity.IsUsedWithin(TimeSpan.FromMinutes(5));
            }

            Assert.IsTrue(await ReportedAsUseAsync(5_000), "Playing");
            Assert.IsFalse(await ReportedAsUseAsync(5_000), "Paused");
            Assert.IsFalse(await ReportedAsUseAsync(5_000), "Still paused");
            Assert.IsTrue(await ReportedAsUseAsync(6_000), "Resumed");
            Assert.IsTrue(await ReportedAsUseAsync(2_000), "Moved back");
            Assert.IsTrue(await ReportedAsUseAsync(2_000, isStarted: true), "Starting to play");
        }

        private sealed class MovingTime : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

            public override DateTimeOffset GetUtcNow() => Now;
        }

        [TestMethod]
        public void ASessionHoldsTwoWaits_AndSixHundredCommandsAMinute()
        {
            var signals = new RemoteSignals(new StoppedTime());
            var session = Guid.NewGuid();
            using var first = signals.Listen(Guid.NewGuid(), RemoteSignalKind.State, session);
            using var second = signals.Listen(Guid.NewGuid(), RemoteSignalKind.State, session);
            Assert.IsFalse(first.IsReleased);
            using var third = signals.Listen(Guid.NewGuid(), RemoteSignalKind.State, session);
            Assert.IsTrue(first.IsReleased);
            Assert.IsFalse(second.IsReleased || third.IsReleased);

            for (var index = 0; index < RemoteSignals.CommandsPerMinute; index++) Assert.IsTrue(signals.TryCountCommand(session));
            Assert.IsFalse(signals.TryCountCommand(session));
            Assert.IsTrue(signals.TryCountCommand(Guid.NewGuid()));
        }

        private sealed class StoppedTime : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
        }

        private static RemoteStateDataV1 Player(string title) => new("player", isPlaying: true, speed: 1m, hasPrevious: false, hasNext: true,
            audioTracks: new([new RemoteTrackV1("a1", "Japanese", true, "ja")]), subtitleTracks: new([]), chapters: new([new RemoteChapterV1(0, "Intro")]),
            title: title, positionMs: 1_000, durationMs: 60_000, textInput: new RemoteTextInputV1("du"));

        private static async Task<IReadOnlyList<RemoteTvV1>> ListAsync(Host host)
        {
            using var listed = await host.SendAsync(HttpMethod.Get, Tvs);
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            return (await listed.Content.ReadFromJsonAsync<BaseDataList<RemoteTvV1>>())!;
        }

        private static async Task QueueAsync(Host host, Guid tvId, RemoteCommandDataV1 command)
        {
            using var queued = await host.SendAsync(HttpMethod.Post, Tvs + "/" + tvId + "/commands", command);
            Assert.AreEqual(HttpStatusCode.OK, queued.StatusCode, await queued.Content.ReadAsStringAsync());
        }

        private static async Task RefusedAsync(Host host, Guid tvId, RemoteCommandDataV1 command, string code)
        {
            using var refused = await host.SendAsync(HttpMethod.Post, Tvs + "/" + tvId + "/commands", command);
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
            StringAssert.Contains(await refused.Content.ReadAsStringAsync(), code);
        }

        private static async Task<RemoteNextV1> NextAsync(Host host, string tvToken, int waitSeconds = 0, bool isAllowed = true)
        {
            using var next = await host.SendAsAppAsync(HttpMethod.Post, "/api/v1/remote/next", tvToken, new RemoteNextDataV1(isAllowed, waitSeconds));
            Assert.AreEqual(HttpStatusCode.OK, next.StatusCode, await next.Content.ReadAsStringAsync());
            return (await next.Content.ReadFromJsonAsync<RemoteNextV1>())!;
        }

        private static async Task<RemoteStateV1> StateAsync(Host host, Guid tvId, string query = "")
        {
            using var read = await host.SendAsync(HttpMethod.Get, Tvs + "/" + tvId + "/state" + query);
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<RemoteStateV1>())!;
        }

        private static async Task ReportAsync(Host host, string tvToken, RemoteStateDataV1 state)
        {
            using var reported = await host.SendAsAppAsync(HttpMethod.Put, "/api/v1/remote/state", tvToken, state);
            Assert.AreEqual(HttpStatusCode.OK, reported.StatusCode, await reported.Content.ReadAsStringAsync());
        }

        private static async Task<(long AssetId, string TvToken)> PrepareAsync(Host host, string storagePath)
        {
            var (assetId, _) = await PlaybackTests.CreatePlayableAsync(host, storagePath, wakeOnDemand: false);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'Devices'");
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/pairings", new StartDevicePairingDataV1("Living room", "AndroidTV"));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            var pairing = (await started.Content.ReadFromJsonAsync<DevicePairingStartedV1>())!;
            using var inspected = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/approvals/inspection", new InspectDevicePairingDataV1(pairing.Code));
            var request = (await inspected.Content.ReadFromJsonAsync<DevicePairingRequestV1>())!;
            using var approved = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/approvals", new ApproveDevicePairingDataV1(request.Id, pairing.Code));
            Assert.AreEqual(HttpStatusCode.OK, approved.StatusCode, await approved.Content.ReadAsStringAsync());
            using var paired = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/pairings/" + pairing.PairingId + "/claim");
            Assert.AreEqual(HttpStatusCode.OK, paired.StatusCode, await paired.Content.ReadAsStringAsync());
            return (assetId, paired.Headers.GetValues(ServiceApi.DeviceTokenHeader).Single());
        }
    }
}
