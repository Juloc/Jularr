using System.Net;
using System.Net.Http.Headers;
using Jularr.Integrations.Data.Common;
using Jularr.Integrations.Logic.Common;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // A direct download that stops part-way continues at the bytes it kept, only while the source proves it is the same file.
    [TestClass]
    public sealed class DirectDownloadResumeTests
    {
        private static readonly Uri Address = new("https://files.example.test/book.epub");
        private static readonly byte[] Book = [.. Enumerable.Range(0, 100_000).Select(index => (byte)(index % 251))];

        [TestMethod]
        public async Task Interrupted_AtSixtyPercent_ContinuesWithTheRestAndNoByteTwice()
        {
            using var directory = new TemporaryDirectory();
            var part = Path.Combine(directory.Path, "book.epub.part");
            var source = new Source(Book, "\"v1\"") { BreakAfter = 60_000 };
            using var http = new HttpClient(source);

            var stopped = await Assert.ThrowsExactlyAsync<DirectDownloadException>(() => DownloadAsync(http, part));
            Assert.AreEqual(DirectDownloadFailure.TimedOut, stopped.Failure);
            Assert.AreEqual(60_000, new FileInfo(part).Length);
            Assert.IsTrue(DirectDownload.CanResume(part));

            source.BreakAfter = null;
            var reported = new List<(long Done, long? Size)>();
            await DownloadAsync(http, part, (done, size) => { reported.Add((done, size)); return Task.CompletedTask; });

            CollectionAssert.AreEqual(Book, File.ReadAllBytes(part));
            Assert.IsFalse(File.Exists(part + ".resume"));
            Assert.AreEqual("bytes=60000-", source.Ranges[^1]);
            Assert.AreEqual("\"v1\"", source.IfRanges[^1]);
            Assert.AreEqual((60_000L, (long?)Book.Length), reported[0]);
            Assert.AreEqual(((long)Book.Length, (long?)Book.Length), reported[^1]);
        }

        [TestMethod]
        public async Task AChangedFile_StartsOver_AndTheOldBytesDoNotStayInFront()
        {
            using var directory = new TemporaryDirectory();
            var part = Path.Combine(directory.Path, "book.epub.part");
            var source = new Source(Book, "\"v1\"") { BreakAfter = 60_000 };
            using var http = new HttpClient(source);
            await Assert.ThrowsExactlyAsync<DirectDownloadException>(() => DownloadAsync(http, part));

            // The source now holds another file: If-Range no longer matches, so it answers 200 with all of it.
            var changed = Book.Select(value => (byte)(value ^ 0x5A)).ToArray();
            source.Replace(changed, "\"v2\"");
            source.BreakAfter = null;
            await DownloadAsync(http, part);

            CollectionAssert.AreEqual(changed, File.ReadAllBytes(part));
            Assert.IsFalse(File.Exists(part + ".resume"));
        }

        [TestMethod]
        [DataRow("416")]
        [DataRow("wrong-range")]
        public async Task ARefusedOrWrongRange_StartsOverOnce(string answer)
        {
            using var directory = new TemporaryDirectory();
            var part = Path.Combine(directory.Path, "book.epub.part");
            var source = new Source(Book, "\"v1\"") { BreakAfter = 60_000 };
            using var http = new HttpClient(source);
            await Assert.ThrowsExactlyAsync<DirectDownloadException>(() => DownloadAsync(http, part));

            source.BreakAfter = null;
            source.RangeAnswer = answer;
            await DownloadAsync(http, part);

            CollectionAssert.AreEqual(Book, File.ReadAllBytes(part));
            Assert.AreEqual(3, source.Requests, "the stopped attempt, the refused range and one full download");
            Assert.IsNull(source.Ranges[^1]);
        }

        [TestMethod]
        public async Task ASourceWithoutValidator_LeavesNoNote_SoThePartStartsOver()
        {
            using var directory = new TemporaryDirectory();
            var part = Path.Combine(directory.Path, "book.epub.part");
            var source = new Source(Book, null) { BreakAfter = 60_000 };
            using var http = new HttpClient(source);
            await Assert.ThrowsExactlyAsync<DirectDownloadException>(() => DownloadAsync(http, part));

            // A file without a note is never overwritten here; the worker removes such a leftover before the next attempt.
            Assert.IsFalse(DirectDownload.CanResume(part));
            source.BreakAfter = null;
            await Assert.ThrowsExactlyAsync<IOException>(() => DownloadAsync(http, part));
            Assert.AreEqual(60_000, new FileInfo(part).Length);
            DirectDownload.Discard(part);
            await DownloadAsync(http, part);

            CollectionAssert.AreEqual(Book, File.ReadAllBytes(part));
            Assert.IsNull(source.Ranges[^1]);
        }

        [TestMethod]
        public async Task ASignedLinkThatChanged_ContinuesUnderTheSameIdentity_ButNotUnderAnother()
        {
            using var directory = new TemporaryDirectory();
            var part = Path.Combine(directory.Path, "book.epub.part");
            var source = new Source(Book, "\"v1\"") { BreakAfter = 60_000 };
            using var http = new HttpClient(source);
            await Assert.ThrowsExactlyAsync<DirectDownloadException>(() =>
                DirectDownload.DownloadAsync(http, new Uri(Address, "?sig=one"), null, part, new NoSourceGateResolver(), null, Reserve, CancellationToken.None, identity: "book:1"));

            source.BreakAfter = null;
            await DirectDownload.DownloadAsync(http, new Uri(Address, "?sig=two"), null, part, new NoSourceGateResolver(), null, Reserve, CancellationToken.None, identity: "book:1");
            Assert.AreEqual("bytes=60000-", source.Ranges[^1]);
            CollectionAssert.AreEqual(Book, File.ReadAllBytes(part));

            source.BreakAfter = 60_000;
            DirectDownload.Discard(part);
            await Assert.ThrowsExactlyAsync<DirectDownloadException>(() =>
                DirectDownload.DownloadAsync(http, Address, null, part, new NoSourceGateResolver(), null, Reserve, CancellationToken.None, identity: "book:1"));
            source.BreakAfter = null;
            await DirectDownload.DownloadAsync(http, Address, null, part, new NoSourceGateResolver(), null, Reserve, CancellationToken.None, identity: "book:2");
            Assert.IsNull(source.Ranges[^1]);
            CollectionAssert.AreEqual(Book, File.ReadAllBytes(part));
        }

        [TestMethod]
        [DataRow(60_000L, 99_999L, 100_000L, true)]
        [DataRow(59_999L, 99_999L, 100_000L, false)]
        [DataRow(60_000L, 99_999L, 100_001L, false)]
        [DataRow(60_000L, 80_000L, 100_000L, false)]
        public void Continues_OnlyAtTheKeptBytesAndToTheEndOfTheSameFile(long from, long to, long length, bool continues)
        {
            Assert.AreEqual(continues, DirectDownload.Continues(new ContentRangeHeaderValue(from, to, length), 60_000, 100_000));
        }

        private static Task DownloadAsync(HttpClient http, string part, Func<long, long?, Task>? progress = null) =>
            DirectDownload.DownloadAsync(http, Address, null, part, new NoSourceGateResolver(), null, Reserve, CancellationToken.None, progress);

        private static IDisposable Reserve(long bytes) => new Nothing();

        private sealed class Nothing : IDisposable
        {
            public void Dispose()
            {
            }
        }

        // A file server that honours Range and If-Range like a real one and can stop sending part-way.
        private sealed class Source(byte[] content, string? etag) : HttpMessageHandler
        {
            private byte[] _content = content;
            private string? _etag = etag;

            public long? BreakAfter { get; set; }
            public string? RangeAnswer { get; set; }
            public int Requests { get; private set; }
            public List<string?> Ranges { get; } = [];
            public List<string?> IfRanges { get; } = [];

            public void Replace(byte[] content, string etag)
            {
                _content = content;
                _etag = etag;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests++;
                var range = request.Headers.Range;
                var ifRange = request.Headers.TryGetValues("If-Range", out var values) ? values.Single() : null;
                Ranges.Add(range?.ToString());
                IfRanges.Add(ifRange);

                var start = 0L;
                var status = HttpStatusCode.OK;
                if (range?.Ranges.Single().From is { } from && (ifRange is null || ifRange == _etag))
                {
                    if (RangeAnswer == "416")
                    {
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
                    }

                    start = RangeAnswer == "wrong-range" ? from - 1 : from;
                    status = HttpStatusCode.PartialContent;
                }

                var body = _content[(int)start..];
                var response = new HttpResponseMessage(status)
                {
                    Content = new StreamContent(new Breaking(body, BreakAfter is { } stop ? Math.Max(0, stop - start) : null))
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/epub+zip");
                response.Content.Headers.ContentLength = body.Length;
                response.Headers.AcceptRanges.Add("bytes");
                if (_etag is not null) response.Headers.ETag = new EntityTagHeaderValue(_etag);
                if (status == HttpStatusCode.PartialContent)
                {
                    response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, _content.Length - 1, _content.Length);
                }

                return Task.FromResult(response);
            }
        }

        // A body whose connection ends after a number of bytes, as when a network drops.
        private sealed class Breaking(byte[] body, long? breakAfter) : MemoryStream(body)
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (breakAfter is { } stop && Position >= stop)
                {
                    throw new HttpIOException(HttpRequestError.ResponseEnded, "The connection ended.");
                }

                var allowed = breakAfter is { } limit ? (int)Math.Min(buffer.Length, limit - Position) : buffer.Length;
                return await base.ReadAsync(buffer[..allowed], cancellationToken);
            }
        }
    }
}
