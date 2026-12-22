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
}
