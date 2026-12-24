namespace Jularr.Web;

/// <summary>An account of the old host that has no base person yet. <see cref="PasswordHash"/> is null when the account has no password row.</summary>
public sealed record PendingAccount(long Id, string Username, string RoleKey, bool IsEnabled, string? PasswordHash, DateTime CreatedAt);
