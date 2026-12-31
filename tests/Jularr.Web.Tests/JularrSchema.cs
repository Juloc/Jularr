namespace Jularr.Web.Tests;

/// <summary>Jularr's own tables in a test database, from the repository's SQL: the frozen baselines in the order the old host installs them, then every migration in order.</summary>
internal static class JularrSchema
{
    private static readonly string[] Baselines = ["Account", "Instance", "Media", "Acquisition", "Storage", "Library", "Playback", "Schema"];

    public static async Task InstallAsync(TestDatabase db)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "database", "Account.sql"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("database/Account.sql not found above the test folder.");
        var database = Path.Combine(root.FullName, "database");
        foreach (var name in Baselines) await db.ExecAsync(await File.ReadAllTextAsync(Path.Combine(database, name + ".sql")));
        foreach (var file in Directory.GetFiles(Path.Combine(database, "migrations"), "*.sql").Order(StringComparer.Ordinal)) await db.ExecAsync(await File.ReadAllTextAsync(file));
    }

    /// <summary>Every account keeps exactly one hidden profile (decision of 2026-12-14) and the user services need it, so the test accounts get theirs.</summary>
    public static async Task ProfilesAsync(TestDatabase db)
    {
        await db.ExecAsync("INSERT INTO \"UiLocales\" (\"Locale\", \"Name\") VALUES ('de', 'Deutsch') ON CONFLICT DO NOTHING");
        await db.ExecAsync("""
            DO $$ DECLARE a bigint; p bigint; BEGIN
              FOR a IN SELECT "Id" FROM "Accounts" WHERE "Id" NOT IN (SELECT "AccountId" FROM "AccountProfiles") LOOP
                INSERT INTO "Profiles" ("OwnerAccountId", "DisplayName", "UiLocaleId") SELECT a, 'p', "Id" FROM "UiLocales" ORDER BY "Id" LIMIT 1 RETURNING "Id" INTO p;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (a, p);
                UPDATE "Accounts" SET "PwaMainProfileId" = p WHERE "Id" = a;
              END LOOP; END $$
            """);
    }
}
