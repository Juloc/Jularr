using Jularr.Backend.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Tmdb;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class CoverTests
    {
        private const string Token = "eyJ-cover-token";

        [TestMethod]
        public async Task Cover_StoredOnceForAWork_IsServedLocally_AndLeavesWithIt()
        {
            var images = new FakeImages();
            await using var host = await CreateHostAsync(images);
            var root = host.Services.GetRequiredService<IOptions<MediaOptions>>().Value.CoversPath;

            // Adding the title keeps its poster and backdrop; the facts name Jularr's own address from then on.
            using var requested = await RequestMatrixAsync(host);
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            var poster = (string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"))!;
            StringAssert.StartsWith(poster, "/api/v1/covers/" + workId + "/poster?v=");
            StringAssert.StartsWith((string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Backdrop'"))!, "/api/v1/covers/" + workId + "/backdrop?v=");
            Assert.AreEqual(2, images.Requests.Count);
            Assert.IsTrue(File.Exists(Path.Combine(root, workId.ToString(), "poster.png")));

            // Served from the endpoint with validators and a lasting lifetime; a width that is not stored falls back to the original.
            using var served = await host.SendAsync(HttpMethod.Get, poster);
            Assert.AreEqual(HttpStatusCode.OK, served.StatusCode);
            Assert.AreEqual("image/png", served.Content.Headers.ContentType!.MediaType);
            CollectionAssert.AreEqual(FakeImages.Png, await served.Content.ReadAsByteArrayAsync());
            StringAssert.Contains(served.Headers.CacheControl!.ToString(), "immutable");
            Assert.IsNotNull(served.Headers.ETag);
            using var revalidated = new HttpRequestMessage(HttpMethod.Get, poster);
            revalidated.Headers.IfNoneMatch.Add(served.Headers.ETag);
            revalidated.Headers.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            using var notModified = await host.Client.SendAsync(revalidated);
            Assert.AreEqual(HttpStatusCode.NotModified, notModified.StatusCode);
            using var narrow = await host.SendAsync(HttpMethod.Get, poster.Replace("poster?", "poster-250?", StringComparison.Ordinal));
            Assert.AreEqual(HttpStatusCode.OK, narrow.StatusCode);
            using var unknownWidth = await host.SendAsync(HttpMethod.Get, "/api/v1/covers/" + workId + "/poster-999");
            Assert.AreEqual(HttpStatusCode.NotFound, unknownWidth.StatusCode);
            using var otherWork = await host.SendAsync(HttpMethod.Get, "/api/v1/covers/" + (workId + 1) + "/poster");
            Assert.AreEqual(HttpStatusCode.NotFound, otherWork.StatusCode);
            using var signedOut = await host.Client.GetAsync(poster);
            Assert.AreEqual(HttpStatusCode.Unauthorized, signedOut.StatusCode);

            // A refresh with the same provider address fetches nothing again.
            using var refreshed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + workId + "/metadata");
            Assert.AreEqual(HttpStatusCode.OK, refreshed.StatusCode, await refreshed.Content.ReadAsStringAsync());
            Assert.AreEqual(2, images.Requests.Count);
            Assert.AreEqual(poster, (string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"))!);

            // Deleting the title removes its covers.
            using var deleted = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + workId + "/deletion", new DeleteWorkDataV1(false, false));
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.IsFalse(Directory.Exists(Path.Combine(root, workId.ToString())));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\""));
        }

        [TestMethod]
        public async Task Cover_JxlWidth_IsServedOnlyToBrowsersThatNameIt()
        {
            // No cjxl needed: the file is put in place, the answer is chosen by the Accept header alone.
            var images = new FakeImages();
            await using var host = await CreateHostAsync(images);
            var root = host.Services.GetRequiredService<IOptions<MediaOptions>>().Value.CoversPath;
            using var requested = await RequestMatrixAsync(host);
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            var poster = (string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"))!;
            var narrow = poster.Replace("poster?", "poster-250?", StringComparison.Ordinal);
            var jxl = new byte[] { 0xFF, 0x0A, 1, 2, 3 };
            await File.WriteAllBytesAsync(Path.Combine(root, workId.ToString(), "poster-250.jxl"), jxl);

            async Task<HttpResponseMessage> GetAsync(string? accept)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, narrow);
                if (accept is not null)
                {
                    request.Headers.Accept.ParseAdd(accept);
                }

                request.Headers.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
                return await host.Client.SendAsync(request);
            }

            using var modern = await GetAsync("image/jxl,image/avif,image/webp,*/*");
            Assert.AreEqual("image/jxl", modern.Content.Headers.ContentType!.MediaType);
            CollectionAssert.AreEqual(jxl, await modern.Content.ReadAsByteArrayAsync());
            Assert.AreEqual("Accept", modern.Headers.Vary.Single());
            using var wildcard = await GetAsync("*/*");
            Assert.AreEqual("image/png", wildcard.Content.Headers.ContentType!.MediaType);
            using var refused = await GetAsync("image/jxl;q=0,image/webp");
            Assert.AreEqual("image/png", refused.Content.Headers.ContentType!.MediaType);
            Assert.AreNotEqual(modern.Headers.ETag, wildcard.Headers.ETag);
        }

        [TestMethod]
        public async Task Cover_WithFfmpegAndCjxl_KeepsOnlyJxlWidths_AndAnswersOtherBrowsersWithWebPOrJpeg()
        {
            // Opt-in: JULARR_TEST_FFMPEG and JULARR_TEST_CJXL name the executables; CI and the image have them.
            var ffmpeg = Environment.GetEnvironmentVariable("JULARR_TEST_FFMPEG");
            var cjxl = Environment.GetEnvironmentVariable("JULARR_TEST_CJXL");
            if (string.IsNullOrEmpty(ffmpeg) || string.IsNullOrEmpty(cjxl))
            {
                Assert.Inconclusive("JULARR_TEST_FFMPEG and JULARR_TEST_CJXL are not both configured.");
                return;
            }

            var images = new FakeImages { Payload = Convert.FromBase64String(OnePixelPng) };
            await using var host = await CreateHostAsync(images, new Dictionary<string, string> { ["Media:FfmpegPath"] = ffmpeg, ["Media:CjxlPath"] = cjxl });
            var root = host.Services.GetRequiredService<IOptions<MediaOptions>>().Value.CoversPath;
            using var requested = await RequestMatrixAsync(host);
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            var folder = Path.Combine(root, workId.ToString());
            foreach (var name in new[] { "poster-250.jxl", "poster-500.jxl", "backdrop-500.jxl", "backdrop-1280.jxl" })
            {
                Assert.IsTrue(File.Exists(Path.Combine(folder, name)), name);
            }

            Assert.AreEqual(0, Directory.EnumerateFiles(folder, "*.webp").Count() + Directory.EnumerateFiles(folder, "*.jpg").Count());
            Assert.IsFalse(Directory.EnumerateFiles(folder, "*.partial*").Any());
            // Every width is made, so the originals are not kept.
            Assert.IsFalse(File.Exists(Path.Combine(folder, "poster.png")));
            Assert.IsFalse(File.Exists(Path.Combine(folder, "backdrop.png")));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FormatId\" = 1"));
            var poster = (string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"))!;
            var narrowAddress = poster.Replace("poster?", "poster-250?", StringComparison.Ordinal);
            using var served = await GetAsync(host, narrowAddress, "image/jxl,image/webp,*/*");
            Assert.AreEqual("image/jxl", served.Content.Headers.ContentType!.MediaType);
            Assert.IsTrue(IsJxl(await served.Content.ReadAsByteArrayAsync()));

            // A browser without JPEG XL is answered by conversion on the fly, WebP when it names it, else JPEG; its folder keeps the chosen format alone.
            using var webp = await GetAsync(host, narrowAddress, "image/webp,*/*");
            Assert.AreEqual("image/webp", webp.Content.Headers.ContentType!.MediaType);
            using var jpeg = await GetAsync(host, narrowAddress, null);
            Assert.AreEqual("image/jpeg", jpeg.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual(3, new[] { served, webp, jpeg }.Select(response => response.Headers.ETag!.Tag).Distinct().Count());
            Assert.AreEqual(0, Directory.EnumerateFiles(folder, "*.webp").Count() + Directory.EnumerateFiles(folder, "*.jpg").Count());

            // Choosing WebP makes the backfill re-encode the JPEG XL widths and remove them once the WebP files are written and checked.
            using var current = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/catalog/covers");
            var settings = (await current.Content.ReadFromJsonAsync<CoverCacheV1>())!;
            Assert.AreEqual((CoverFormat.Jxl, CoverFormat.Jxl), (settings.FormatId, settings.ActiveFormatId));
            using var chosen = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/catalog/covers", new UpdateCoverCacheDataV1(settings.KeepDays, settings.MaximumMegabytes, CoverFormat.WebP, settings.Version));
            Assert.AreEqual(HttpStatusCode.OK, chosen.StatusCode, await chosen.Content.ReadAsStringAsync());
            for (var pass = 0; pass < 4; pass++)
            {
                await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<ConvertCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            }

            foreach (var name in new[] { "poster-250.webp", "poster-500.webp", "backdrop-500.webp", "backdrop-1280.webp" })
            {
                Assert.IsTrue(File.Exists(Path.Combine(folder, name)), name);
            }

            Assert.AreEqual(0, Directory.EnumerateFiles(folder, "*.jxl").Count());
            Assert.IsFalse(File.Exists(Path.Combine(folder, "poster.png")));

            // Without an original, the address with no width is answered by the largest width.
            using var full = await GetAsync(host, poster, "image/webp,*/*");
            Assert.AreEqual(HttpStatusCode.OK, full.StatusCode);
            Assert.AreEqual("image/webp", full.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FormatId\" = 2"));
        }

        // Stand-ins for ffmpeg, cjxl and djxl: each writes the first bytes of the format its output's name asks for and a line per call into calls.log.
        private static (Dictionary<string, string> Settings, Func<string, int> Calls) FakeTools(string folder)
        {
            Directory.CreateDirectory(folder);
            var log = Path.Combine(folder, "calls.log");
            string Tool(string name)
            {
                var path = Path.Combine(folder, name);
                File.WriteAllText(path, $$"""
                    #!/bin/sh
                    [ "$1" = "--version" ] && { echo fake; exit 0; }
                    for last; do case "$last" in *.webp|*.png|*.jpg|*.jxl) out="$last";; esac; done
                    case "$out" in
                      *.webp) printf 'RIFF0000WEBPVP8 ' > "$out";;
                      *.jpg) printf '\377\330\377\340 made' > "$out";;
                      *.png) printf '\211PNG\r\n\032\n made' > "$out";;
                      *.jxl) printf '\377\012 made just now' > "$out";;
                    esac
                    echo "{{name}} ${out##*.}" >> "{{log}}"
                    """.ReplaceLineEndings("\n"));
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return path;
            }

            return (new() { ["Media:FfmpegPath"] = Tool("ffmpeg"), ["Media:CjxlPath"] = Tool("cjxl"), ["Media:DjxlPath"] = Tool("djxl") },
                call => File.Exists(log) ? File.ReadAllLines(log).Count(line => line == call) : 0);
        }

        [TestMethod]
        public async Task Cover_ForABrowserWithoutJpegXl_IsConvertedOnce_AndTheCopyFollowsTheCover()
        {
            var tools = Path.Combine(Path.GetTempPath(), "jularr-fake-tools-" + Guid.NewGuid().ToString("N"));
            try
            {
                var (settings, calls) = FakeTools(tools);
                await using var host = await CreateHostAsync(new FakeImages(), settings);
                var root = host.Services.GetRequiredService<IOptions<MediaOptions>>().Value.CoversPath;
                using var requested = await RequestMatrixAsync(host);
                Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
                var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
                var poster = (string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"))!;
                var narrow = poster.Replace("poster?", "poster-250?", StringComparison.Ordinal);
                var stored = Path.Combine(root, workId.ToString(), "poster-250.jxl");
                Assert.IsTrue(File.Exists(stored));
                Assert.AreEqual(0, calls("ffmpeg webp"));

                for (var visit = 0; visit < 3; visit++)
                {
                    using var webp = await GetAsync(host, narrow, "image/webp,*/*");
                    Assert.AreEqual("image/webp", webp.Content.Headers.ContentType!.MediaType);
                }

                Assert.AreEqual(1, calls("ffmpeg webp"), "Every later answer is the kept copy.");
                Assert.AreEqual(1, calls("djxl png"));
                Assert.AreEqual(0, Directory.EnumerateFiles(Path.GetDirectoryName(stored)!, "*.webp").Count(), "The Work's folder keeps the chosen format alone.");

                // Another picture in the same place gets a copy of its own.
                await File.WriteAllBytesAsync(stored, [0xFF, 0x0A, 9, 9, 9]);
                using var changed = await GetAsync(host, narrow, "image/webp,*/*");
                Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode);
                Assert.AreEqual(2, calls("ffmpeg webp"));
            }
            finally
            {
                Directory.Delete(tools, true);
            }
        }

        [TestMethod]
        public async Task DiscoverCovers_AreReadyBeforeAnybodyAsks_AndAFirstLookDoesNotWaitForTheEncoder()
        {
            var tools = Path.Combine(Path.GetTempPath(), "jularr-fake-tools-" + Guid.NewGuid().ToString("N"));
            try
            {
                var (settings, calls) = FakeTools(tools);
                var images = new FakeImages();
                await using var host = await CreateHostAsync(images, settings);
                await host.Fixture.RunSqlAsync("""
                    UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'DiscoverCache';
                    INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "ImageUrl", "BackdropUrl") VALUES
                        (901, 1, 'First', 'tmdb_movie', 'https://image.tmdb.org/t/p/w500/first.png', 'https://image.tmdb.org/t/p/w1280/first.png'),
                        (902, 1, 'Later', 'tmdb_movie', 'https://image.tmdb.org/t/p/w500/later.png', 'https://image.tmdb.org/t/p/w1280/later.png');
                    INSERT INTO "ExternalWorkFeeds" ("Id", "Key", "Namespace", "MediaTypeId", "DiscoverFeedTypeId", "Page") OVERRIDING SYSTEM VALUE VALUES (901, 'test', 'tmdb_movie', 1, 1, 1);
                    INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId") VALUES (901, 1, 901), (901, 30, 902);
                    """);
                async Task<bool> PrepareAsync()
                {
                    await using var scope = host.Services.CreateAsyncScope();
                    return (await scope.ServiceProvider.GetRequiredService<PrepareDiscoverCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default)).Success;
                }

                // Only what is seen first: the poster and the backdrop of the first title, each in the Owner's format and as WebP.
                Assert.IsFalse(await PrepareAsync());
                CollectionAssert.AreEquivalent(new[] { "/t/p/w500/first.png", "/t/p/w1280/first.png" }, images.Requests.Select(request => request.AbsolutePath).ToArray());
                Assert.AreEqual((2, 2), (calls("cjxl jxl"), calls("ffmpeg webp")));
                using var modern = await GetAsync(host, CoverPaths.External("https://image.tmdb.org/t/p/w500/first.png", 500), "image/jxl,image/webp,*/*");
                Assert.AreEqual("image/jxl", modern.Content.Headers.ContentType!.MediaType);
                using var older = await GetAsync(host, CoverPaths.External("https://image.tmdb.org/t/p/w500/first.png", 500), "image/webp,*/*");
                Assert.AreEqual("image/webp", older.Content.Headers.ContentType!.MediaType);
                Assert.IsFalse(await PrepareAsync());
                Assert.AreEqual((2, 2, 2), (images.Requests.Count, calls("cjxl jxl"), calls("ffmpeg webp")));

                // A title nobody prepared: the provider's own small file answers at once and for an hour only, the width follows behind it.
                var address = CoverPaths.External("https://image.tmdb.org/t/p/w500/later.png", 500);
                using var first = await GetAsync(host, address, "image/jxl,image/webp,*/*");
                Assert.AreEqual("image/png", first.Content.Headers.ContentType!.MediaType);
                Assert.AreEqual(TimeSpan.FromHours(1), first.Headers.CacheControl!.MaxAge);
                string? later = null;
                for (var wait = 0; wait < 100 && later != "image/jxl"; wait++)
                {
                    await Task.Delay(50);
                    using var next = await GetAsync(host, address, "image/jxl,image/webp,*/*");
                    later = next.Content.Headers.ContentType!.MediaType;
                }

                Assert.AreEqual("image/jxl", later);
            }
            finally
            {
                Directory.Delete(tools, true);
            }
        }

        private static async Task<HttpResponseMessage> GetAsync(Host host, string address, string? accept)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            if (accept is not null)
            {
                request.Headers.Accept.ParseAdd(accept);
            }

            request.Headers.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            return await host.Client.SendAsync(request);
        }

        [TestMethod]
        public void CoverPaths_Accepts_NamesOnlyTheFormatsTheBrowserAsksFor()
        {
            Assert.AreEqual(CoverFormats.None, CoverPaths.Accepts(null));
            Assert.AreEqual(CoverFormats.None, CoverPaths.Accepts("*/*"));
            Assert.AreEqual(CoverFormats.None, CoverPaths.Accepts("image/*,text/html"));
            Assert.AreEqual(CoverFormats.WebP, CoverPaths.Accepts("image/avif,image/webp,image/apng,*/*;q=0.8"));
            Assert.AreEqual(CoverFormats.Jxl, CoverPaths.Accepts("image/jxl"));
            Assert.AreEqual(CoverFormats.Jxl | CoverFormats.WebP, CoverPaths.Accepts("IMAGE/JXL, image/webp;q=0.5"));
            Assert.AreEqual(CoverFormats.WebP, CoverPaths.Accepts("image/jxl;q=0,image/webp"));
            Assert.AreEqual(CoverFormats.None, CoverPaths.Accepts("image/jxlx,image/webp2"));
        }

        [TestMethod]
        public async Task JxlEncoder_Arguments_AreOneListWithDistanceEffortAndProgressive_AndAMissingToolSwitchesItOff()
        {
            CollectionAssert.AreEqual(new[] { "in.png", "out.jxl", "-d", "1.0", "-e", "7", "--progressive", "--num_threads=1", "--quiet" }, JxlEncoder.BuildArguments("in.png", "out.jxl", true).ToArray());
            CollectionAssert.AreEqual(new[] { "in.png", "out.jxl", "-d", "1.0", "-e", "7", "--num_threads=1", "--quiet" }, JxlEncoder.BuildArguments("in.png", "out.jxl", false).ToArray());

            var folder = Directory.CreateTempSubdirectory("jularr-jxl").FullName;
            try
            {
                Assert.IsFalse(new JxlEncoder().IsAvailable);
                var missing = new JxlEncoder { ExecutablePath = Path.Combine(folder, "no-such-cjxl") };
                Assert.IsTrue(missing.IsAvailable);
                Assert.IsFalse(await missing.DetectAsync(default));
                Assert.IsFalse(missing.IsAvailable);
                Assert.IsFalse(await missing.EncodeAsync(Path.Combine(folder, "in.png"), Path.Combine(folder, "out.jxl"), default));
                Assert.IsFalse(File.Exists(Path.Combine(folder, "out.jxl")));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [TestMethod]
        public async Task JxlEncoder_WithCjxl_WritesAJxlFile()
        {
            // Opt-in: JULARR_TEST_CJXL names a cjxl executable.
            var cjxl = Environment.GetEnvironmentVariable("JULARR_TEST_CJXL");
            if (string.IsNullOrEmpty(cjxl))
            {
                Assert.Inconclusive("JULARR_TEST_CJXL is not configured.");
                return;
            }

            var folder = Directory.CreateTempSubdirectory("jularr-jxl").FullName;
            try
            {
                var encoder = new JxlEncoder { ExecutablePath = cjxl };
                Assert.IsTrue(await encoder.DetectAsync(default));
                StringAssert.Contains(encoder.Version!, "cjxl");
                var input = Path.Combine(folder, "in.png");
                var output = Path.Combine(folder, "out.jxl");
                await File.WriteAllBytesAsync(input, Convert.FromBase64String(OnePixelPng));
                Assert.IsTrue(await encoder.EncodeAsync(input, output, default));
                Assert.IsTrue(IsJxl(await File.ReadAllBytesAsync(output)));

                // A file that is no picture leaves nothing behind.
                var broken = Path.Combine(folder, "broken.png");
                await File.WriteAllTextAsync(broken, "not a picture");
                Assert.IsFalse(await encoder.EncodeAsync(broken, Path.Combine(folder, "broken.jxl"), default));
                Assert.IsFalse(File.Exists(Path.Combine(folder, "broken.jxl")));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

        // The bare codestream starts FF 0A; the ISO container with 00 00 00 0C 'JXL '.
        private static bool IsJxl(byte[] bytes) =>
            bytes is [0xFF, 0x0A, ..] || bytes.Length > 12 && bytes[4..8].SequenceEqual("JXL "u8.ToArray());

        [TestMethod]
        public async Task BookWithoutAnyProvider_GetsTheCoverOfItsOwnFile_AndAFileWithoutOneIsNotAskedAgain()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (_, _) = await ReadingTests.CreateBooksAsync(host, storage.Path, "Covered Book", "Broken Book");

            // Both books are Works of the library that no provider knows: no poster at all.
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"MediaTypeId\" = 3"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"));
            var broken = Directory.EnumerateFiles(storage.Path, "Broken Book.epub", SearchOption.AllDirectories).Single();
            await File.WriteAllTextAsync(broken, "this is no archive");

            // The cover job takes the cover from the EPUB's package; the unreadable file gets none.
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreBookFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default));
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\" WHERE \"CanonicalTitle\" = 'Covered Book'"))!;
            StringAssert.StartsWith((string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster' AND \"WorkId\" = " + workId))!,
                "/api/v1/covers/" + workId + "/poster?v=");
            using var served = await host.SendAsync(HttpMethod.Get, "/api/v1/covers/" + workId + "/poster");
            Assert.AreEqual(HttpStatusCode.OK, served.StatusCode);
            StringAssert.StartsWith(served.Content.Headers.ContentType!.MediaType, "image/");
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"));

            // It is not asked again for a week, and a book with a provider's poster is left alone.
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FailedAt\" IS NOT NULL AND \"SourceUrl\" = '" + CoverStore.FileSource + "'"));
            await File.WriteAllBytesAsync(broken, ReadingTests.BuildEpub("Broken Book"));
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreBookFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"));
            await host.Fixture.RunSqlAsync("UPDATE \"WorkCovers\" SET \"FailedAt\" = now() - interval '8 days' WHERE \"FailedAt\" IS NOT NULL");
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreBookFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"));
        }

        [TestMethod]
        public async Task Cover_ChangedAddress_IsFetchedAgain_AndAFailureKeepsTheProviderAddress()
        {
            var images = new FakeImages();
            await using var host = await CreateHostAsync(images);
            using var requested = await RequestMatrixAsync(host);
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            var before = (string)(await host.ScalarAsync("SELECT \"LocalUrl\" FROM \"WorkCovers\" WHERE \"CoverKindId\" = 1"))!;

            // The provider names another poster; the new bytes replace the old and get a new version.
            images.Changed = true;
            await host.ScalarAsync("UPDATE \"WorkMetadataFacts\" SET \"Value\" = 'https://image.tmdb.org/t/p/w500/other.png' WHERE \"FactKey\" = 'Poster'");
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            var after = (string)(await host.ScalarAsync("SELECT \"LocalUrl\" FROM \"WorkCovers\" WHERE \"CoverKindId\" = 1"))!;
            Assert.AreNotEqual(before, after);
            Assert.AreEqual(after, (string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"))!);

            // An address that cannot be fetched stays the provider's own and is not tried again at once.
            images.Failing = true;
            await host.ScalarAsync("UPDATE \"WorkMetadataFacts\" SET \"Value\" = 'https://image.tmdb.org/t/p/w500/gone.png' WHERE \"FactKey\" = 'Poster'");
            var requests = images.Requests.Count;
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            Assert.AreEqual(requests + 1, images.Requests.Count);
            Assert.AreEqual("https://image.tmdb.org/t/p/w500/gone.png", (string)(await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"))!);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"LocalUrl\" IS NULL FROM \"WorkCovers\" WHERE \"CoverKindId\" = 1 AND \"WorkId\" = " + workId));
        }

        [TestMethod]
        public async Task StoreCovers_ManyAddressesThatFailedToday_AreWalkedInBoundedWindows_AndThePendingOnesAfterThemAreFetched()
        {
            var images = new FakeImages();
            await using var host = await CreateHostAsync(images);
            var provider = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;

            // More posters than one window whose addresses failed today, then a poster and an episode image still to fetch.
            var failed = StoreCoversV1.Window + 200;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE SELECT number, 1, 'Title ' || number FROM generate_series(1, {failed + 2}) AS number;
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "ProviderId")
                SELECT number, 'Poster', 'https://image.tmdb.org/t/p/w500/' || number || '.png', {provider} FROM generate_series(1, {failed + 1}) AS number;
                INSERT INTO "WorkCovers" ("WorkId", "CoverKindId", "SourceUrl", "FailedAt")
                SELECT number, 1, 'https://image.tmdb.org/t/p/w500/' || number || '.png', now() - interval '1 hour' FROM generate_series(1, {failed}) AS number;
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number", "ImageUrl") VALUES ({failed + 2}, 1, 1, 'https://image.tmdb.org/t/p/w500/season.png');
                """);

            async Task<bool> RoundAsync()
            {
                await using var scope = host.Services.CreateAsyncScope();
                return (await scope.ServiceProvider.GetRequiredService<StoreCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default)).Success;
            }

            // The first round looks at one window only: nothing is fetched yet, and there is more to walk.
            Assert.IsTrue(await RoundAsync());
            Assert.AreEqual(0, images.Requests.Count);

            // The next round walks the rest, fetches the two that wait and ends the walk; a failed address is not asked again today.
            Assert.IsFalse(await RoundAsync());
            CollectionAssert.AreEquivalent(new[] { $"/t/p/w500/{failed + 1}.png", "/t/p/w500/season.png" }, images.Requests.Select(uri => uri.AbsolutePath).ToArray());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"StoredAt\" IS NOT NULL"));

            // A new walk begins at the first address again and finds nothing new.
            Assert.IsTrue(await RoundAsync());
            Assert.IsFalse(await RoundAsync());
            Assert.AreEqual(2, images.Requests.Count);
        }

        [TestMethod]
        public async Task BookFileCovers_FindTheLibraryBooks_AmongManyCatalogBooksWithoutAFile()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            await ReadingTests.CreateBooksAsync(host, storage.Path, "Covered Book", "Second Book");

            // Many catalog books without a poster and without a file stand before the library's books.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") SELECT 3, 'Catalog ' || number FROM generate_series(1, 300) AS number;
                """);
            await using var scope = host.Services.CreateAsyncScope();
            var sql = new Jularr.Backend.Infrastructure.Sql.SqlContext(host.Services.GetRequiredService<Jularr.Backend.Infrastructure.Sql.SqlDatabase>().DataSource);
            await using var _ = sql;
            await sql.BeginAsync(Jularr.Backend.Data.Enums.Sql.SqlAccessMode.ReadOnly);
            var books = await new Jularr.Backend.Infrastructure.Sql.LogicContext(sql).ReadFileCoverTargetsAsync(new Jularr.Backend.Data.Logic.Media.WorkCoverQueryData(null, 5), default);
            await sql.CommitAsync();
            CollectionAssert.AreEquivalent(new[] { "Covered Book", "Second Book" }, books.Select(book => book.Title).ToArray());
        }

        [TestMethod]
        public async Task AlbumFileCovers_TakeThePictureOfTheAudioFiles_WhereNoProviderHasOne_AndAnAlbumWithoutOneRestsAWeek()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var mountId = await LibraryTests.CreateMountAsync(host);
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Music", MediaType.Music);
            var music = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Music");
            foreach (var album in new[] { "Covered", "Plain", "Pending" })
            {
                Directory.CreateDirectory(Path.Combine(music, album));
                WriteFlac(Path.Combine(music, album, "01.flac"), album == "Plain" ? null : FakeImages.Png);
            }

            // Covered: the Cover Art Archive has none (its address failed). Plain: no poster at all, and no picture in the files. Pending: an address not tried yet.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 6, 'Covered'), (20, 6, 'Plain'), (30, 6, 'Pending');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10), (2, 20), (3, 30);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1), (2, 20, 2), (3, 30, 3);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 10, 1, 2), (2, 20, 2, 2), (3, 30, 3, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "MissingSince")
                VALUES ({rootId}, 'Covered/01.flac', 1, now(), now(), 1, NULL), ({rootId}, 'Plain/01.flac', 1, now(), now(), 2, NULL), ({rootId}, 'Pending/01.flac', 1, now(), now(), 3, NULL);
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "UiLocaleId", "Value", "ProviderId")
                SELECT work, 'Poster', NULL, 'https://coverartarchive.org/release-group/' || work || '/front-500', provider."Id"
                FROM (VALUES (10), (30)) AS albums (work) CROSS JOIN "Providers" AS provider WHERE provider."Key" = 'musicbrainz';
                INSERT INTO "WorkCovers" ("WorkId", "WorkUnitId", "CoverKindId", "SourceUrl", "FailedAt") VALUES (10, NULL, 1, 'https://coverartarchive.org/release-group/10/front-500', now());
                """);

            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreAlbumFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default));
            const string Poster = "SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster' AND \"WorkId\" = ";
            StringAssert.StartsWith((string)(await host.ScalarAsync(Poster + 10))!, "/api/v1/covers/10/poster?v=");
            using var served = await host.SendAsync(HttpMethod.Get, "/api/v1/covers/10/poster");
            Assert.AreEqual(HttpStatusCode.OK, served.StatusCode);
            CollectionAssert.AreEqual(FakeImages.Png, await served.Content.ReadAsByteArrayAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"WorkId\" = 10 AND \"StoredAt\" IS NOT NULL"));

            // The album with no picture keeps no poster and is not asked again for a week; an address still to be fetched is left to its provider.
            Assert.IsNull(await host.ScalarAsync(Poster + 20));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"WorkId\" = 20 AND \"StoredAt\" IS NULL AND \"FileTriedAt\" IS NOT NULL"));
            Assert.AreEqual("https://coverartarchive.org/release-group/30/front-500", await host.ScalarAsync(Poster + 30));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"WorkId\" = 30"));
            WriteFlac(Path.Combine(music, "Plain", "01.flac"), FakeImages.Png);
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreAlbumFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default));
            Assert.IsNull(await host.ScalarAsync(Poster + 20));
            await host.Fixture.RunSqlAsync("UPDATE \"WorkCovers\" SET \"FileTriedAt\" = now() - interval '8 days' WHERE \"WorkId\" = 20");
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreAlbumFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default));
            StringAssert.StartsWith((string)(await host.ScalarAsync(Poster + 20))!, "/api/v1/covers/20/poster?v=");
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster' AND \"WorkId\" = 20"));
        }

        [TestMethod]
        public async Task AlbumFileCovers_TakeThePictureBesideTheTracks_WhereTheFilesCarryNone()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var mountId = await LibraryTests.CreateMountAsync(host);
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Music", MediaType.Music);
            var album = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Music", "Album");
            Directory.CreateDirectory(Path.Combine(album, "CD 1"));
            WriteFlac(Path.Combine(album, "CD 1", "01.flac"), null);
            File.WriteAllBytes(Path.Combine(album, "Folder.PNG"), FakeImages.Png);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 6, 'Album');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 10, 1, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES ({rootId}, 'Album/CD 1/01.flac', 1, now(), now(), 1);
                """);

            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<StoreAlbumFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default));
            using var served = await host.SendAsync(HttpMethod.Get, "/api/v1/covers/10/poster");
            Assert.AreEqual(HttpStatusCode.OK, served.StatusCode);
            CollectionAssert.AreEqual(FakeImages.Png, await served.Content.ReadAsByteArrayAsync());
        }

        // A FLAC stream header without audio, with a front cover where one is given.
        private static void WriteFlac(string path, byte[]? picture)
        {
            var info = new byte[34];
            info[0] = 0x10;
            info[2] = 0x10;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(info.AsSpan(10), (44100UL << 44) | (1UL << 41) | (15UL << 36));
            File.WriteAllBytes(path, [.. "fLaC"u8, 0x80, 0, 0, 34, .. info, .. new byte[64]]);
            using var file = TagLib.File.Create(path);
            file.Tag.Title = "Track";
            if (picture is not null)
            {
                file.Tag.Pictures = [new TagLib.Picture(new TagLib.ByteVector(picture)) { Type = TagLib.PictureType.FrontCover, MimeType = "image/png" }];
            }

            file.Save();
        }

        [TestMethod]
        public void AudioTagReader_ReadsTheEmbeddedPicture_OfFlacAndId3()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var flac = Path.Combine(folder.Path, "a.flac");
            WriteFlac(flac, FakeImages.Png);
            using (var stream = File.OpenRead(flac))
            {
                Assert.AreEqual("image/png", AudioTagReader.ReadCover("a.flac", stream)?.ContentType);
            }

            var mp3 = Path.Combine(folder.Path, "a.mp3");
            File.WriteAllBytes(mp3, new byte[2048]);
            using (var file = TagLib.File.Create(mp3, TagLib.ReadStyle.None))
            {
                file.Tag.Pictures = [new TagLib.Picture(new TagLib.ByteVector(FakeImages.Png)) { Type = TagLib.PictureType.FrontCover, MimeType = "image/png" }];
                file.Save();
            }

            using (var stream = File.OpenRead(mp3))
            {
                CollectionAssert.AreEqual(FakeImages.Png, AudioTagReader.ReadCover("a.mp3", stream)?.Bytes);
            }

            // Without a picture, or with bytes that are no image, there is no cover.
            var plain = Path.Combine(folder.Path, "b.flac");
            WriteFlac(plain, null);
            using var plainStream = File.OpenRead(plain);
            Assert.IsNull(AudioTagReader.ReadCover("b.flac", plainStream));
        }

        [TestMethod]
        public async Task CoverSweep_RemovesFilesNoStoredCoverRefersTo_AndKeepsTheRest()
        {
            var images = new FakeImages();
            await using var host = await CreateHostAsync(images);
            var root = host.Services.GetRequiredService<IOptions<MediaOptions>>().Value.CoversPath;
            using var requested = await RequestMatrixAsync(host);
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;

            // A deleted Work's folder and a replaced image's leftover, both older than an hour.
            var orphanFolder = Directory.CreateDirectory(Path.Combine(root, "999999"));
            var orphan = Path.Combine(orphanFolder.FullName, "poster.jpg");
            var leftover = Path.Combine(root, workId.ToString(), "unit-77.png");
            await File.WriteAllBytesAsync(orphan, FakeImages.Png);
            await File.WriteAllBytesAsync(leftover, FakeImages.Png);
            foreach (var path in new[] { orphan, leftover })
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
            }

            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<CleanCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            Assert.IsFalse(Directory.Exists(orphanFolder.FullName));
            Assert.IsFalse(File.Exists(leftover));
            Assert.IsTrue(File.Exists(Path.Combine(root, workId.ToString(), "poster.png")));

            // An original from before, once its widths are all stored, leaves with the next sweep; one with a width missing stays.
            var folder = Path.Combine(root, workId.ToString());
            foreach (var name in new[] { "poster-250.webp", "poster-500.webp", "backdrop-500.webp" })
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, name), [1, 2, 3]);
            }

            foreach (var name in new[] { "poster.png", "backdrop.png" })
            {
                File.SetLastWriteTimeUtc(Path.Combine(folder, name), DateTime.UtcNow.AddDays(-1));
            }

            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<CleanCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            Assert.IsFalse(File.Exists(Path.Combine(folder, "poster.png")));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "backdrop.png")), "backdrop-1280 is missing, so the original still answers.");
            Assert.IsTrue(File.Exists(Path.Combine(folder, "poster-250.webp")));
        }

        [TestMethod]
        public async Task ExternalCover_TheTvdbArtwork_IsFetchedAndKeptByJularr()
        {
            var images = new FakeImages();
            await using var host = await CreateHostAsync(images);
            var address = CoverPaths.External("https://artworks.thetvdb.com/banners/posters/1-1.jpg");

            using var first = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode, await first.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(FakeImages.Png, await first.Content.ReadAsByteArrayAsync());
            using var second = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);
            Assert.AreEqual(1, images.Requests.Count);
            Assert.AreEqual("artworks.thetvdb.com", images.Requests[0].Host);

            // A host that only ends in the provider's name is not the provider.
            using var lookalike = await host.SendAsync(HttpMethod.Get, CoverPaths.External("https://notthetvdb.com/x.jpg"));
            Assert.AreEqual(HttpStatusCode.NotFound, lookalike.StatusCode);
        }

        [TestMethod]
        public async Task ExternalCover_FetchedOnceKeptByUse_AndTrimmedByTheOwnersDaysAndSize()
        {
            var images = new FakeImages();
            await using var host = await CreateHostAsync(images);
            var root = host.Services.GetRequiredService<IOptions<MediaOptions>>().Value.CoversPath;
            const string provider = "https://image.tmdb.org/t/p/w500/other.png";
            var address = CoverPaths.External(provider);

            // The first look fetches and keeps the image, the next ones are answered from the cache; the browser never goes to the provider.
            using var first = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode, await first.Content.ReadAsStringAsync());
            Assert.AreEqual(TimeSpan.FromDays(7), first.Headers.CacheControl!.MaxAge);
            CollectionAssert.AreEqual(FakeImages.Png, await first.Content.ReadAsByteArrayAsync());
            using var second = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);
            Assert.AreEqual(1, images.Requests.Count);
            var kept = Directory.EnumerateFiles(Path.Combine(root, "external"), "*", SearchOption.AllDirectories).Single();

            // Only the providers' image hosts and the known widths are served.
            using var elsewhere = await host.SendAsync(HttpMethod.Get, CoverPaths.External("https://example.test/poster.png"));
            Assert.AreEqual(HttpStatusCode.NotFound, elsewhere.StatusCode);
            using var odd = await host.SendAsync(HttpMethod.Get, CoverPaths.External(provider, 333));
            Assert.AreEqual(HttpStatusCode.NotFound, odd.StatusCode);
            Assert.AreEqual(1, images.Requests.Count);

            // The Owner's settings: unused images leave after their days, used ones stay.
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/catalog/covers");
            var settings = (await read.Content.ReadFromJsonAsync<CoverCacheV1>())!;
            Assert.AreEqual((14, 500), (settings.KeepDays, settings.MaximumMegabytes));
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/catalog/covers", new UpdateCoverCacheDataV1(3, 50, CoverFormat.Jxl, settings.Version));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            using var stale = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/catalog/covers", new UpdateCoverCacheDataV1(3, 50, CoverFormat.Jxl, settings.Version));
            Assert.AreEqual(HttpStatusCode.BadRequest, stale.StatusCode);
            File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddDays(-2));
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<CleanCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            Assert.IsTrue(File.Exists(kept));
            using var used = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.OK, used.StatusCode);
            Assert.IsTrue(File.GetLastWriteTimeUtc(kept) > DateTime.UtcNow.AddMinutes(-1));
            File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddDays(-4));
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<CleanCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            Assert.IsFalse(File.Exists(kept));

            // With a size of zero nothing is kept, the image is still passed on.
            using var current = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/catalog/covers");
            var version = (await current.Content.ReadFromJsonAsync<CoverCacheV1>())!.Version;
            using var none = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/catalog/covers", new UpdateCoverCacheDataV1(3, 0, CoverFormat.Jxl, version));
            Assert.AreEqual(HttpStatusCode.OK, none.StatusCode);
            using var passed = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.OK, passed.StatusCode);
            Assert.IsFalse(Directory.EnumerateFiles(Path.Combine(root, "external"), "*", SearchOption.AllDirectories).Any());
        }

        [TestMethod]
        public void CoverPaths_StoredFormat_IsServedToBrowsersThatTakeIt_AndDerivedForTheOthers()
        {
            // One stored file answers when its format is taken; the older triple still resolves to the best taken one.
            Assert.AreEqual("jxl", CoverPaths.Serve(["jxl"], CoverFormats.Jxl));
            Assert.AreEqual("jxl", CoverPaths.Serve(["jpg", "webp", "jxl"], CoverFormats.Jxl | CoverFormats.WebP));
            Assert.AreEqual("webp", CoverPaths.Serve(["webp"], CoverFormats.WebP));
            Assert.AreEqual("jpg", CoverPaths.Serve(["webp", "jpg"], CoverFormats.Jxl));
            Assert.IsNull(CoverPaths.Serve(["jxl"], CoverFormats.None));
            Assert.IsNull(CoverPaths.Serve(["webp"], CoverFormats.Jxl));
            Assert.IsNull(CoverPaths.Serve([], CoverFormats.Jxl | CoverFormats.WebP));

            // What a browser that takes none of them gets: WebP when it names it, else JPEG.
            Assert.AreEqual("webp", CoverPaths.Derive(CoverFormats.WebP));
            Assert.AreEqual("webp", CoverPaths.Derive(CoverFormats.Jxl | CoverFormats.WebP));
            Assert.AreEqual("jpg", CoverPaths.Derive(CoverFormats.Jxl));
            Assert.AreEqual("jpg", CoverPaths.Derive(CoverFormats.None));

            // A width is made in the chosen format, then in what the tools can still make, never in a better one.
            CollectionAssert.AreEqual(new[] { "jxl", "webp", "jpg" }, CoverPaths.Extensions(CoverFormat.Jxl).ToArray());
            CollectionAssert.AreEqual(new[] { "webp", "jpg" }, CoverPaths.Extensions(CoverFormat.WebP).ToArray());

            // A written file counts only when its first bytes name its format.
            Assert.IsTrue(CoverPaths.IsFormat([0xFF, 0x0A, 1, 2], "jxl"));
            Assert.IsTrue(CoverPaths.IsFormat([0, 0, 0, 12, (byte)'J', (byte)'X', (byte)'L', (byte)' ', 0x0D], "jxl"));
            Assert.IsTrue(CoverPaths.IsFormat("RIFF\0\0\0\0WEBPVP8 "u8, "webp"));
            Assert.IsTrue(CoverPaths.IsFormat([0xFF, 0xD8, 0xFF, 0xE0], "jpg"));
            Assert.IsFalse(CoverPaths.IsFormat([0xFF, 0xD8, 0xFF, 0xE0], "webp"));
            Assert.IsFalse(CoverPaths.IsFormat("RIFF\0\0\0\0WAVEfmt "u8, "webp"));
            Assert.IsFalse(CoverPaths.IsFormat([], "jxl"));
        }

        [TestMethod]
        public void CoverStore_EffectiveFormat_IsJxlOnlyWhereCjxlIsThere_ElseWebP()
        {
            CoverStore Store(JxlEncoder encoder) => new(Options.Create(new MediaOptions()), null!, new MediaTranscoder(), encoder, Microsoft.Extensions.Logging.Abstractions.NullLogger<CoverStore>.Instance);
            Assert.AreEqual(CoverFormat.WebP, Store(new JxlEncoder()).EffectiveFormat(CoverFormat.Jxl));
            Assert.AreEqual(CoverFormat.Jxl, Store(new JxlEncoder { ExecutablePath = "cjxl" }).EffectiveFormat(CoverFormat.Jxl));
            Assert.AreEqual(CoverFormat.WebP, Store(new JxlEncoder { ExecutablePath = "cjxl" }).EffectiveFormat(CoverFormat.WebP));
            Assert.IsFalse(Store(new JxlEncoder()).CanScale);
        }

        [TestMethod]
        public async Task CoverBackfill_ConvertsOnlyWhatIsNotInTheChosenFormat_AndNeverRemovesBeforeTheNewFileExists()
        {
            // Tools that cannot run: the files are fakes, the job's decisions are what is checked. Without a cjxl that runs, the one format the widths are kept in is WebP.
            var missing = Path.Combine(Path.GetTempPath(), "jularr-no-tool-" + Guid.NewGuid().ToString("N"));
            await using var host = await CreateHostAsync(new FakeImages(), new Dictionary<string, string> { ["Media:FfmpegPath"] = missing, ["Media:CjxlPath"] = missing });
            var root = host.Services.GetRequiredService<IOptions<MediaOptions>>().Value.CoversPath;
            using var requested = await RequestMatrixAsync(host);
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            var folder = Path.Combine(root, workId.ToString());

            // New covers are recorded in the format they were made for, even when no tool could make the widths.
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FormatId\" = 2"));

            // Covers from before: the triple of formats, no recorded format.
            foreach (var name in new[] { "poster-250.webp", "poster-250.jpg", "poster-500.webp", "poster-500.jpg", "poster-250.jxl", "poster-500.jxl" })
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, name), [1, 2, 3]);
            }

            await host.ScalarAsync("UPDATE \"WorkCovers\" SET \"FormatId\" = NULL WHERE \"CoverKindId\" = 1");
            Assert.IsFalse((await ConvertAsync(host)).Success, "One pass takes the whole cover and nothing else is waiting.");

            // The poster's widths are already WebP: the other formats of them leave, the download stays, the cover is recorded.
            foreach (var name in new[] { "poster-250.webp", "poster-500.webp", "poster.png" })
            {
                Assert.IsTrue(File.Exists(Path.Combine(folder, name)), name);
            }

            foreach (var name in new[] { "poster-250.jxl", "poster-250.jpg", "poster-500.jxl", "poster-500.jpg" })
            {
                Assert.IsFalse(File.Exists(Path.Combine(folder, name)), name);
            }

            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FormatId\" IS NULL"));

            // A width in JPEG XL only, WebP chosen, and no tool that can make it: nothing is removed, the cover is recorded and not tried again until the choice changes.
            File.Delete(Path.Combine(folder, "poster-250.webp"));
            await File.WriteAllBytesAsync(Path.Combine(folder, "poster-250.jxl"), [1, 2, 3]);
            await host.ScalarAsync("UPDATE \"WorkCovers\" SET \"FormatId\" = 1 WHERE \"CoverKindId\" = 1");
            await ConvertAsync(host);
            Assert.IsTrue(File.Exists(Path.Combine(folder, "poster-250.jxl")), "The old width stays when the new one could not be written.");
            Assert.IsTrue(File.Exists(Path.Combine(folder, "poster.png")));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FormatId\" = 2"));
            await ConvertAsync(host);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FormatId\" = 2"));

            // The sweep knows every extension a width may have and still removes what no cover refers to.
            var stale = Path.Combine(folder, "unit-77-250.jxl");
            await File.WriteAllBytesAsync(stale, [1]);
            File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-1));
            File.SetLastWriteTimeUtc(Path.Combine(folder, "poster-250.jxl"), DateTime.UtcNow.AddDays(-1));
            await RunAsync(host, scope => scope.ServiceProvider.GetRequiredService<CleanCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default));
            Assert.IsFalse(File.Exists(stale));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "poster-250.jxl")));
        }

        [TestMethod]
        public async Task CoverBackfill_WithoutFfmpeg_ChangesNothing_AndIsAnOwnerVisibleJob()
        {
            await using var host = await CreateHostAsync(new FakeImages(), new Dictionary<string, string> { ["Media:FfmpegPath"] = "" });
            using var requested = await RequestMatrixAsync(host);
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            await host.ScalarAsync("UPDATE \"WorkCovers\" SET \"FormatId\" = NULL");
            Assert.IsFalse((await ConvertAsync(host)).Success);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkCovers\" WHERE \"FormatId\" IS NULL"));

            // The job is listed and may be run on request, paused while Jularr is used, like the other heavy ones.
            var job = WorkerJobs.Definition("coverBackfill");
            Assert.IsTrue(job.CanRunNow && job.CanPauseWhileUsed && job.PausesWhileUsedByDefault);
        }

        private static async Task<Jularr.Backend.Data.Common.UpdateResult> ConvertAsync(Host host)
        {
            await using var scope = host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ConvertCoversV1>().ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new CoverParametersV1(), default);
        }

        [TestMethod]
        public void CoverPaths_NamesAndWidths_FollowOneRule()
        {
            Assert.AreEqual("/api/v1/covers/5/unit-9?v=ab", CoverPaths.Url(5, Jularr.Backend.Data.Enums.Media.CoverKind.UnitImage, 9, "ab"));
            Assert.AreEqual("/api/v1/covers/5/poster-500?v=ab12", CoverPaths.Sized("/api/v1/covers/5/poster?v=ab12", 342));
            Assert.AreEqual("/api/v1/covers/external?u=https%3A%2F%2Fimage.tmdb.org%2Fx.jpg&w=500", CoverPaths.Sized("https://image.tmdb.org/x.jpg", 342));
            Assert.AreEqual("/api/v1/covers/external?u=https%3A%2F%2Fartworks.thetvdb.com%2Fbanners%2Fposters%2F1-1.jpg&w=500", CoverPaths.Sized("https://artworks.thetvdb.com/banners/posters/1-1.jpg", 342));
            Assert.AreEqual("https://notthetvdb.com/x.jpg", CoverPaths.Sized("https://notthetvdb.com/x.jpg", 342));
            Assert.AreEqual("https://i.ytimg.com/vi/a/hqdefault.jpg", CoverPaths.Sized("https://i.ytimg.com/vi/a/hqdefault.jpg", 480));
            Assert.AreEqual("/api/v1/covers/5/backdrop-1280?v=ab12", CoverPaths.Sized("/api/v1/covers/5/backdrop?v=ab12", 1280));
            Assert.AreEqual("/api/v1/covers/5/unit-9?v=ab12", CoverPaths.Sized("/api/v1/covers/5/unit-9?v=ab12", 400));
                        Assert.IsFalse(CoverPaths.TryParse("poster-999", out _, out _, out _));
            Assert.IsFalse(CoverPaths.TryParse("../poster", out _, out _, out _));
            Assert.IsTrue(CoverPaths.TryParse("unit-12-250", out var kind, out var unit, out var width));
            Assert.AreEqual((Jularr.Backend.Data.Enums.Media.CoverKind.UnitImage, 12L, 250), (kind, unit, width));
        }

        [TestMethod]
        public void CoverClient_Signatures_AreRecognizedByTheirBytes()
        {
            Assert.AreEqual("image/png", CoverClient.Recognize(FakeImages.Png));
            Assert.AreEqual("image/jpeg", CoverClient.Recognize([.. new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, .. new byte[40]]));
            Assert.IsNull(CoverClient.Recognize(Encoding.ASCII.GetBytes("<html><body>not an image at all, only text here</body></html>")));
        }

        private static async Task RunAsync(Host host, Func<IServiceScope, Task> action)
        {
            await using var scope = host.Services.CreateAsyncScope();
            await action(scope);
        }

        // The catalog title is a Work already; the normal request imports its details (poster, backdrop) into it.
        private static async Task<HttpResponseMessage> RequestMatrixAsync(Host host)
        {
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (1, 'The Matrix', 1999, 'tmdb_movie');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'tmdb_movie', '603' FROM "Works";
                """);
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            return await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/requests", new CreateRequestDataV1(1));
        }

        private static async Task<Host> CreateHostAsync(FakeImages images,IReadOnlyDictionary<string, string>? settings = null)
        {
            var tmdb = new FakeTmdb();
            var host = await Host.CreateAsync(library: true, settings: settings, services: services =>
            {
                services.AddHttpClient<TmdbClient>().ConfigurePrimaryHttpMessageHandler(() => tmdb);
                services.AddHttpClient<CoverClient>().ConfigurePrimaryHttpMessageHandler(() => images);
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            var provider = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1(Token));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            return host;
        }

        // The provider's image server: any address answers with a small PNG, a changed one with other bytes.
        private sealed class FakeImages : HttpMessageHandler
        {
            public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];
            public List<Uri> Requests { get; } = [];
            public bool Changed { get; set; }
            public bool Failing { get; set; }
            public byte[] Payload { get; init; } = Png;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request.RequestUri!);
                if (Failing) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                var bytes = Changed ? [.. Payload, 1, 2, 3] : Payload;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } } });
            }
        }

        private sealed class FakeTmdb : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.Headers.Authorization?.Parameter != Token) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
                var body = request.RequestUri!.AbsolutePath == "/3/movie/603"
                    ? """{"id":603,"title":"The Matrix","original_title":"The Matrix","release_date":"1999-03-31","overview":"A hacker learns the truth.","poster_path":"/poster.png","backdrop_path":"/backdrop.png","external_ids":{"imdb_id":"tt0133093"}}"""
                    : null;
                return Task.FromResult(body is null
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
