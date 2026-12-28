using Jularr.Web;

namespace Jularr.Web.Tests;

/// <summary>The menu of the host: every place stands once (a merge once kept two "Works" and two "Library" places).</summary>
public sealed class MenuPlacesTests
{
    [Fact]
    public void EveryPlaceStandsOnce()
    {
        var paths = JularrWebHost.Options.Places.Select(place => place.Path).ToList();
        Assert.Equal(paths.Count, paths.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryPageOfMediaHasTheSameMediaUnderIt()
    {
        var places = JularrWebHost.Options.Places;
        string[] Under(string head) => [.. places.Where(p => p.Under == head).Select(p => p.Path[head.Length..])];
        Assert.Equal(["/alles", "/filme", "/serien", "/anime", "/manga", "/lightnovels", "/buecher", "/musik", "/spiele"], Under("/discover"));
        Assert.Equal(Under("/discover"), Under("/library"));
        foreach (var page in new[] { "/favorites", "/calendar", "/requests", "/statistics" }) Assert.Equal(Under("/discover"), Under(page));
        // a phone's bar: the first four, the rest behind "More"
        Assert.Equal(["/discover", "/library", "/favorites", "/calendar"], places.Where(p => p.PhoneBar).Select(p => p.Path));
        Assert.Equal(["/discover", "/library", "/favorites", "/calendar", "/requests", "/statistics"], places.Where(p => !p.IsArea && p.Under is null).Select(p => p.Path));
    }

    [Fact]
    public void AnAdministratorsPlaceIsInTheAdministrationOnly()
    {
        var places = JularrWebHost.Options.Places;
        Assert.All(places, p => Assert.Equal(p.Permission != Base.Service.Permissions.Session, p.IsAdminArea));
        // no description line: sixteen places have to fit, and their names say it
        Assert.All(places.Where(p => p.IsAdminArea), p => Assert.Null(p.SubKey));
    }

    [Fact]
    public void TheAdministrationStandsUnderItsHeadings()
    {
        // every heading once and in this order; the two pages of every day come first, without one
        var groups = new List<string?>();
        foreach (var place in JularrWebHost.Options.Places.Where(p => p.IsAdminArea))
            if (groups.Count == 0 || groups[^1] != place.NavGroup) groups.Add(place.NavGroup);
        Assert.Equal([null, "nav.group.media", "nav.group.loading", "nav.group.system"], groups);
    }

    [Fact]
    public void AMediumThatIsOffIsNotShown()
    {
        var kind = Pages.LibraryKind.All.First(k => k.Key == "lightnovels");
        try
        {
            Pages.LibraryKind.SetOff(["LightNovel"]);
            Assert.False(kind.IsOn);
            Assert.Equal(Pages.LibraryKind.All.Count - 1, Pages.LibraryKind.Shown.Count());
        }
        finally { Pages.LibraryKind.SetOff([]); }
        Assert.True(kind.IsOn);
    }
}
