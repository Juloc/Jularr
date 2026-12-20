namespace Jularr.Integrations.Data.Browser
{
    // Where the browser's connections leave the host. A route that requires a VPN reaches the target only through a verified tunnel, by host name, and
    // fails when there is none; it never falls back to a direct connection.
    internal interface IBrowserRoute
    {
        // Asked for every connection: a failure counts as "required" for the caller that cannot ask (the connection is refused).
        Task<bool> RequiresVpnAsync(CancellationToken ct);

        // Rises whenever the choice or the tunnel changes. A connection that decided "direct" compares it right before it dials, and is refused when it moved: a switch is honoured at once.
        long Epoch => 0;

        // Only when a VPN is required. The stream's disposal ends the connection and the hold on the tunnel.
        Task<Stream> ConnectAsync(string host, int port, CancellationToken ct);
    }

    // A real browser reads what a plain request cannot: a page behind a browser check and the file it names.
    internal interface ISourceBrowser
    {
        // False when no browser binary is configured or found; the source then keeps its own way.
        bool IsAvailable { get; }

        // What the browser is and what it did last, so an administrator can see and steer it.
        SourceBrowserStatus Status { get; }
        IReadOnlyList<SourceBrowserEvent> Events { get; }

        // The rendered page, or null when the browser cannot answer it.
        Task<string?> ReadPageAsync(Uri uri, CancellationToken ct);

        // Several addresses at the same time; the first that answers wins.
        Task<BrowserPage?> ReadPagesAsync(IReadOnlyList<Uri> addresses, CancellationToken ct);

        // The file is written to the destination; the limit and the write reservation are the caller's rules. The bytes the browser has so far are
        // reported while it downloads; a download that does not start or stops growing fails instead of holding the browser.
        Task SaveFileAsync(Uri file, string destination, long? maximumBytes, Func<long, IDisposable>? reserveWrite, CancellationToken ct, Func<long, long?, Task>? progress = null);

        // The browser starts, stops and begins again as a new client.
        Task<SourceBrowserStatus> StartAsync(CancellationToken ct);
        Task StopAsync();
        Task ResetAsync();

        // When the source of this address may be asked again after it refused: in the future while it waits, in the past once the wait is over,
        // null once it answered. Without an address the latest of all sources counts.
        DateTimeOffset? RetryAt(Uri? address = null) => null;

        // The source refused a plain request (429): it waits like after a refusal of the browser, or as long as it asked.
        void Refused(Uri address, TimeSpan? retryAfter) { }
    }

    internal sealed class SourceBrowserException : Exception
    {
        public SourceBrowserException(string message, Exception? innerException = null) : base(message, innerException)
        {
        }
    }

    // What the browser is and what it did last.
    internal sealed class SourceBrowserStatus
    {
        public SourceBrowserStatus(string? path, string? remoteAddress, string profilePath, bool isRunning, string? version, string? lastUrl, string? lastOutcome, string? lastError, DateTime? lastAttemptAt, int eventCount, string? display = null, DateTime? nextTryAt = null)
        {
            NextTryAt = nextTryAt;
            Path = path;
            RemoteAddress = remoteAddress;
            ProfilePath = profilePath;
            IsRunning = isRunning;
            Version = version;
            LastUrl = lastUrl;
            LastOutcome = lastOutcome;
            LastError = lastError;
            LastAttemptAt = lastAttemptAt;
            EventCount = eventCount;
            Display = display;
        }

        public string? Path { get; }
        public string? RemoteAddress { get; }
        public string ProfilePath { get; }
        public bool IsRunning { get; }
        public string? Version { get; }
        public string? LastUrl { get; }
        public string? LastOutcome { get; }
        public string? LastError { get; }
        public DateTime? LastAttemptAt { get; }
        public int EventCount { get; }

        // How the running browser draws its pages: "virtual" on Xvfb, "headless" without a display, null on a display of the host's own.
        public string? Display { get; }

        // While a source that refused the browser waits: when it is asked again.
        public DateTime? NextTryAt { get; }
    }

    // One thing the browser did.
    internal sealed class SourceBrowserEvent
    {
        public SourceBrowserEvent(DateTime at, string kind, string message)
        {
            At = at;
            Kind = kind;
            Message = message;
        }

        public DateTime At { get; }
        public string Kind { get; }
        public string Message { get; }
    }

    // One address that the browser read.
    internal sealed class BrowserPage
    {
        public BrowserPage(Uri address, string html)
        {
            Address = address;
            Html = html;
        }

        public Uri Address { get; }
        public string Html { get; }
    }
}
