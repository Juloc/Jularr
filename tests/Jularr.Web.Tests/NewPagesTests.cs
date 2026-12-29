using System.Reflection;
using Base.Ui;
using Jularr.Frontend.OneProgram;

namespace Jularr.Web.Tests;

/// <summary>The switch JULARR_NEW_PAGES: its words, which pages are the administration's and the menu while the new administration is off.</summary>
public sealed class NewPagesTests
{
    // the words that named single user areas are accepted and do nothing, so an existing setting never stops the start
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("off", false)]
    [InlineData("OFF", false)]
    [InlineData("calendar", false)]
    [InlineData("discover,library,favorites,requests,statistics,title", false)]
    [InlineData("admin", true)]
    [InlineData(" admin , Title ", true)]
    [InlineData("all", true)]
    public void OnlyAdminAndAllTurnOnTheNewAdministration(string? value, bool administration) => Assert.Equal(administration, NewPages.Parse(value).Administration);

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

    // with the administration off no user page is missing, and no page of the administration is there
    [Fact]
    public void EveryPageOutsideTheAdministrationIsAlwaysServed()
    {
        var off = NewPages.Parse("off");
        var routes = typeof(JularrWebHost).Assembly.GetTypes()
            .SelectMany(type => new[] { type.GetCustomAttribute<PageAttribute>()?.Route, type.GetCustomAttribute<PartAttribute>()?.Route })
            .OfType<string>().ToList();
        var missing = routes.Where(route => !off.Serves(route)).ToList();

        Assert.All(missing, route => Assert.True(NewPages.IsAdministration(route) || route is "/Account/{name}" or "/Error/{code?}" or "/Player/{id}" or "/Read/{id}", route));
        foreach (var route in new[] { "/discover", "/library", "/title/{id}", "/series/{id}", "/person/{id}", "/watch/{mediaAssetId:long}", "/listen", "/settings/remote", "/admin/people/{id:guid}/jularr" })
        {
            Assert.True(off.Serves(route), route);
        }

        foreach (var route in new[] { "/admin", "/works", "/downloads", "/activity", "/admin/settings", "/maintenance/logs" })
        {
            Assert.False(off.Serves(route), route);
        }
    }

    [Fact]
    public void TheMenuLeadsToTheOldAdministrationWhileTheNewOneIsOff()
    {
        var places = JularrWebHost.Options.Places;
        var shown = NewPages.Parse("off").Places(places);

        Assert.Equal(places.Count, shown.Count);
        for (var i = 0; i < places.Count; i++)
        {
            if (NewPages.IsAdministration(places[i].Path)) Assert.StartsWith("/Admin", shown[i].Path);
            else Assert.Equal(places[i].Path, shown[i].Path);
        }

        Assert.Equal(places.Select(p => p.Path), NewPages.Parse("all").Places(places).Select(p => p.Path));
    }
}
