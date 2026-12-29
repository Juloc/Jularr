using System.Globalization;
using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>How words are put in order for a person: by their language, not by the culture of the server.</summary>
internal static class PersonOrder
{
    public static StringComparer Of(TextSet texts) => CultureInfo.GetCultureInfo(texts.Language).CompareInfo.GetStringComparer(CompareOptions.IgnoreCase);
}
