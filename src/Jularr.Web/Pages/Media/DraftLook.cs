using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>DRAFT, never released: the styles of the looks chosen on Discover for a started title, the keys of the banner and the sign of what is there. Goes when they are chosen.</summary>
public sealed class DraftLook(char started, char keys, char sign) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("banner.css");
        h.Use("draft-started.css");
        h.Use("draft-started-" + started + ".css");
        h.Use("draft-keys-" + keys + ".css");
        if (sign == 'a') h.Use("draft-sign.css");
    }
}
