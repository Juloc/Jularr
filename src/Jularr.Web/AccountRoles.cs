namespace Jularr.Web;

/// <summary>The role mapping between Jularr's account roles and base's person roles, both directions in one place (the people import and the person-changed hook use it).</summary>
public static class AccountRoles
{
    /// <summary>Jularr's role key to base's: owner to admin, user to member, media_manager to media_manager; null for a key Jularr does not know.</summary>
    public static string? ToBase(string? jularrRole) => jularrRole switch
    {
        "owner" => Base.Accounts.Roles.Admin,
        "user" => "member",
        "media_manager" => JularrWebHost.MediaManagerRole,
        _ => null,
    };

    /// <summary>The backend's role type to base's role key.</summary>
    public static string ToBase(Jularr.Backend.Data.Enums.Account.AccountRoleType role) => role switch
    {
        Jularr.Backend.Data.Enums.Account.AccountRoleType.Owner => Base.Accounts.Roles.Admin,
        Jularr.Backend.Data.Enums.Account.AccountRoleType.MediaManager => JularrWebHost.MediaManagerRole,
        _ => "member",
    };

    /// <summary>Base's role key to Jularr's, the reverse of <see cref="ToBase"/>; null for a role Jularr does not know.</summary>
    public static string? FromBase(string? baseRole) => baseRole switch
    {
        Base.Accounts.Roles.Admin => "owner",
        "member" => "user",
        JularrWebHost.MediaManagerRole => "media_manager",
        _ => null,
    };

    /// <summary>Base's role key as the backend's role type; null for a role Jularr does not know.</summary>
    public static Jularr.Backend.Data.Enums.Account.AccountRoleType? TypeFromBase(string? baseRole) => FromBase(baseRole) switch
    {
        "owner" => Jularr.Backend.Data.Enums.Account.AccountRoleType.Owner,
        "user" => Jularr.Backend.Data.Enums.Account.AccountRoleType.User,
        "media_manager" => Jularr.Backend.Data.Enums.Account.AccountRoleType.MediaManager,
        _ => null,
    };
}
