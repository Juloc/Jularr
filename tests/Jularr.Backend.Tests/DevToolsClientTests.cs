using System.Net;
using System.Net.WebSockets;
using System.Text;
using Jularr.Integrations.Data.Browser;
using Jularr.Integrations.Logic.Browser;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // A dead DevTools connection fails as a browser error and is replaced; no real browser is needed.
    [TestClass]
    public sealed class DevToolsClientTests
    {
        [TestMethod]
        public async Task Send_AfterTheServerAbortedTheConnection_ThrowsABrowserError()
        {
            await using var server = new FakeDevTools(answerCommands: 0);
            await using var client = new DevToolsClient();
            await client.ConnectAsync(server.SocketUrl, CancellationToken.None);
            Assert.IsTrue(client.IsOpen);

            await WaitUntilAsync(() => !client.IsOpen);

            Assert.IsFalse(client.IsOpen);
            await Assert.ThrowsExactlyAsync<SourceBrowserException>(() => client.SendAsync("Page.enable", null, CancellationToken.None));
        }

        [TestMethod]
        public async Task Source_ConnectsAgain_AfterTheConnectionWasAborted()
        {
            using var folder = new TemporaryDirectory();
            await using var server = new FakeDevTools(answerCommands: 2, holdOpen: true);
            await using var source = new SourceBrowser(new BrowserOptions { RemoteAddress = server.Address, ProfilePath = folder.Path, AllowPrivateAddressesForTests = true });

            Assert.IsTrue((await source.StartAsync(CancellationToken.None)).IsRunning);
            Assert.AreEqual(1, server.Connections);

            server.DropConnections();
            await WaitUntilAsync(() => !source.Status.IsRunning);
            Assert.IsFalse(source.Status.IsRunning);

            Assert.IsTrue((await source.StartAsync(CancellationToken.None)).IsRunning);
            Assert.AreEqual(2, server.Connections);
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (var look = 0; look < 100 && !condition(); look++)
            {
                await Task.Delay(50);
            }
        }

        // Lists one page, answers a number of commands on each connection and then aborts it.
        private sealed class FakeDevTools : IAsyncDisposable
        {
            private readonly HttpListener _listener = new();
            private readonly int _answerCommands;
            private readonly CancellationTokenSource _stop = new();
            private readonly Task _loop;
            private readonly bool _holdOpen;
            private TaskCompletionSource _drop = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _connections;

            public FakeDevTools(int answerCommands, bool holdOpen = false)
            {
                _holdOpen = holdOpen;
                _answerCommands = answerCommands;
                using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                var port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
                Address = $"http://127.0.0.1:{port}";
                _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                _listener.Start();
                _loop = Task.Run(LoopAsync);
            }

            // Ends the connections open now; a connection made later is held until the next call.
            public void DropConnections() => Interlocked.Exchange(ref _drop, new(TaskCreationOptions.RunContinuationsAsynchronously)).SetResult();

            public string Address { get; }
            public string SocketUrl => $"ws://{new Uri(Address).Authority}/devtools/page/1";
            public int Connections => Volatile.Read(ref _connections);

            private async Task LoopAsync()
            {
                while (!_stop.IsCancellationRequested)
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

                    if (context.Request.IsWebSocketRequest)
                    {
                        _ = Task.Run(() => ServeAsync(context));
                        continue;
                    }

                    var body = Encoding.UTF8.GetBytes($"[{{\"type\":\"page\",\"webSocketDebuggerUrl\":\"{SocketUrl}\"}}]");
                    context.Response.ContentType = "application/json";
                    await context.Response.OutputStream.WriteAsync(body);
                    context.Response.Close();
                }
            }

            private async Task ServeAsync(HttpListenerContext context)
            {
                var accepted = await context.AcceptWebSocketAsync(null);
                var socket = accepted.WebSocket;
                var drop = Volatile.Read(ref _drop);
                Interlocked.Increment(ref _connections);
                var buffer = new byte[16 * 1024];
                try
                {
                    for (var answered = 0; answered < _answerCommands; answered++)
                    {
                        var received = await socket.ReceiveAsync(buffer, _stop.Token);
                        var text = Encoding.UTF8.GetString(buffer, 0, received.Count);
                        var id = System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("id").GetInt32();
                        await socket.SendAsync(Encoding.UTF8.GetBytes($"{{\"id\":{id},\"result\":{{}}}}"), WebSocketMessageType.Text, true, _stop.Token);
                    }

                    if (_holdOpen)
                    {
                        await drop.Task.WaitAsync(_stop.Token);
                    }
                }
                catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
                {
                    // The test ends.
                }
                finally
                {
                    socket.Abort();
                    context.Response.Abort();
                }
            }

            public async ValueTask DisposeAsync()
            {
                await _stop.CancelAsync();
                _listener.Close();
                await _loop;
            }
        }
    }
}
