using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>The words of a backend error code (<c>storage_unavailable</c> is <c>logs.error.storage-unavailable</c>), the same ones on every page that says why something failed.</summary>
internal static class ErrorWords
{
    /// <summary>The key of the text that says this error, or null when there are no words for it.</summary>
    public static string? Key(TextSet texts, string error)
    {
        var key = "logs.error." + error.ToLowerInvariant().Replace('_', '-');
        return texts.Has(key) ? key : null;
    }
}
