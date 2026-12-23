using Jularr.Web.Pages;

namespace Jularr.Web;

/// <summary>
/// What the program that serves these pages tells them about pages that are not served here: with an area switched off, a link into it leads to the old host's
/// page of the same thing instead. On its own this host serves everything, the default.
/// </summary>
public sealed record HostedPages
{
    /// <summary>Whether the new page of a title is served.</summary>
    public bool Title { get; init; } = true;

    /// <summary>Whether the new administration is served.</summary>
    public bool Admin { get; init; } = true;

    public string TitleAddress(long workId) => (Title ? TitlePage.Path : "/Details/") + workId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string WorkAddress(long workId) => (Admin ? WorkPage.Path : "/Admin/Works/") + workId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
