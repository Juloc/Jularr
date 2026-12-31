using Jularr.Frontend.OneProgram;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace Jularr.Web.Tests;

/// <summary>The table of the old addresses of the user pages: every line, and what of a query goes over to the new address.</summary>
public sealed class OldPageAddressesTests
{
    [Theory]
    [InlineData("/", "/discover")]
    [InlineData("/?q=two+words&type=anime&availability=local", "/discover/anime?have=da&q=two%20words")]
    [InlineData("/?type=movies&view=Top100&sort=score&p=3", "/discover/filme?list=top&sort=rating&p=3")]
    [InlineData("/?feed=trending&type=movies,series", "/discover?list=trend")]
    [InlineData("/Discover?q=abc", "/discover?q=abc")]
    [InlineData("/Discover/Feed", "/discover")]
    [InlineData("/Library", "/library")]
    [InlineData("/library/", "/library")]
    [InlineData("/Library?type=books&sort=Title&year=old&progress=InProgress&audio=de,ja&genre=Drama&rating=7&availability=MyRequests&q=x&p=2",
        "/library/buecher?sort=title&have=mine&genre=Drama&ton=de&ton=ja&yto=2019&rmin=7&progress=angefangen&q=x&p=2")]
    [InlineData("/Details/12", "/title/12")]
    [InlineData("/Details/12?season=2", "/title/12?tab=units&season=2")]
    [InlineData("/Details/12?tab=similar&view=list&p=3", "/title/12?tab=like&view=list")]
    [InlineData("/Details/12?tab=files", "/title/12")]
    [InlineData("/People/3", "/person/3")]
    [InlineData("/Franchise/4?pageNumber=2", "/series/4")]
    [InlineData("/Read/5?s=3&p=4&q=word", "/reader/5?s=3&p=4&q=word")]
    [InlineData("/Read/5?view=smart", "/reader/5?view=smart")]
    [InlineData("/Game/6", "/play/6")]
    [InlineData("/Games/Files?pageNumber=2", "/games/files?page=2")]
    [InlineData("/Requests", "/requests")]
    [InlineData("/Requests?state=Available&type=music&p=2", "/requests/musik?list=done&page=2")]
    [InlineData("/Favorites?type=games&collection=9&status=finished", "/favorites/spiele?list=9&progress=fertig")]
    [InlineData("/Watchlist?year=2020", "/favorites?yfrom=2020")]
    [InlineData("/Collections", "/favorites")]
    [InlineData("/Collections/9", "/favorites?list=9")]
    [InlineData("/Calendar?view=month&date=2026-03-04&type=anime", "/calendar/anime?view=month&day=2026-03-04")]
    [InlineData("/Statistics?days=7", "/statistics?days=7")]
    [InlineData("/Settings", "/account")]
    [InlineData("/Notifications", "/notifications")]
    [InlineData("/Companion", "/settings/remote")]
    [InlineData("/Devices/Pair?code=123456", "/settings/devices?code=123456")]
    [InlineData("/Account/Logout", "/account")]
    public void AnOldAddressLeadsToItsNewPage(string old, string expected) => Assert.Equal(expected, Target(old));

    [Theory]
    [InlineData("/Read/5?view=original&pg=2")]   // the original pages of a PDF are still the old reader's
    [InlineData("/Read/5?view=smartpages")]
    [InlineData("/Devices/Link")]
    [InlineData("/Account/Sessions")]
    [InlineData("/Account/AccessDenied")]
    [InlineData("/Game/Files/7")]
    [InlineData("/Admin/Works/1")]
    [InlineData("/Details/abc")]
    [InlineData("/Details/1/more")]
    [InlineData("/Player/1")]                     // depends on the file, so it is not a line of the table
    [InlineData("/Setup")]
    public void AnAddressWithoutANewPageStays(string old) => Assert.Null(Target(old));

    private static string? Target(string address)
    {
        var at = address.IndexOf('?');
        var query = new QueryCollection(QueryHelpers.ParseQuery(at < 0 ? "" : address[at..]));
        return OldPageAddresses.Target(at < 0 ? address : address[..at], query);
    }
}
