using System.Net;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class SubtitlePreparationTests
    {
        [TestMethod]
        public void Queue_TakesTheNewestFirst_WithoutDuplicates_Bounded_AndWaitsForDelayedOnes()
        {
            var clock = new Clock();
            var queue = new SubtitlePreparations(clock);
            queue.Ask(Item(1));
            queue.Ask(Item(2));
            queue.Ask(Item(1));
            queue.AddRecent([2, 3]);
            queue.Ask(Item(4), TimeSpan.FromMinutes(2));
            CollectionAssert.AreEqual(new long[] { 1, 2, 3 }, Take(queue));

            clock.Now += TimeSpan.FromMinutes(2);
            CollectionAssert.AreEqual(new long[] { 4 }, Take(queue));

            for (var id = 1; id <= SubtitlePreparations.Capacity + 5; id++)
            {
                queue.Ask(Item(id));
            }

            var taken = Take(queue);
            Assert.HasCount(SubtitlePreparations.Capacity, taken);
            Assert.AreEqual(SubtitlePreparations.Capacity + 5, taken[0]);
            Assert.AreEqual(6, taken[^1]);
        }

        [TestMethod]
        public void RecentFiles_AreNotQueuedAgain_AndAFailedOneOnlyAfterADay()
        {
            var clock = new Clock();
            var queue = new SubtitlePreparations(clock);
            queue.Prepared(1);
            queue.Failed(2);
            queue.AddRecent([1, 2]);
            Assert.IsEmpty(Take(queue));

            clock.Now += TimeSpan.FromDays(1);
            Assert.IsFalse(queue.IsFailed(2));
            queue.AddRecent([1, 2]);
            CollectionAssert.AreEqual(new long[] { 2 }, Take(queue));
        }

        [TestMethod]
        public async Task OpeningATitle_PlayingIt_AndANewFile_PrepareWhatIsNotCachedYet()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Inconclusive("The fake tool is a shell script.");
                return;
            }

            using var storage = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            // The fake FFmpeg notes each run and writes its subtitle outputs.
            var ffmpeg = Path.Combine(tools.Path, "ffmpeg");
            File.WriteAllText(ffmpeg, """
                #!/bin/sh
                echo run >> "$(dirname "$0")/log"
                previous=""
                before=""
                for argument in "$@"; do
                  if [ "$before" = "-f" ]; then echo WEBVTT > "$argument"; fi
                  before="$previous"
                  previous="$argument"
                done
                """.ReplaceLineEndings("\n") + "\n");
            File.SetUnixFileMode(ffmpeg, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var cache = Path.Combine(tools.Path, "cache");
            var clock = new Clock();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = ffmpeg,
                ["Media:FfprobePath"] = "",
                ["Media:TranscodeCachePath"] = cache
            }, services: services => services.AddSingleton(new SubtitlePreparations(clock)));

            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Movies");
            Directory.CreateDirectory(Path.Combine(folder, "Film (2001)"));
            foreach (var name in (string[])["Film (2001)/Film.mp4", "first.mkv", "second.mkv"])
            {
                File.WriteAllText(Path.Combine(folder, name), "clip");
            }

            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var filmFile = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%Film.mp4'"))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + filmFile + "/assignment",
                new Jularr.Backend.Data.Admin.Library.V1.AssignLibraryFileDataV1(null, "Film", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            var film = (long)(await host.ScalarAsync("SELECT \"MediaAssetId\" FROM \"StoredFiles\" WHERE \"Id\" = " + filmFile))!;
            var work = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"MediaAssets\" WHERE \"Id\" = " + film))!;
            // Two episodes beside the film's own file, each with a text track.
            await host.Fixture.RunSqlAsync($$"""
                DELETE FROM "StoredFiles" WHERE "Id" <> {{filmFile}};
                UPDATE "StoredFiles" SET "DurationMs" = 13500;
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (9801, {{work}}, 2, 1), (9802, {{work}}, 2, 2);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                    SELECT unit."Id", asset."WorkId", asset."WorkVersionId", unit."Id", 1 FROM "WorkUnits" AS unit, "MediaAssets" AS asset WHERE unit."Id" IN (9801, 9802) AND asset."Id" = {{film}};
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs", "MediaAssetId")
                    SELECT 9801, "Id", 'first.mkv', 4, now(), now(), 13500, 9801 FROM "LibraryRoots";
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs", "MediaAssetId")
                    SELECT 9802, "Id", 'second.mkv', 4, now(), now(), 13500, 9802 FROM "LibraryRoots";
                DELETE FROM "MediaTracks";
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "IsDefault", "IsForced")
                    SELECT file."Id", track.index, track.type, track.codec, TRUE, FALSE
                    FROM "StoredFiles" AS file, (VALUES (0, 1, 'h264'), (1, 2, 'aac'), (2, 3, 'subrip')) AS track(index, type, codec);
                """);
            var preparations = host.Services.GetRequiredService<SubtitlePreparations>();

            // Opening the title prepares what its Play button starts: the film's own file.
            using var opened = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work);
            Assert.AreEqual(HttpStatusCode.OK, opened.StatusCode, await opened.Content.ReadAsStringAsync());
            Assert.IsTrue(await PrepareAsync());
            CollectionAssert.AreEqual(new[] { filmFile.ToString(System.Globalization.CultureInfo.InvariantCulture) }, Cached());

            // Starting an episode asks for the next one, but only two minutes later.
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/9801/sessions",
                new StartPlaybackDataV1(["hls", "mp4", "matroska"], ["h264"], ["aac"]));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            Assert.IsFalse(await PrepareAsync());
            clock.Now += TimeSpan.FromMinutes(2);
            Assert.IsTrue(await PrepareAsync());
            CollectionAssert.AreEquivalent(new[] { "9802", filmFile.ToString(System.Globalization.CultureInfo.InvariantCulture) }, Cached());

            // The look for new files finds all three and reads only the one that is missing.
            clock.Now += TimeSpan.FromMinutes(15);
            while (await PrepareAsync())
            {
            }

            Assert.HasCount(3, Cached());
            Assert.HasCount(3, File.ReadAllLines(Path.Combine(tools.Path, "log")));
            clock.Now += TimeSpan.FromMinutes(15);
            Assert.IsFalse(await PrepareAsync());
            using var again = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work);
            Assert.IsTrue(await PrepareAsync());
            Assert.HasCount(3, File.ReadAllLines(Path.Combine(tools.Path, "log")));
            Assert.IsFalse(preparations.IsDue);

            async Task<bool> PrepareAsync()
            {
                await using var scope = host.Services.CreateAsyncScope();
                return (await scope.ServiceProvider.GetRequiredService<PrepareSubtitlesV1>()
                    .ExecuteAsync<UpdateResult>(new SubtitlePreparationParametersV1(), default, CancellationToken.None)).Success;
            }

            // The stored files whose subtitle is in the cache.
            string[] Cached() => Directory.Exists(Path.Combine(cache, "subtitles"))
                ? [.. Directory.GetFiles(Path.Combine(cache, "subtitles"), "*.vtt").Select(path => Path.GetFileName(path).Split('-')[0])]
                : [];
        }

        [TestMethod]
        public void Cache_SubtitlesAndFontsDoNotCountForConversions_AndLeaveLeastRecentlyUsedFirstButNotWithinADay()
        {
            using var cache = new LibraryTests.TemporaryDirectory();
            var now = DateTime.UtcNow;
            string Write(string name, int daysAgo)
            {
                var path = Path.Combine(cache.Path, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, new byte[100]);
                File.SetLastWriteTimeUtc(path, now.AddDays(-daysAgo));
                return path;
            }

            var segment = Write("session/segment0.ts", 9);
            var oldest = Write("subtitles/1-s2-1.vtt", 5);
            var fonts = Write("fonts/1-1/names.json", 4);
            var font = Write("fonts/1-1/3.font", 4);
            var older = Write("subtitles/2-s2-1.vtt", 3);
            var recent = Write("subtitles/3-s2-1.vtt", 0);
            var translated = Write("subtitles/translated/3-s2-1-de.vtt", 9);
            Assert.AreEqual(100, PlaybackTranscodes.CacheBytes(cache.Path));

            SubtitleCache.Trim(cache.Path, 200, now);
            Assert.IsFalse(File.Exists(oldest));
            Assert.IsFalse(File.Exists(fonts) || File.Exists(font));
            Assert.IsTrue(File.Exists(older) && File.Exists(recent));

            SubtitleCache.Trim(cache.Path, 0, now);
            Assert.IsFalse(File.Exists(older));
            Assert.IsTrue(File.Exists(recent) && File.Exists(translated) && File.Exists(segment));
        }

        private static SubtitlePreparation Item(long id) => new(SubtitlePreparationKind.File, id);

        private static long[] Take(SubtitlePreparations queue)
        {
            var taken = new List<long>();
            while (queue.TryTake(out var item))
            {
                taken.Add(item.Id);
            }

            return [.. taken];
        }

        private sealed class Clock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
