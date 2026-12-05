using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Public.Device.V1;
using Jularr.Backend.Data.User.Device.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class TvLaunchTests
    {
        private static readonly StartPlaybackDataV1 Tv = new(["mp4", "webm"], ["h264", "vp9"], ["aac", "opus"]);

        [TestMethod]
        public async Task PhoneStartsOpenTv_TvTakesItOnce_AndPhoneBecomesItsRemote()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, tvToken) = await PrepareAsync(host, storage.Path);

            // Before the TV app asks, it is not open: nothing to pick and nothing to start.
            Assert.AreEqual(0, (await TargetsAsync(host)).Count);
            using var tooEarly = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/tvs/" + Guid.NewGuid() + "/launches", new StartTvLaunchDataV1(assetId));
            Assert.AreEqual(HttpStatusCode.NotFound, tooEarly.StatusCode);

            Assert.IsNull((await NextAsync(host, tvToken)).Id);
            var targets = await TargetsAsync(host);
            Assert.AreEqual(1, targets.Count);
            Assert.AreEqual("Living room", targets[0].Name);

            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/tvs/" + targets[0].Id + "/launches", new StartTvLaunchDataV1(assetId));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            var launch = (await started.Content.ReadFromJsonAsync<TvLaunchV1>())!;
            var waiting = await StateAsync(host, launch.Id);
            Assert.IsFalse(waiting.IsDelivered);
            Assert.IsNull(waiting.CompanionId);

            var taken = await NextAsync(host, tvToken);
            Assert.AreEqual(launch.Id, taken.Id);
            Assert.AreEqual(assetId, taken.MediaAssetId);
            Assert.IsNull((await NextAsync(host, tvToken)).Id);
            Assert.IsTrue((await StateAsync(host, launch.Id)).IsDelivered);

            using var playing = await host.SendAsAppAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", tvToken, Tv);
            Assert.AreEqual(HttpStatusCode.OK, playing.StatusCode, await playing.Content.ReadAsStringAsync());
            var plan = (await playing.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;

            // Only the TV links its playback, and only once.
            using var fromPhone = await host.SendAsync(HttpMethod.Put, AttachPath(launch.Id), new AttachTvLaunchDataV1(plan.PlaybackSessionId));
            Assert.AreEqual(HttpStatusCode.Forbidden, fromPhone.StatusCode);
            using var attached = await host.SendAsAppAsync(HttpMethod.Put, AttachPath(launch.Id), tvToken, new AttachTvLaunchDataV1(plan.PlaybackSessionId));
            Assert.AreEqual(HttpStatusCode.OK, attached.StatusCode, await attached.Content.ReadAsStringAsync());
            using var again = await host.SendAsAppAsync(HttpMethod.Put, AttachPath(launch.Id), tvToken, new AttachTvLaunchDataV1(plan.PlaybackSessionId));
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode);

            // The phone now holds an ordinary remote grant for that playback, without a QR code.
            var remote = (await StateAsync(host, launch.Id)).CompanionId;
            Assert.IsNotNull(remote);
            using var control = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/companion/" + remote);
            Assert.AreEqual(HttpStatusCode.OK, control.StatusCode, await control.Content.ReadAsStringAsync());
            Assert.AreEqual(plan.PlaybackSessionId, (await control.Content.ReadFromJsonAsync<CompanionStateV1>())!.PlaybackSessionId);
        }

        [TestMethod]
        public async Task ClosedTv_ExpiredLaunch_AndRevokedPhone_StartNothing()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, tvToken) = await PrepareAsync(host, storage.Path);
            await NextAsync(host, tvToken);
            var tv = (await TargetsAsync(host)).Single();

            // A TV that stopped asking is closed: it leaves the list and cannot be asked.
            await host.Fixture.RunSqlAsync("UPDATE \"PlaybackLaunchTargets\" SET \"PolledAt\" = now() - interval '1 minute'");
            Assert.AreEqual(0, (await TargetsAsync(host)).Count);
            using var closed = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/tvs/" + tv.Id + "/launches", new StartTvLaunchDataV1(assetId));
            Assert.AreEqual(HttpStatusCode.NotFound, closed.StatusCode);

            // A launch the TV did not take in time expires unseen.
            await NextAsync(host, tvToken);
            var late = await StartAsync(host, tv.Id, assetId);
            await host.Fixture.RunSqlAsync("UPDATE \"PlaybackLaunches\" SET \"ExpiresAt\" = now() - interval '1 second'");
            Assert.IsNull((await NextAsync(host, tvToken)).Id);
            Assert.IsTrue((await StateAsync(host, late)).IsExpired);

            // A launch from a phone that signed out is never handed to the TV.
            await StartAsync(host, tv.Id, assetId);
            await host.Fixture.RunSqlAsync("UPDATE \"AccountSessions\" SET \"RevokedAt\" = now() WHERE \"DevicePlatform\" IS NULL AND \"RevokedAt\" IS NULL");
            Assert.IsNull((await NextAsync(host, tvToken)).Id);
        }

        [TestMethod]
        public async Task OnlyTheTvTakesLaunches_AndOnlyForItsOwnPlaybackOfThatAsset()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, tvToken) = await PrepareAsync(host, storage.Path);

            using var browser = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/launches/next");
            Assert.AreEqual(HttpStatusCode.Forbidden, browser.StatusCode);

            await NextAsync(host, tvToken);
            var launch = await StartAsync(host, (await TargetsAsync(host)).Single().Id, assetId);
            Assert.AreEqual(launch, (await NextAsync(host, tvToken)).Id);

            // A playback the phone started itself is not the TV's: it cannot be linked to the launch.
            using var own = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Tv);
            Assert.AreEqual(HttpStatusCode.OK, own.StatusCode, await own.Content.ReadAsStringAsync());
            var phonePlayback = (await own.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
            using var foreign = await host.SendAsAppAsync(HttpMethod.Put, AttachPath(launch), tvToken, new AttachTvLaunchDataV1(phonePlayback.PlaybackSessionId));
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.IsNull((await StateAsync(host, launch)).CompanionId);
        }

        private static string AttachPath(Guid launchId) => "/api/v1/playback/launches/" + launchId + "/session";

        private static async Task<Guid> StartAsync(Host host, Guid tvId, long assetId)
        {
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/tvs/" + tvId + "/launches", new StartTvLaunchDataV1(assetId));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            return (await started.Content.ReadFromJsonAsync<TvLaunchV1>())!.Id;
        }

        private static async Task<IReadOnlyList<TvTargetV1>> TargetsAsync(Host host)
        {
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/tvs");
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            return (await listed.Content.ReadFromJsonAsync<BaseDataList<TvTargetV1>>())!;
        }

        private static async Task<TvLaunchStateV1> StateAsync(Host host, Guid launchId)
        {
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/launches/" + launchId);
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<TvLaunchStateV1>())!;
        }

        private static async Task<TvPendingLaunchV1> NextAsync(Host host, string tvToken)
        {
            using var next = await host.SendAsAppAsync(HttpMethod.Post, "/api/v1/playback/launches/next", tvToken);
            Assert.AreEqual(HttpStatusCode.OK, next.StatusCode, await next.Content.ReadAsStringAsync());
            return (await next.Content.ReadFromJsonAsync<TvPendingLaunchV1>())!;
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
