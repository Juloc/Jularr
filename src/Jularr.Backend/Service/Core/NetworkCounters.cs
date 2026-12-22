using System.Globalization;

namespace Jularr.Backend.Service.Core
{
    // The host's network traffic from /proc/net/dev (Linux): every interface but loopback, bytes received plus sent. Pure parts so the arithmetic is tested; null where the host does not tell.
    internal static class NetworkCounters
    {
        private const string Path = "/proc/net/dev";

        public static long? ReadTotal()
        {
            try
            {
                return OperatingSystem.IsLinux() && File.Exists(Path) ? ParseTotal(File.ReadAllText(Path)) : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        // Lines are "name: rxBytes rxPackets ... (8 receive fields) txBytes ..."; the two header lines have no colon-name pair of numbers and are skipped. Null without a single interface.
        public static long? ParseTotal(string text)
        {
            long? total = null;
            foreach (var line in text.Split('\n'))
            {
                var colon = line.IndexOf(':');
                if (colon < 0) continue;
                var name = line[..colon].Trim();
                if (name.Length == 0 || name == "lo") continue;
                var fields = line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 9 || !long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var received) || !long.TryParse(fields[8], NumberStyles.None, CultureInfo.InvariantCulture, out var sent)) continue;
                total = (total ?? 0) + received + sent;
            }

            return total;
        }

        // Bytes per second between two readings; null for the first reading, a counter that went back (an interface came or went) and no time passed.
        public static long? Rate(long? previous, long? current, TimeSpan elapsed) =>
            previous is { } before && current is { } now && now >= before && elapsed > TimeSpan.Zero ? (long)Math.Round((now - before) / elapsed.TotalSeconds) : null;
    }
}
