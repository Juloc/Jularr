using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>Pins what a page answers when the backend refuses, one page of each kind: the frame around every call into the backend (<c>JularrPage</c>) must not change any of it.</summary>
public sealed class PageAnswersTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Acquisition';
        INSERT INTO "Tags" ("Label") VALUES ('made-up-tag');
        """;

    private static async Task<(HttpStatusCode Status, string? Location, string Body)> PostAsync(Microsoft.AspNetCore.Builder.WebApplication app, string path, string session, params (string, string)[] fields)
    {
        var (status, body, location) = await RequestRulesPageTests.PostAsync(app, path, session, true, fields);
        return (status, location, body);
    }

    [Fact]
    public async Task APersonWithoutAJularrAccountIsRefusedOnEveryKindOfPage()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        await DownloadsPageTests.PeopleAsync(app, db);
        var stray = await app.Services.GetRequiredService<UserStore>().CreateAsync("stray", "", "made-up-secret", true, [], [Roles.Admin], false, noTotp: true);
        var session = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stray.Id, "192.0.2.7", "test");

        // a list, an edit page, a delete question and a page under the reader's own routes
        foreach (var path in new[] { "/admin/profiles/tags", "/admin/profiles/tags/new", "/admin/profiles/tags/1/delete", "/favorites", "/statistics", "/requests" })
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await DownloadsPageTests.GetAsync(app, path, session)).Status));
        foreach (var path in new[] { "/admin/profiles/tags/new", "/admin/profiles/tags/1/delete" })
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await PostAsync(app, path, session, ("label", "made-up-x"), ("version", "1"))).Status));
        Assert.Equal(["made-up-tag"], await db.ColumnAsync("""SELECT "Label" FROM "Tags" WHERE "AutoKey" IS NULL"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task WhatIsNotThereAFormThatIsNotOursAndAStaleVersionAnswerAsBefore()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var tag = (await db.ColumnAsync("""SELECT "Id"::text FROM "Tags" WHERE "Label" = 'made-up-tag'""")).Single();

        foreach (var path in new[] { "/admin/profiles/tags/999999", "/admin/profiles/tags/abc", "/admin/profiles/tags/999999/delete", "/admin/profiles/formats/999999", "/admin/profiles/formats/999999/delete",
                     "/admin/sources/999999", "/admin/sources/999999/delete", "/admin/storage/999999", "/admin/storage/999999/delete", "/admin/requests/rules/999999", "/admin/requests/rules/999999/delete", "/works/999999" })
            Assert.Equal((path, HttpStatusCode.NotFound), (path, (await DownloadsPageTests.GetAsync(app, path, admin)).Status));

        var unreadable = await PostAsync(app, "/admin/profiles/tags/" + tag + "/delete", admin);
        Assert.Equal(HttpStatusCode.BadRequest, unreadable.Status);
        var wrong = await PostAsync(app, "/admin/profiles/tags/new", admin, ("label", ""));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.Status);

        // a stale version: the question again, with the reason
        var stale = await PostAsync(app, "/admin/profiles/tags/" + tag + "/delete", admin, ("version", "999999"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, stale.Status);
        Assert.Contains("<dialog", stale.Body);
        var staleSave = await PostAsync(app, "/admin/profiles/tags/" + tag, admin, ("label", "made-up-other"), ("version", "999999"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, staleSave.Status);
        Assert.Contains("value=\"made-up-other\"", staleSave.Body);
        Assert.Equal(["made-up-tag"], await db.ColumnAsync("""SELECT "Label" FROM "Tags" WHERE "AutoKey" IS NULL"""));
        await app.StopAsync();
    }

    /// <summary>What a page has no word of its own for is still no fault of the server: these addresses answered 500 for something that is gone.</summary>
    [Fact]
    public async Task WhatIsGoneIsNeverAServerError()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        foreach (var path in new[] { "/activity/retry/999999", "/activity/dismiss/999999", "/admin/libraries/scan/999999", "/downloads/remove/999999", "/favorites/collections/999999/delete",
                     "/admin/requests/rules/999999/delete", "/admin/profiles/999999/delete" })
        {
            var (status, _, body) = await PostAsync(app, path, admin, ("version", "1"));
            Assert.True(status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, path + " answered " + (int)status + " " + body[..Math.Min(200, body.Length)]);
        }

        await app.StopAsync();
    }

    [Fact]
    public void OnlyARefusalOfTheBackendIsAnswered_AFaultOfThePageStaysAnError()
    {
        Assert.Null(Pages.Frame.Plain(Assert.Throws<KeyNotFoundException>(() => new Dictionary<string, string>()["made-up"])));
        Assert.Null(Pages.Frame.Plain(Assert.Throws<UnauthorizedAccessException>(static void () => throw new UnauthorizedAccessException())));
    }

    [Fact]
    public async Task AModuleThatIsOffAndAServiceThatCannotRunAnswerAsBefore()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        // a list says so with its empty state, a heart is refused
        Assert.Equal(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, "/admin/profiles/tags", admin)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(app, "/favorites/heart/1", admin, ("on", "1"))).Status);
        var benchmark = await PostAsync(app, "/admin/system/transcoding/benchmark", admin);
        Assert.Equal((HttpStatusCode.SeeOther, "/admin/system/transcoding"), (benchmark.Status, benchmark.Location));
        await app.StopAsync();
    }

    [Fact]
    public void EveryQuestionBeforeADeleteStillOpensAsAWindow()
    {
        // base finds these pages in the compiled code, and the dialog of a delete page is now made by its base class
        var build = typeof(Base.Ui.Page).Assembly.GetType("Base.Ui.DialogPages", true)!.GetMethod("Module")!;
        var module = System.Text.Encoding.UTF8.GetString((byte[])build.Invoke(null, [new[] { typeof(JularrWebHost).Assembly }])!);
        if (Environment.GetEnvironmentVariable("JULARR_DIALOGS_OUT") is { } to) File.WriteAllText(to, module);
        foreach (var path in new[] { "/admin/profiles/[^/]+", "/admin/profiles/tags/[^/]+", "/admin/profiles/formats/[^/]+", "/admin/profiles/releases/[^/]+", "/admin/requests/rules/[^/]+", "/admin/sources/[^/]+", "/admin/storage/[^/]+" })
            Assert.Contains("'^" + path + "/delete/?$'", module);
    }

}
