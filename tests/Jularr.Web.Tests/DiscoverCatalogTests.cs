using System.Net;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Jularr.Web.Tests;

// The filters only a medium's provider answers: the page stands at once, the titles come from its part, unknown values are left out and a provider that does not answer says so.
public sealed class DiscoverCatalogTests
{
    // no catalog is reached: every request of the program's own HTTP clients fails
    private sealed class Silent : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder => { next(builder); builder.PrimaryHandler = new Handler(); };

        private sealed class Handler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    // anime held whole, so the provider's filters are answered from here; 25 titles from Japan and one from Korea
    private const string Whole = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'LocalDiscovery');
        UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'anilist';
        INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "Popularity", "TrendingRank", "GenreIds", "CatalogFormatId", "CountryOfOrigin", "ImageUrl")
        SELECT 9800 + rank, 'anilist', 2, 1, 'Robot ' || rank, 2020, 1000 - rank, rank, '{10}', 1, CASE WHEN rank = 7 THEN 'KR' ELSE 'JP' END, 'https://images.example.com/' || rank || '.jpg' FROM generate_series(1, 26) AS rank;
        INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'anilist', "Id"::text FROM "Works" WHERE "Id" BETWEEN 9801 AND 9826;
        """;

    private static async Task<(Microsoft.AspNetCore.Builder.WebApplication App, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db, b => b.Services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new Silent()));
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        return (app, member);
    }

    private static async Task<string> Page(Microsoft.AspNetCore.Builder.WebApplication app, string member, string path)
    {
        var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
        Assert.True(status == HttpStatusCode.OK, path + ": " + status);
        return WebUtility.HtmlDecode(body);
    }

    [Fact]
    public async Task ACountryShowsItsChipAndThePartBringsTheTitlesPageByPage()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;
        await db.ExecAsync(Whole);

        var page = await Page(app, member, "/discover/anime?country=JP");
        Assert.Contains("Japan", page);
        Assert.Contains("data-part=\"/discover-found?kind=anime&country=JP\"", page);
        Assert.DoesNotContain("Robot 1<", page);
        // the sheet offers the medium's filters, the mixed page none of them
        Assert.Contains("name=\"country\"", page);
        Assert.DoesNotContain("name=\"country\"", await Page(app, member, "/discover?country=JP"));

        var first = await Page(app, member, "/discover-found?kind=anime&country=JP");
        Assert.Contains("Robot 1<", first);
        Assert.DoesNotContain("Robot 7<", first);
        Assert.Contains("data-part=\"/discover-found?kind=anime&country=JP&p=2\"", first);
        var second = await Page(app, member, "/discover-found?kind=anime&country=JP&p=2");
        Assert.Contains("Robot 26<", second);
        Assert.DoesNotContain("Robot 1<", second);

        // without script the page writes the part with it
        Assert.Contains("Robot 1<", await Page(app, member, "/discover/anime?country=JP&net=1"));
        await app.StopAsync();
    }

    [Fact]
    public async Task WhatTheProviderDoesNotKnowIsNotClaimed()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;
        await db.ExecAsync(Whole);

        // an unknown value is left out, of the address too
        var unknown = await Page(app, member, "/discover/anime?country=ZZ&status=Nothing&season=9");
        Assert.DoesNotContain("discover-found", unknown);
        Assert.DoesNotContain("country=ZZ", unknown);
        // "here" and the list are the library's: no chip claims them beside a provider's filter
        var both = await Page(app, member, "/discover/anime?country=KR&have=da&list=top");
        Assert.DoesNotContain("have=da", both);
        Assert.DoesNotContain("list=top&", both);
        Assert.Contains("Nicht jeden gewählten Filter kennt der Anbieter", both);
        // while searching, the provider's filters do not count
        var search = await Page(app, member, "/discover/anime?country=KR&q=robot");
        Assert.DoesNotContain("discover-found", search);
        Assert.Contains("Beim Suchen zählen die Filter des Anbieters nicht", search);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/discover-found?kind=anime", member)).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task AProviderThatDoesNotAnswerFailsThePart()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;

        var page = await Page(app, member, "/discover/anime?country=JP");
        Assert.Contains("data-part=\"/discover-found?kind=anime&country=JP\"", page);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await DownloadsPageTests.GetAsync(app, "/discover-found?kind=anime&country=JP", member)).Status);
        await app.StopAsync();
    }
}
