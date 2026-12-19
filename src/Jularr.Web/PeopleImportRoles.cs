namespace Jularr.Web;

/// <summary>The logic of the role mapping of the people import: Jularr's role key of an account to the role key of its base person.</summary>
public static class PeopleImportRoles
{
    /// <summary>owner to admin, user to member, media_manager to media_manager; null for a key Jularr does not know.</summary>
    public static string? Map(string? jularrRole) => jularrRole switch
    {
        "owner" => Base.Accounts.Roles.Admin,
        "user" => "member",
        "media_manager" => JularrWebHost.MediaManagerRole,
        _ => null,
    };
}
