namespace Jularr.Backend.Logic.Security
{
    // A stored key or password goes only to the server it was typed for. Another path on that server is the same server.
    public static class StoredSecretRule
    {
        // An HTTP address: scheme, host and port.
        public static bool SameServer(string? url, string? storedUrl) =>
            string.Equals((url ?? "").TrimEnd('/'), (storedUrl ?? "").TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
            || Uri.TryCreate(url, UriKind.Absolute, out var a) && Uri.TryCreate(storedUrl, UriKind.Absolute, out var b)
                && a.Scheme == b.Scheme && a.Port == b.Port && string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase);

        // A news server: host, port and SSL; no port means the usual one.
        public static bool SameNewsServer(string? host, int? port, bool? useSsl, string? storedHost, int? storedPort, bool? storedUseSsl) =>
            string.Equals(host, storedHost, StringComparison.OrdinalIgnoreCase) && useSsl == storedUseSsl
            && (port ?? (useSsl == true ? 563 : 119)) == (storedPort ?? (storedUseSsl == true ? 563 : 119));

        // An SMB share: host, user and domain.
        public static bool SameShareAccount(string? host, string? user, string? domain, string? storedHost, string? storedUser, string? storedDomain) =>
            string.Equals(host, storedHost, StringComparison.OrdinalIgnoreCase) && (user ?? "") == (storedUser ?? "") && (domain ?? "") == (storedDomain ?? "");
    }
}
