namespace Jularr.Web;

/// <summary>The programs of the player and the reader, which the old host's build makes (Vite; docs/DECISIONS.md, 14 Dec 2026). The host that has them says where they lie; a host without them has no such service, and the page says that nothing can play here.</summary>
public interface IClientFiles
{
    /// <summary>The address of a built program, named as its source is ("Modules/Player/video.entry.ts").</summary>
    string Url(string entry);

    /// <summary>The addresses of the style sheets a program brings along (the paper of a book).</summary>
    IReadOnlyList<string> Styles(string entry);
}
