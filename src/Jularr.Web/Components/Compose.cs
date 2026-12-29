using Base.Ui;

namespace Jularr.Web;

internal delegate void WriteInto(ref Html h);

/// <summary>A part made of what one row or line writes at once (a text with sizes and speeds in the person's language, which only the writer knows): it adds no markup of its own.</summary>
internal sealed class Compose(WriteInto write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}
