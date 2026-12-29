using Jularr.Frontend.Framework;
using Jularr.Web;

namespace Jularr.Frontend.OneProgram;

// The built programs of the player and the reader, for the new pages.
public sealed class ClientFiles(FrontendAssets assets) : IClientFiles
{
    public string Url(string entry) => assets.ScriptUrl(entry);
    public IReadOnlyList<string> Styles(string entry) => assets.StyleUrls(entry);
}
