using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Instance.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Offline.V1;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class OfflineTests
    {
        private const string Original = "jklmnopq";

        private static string Manifest(long assetId) => "/api/v1/offline/media/" + assetId + "/manifest";
        private static string Content(long assetId) => "/api/v1/offline/media/" + assetId + "/content";
        private static string Progress(long assetId) => "/api/v1/playback/assets/" + assetId + "/progress";

        // The same vector as the phone's OfflineMediaVerifier: 200,000 bytes counting 0..250 again and again, computed with its algorithm.
        [TestMethod]
        public async Task Fingerprint_MatchesThePhonesAlgorithm()
        {
            var bytes = new byte[200_000];
            for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)(i % 251);

            async Task<string> OfAsync(int length) => await OfflineFingerprint.ComputeAsync(new MemoryStream(bytes[..length]), CancellationToken.None);

            Assert.AreEqual("1919be216570e34e7131d85385b20211fca7dd046dae3513c2d6fb9f0f56fcdd", await OfAsync(200_000));
            Assert.AreEqual("35ad68a7b9d386a036d20004ecb65b14ae2d42d8861480babaa36bfea33580cd", await OfAsync(100_000));
            Assert.AreEqual("3192f0200afc272bf234494004343e428a932e979a8b840cd14da25465b442a7", await OfAsync(65_536));
            Assert.AreEqual("4b98f853b9f172c19cda9b3a5fe65f22533ae3aa2d143acb66fee8d28ef27fe8", await OfAsync(8));
        }

        [TestMethod]
        public void ExecutingOnAGet_IsRefusedWithoutTheMark()
        {
            var get = new ServiceEndpointAttribute("GET", "/api/v1/test");
            var post = new ServiceEndpointAttribute("POST", "/api/v1/test");
            Assert.ThrowsExactly<InvalidOperationException>(() => ServiceApi.CheckedMethod(typeof(Unmarked), get, ServiceOperationType.Execute));
            Assert.AreEqual("POST", ServiceApi.CheckedMethod(typeof(Unmarked), post, ServiceOperationType.Execute));
            Assert.AreEqual("GET", ServiceApi.CheckedMethod(typeof(Marked), get, ServiceOperationType.Execute));
            Assert.ThrowsExactly<InvalidOperationException>(() => ServiceApi.CheckedMethod(typeof(Marked), post, ServiceOperationType.Execute));
            Assert.ThrowsExactly<InvalidOperationException>(() => ServiceApi.CheckedMethod(typeof(Marked), get, ServiceOperationType.Read));
        }

        [TestMethod]
        public void ExecutingOnAGet_IsAllowedForTheTwoOfflineRoutesOnly()
        {
            var marked = typeof(ServiceApi).Assembly.GetTypes().Where(type => type.IsDefined(typeof(ExecutesOnGetAttribute), false));
            CollectionAssert.AreEquivalent(new[] { typeof(ReadOfflineManifestV1), typeof(ReadOfflineContentV1) }, marked.ToArray());
        }

        private sealed class Unmarked;

        [ExecutesOnGet]
        private sealed class Marked;

        [TestMethod]
        public async Task Right_IsOnByDefault_AndSwitchedOffClosesBothRoutesAndTheirPermission()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, _) = await PlaybackTests.CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"MayDownload\" FROM \"Accounts\" WHERE \"Id\" = 41"));
            await AssertPermissionAsync(host, true);
            using var allowed = await host.SendAsync(HttpMethod.Get, Manifest(assetId));
            Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode, await allowed.Content.ReadAsStringAsync());

            // The administrator's switch; a client that does not name it keeps it.
            using var off = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/accounts/41/flags", new { mayConfirmSources = false, transcodingPriority = true, mayDownload = false });
            Assert.AreEqual(HttpStatusCode.OK, off.StatusCode, await off.Content.ReadAsStringAsync());
            using var kept = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/accounts/41/flags", new { mayConfirmSources = false, transcodingPriority = true });
            Assert.AreEqual(HttpStatusCode.OK, kept.StatusCode, await kept.Content.ReadAsStringAsync());
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"MayDownload\" FROM \"Accounts\" WHERE \"Id\" = 41"));

            await AssertPermissionAsync(host, false);
            foreach (var route in new[] { Manifest(assetId), Content(assetId), Content(assetId + 999) })
            {
                using var refused = await host.SendAsync(HttpMethod.Get, route);
                Assert.AreEqual(HttpStatusCode.Forbidden, refused.StatusCode, route);
                StringAssert.Contains(await refused.Content.ReadAsStringAsync(), "offline_not_allowed");
            }

            using var range = await FetchAsync(host, Content(assetId), request => request.Headers.Range = new RangeHeaderValue(2, null));
            Assert.AreEqual(HttpStatusCode.Forbidden, range.StatusCode);
        }

        [TestMethod]
        public async Task ForeignOrBlockedTitles_AndDisabledAccounts_GetNothing()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, _) = await PlaybackTests.CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);

            // A title of a media type the profile may not open answers as if it did not exist, as playback does.
            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "Id", 1, TRUE FROM "Profiles" """);
            foreach (var route in new[] { Manifest(assetId), Content(assetId), "/api/v1/playback/assets/" + assetId })
            {
                using var hidden = await host.SendAsync(HttpMethod.Get, route);
                Assert.AreEqual(HttpStatusCode.NotFound, hidden.StatusCode, route);
            }

            using var late = await host.SendAsync(HttpMethod.Put, Progress(assetId), Report(1_000, TimeSpan.Zero));
            Assert.AreEqual(HttpStatusCode.NotFound, late.StatusCode);
            using var unknown = await host.SendAsync(HttpMethod.Get, Manifest(assetId + 999));
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);

            await host.Fixture.RunSqlAsync("DELETE FROM \"ProfileMediaRules\"; UPDATE \"Accounts\" SET \"IsEnabled\" = FALSE WHERE \"Id\" = 41");
            foreach (var route in new[] { Manifest(assetId), Content(assetId) })
            {
                using var disabled = await host.SendAsync(HttpMethod.Get, route);
                Assert.AreEqual(HttpStatusCode.Unauthorized, disabled.StatusCode, route);
            }
        }

        [TestMethod]
        public async Task Manifest_OfAFilm_ThenOfAnEpisode_NamesEverythingAndStartsNothing()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, workId) = await PlaybackTests.CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            var folder = Path.GetDirectoryName(Directory.GetFiles(storage.Path, "Film.mp4", SearchOption.AllDirectories).Single())!;
            File.WriteAllText(Path.Combine(folder, "Film.de.srt"), "1\n00:00:01,000 --> 00:00:02,000\nHallo\n");
            File.WriteAllText(Path.Combine(folder, "Film.en.forced.ass"), "[Script Info]\n");
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                SELECT "LibraryRootId", replace("RelativePath", 'Film.mp4', name), 1, now(), "MediaAssetId", now()
                FROM "StoredFiles", (VALUES ('Film.de.srt'), ('Film.en.forced.ass')) AS beside (name) WHERE "MediaAssetId" = {assetId};
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "Width", "Height", "Channels", "BitDepth", "DynamicRange", "IsDefault", "IsForced")
                SELECT "Id", stream, type, codec, language, width, height, channels, depth, range, TRUE, FALSE
                FROM "StoredFiles", (VALUES (0, 1, 'hevc', NULL, 1920, 800, NULL, 10, 'HDR10'), (1, 2, 'aac', 'ger', NULL, NULL, 6, NULL, NULL)) AS stream_ (stream, type, codec, language, width, height, channels, depth, range)
                WHERE "RelativePath" LIKE '%Film.mp4';
                UPDATE "StoredFiles" SET "DurationMs" = 60000 WHERE "RelativePath" LIKE '%Film.mp4';
                INSERT INTO "MediaChapters" ("StoredFileId", "ChapterIndex", "StartMs", "EndMs", "Title") SELECT "Id", number, start, stop, name FROM "StoredFiles", (VALUES (0, 0, 30000, 'One'), (1, 30000, 60000, 'Two')) AS chapter (number, start, stop, name) WHERE "RelativePath" LIKE '%Film.mp4';
                INSERT INTO "MediaMarkers" ("StoredFileId", "MediaMarkerKindTypeId", "MediaMarkerSourceTypeId", "StartMs", "EndMs") SELECT "Id", 1, 1, 1000, 9000 FROM "StoredFiles" WHERE "RelativePath" LIKE '%Film.mp4';
                """);

            using var response = await host.SendAsync(HttpMethod.Get, Manifest(assetId));
            var text = await response.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, text);
            Console.WriteLine(text);
            var film = JsonDocument.Parse(text).RootElement;
            Assert.AreEqual(("film", "Film", workId), (film.GetProperty("kind").GetString(), film.GetProperty("title").GetString(), film.GetProperty("workId").GetInt64()));
            var file = film.GetProperty("file");
            Assert.AreEqual((8L, "video/mp4", 1920, 800, 60000L, "HDR10"), (file.GetProperty("sizeBytes").GetInt64(), file.GetProperty("mime").GetString(), file.GetProperty("width").GetInt32(),
                file.GetProperty("height").GetInt32(), file.GetProperty("durationMs").GetInt64(), file.GetProperty("dynamicRange").GetString()));
            Assert.AreEqual(("hevc", 10), (file.GetProperty("videoCodec").GetString(), file.GetProperty("bitDepth").GetInt32()));
            Assert.AreEqual(await OfflineFingerprint.ComputeAsync(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(Original)), CancellationToken.None), file.GetProperty("fingerprint").GetString());
            Assert.AreEqual(("original", 8L), (film.GetProperty("versions")[0].GetProperty("name").GetString(), film.GetProperty("versions")[0].GetProperty("sizeBytes").GetInt64()));
            var audio = film.GetProperty("audio")[0];
            Assert.AreEqual((1, "de", 6, "aac"), (audio.GetProperty("streamIndex").GetInt32(), audio.GetProperty("languageCode").GetString(), audio.GetProperty("channels").GetInt32(), audio.GetProperty("codec").GetString()));
            var subtitles = film.GetProperty("subtitles").EnumerateArray().ToList();
            CollectionAssert.AreEquivalent(new[] { "ass", "vtt" }, subtitles.Select(item => item.GetProperty("format").GetString()).ToArray());
            // Only Matroska carries fonts.
            Assert.AreEqual(JsonValueKind.Null, film.GetProperty("fonts").ValueKind);
            Assert.AreEqual(1000, film.GetProperty("markers")[0].GetProperty("startMs").GetInt64());
            Assert.AreEqual("One", film.GetProperty("chapters")[0].GetProperty("title").GetString());

            // Every route the manifest names answers as it is.
            foreach (var route in subtitles.Select(item => item.GetProperty("route").GetString()!).Append(file.GetProperty("route").GetString()!))
            {
                using var followed = await host.SendAsync(HttpMethod.Get, route);
                Assert.AreEqual(HttpStatusCode.OK, followed.StatusCode, route + " " + await followed.Content.ReadAsStringAsync());
            }

            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackSessions\""));

            await host.Fixture.RunSqlAsync($"""
                UPDATE "Works" SET "MediaTypeId" = 2 WHERE "Id" = {workId};
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title") VALUES (910001, {workId}, NULL, 1, 2, NULL), (910002, {workId}, 910001, 2, 3, 'The Third');
                UPDATE "MediaAssets" SET "WorkUnitId" = 910002 WHERE "Id" = {assetId};
                """);
            using var second = await host.SendAsync(HttpMethod.Get, Manifest(assetId));
            var other = await second.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, second.StatusCode, other);
            var episode = JsonDocument.Parse(other).RootElement;
            Assert.AreEqual(("episode", "The Third", 2m, 3m), (episode.GetProperty("kind").GetString(), episode.GetProperty("unitTitle").GetString(),
                episode.GetProperty("seasonNumber").GetDecimal(), episode.GetProperty("episodeNumber").GetDecimal()));
        }

        [TestMethod]
        public async Task Content_ResumesByEntityTag_AndNeverMixesAChangedFile()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, _) = await PlaybackTests.CreatePlayableAsync(host, storage.Path, wakeOnDemand: true);

            using var whole = await FetchAsync(host, Content(assetId));
            Assert.AreEqual(HttpStatusCode.OK, whole.StatusCode);
            Assert.AreEqual(Original, await whole.Content.ReadAsStringAsync());
            var tag = whole.Headers.ETag!;
            Assert.IsFalse(tag.IsWeak);
            Assert.AreEqual("video/mp4", whole.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual("bytes", whole.Headers.AcceptRanges.Single());
            using var manifest = await host.SendAsync(HttpMethod.Get, Manifest(assetId));
            Assert.AreEqual(tag.Tag, JsonDocument.Parse(await manifest.Content.ReadAsStringAsync()).RootElement.GetProperty("file").GetProperty("etag").GetString());

            using var head = await FetchAsync(host, Content(assetId), request => request.Method = HttpMethod.Head);
            Assert.AreEqual((HttpStatusCode.OK, 8L, tag.Tag), (head.StatusCode, head.Content.Headers.ContentLength!.Value, head.Headers.ETag!.Tag));
            Assert.AreEqual("", await head.Content.ReadAsStringAsync());

            using var resumed = await ResumeAsync(tag);
            Assert.AreEqual(HttpStatusCode.PartialContent, resumed.StatusCode);
            Assert.AreEqual("mnopq", await resumed.Content.ReadAsStringAsync());
            using var otherTag = await ResumeAsync(new EntityTagHeaderValue("\"other\""));
            Assert.AreEqual(HttpStatusCode.OK, otherTag.StatusCode);
            Assert.AreEqual(Original, await otherTag.Content.ReadAsStringAsync());
            using var beyond = await FetchAsync(host, Content(assetId), request => request.Headers.Range = new RangeHeaderValue(100, null));
            Assert.AreEqual(HttpStatusCode.RequestedRangeNotSatisfiable, beyond.StatusCode);

            // Replaced on disk since the last scan: the old tag gets the whole new file.
            var path = Directory.GetFiles(storage.Path, "Film.mp4", SearchOption.AllDirectories).Single();
            File.WriteAllText(path, "0123456789");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
            using var changed = await ResumeAsync(tag);
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode);
            Assert.AreEqual("0123456789", await changed.Content.ReadAsStringAsync());
            Assert.AreNotEqual(tag.Tag, changed.Headers.ETag!.Tag);

            // A sleeping disk and a gone file answer as when playback starts.
            var movies = Path.Combine(storage.Path, "1", "Movies");
            Directory.Move(movies, movies + "-asleep");
            using var waking = await host.SendAsync(HttpMethod.Get, Content(assetId));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, waking.StatusCode);
            StringAssert.Contains(await waking.Content.ReadAsStringAsync(), "storage_waking");
            Directory.Move(movies + "-asleep", movies);
            File.Delete(path);
            using var gone = await host.SendAsync(HttpMethod.Get, Manifest(assetId));
            Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
            StringAssert.Contains(await gone.Content.ReadAsStringAsync(), "playback_file_missing");

            Task<HttpResponseMessage> ResumeAsync(EntityTagHeaderValue of) => FetchAsync(host, Content(assetId), request =>
            {
                request.Headers.Range = new RangeHeaderValue(3, null);
                request.Headers.IfRange = new RangeConditionHeaderValue(of);
            });
        }

        [TestMethod]
        public async Task LateProgress_CountsOnlyWhenNewer_HoweverWrongThePhonesClockIs()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, _) = await PlaybackTests.CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);

            // The first report of a title is taken; a copy may be older than a change of the right to download.
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"MayDownload\" = FALSE");
            Assert.IsTrue(await SendAsync(Report(1_000, TimeSpan.FromHours(5))));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"UpdatedAt\" BETWEEN now() - interval '5 hours 1 minute' AND now() - interval '4 hours 59 minutes' FROM \"MediaProgress\""));

            foreach (var clock in new[] { TimeSpan.FromDays(1), TimeSpan.FromDays(-1) })
            {
                // Watched two hours ago by a phone whose clock is a day off: the server's state of one hour ago stays.
                await ServerStateAsync(7_000, "1 hour");
                Assert.IsFalse(await SendAsync(Report(2_000, TimeSpan.FromHours(2), clock)));
                Assert.AreEqual(7_000L, await PositionAsync());

                // The state of three hours ago is replaced.
                await ServerStateAsync(7_000, "3 hours");
                var report = Report(2_000, TimeSpan.FromHours(2), clock);
                Assert.IsTrue(await SendAsync(report));
                Assert.AreEqual(2_000L, await PositionAsync());

                // Sent again, the very same or with a later sending time, it changes nothing.
                var when = await host.ScalarAsync("SELECT \"UpdatedAt\" FROM \"MediaProgress\"");
                Assert.IsFalse(await SendAsync(report));
                Assert.IsFalse(await SendAsync(Report(2_000, TimeSpan.FromHours(2), clock)));
                Assert.AreEqual(when, await host.ScalarAsync("SELECT \"UpdatedAt\" FROM \"MediaProgress\""));

                // And never over something newer.
                await ServerStateAsync(9_000, "1 minute");
                Assert.IsFalse(await SendAsync(Report(2_000, TimeSpan.FromHours(2), clock)));
                Assert.AreEqual(9_000L, await PositionAsync());
            }

            // A time after the sending counts as now, never later.
            await ServerStateAsync(7_000, "1 hour");
            Assert.IsTrue(await SendAsync(Report(3_000, TimeSpan.FromHours(-3))));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"UpdatedAt\" <= now() FROM \"MediaProgress\""));

            // Completion stays and restarts at zero, as a session's.
            await ServerStateAsync(7_000, "1 hour");
            Assert.IsTrue(await SendAsync(new { positionMs = 60_000, durationMs = 60_000, isCompleted = true, watchedAt = DateTime.UtcNow, sentAt = DateTime.UtcNow }));
            await host.Fixture.RunSqlAsync("UPDATE \"MediaProgress\" SET \"UpdatedAt\" = now() - interval '1 hour'");
            Assert.IsTrue(await SendAsync(Report(4_000, TimeSpan.Zero)));
            Assert.AreEqual("4000 t", await host.ScalarAsync("SELECT \"PositionMs\" || ' ' || left(\"IsCompleted\"::text, 1) FROM \"MediaProgress\""));

            foreach (var broken in new object[]
            {
                new { positionMs = 1, isCompleted = false, watchedAt = DateTime.UtcNow },
                new { positionMs = 1, isCompleted = false, sentAt = DateTime.UtcNow },
                Report(1, TimeSpan.FromDays(400))
            })
            {
                using var refused = await host.SendAsync(HttpMethod.Put, Progress(assetId), broken);
                Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, await refused.Content.ReadAsStringAsync());
            }

            async Task<bool> SendAsync(object report)
            {
                using var response = await host.SendAsync(HttpMethod.Put, Progress(assetId), report);
                var text = await response.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, text);
                return JsonDocument.Parse(text).RootElement.GetProperty("isTaken").GetBoolean();
            }

            Task ServerStateAsync(long position, string age) =>
                host.Fixture.RunSqlAsync($"UPDATE \"MediaProgress\" SET \"PositionMs\" = {position}, \"UpdatedAt\" = now() - interval '{age}'");

            async Task<long> PositionAsync() => (long)(await host.ScalarAsync("SELECT \"PositionMs\" FROM \"MediaProgress\""))!;
        }

        // A report of something watched this long before it is sent, by a phone whose clock is off by that much.
        private static object Report(long positionMs, TimeSpan age, TimeSpan clock = default)
        {
            var phone = DateTime.UtcNow + clock;
            return new { positionMs, durationMs = 60_000, isCompleted = false, watchedAt = phone - age, sentAt = phone };
        }

        private static async Task AssertPermissionAsync(Host host, bool isGranted)
        {
            using var auth = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            var signedIn = (await auth.Content.ReadFromJsonAsync<AuthenticationResultV1>())!.Permissions;
            using var instance = await host.SendAsync(HttpMethod.Get, "/api/v1/instance/capabilities");
            var capabilities = (await instance.Content.ReadFromJsonAsync<InstanceCapabilitiesDetailsV1>())!.Permissions;
            Assert.AreEqual((isGranted, isGranted), (signedIn.Contains("profile.offline"), capabilities.Contains("profile.offline")));
        }

        // As a downloader asks: the session cookie, no antiforgery token.
        private static async Task<HttpResponseMessage> FetchAsync(Host host, string route, Action<HttpRequestMessage>? configure = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, route);
            configure?.Invoke(request);
            request.Headers.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            using var client = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            return await client.SendAsync(request);
        }
    }
}
