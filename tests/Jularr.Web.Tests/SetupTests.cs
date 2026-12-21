using System.Net;
using Base.Accounts;
using Base.Web;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>Jularr's own setup as steps of base's guided setup: the first owner's account, the start, the finish, and the steps' declaration.</summary>
public sealed class SetupTests
{
    private static Task<List<string>> SetupRowAsync(TestDatabase db) =>
        db.ColumnAsync("""select ("OwnerCreatedAt" is not null)::text || ',' || "SetupStepTypeId" || ',' || "SetupStartTypeId" || ',' || ("CompletedAt" is not null)::text from "InstanceSetupState" """);

    private static async Task<(Guid Id, string Session)> PersonAsync(Microsoft.AspNetCore.Builder.WebApplication app, string name, string role)
    {
        var person = await app.Services.GetRequiredService<UserStore>().CreateAsync(name, "", "made-up-secret", true, [], [role], false, noTotp: true);
        return (person.Id, await app.Services.GetRequiredService<SessionStore>().CreateAsync(person.Id, "192.0.2.7", "test"));
    }

    [Fact]
    public void TheStepsAreAValidDeclarationAndOnlyPagesOfThisHostAreServed()
    {
        SetupPlan.Check(JularrSetup.Steps);
        Assert.Equal(JularrSetup.StartKey, JularrSetup.Steps[0].Key);
        Assert.Equal(JularrSetup.FinishKey, JularrSetup.Steps[^1].Key);
        Assert.True(JularrSetup.Serves(SetupStartPage.Path + "?setup=start"));
        Assert.True(JularrSetup.Serves(RequestRulesPage.Path));
        Assert.False(JularrSetup.Serves("/admin/never-a-page"));
        Assert.Equal("providers", SetupFinishPage.StepOf("tmdb"));
        Assert.Equal("libraries", SetupFinishPage.StepOf("library.type.Movie"));
        Assert.Null(SetupFinishPage.StepOf("ffmpeg"));
    }

    [Fact]
    public async Task OnAFreshInstallationTheStartMakesTheFirstOwnerOnceAndLeadsOn()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, session) = await PersonAsync(app, "first", Roles.Admin);
        var (_, later) = await PersonAsync(app, "later", Roles.Admin);

        // an administrator added after base's first setup never becomes the first owner, not even when they press first
        var (early, _, _) = await DownloadsPageTests.PostAsync(app, SetupStartPage.Path, later, ("start", "new"));
        Assert.Equal(HttpStatusCode.Forbidden, early);
        Assert.Empty(await db.ColumnAsync("""select "Id"::text from "Accounts" """));
        Assert.Equal(["false,1,1,false"], await SetupRowAsync(db));

        var (status, body) = await DownloadsPageTests.GetAsync(app, SetupStartPage.Path + "?setup=start", session);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Neu einrichten", body);
        Assert.Contains("Übernehmen", body);
        Assert.Contains("action=\"/admin/setup/start?setup=start\"", body);
        Assert.DoesNotContain("<style", body);

        var (post, _, location) = await DownloadsPageTests.PostAsync(app, SetupStartPage.Path + "?setup=start", session, ("start", "takeover"));
        Assert.Equal(HttpStatusCode.SeeOther, post);
        Assert.Equal(SetupFrame.AfterStep(JularrSetup.StartKey), location);
        Assert.Equal(["true,2,2,false"], await SetupRowAsync(db));
        Assert.Equal(["first,owner"], await db.ColumnAsync($"""
            select a."Username" || ',' || t."Key" from "AccountBaseUsers" m join "Accounts" a on a."Id" = m."AccountId" join "AccountRoleTypes" t on t."Id" = a."AccountRoleTypeId" where m."BaseUserId" = '{admin}'
            """));

        // a second administrator never becomes an owner by the start: the first owner exists
        var (_, other) = await PersonAsync(app, "second", Roles.Admin);
        var (refused, _, _) = await DownloadsPageTests.PostAsync(app, SetupStartPage.Path, other, ("start", "new"));
        Assert.Equal(HttpStatusCode.Forbidden, refused);
        Assert.Equal(["1"], await db.ColumnAsync("""select count(*)::text from "Accounts" """));
        Assert.Equal(["true,2,2,false"], await SetupRowAsync(db));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheFinishListsWhatIsMissingFinishesAnywayAndAMemberCannotOpenTheSetup()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceSetupState" SET "OwnerCreatedAt" = now(), "SetupStepTypeId" = 12""");
        await db.ExecAsync("""UPDATE "MediaTypes" SET "IsEnabled" = TRUE WHERE "Key" = 'Movie'""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, SetupFinishPage.Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Filme brauchen einen TMDB-Schlüssel.", body);
        Assert.Contains("Trotzdem abschließen", body);
        var version = (await db.ColumnAsync("""select "Version"::text from "InstanceSetupState" """)).Single();

        var (post, _, location) = await DownloadsPageTests.PostAsync(app, SetupFinishPage.Path, admin, ("version", version), ("accept", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, post);
        Assert.Equal("/", location);
        Assert.Equal(["true"], await db.ColumnAsync("""select ("CompletedAt" is not null)::text from "InstanceSetupState" """));
        var (_, done) = await DownloadsPageTests.GetAsync(app, SetupFinishPage.Path, admin);
        Assert.Contains("Die Einrichtung ist abgeschlossen.", done);
        // a finished setup sends the start page home
        Assert.Equal(HttpStatusCode.SeeOther, (await DownloadsPageTests.PostAsync(app, SetupStartPage.Path, admin, ("start", "new"))).Status);

        Assert.NotEqual(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, SetupFinishPage.Path, member)).Status);
        Assert.NotEqual(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, SetupStartPage.Path, member)).Status);
        await app.StopAsync();
    }
}
