using System.Reflection;
using Base.Ui;
using Jularr.Frontend.OneProgram;

namespace Jularr.Web.Tests;

/// <summary>The switch JULARR_NEW_PAGES: its words, the areas of the pages and the menu of an area that is off.</summary>
public sealed class NewPagesTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("off")]
    [InlineData("OFF")]
    public void NothingIsOnByDefault(string? value) => Assert.False(NewPages.Parse(value).IsOn);

    [Fact]
    public void AListNamesItsAreasAndAllNamesEveryOne()
    {
        Assert.Equal(NewPageAreas.Admin | NewPageAreas.Title, NewPages.Parse(" admin , Title ").Areas);
        Assert.Equal(NewPageAreas.All, NewPages.Parse("all").Areas);
    }

    [Theory]
    [InlineData("on")]
    [InlineData("true")]
    [InlineData("admin,libary")]
    [InlineData("off,admin")]
    [InlineData(",")]
    public void AnUnknownWordIsRefusedByName(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => NewPages.Parse(value));
        Assert.StartsWith(NewPages.Setting + ":", error.Message);
    }

    // a new page must be put into an area (or be one that is always there) before it can ship
    [Fact]
    public void EveryPageOfJularrOnBaseHasItsArea()
    {
        var routes = typeof(JularrWebHost).Assembly.GetTypes()
            .SelectMany(type => new[] { type.GetCustomAttribute<PageAttribute>()?.Route, type.GetCustomAttribute<PartAttribute>()?.Route })
            .OfType<string>().ToList();
        Assert.NotEmpty(routes);
        var always = routes.Where(route => NewPages.AreasOf(route) == NewPageAreas.None)
            .Where(route => !(route.StartsWith("/settings/", StringComparison.Ordinal) || route.StartsWith("/admin/people/", StringComparison.Ordinal)
                || route.StartsWith("/Account/", StringComparison.Ordinal) || route.StartsWith("/Error/", StringComparison.Ordinal))).ToList();
        Assert.Empty(always);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("calendar")]
    public void TheMenuLeadsToTheOldPageForEveryAreaThatIsOff(string only)
    {
        var pages = NewPages.Parse(only);
        var places = JularrWebHost.Options.Places;
        var shown = pages.Places(places);
        Assert.Equal(places.Count, shown.Count);
        for (var i = 0; i < places.Count; i++)
        {
            if (pages.Serves(places[i].Path)) Assert.Equal(places[i].Path, shown[i].Path);
            else Assert.True(shown[i].Path != places[i].Path && shown[i].Path is "/" or ['/', >= 'A' and <= 'Z', ..], places[i].Path + " leads to " + shown[i].Path);
        }

        Assert.Equal(places.Select(p => p.Path), NewPages.Parse("all").Places(places).Select(p => p.Path));
    }
}
