using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class ImportListPageTests
{
    [Theory]
    [InlineData("The Matrix", "The Matrix", null)]
    [InlineData("  The Matrix  ", "The Matrix", null)]
    [InlineData("The Matrix (1999)", "The Matrix", 1999)]
    [InlineData("The Matrix(1999)", "The Matrix", 1999)]
    [InlineData("The Matrix 1999", "The Matrix", 1999)]
    [InlineData("Blade Runner 2049", "Blade Runner 2049", null)]
    [InlineData("Blade Runner 2049 (2017)", "Blade Runner 2049", 2017)]
    [InlineData("2001", "2001", null)]
    [InlineData("Apollo 99", "Apollo 99", null)]
    [InlineData("Heat 1234", "Heat 1234", null)]
    public void ALineIsATitleWithAnOptionalYear(string line, string title, int? year)
    {
        var (t, y) = ImportListText.Line(line);
        Assert.Equal(title, t);
        Assert.Equal(year, y);
    }

    [Fact]
    public void BlankLinesAreIgnoredAndTheOrderStays()
    {
        var lines = ImportListText.Lines("Alien\r\n\r\n   \nAliens (1986)\n\t\nAlien 3 1992\n");
        Assert.Equal([("Alien", (int?)null), ("Aliens", 1986), ("Alien 3", 1992)], lines);
        Assert.Empty(ImportListText.Lines(" \n\n"));
    }

    [Fact]
    public void ATextListBecomesTheBackendsJsonAndJsonPassesAsItIs()
    {
        var json = ImportListText.ToJson("Alien (1979)\nHeat", "movie")!;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        var items = doc.RootElement.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("movie", items[0].GetProperty("type").GetString());
        Assert.Equal("Alien", items[0].GetProperty("title").GetString());
        Assert.Equal(1979, items[0].GetProperty("year").GetInt32());
        Assert.False(items[1].TryGetProperty("year", out _));

        const string own = "{ \"version\": 1, \"items\": [ { \"type\": \"anime\", \"title\": \"Berserk\" } ] }";
        Assert.Equal(own, ImportListText.ToJson(own, "movie"));
        // text that only starts like JSON is a text list
        Assert.Equal("{ not json", System.Text.Json.JsonDocument.Parse(ImportListText.ToJson("{ not json", "game")!).RootElement.GetProperty("items")[0].GetProperty("title").GetString());
        Assert.Null(ImportListText.ToJson(" \n ", "movie"));
    }

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        return (app, admin, member);
    }

    [Fact]
    public async Task AdminSeesTheInputAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/import", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Liste importieren", body);
        Assert.Contains("name=\"list\"", body);
        Assert.Contains("name=\"file\"", body);
        Assert.Contains("value=\"preview\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/works/import", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("name=\"list\"", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task APostNeedsTheTokenAndAMemberCannotPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/works/import");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([new("step", "preview"), new("list", "Alien")]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("Alien", await response.Content.ReadAsStringAsync());
        }

        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/works/import", member, ("step", "preview"), ("list", "Alien"));
        Assert.Equal(HttpStatusCode.Forbidden, denied);

        // with the token an empty list is shown again with its error, and nothing is asked of a provider
        var (empty, page, _) = await DownloadsPageTests.PostAsync(app, "/works/import", admin, ("step", "preview"), ("list", " \n "));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, empty);
        Assert.Contains("name=\"list\"", page);
        await app.StopAsync();
    }
}
