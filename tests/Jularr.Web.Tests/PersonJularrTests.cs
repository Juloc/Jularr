using System.Net;

namespace Jularr.Web.Tests;

public sealed class PersonJularrTests
{
    // the member's account gets its one profile, so its blocked media can be shown and changed
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');
        INSERT INTO "RequestRules" ("Name", "RequestLimit", "PeriodDays", "IsAutomaticApproval") VALUES ('Made-up family', 5, 7, TRUE);
        WITH p AS (INSERT INTO "Profiles" ("OwnerAccountId", "DisplayName", "UiLocaleId")
            SELECT account."Id", 'p', (SELECT "Id" FROM "UiLocales" ORDER BY "Id" LIMIT 1) FROM "Accounts" AS account WHERE account."Username" = 'ulrich' RETURNING "Id", "OwnerAccountId")
        INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") SELECT "OwnerAccountId", "Id" FROM p;
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static async Task<(Microsoft.AspNetCore.Builder.WebApplication App, string Admin, string Member, string Person)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync(Seed);
        return (app, admin, member, await OneAsync(db, "SELECT id::text FROM base.users WHERE name = 'someone'"));
    }

    [Fact]
    public async Task ThePersonPageShowsJularrsCardAndOnlyAnAdminOpensItsForm()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member, person) = await StartAsync(db);
        await using var _ = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/people/" + person, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Anfrageregel", body);
        Assert.Contains("Standardregel", body);
        Assert.Contains("Vorrang beim Umwandeln", body);
        Assert.Contains("href=\"/admin/people/" + person + "/jularr\"", body);
        Assert.DoesNotContain("<style", body);

        var (formStatus, form) = await DownloadsPageTests.GetAsync(app, "/admin/people/" + person + "/jularr", admin);
        Assert.Equal(HttpStatusCode.OK, formStatus);
        Assert.Contains("Made-up family", form);
        Assert.Contains("Eigene Grenzen", form);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/people/" + person + "/jularr", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up family", memberBody);
        var (unknown, _) = await DownloadsPageTests.GetAsync(app, "/admin/people/" + Guid.NewGuid() + "/jularr", admin);
        Assert.Equal(HttpStatusCode.NotFound, unknown);
        await app.StopAsync();
    }

    [Fact]
    public async Task OneSaveSetsRuleBlockedMediaAndFlagsAndNeedsTheTokenAndAnAdmin()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member, person) = await StartAsync(db);
        await using var _ = app;
        var path = "/admin/people/" + person + "/jularr";
        var rule = await OneAsync(db, """SELECT "Id"::text FROM "RequestRules" WHERE "Name" = 'Made-up family'""");
        var fields = new[] { ("rule", rule), ("blocked", "Movie"), ("priority", "1"), ("confirm", "1"), ("limit", "3"), ("period", "9") };
        const string State = """
            SELECT concat_ws('|', account."TranscodingPriority", account."MayConfirmSources",
                (SELECT count(*) FROM "ProfileMediaRules" AS r JOIN "AccountProfiles" AS ap ON ap."ProfileId" = r."ProfileId" WHERE ap."AccountId" = account."Id" AND r."IsBlocked"),
                (SELECT "RequestRuleId" FROM "AccountRequestRules" AS ar WHERE ar."AccountId" = account."Id"))
            FROM "Accounts" AS account WHERE account."Username" = 'ulrich'
            """;
        var before = await OneAsync(db, State);

        var (noToken, _, _) = await RequestRulesPageTests.PostAsync(app, path, admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (byMember, _, _) = await RequestRulesPageTests.PostAsync(app, path, member, true, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, byMember);
        Assert.Equal(before, await OneAsync(db, State));

        var (saved, _, location) = await RequestRulesPageTests.PostAsync(app, path, admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal("/people/" + person, location);
        Assert.Equal("t|t|1|" + rule, await OneAsync(db, State));
        // the own limits were off, so the typed limit is not taken; the role and state stay as they were
        Assert.Equal("f|t", await OneAsync(db, """SELECT concat_ws('|', ar."HasLimitOverride", account."IsEnabled") FROM "Accounts" AS account JOIN "AccountRequestRules" AS ar ON ar."AccountId" = account."Id" WHERE account."Username" = 'ulrich'"""));

        var (wrong, _, _) = await RequestRulesPageTests.PostAsync(app, path, admin, true, ("rule", "default"), ("override", "1"), ("limit", "0"), ("period", "9"));
        Assert.NotEqual(HttpStatusCode.SeeOther, wrong);
        Assert.Equal("t|t|1|" + rule, await OneAsync(db, State));
        await app.StopAsync();
    }
}
