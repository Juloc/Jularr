namespace Jularr.Integrations.Logic.Common
{
    // Whether this process may reach other machines at all. Closed for the whole process by the preview (JULARR_PREVIEW): what opens a connection or starts a
    // program by itself, without the registered HTTP clients, asks here first. The registered clients are closed one level above (PreviewMode).
    internal static class OutsideCalls
    {
        private static volatile bool _closed;

        public static bool IsClosed => _closed;

        public static void Close() => _closed = true;

        // Only for a test that closed it.
        internal static void Open() => _closed = false;

        public static void ThrowIfClosed()
        {
            if (_closed) throw new HttpRequestException("This is a preview: it reaches no other machine.");
        }
    }
}
