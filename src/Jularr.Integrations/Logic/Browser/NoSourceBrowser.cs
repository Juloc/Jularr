using Jularr.Integrations.Data.Browser;

namespace Jularr.Integrations.Logic.Browser
{
    // The browser a source gets when it must not leave the host directly (a source that chose VPN): none. The source keeps to its plain requests,
    // which go through the tunnel, and a check only the browser could pass goes to a person.
    internal sealed class NoSourceBrowser : ISourceBrowser
    {
        public bool IsAvailable => false;
        public SourceBrowserStatus Status { get; } = new(null, null, "", false, null, null, null, null, null, 0);
        public IReadOnlyList<SourceBrowserEvent> Events => [];
        public Task<string?> ReadPageAsync(Uri uri, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<BrowserPage?> ReadPagesAsync(IReadOnlyList<Uri> addresses, CancellationToken ct) => Task.FromResult<BrowserPage?>(null);
        public Task SaveFileAsync(Uri file, string destination, long? maximumBytes, Func<long, IDisposable>? reserveWrite, CancellationToken ct, Func<long, long?, Task>? progress = null) =>
            throw new SourceBrowserException("No browser for a source behind a VPN.");
        public Task<SourceBrowserStatus> StartAsync(CancellationToken ct) => Task.FromResult(Status);
        public Task StopAsync() => Task.CompletedTask;
        public Task ResetAsync() => Task.CompletedTask;
    }
}
