namespace Jularr.Shared;

/// <summary>
/// What the old host and the base host (Jularr.Web) must agree on, once: base's app id (it names the session cookie) and the schema of base's tables in Jularr's database.
/// The file is compiled into both projects (a linked source file), so neither references the other.
/// </summary>
internal static class BaseHostIdentity
{
    public const string AppId = "jularr";

    public const string Schema = "base";

    /// <summary>Base's folder under the data folder; its secret key lives there.</summary>
    public const string DataFolder = "base";
}
