using System.Diagnostics;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Http;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Npgsql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class LibraryPerformanceTests
    {
        public TestContext TestContext { get; set; } = null!;

        [TestMethod]
        [TestCategory("Performance")]
        public async Task Library_MixedInventory_ReportsWarmReadLatency()
        {
            if (Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_PERFORMANCE") != "1")
            {
                Assert.Inconclusive("Opt in with JULARR_TEST_LIBRARY_PERFORMANCE=1 on the isolated test server.");
            }

            var stress = Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_STRESS") == "1";
            var movies = stress ? 2000 : 300;
            var works = stress ? 2120 : 411;
            var query = stress ? "Title 020" : "Title 003";
            var commands = new CommandLog();
            using var logs = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(commands));
            await using var host = await Host.CreateAsync(media: true, services: services =>
            {
                services.Replace(ServiceDescriptor.Singleton(provider =>
                {
                    var configuration = provider.GetRequiredService<IConfiguration>();
                    var connection = new NpgsqlConnectionStringBuilder(configuration["JULARR_DB"]!) { Pooling = true };
                    return new SqlDatabase(new NpgsqlDataSourceBuilder(connection.ConnectionString)
                        .UseLoggerFactory(logs).Build());
                }));
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            await SeedInventoryAsync(host, movies, works, stress);
            await host.Fixture.RunSqlAsync("""UPDATE "Profiles" SET "FirstContentLanguage" = 'de', "SecondContentLanguage" = 'en' WHERE "Id" = 101;""");
            await host.Fixture.RunSqlAsync("""INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") SELECT "Id", 'Genres', 'Drama', TRUE FROM "Works";""");
            if (Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_ANALYZE") != "0")
            {
                await host.Fixture.RunSqlAsync("ANALYZE");
            }

            var samples = int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_SAMPLES"), out var configuredSamples) ? configuredSamples : 30;
            var budget = double.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_MAX_MS"), System.Globalization.CultureInfo.InvariantCulture, out var maximum) ? maximum : double.PositiveInfinity;
            var overBudget = new List<string>();
            var availableWorks = (long)(await host.ScalarAsync("""SELECT count(DISTINCT asset."WorkId") FROM "MediaAssets" AS asset JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" WHERE file."MissingSince" IS NULL AND NOT file."IsSubtitle";"""))!;
            TestContext.WriteLine($"Inventory: {works} works, {(works - movies) * 100} episodes, pool enabled; samples {samples}.");
            foreach (var filter in new[] { "", "librarySortTypeId=2", "librarySortTypeId=3", "librarySortTypeId=4", "mediaTypeIds=2", "page=2", "genres=Drama&audioLanguages=en&subtitleLanguages=de", "progressStateId=InProgress", "query=" + Uri.EscapeDataString(query) })
            {
                var durations = new List<double>();
                var httpDurations = new List<double>();
                for (var iteration = 0; iteration < samples + 2; iteration++)
                {
                    commands.Last = null;
                    commands.JitDisabled = false;
                    commands.Executions.Clear();
                    var timings = host.Services.GetRequiredService<ServiceTimings>();
                    var before = timings.Read(100).SingleOrDefault(item => item.Service == "User/ReadLibraryV1")?.TotalMilliseconds ?? 0;
                    var started = Stopwatch.GetTimestamp();
                    using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/library?pageSize=48&" + filter);
                    Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                    var page = await response.Content.ReadFromJsonAsync<PageResult<LibraryItemV1>>();
                    Assert.IsNotNull(page);
                    var expected = stress ? 48 : filter switch { "mediaTypeIds=2" or "progressStateId=InProgress" => 10, "page=2" => Math.Max((int)availableWorks - 48, 0), _ when filter.StartsWith("query=", StringComparison.Ordinal) => 10, _ => 48 };
                    Assert.AreEqual(expected, page.Items.Count, filter);
                    var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    var service = timings.Read(100).Single(item => item.Service == "User/ReadLibraryV1").TotalMilliseconds - before;
                    if (iteration >= 2)
                    {
                        durations.Add(service);
                        httpDurations.Add(elapsed);
                    }
                    if (iteration == 0)
                    {
                        TestContext.WriteLine($"{filter}: first HTTP {elapsed:F1} ms, service {service:F1} ms");
                        var cardsPath = Path.Combine(TestContext.TestResultsDirectory!, "cards-" + (filter.Length == 0 ? "default" : Uri.EscapeDataString(filter)) + ".json");
                        await File.WriteAllTextAsync(cardsPath, await response.Content.ReadAsStringAsync());
                        TestContext.AddResultFile(cardsPath);
                        if (commands.Last is { } command)
                        {
                            var values = command.ToDictionary(pair => pair.Key, pair => pair.Value);
                            TestContext.WriteLine($"Library SQL {values["DurationMs"]} ms");
                            await using var connection = await host.Fixture.Database.OpenConnectionAsync();
                            await using var transaction = await connection.BeginTransactionAsync();
                            if (commands.JitDisabled)
                            {
                                await using var configure = new NpgsqlCommand("SET LOCAL jit = off", connection, transaction);
                                await configure.ExecuteNonQueryAsync();
                            }
                            await using var explain = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + values["CommandText"], connection, transaction);
                            explain.Parameters.AddWithValue(101L);
                            explain.Parameters.AddWithValue(new short[] { 1 });
                            explain.Parameters.AddWithValue(filter == "mediaTypeIds=2" ? new short[] { 2 } : Array.Empty<short>());
                            explain.Parameters.AddWithValue(Array.Empty<short>());
                            explain.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer, Value = DBNull.Value });
                            explain.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer, Value = DBNull.Value });
                            explain.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = filter.StartsWith("query=", StringComparison.Ordinal) ? query : DBNull.Value });
                            if (filter.Contains("progressStateId", StringComparison.Ordinal)) explain.Parameters.AddWithValue((short)2);
                            if (filter.Contains("genres=", StringComparison.Ordinal)) explain.Parameters.AddWithValue(new[] { "Drama" });
                            if (filter.Contains("audioLanguages=", StringComparison.Ordinal)) explain.Parameters.AddWithValue(new[] { "en" });
                            if (filter.Contains("subtitleLanguages=", StringComparison.Ordinal)) explain.Parameters.AddWithValue(new[] { "de" });
                            explain.Parameters.AddWithValue(48);
                            explain.Parameters.AddWithValue(filter == "page=2" ? 48 : 0);
                            explain.Parameters.AddWithValue(LanguageCodes.Aliases.LanguageAliases);
                            var plan = (string)(await explain.ExecuteScalarAsync())!;
                            var planPath = Path.Combine(TestContext.TestResultsDirectory!, "library-" + (filter.Length == 0 ? "default" : Uri.EscapeDataString(filter)) + ".json");
                            await File.WriteAllTextAsync(planPath, plan);
                            TestContext.AddResultFile(planPath);
                            using var parsed = JsonDocument.Parse(plan);
                            var rootPlan = parsed.RootElement[0];
                            TestContext.WriteLine($"Planning {rootPlan.GetProperty("Planning Time")} ms; execution {rootPlan.GetProperty("Execution Time")} ms");
                            if (rootPlan.TryGetProperty("JIT", out var jit)) TestContext.WriteLine("JIT " + jit.GetRawText());
                        }
                    }
                }

                durations.Sort();
                httpDurations.Sort();
                var p95 = durations[(int)Math.Ceiling(durations.Count * .95) - 1];
                TestContext.WriteLine($"{filter}: warm service median {durations[durations.Count / 2]:F1} ms, p95 {p95:F1} ms");
                TestContext.WriteLine($"{filter}: warm HTTP median {httpDurations[httpDurations.Count / 2]:F1} ms, p95 {httpDurations[(int)Math.Ceiling(httpDurations.Count * .95) - 1]:F1} ms");
                if (p95 >= budget) overBudget.Add($"{filter}: {p95:F1} ms");
            }

            var overlayDurations = new List<double>();
            var overlayIds = Enumerable.Range(1, 10).Concat(Enumerable.Range(movies + 1, 10)).ToArray();
            var overlayQuery = string.Join('&', overlayIds.Select(id => "workIds=" + id));
            for (var iteration = 0; iteration < samples + 2; iteration++)
            {
                var started = Stopwatch.GetTimestamp();
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/library/availability?" + overlayQuery);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                var rows = (await response.Content.ReadFromJsonAsync<BaseDataList<WorkAvailabilityStateV1>>())!;
                Assert.AreEqual(overlayIds.Length, rows.Count);
                if (iteration >= 2) overlayDurations.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            overlayDurations.Sort();
            var overlayP95 = overlayDurations[(int)Math.Ceiling(overlayDurations.Count * .95) - 1];
            TestContext.WriteLine($"Availability overlay: warm HTTP p95 {overlayP95:F1} ms");
            if (overlayP95 >= budget) overBudget.Add($"availability overlay HTTP: {overlayP95:F1} ms");

            var optionDurations = new List<double>();
            for (var iteration = 0; iteration < samples + 2; iteration++)
            {
                var started = Stopwatch.GetTimestamp();
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/library/filter-options");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                var options = (await response.Content.ReadFromJsonAsync<LibraryFilterOptionsV1>())!;
                CollectionAssert.AreEqual(new[] { "Drama" }, options.Genres);
                CollectionAssert.AreEqual(new[] { "en" }, options.AudioLanguages);
                CollectionAssert.AreEqual(new[] { "de" }, options.SubtitleLanguages);
                if (iteration >= 2) optionDurations.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            optionDurations.Sort();
            var optionsP95 = optionDurations[(int)Math.Ceiling(optionDurations.Count * .95) - 1];
            TestContext.WriteLine($"Filter options: warm HTTP p95 {optionsP95:F1} ms");
            if (optionsP95 >= budget) overBudget.Add($"filter options HTTP: {optionsP95:F1} ms");
            Assert.IsEmpty(overBudget, "Service p95 exceeded the configured budget: " + string.Join("; ", overBudget));
        }

        // Opt-in: a large catalog next to the library fixture. Reports warm latencies of the library, the calendar, the Admin list and the cleanup's selects.
        [TestMethod]
        [TestCategory("Performance")]
        public async Task CatalogScale_LibraryCalendarAdminListAndCleanup_ReportLatency()
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_SCALE"), out var catalogWorks) || catalogWorks <= 0)
                Assert.Inconclusive("Opt in with JULARR_TEST_CATALOG_SCALE=<number of catalog Works> on the isolated test server.");

            var commands = new CommandLog();
            using var logs = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(commands));
            await using var host = await Host.CreateAsync(media: true, services: services =>
            {
                services.Replace(ServiceDescriptor.Singleton(provider =>
                {
                    var configuration = provider.GetRequiredService<IConfiguration>();
                    var connection = new NpgsqlConnectionStringBuilder(configuration["JULARR_DB"]!) { Pooling = true };
                    return new SqlDatabase(new NpgsqlDataSourceBuilder(connection.ConnectionString).UseLoggerFactory(logs).Build());
                }));
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            await SeedInventoryAsync(host, 300, 411, false);
            await host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" f SET \"MissingSince\" = NULL FROM \"MediaAssets\" a WHERE a.\"Id\" = f.\"MediaAssetId\" AND a.\"WorkId\" = 1;");
            var started = Stopwatch.GetTimestamp();
            await SeedCatalogAsync(host, catalogWorks);
            TestContext.WriteLine($"Seeded {catalogWorks} catalog Works in {Stopwatch.GetElapsedTime(started).TotalSeconds:F1} s.");
            await host.Fixture.RunSqlAsync("ANALYZE");

            var budget = double.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_MAX_MS"), System.Globalization.CultureInfo.InvariantCulture, out var maximum) ? maximum : double.PositiveInfinity;
            var overBudget = new List<string>();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            foreach (var (name, path) in new[]
            {
                ("library", "/api/v1/library?pageSize=48"),
                ("library-search", "/api/v1/library?pageSize=48&query=Title%20003"),
                ("calendar", $"/api/v1/calendar?from={today:yyyy-MM-dd}&days=30"),
                ("admin-works", "/api/v1/admin/works?pageSize=25"),
                ("admin-works-search", "/api/v1/admin/works?pageSize=25&query=Title%20003"),
                ("admin-works-summary", "/api/v1/admin/works/summary"),
                ("continue", "/api/v1/continue"),
                ("system-health", "/api/v1/admin/system")
            })
            {
                var durations = new List<double>();
                for (var iteration = 0; iteration < 12; iteration++)
                {
                    commands.Executions.Clear();
                    var begin = Stopwatch.GetTimestamp();
                    using var response = await host.SendAsync(HttpMethod.Get, path);
                    Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, name + await response.Content.ReadAsStringAsync());
                    if (name == "continue") Assert.AreEqual(20, (await response.Content.ReadFromJsonAsync<BaseDataList<ContinueItemV1>>())!.Count);
                    if (iteration >= 2) durations.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                    if (iteration == 3 && name == "continue" && Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_PLANS") == "1"
                        && commands.Executions.FirstOrDefault(command => command.Sql.Contains("WITH started AS MATERIALIZED", StringComparison.Ordinal)).Sql is { } continueSql)
                    {
                        await using var connection = await host.Fixture.Database.OpenConnectionAsync();
                        await using var explain = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS) " + continueSql, connection);
                        explain.Parameters.AddWithValue(101L);
                        await using var reader = await explain.ExecuteReaderAsync();
                        while (await reader.ReadAsync()) TestContext.WriteLine("PLAN " + reader.GetString(0));
                    }
                    if (iteration == 3)
                        foreach (var command in commands.Executions.OrderByDescending(command => command.Milliseconds).Take(3))
                        {
                            var text = command.Sql.Replace('\n', ' ').Replace("  ", " ");
                            TestContext.WriteLine($"PERF   SQL {command.Milliseconds:F1} ms: " + text[..Math.Min(400, text.Length)]);
                        }
                }
                durations.Sort();
                TestContext.WriteLine($"PERF {name}: median {durations[durations.Count / 2]:F1} ms, p95 {durations[(int)Math.Ceiling(durations.Count * .95) - 1]:F1} ms, max {durations[^1]:F1} ms");
                if (name != "system-health" && durations[(int)Math.Ceiling(durations.Count * .95) - 1] >= budget) overBudget.Add($"{name}: {durations[^1]:F1} ms");
            }

            // One cleanup statement of a thousand titles, never committed: reset the details, delete the rows.
            foreach (var step in new[] { "reset", "delete" })
            {
                var durations = new List<double>();
                var changed = 0;
                for (var iteration = 0; iteration < 5; iteration++)
                {
                    await using var context = new SqlContext(host.Services.GetRequiredService<SqlDatabase>().DataSource);
                    await context.BeginAsync(SqlAccessMode.ReadWrite);
                    var begin = Stopwatch.GetTimestamp();
                    changed = step == "reset"
                        ? await new LogicContext(context).ResetUnusedCatalogDetailsAsync(CatalogCleanupLogic.CleanupFor(CachingTier.Standard, 1000), default)
                        : await new LogicContext(context).DeleteUnusedCatalogTitlesAsync(CatalogCleanupLogic.CleanupFor(CachingTier.Standard, 1000), default);
                    durations.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                }
                durations.Sort();
                TestContext.WriteLine($"PERF cleanup-{step} (batch of 1000, {changed} changed): median {durations[durations.Count / 2]:F1} ms, max {durations[^1]:F1} ms");
            }
            Assert.IsEmpty(overBudget, "Warm P95 exceeded the configured budget: " + string.Join("; ", overBudget));
        }

        [TestMethod]
        [TestCategory("Performance")]
        public async Task Favorites_LargeCatalog_ReadsStayIndependentOfCatalogSize()
        {
            var catalogTitles = int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_FAVORITES_CATALOG"), out var configuredTitles) ? configuredTitles : 500_000;
            var samples = int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_SAMPLES"), out var configuredSamples) ? configuredSamples : 10;
            var budget = double.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_MAX_MS"), System.Globalization.CultureInfo.InvariantCulture, out var maximum) ? maximum : 400;
            await using var host = await Host.CreateAsync(media: true);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            await SeedInventoryAsync(host, 300, 411, false);

            // A film and a series with progress are the favorites; the catalog around them is only Discover titles without any tie to the profile.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "InstanceModules" ("Key", "IsEnabled") VALUES ('Collections', TRUE) ON CONFLICT ("Key") DO UPDATE SET "IsEnabled" = TRUE;
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId", "CreatedAt") VALUES (101, 1, now()), (101, 301, now() - interval '1 day');
                INSERT INTO "Collections" ("Id", "ProfileId", "Name") OVERRIDING SYSTEM VALUE VALUES (1, 101, 'Picked');
                INSERT INTO "CollectionWorks" ("CollectionId", "WorkId", "Position") VALUES (1, 1, 1);
                """);
            for (var first = 1; first <= catalogTitles; first += 50_000)
            {
                await host.Fixture.RunSqlAsync($"""
                    INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace")
                    SELECT 10000 + number, 1 + number % 2, 'Catalog ' || lpad(number::text, 7, '0'), 1950 + number % 75, 'tmdb_movie'
                    FROM generate_series({first}, {Math.Min(first + 49_999, catalogTitles)}) AS number;
                    """);
            }
            await host.Fixture.RunSqlAsync("ANALYZE");

            var cases = new (string Name, string Service, string Path)[]
            {
                ("watchlist-newest", "User/ReadWatchlistV1", "/api/v1/watchlist?page=1&pageSize=4"),
                ("watchlist-page", "User/ReadWatchlistV1", "/api/v1/watchlist?page=1&pageSize=48"),
                ("watchlist-type", "User/ReadWatchlistV1", "/api/v1/watchlist?page=1&pageSize=48&mediaTypeIds=2&librarySortTypeId=2"),
                ("watchlist-progress", "User/ReadWatchlistV1", "/api/v1/watchlist?page=1&pageSize=48&progressStateId=2&librarySortTypeId=4"),
                ("watchlist-year", "User/ReadWatchlistV1", "/api/v1/watchlist?page=1&pageSize=48&releaseYearFrom=1990&releaseYearTo=2030&librarySortTypeId=3"),
                ("watchlist-count", "User/ReadWatchlistCountV1", "/api/v1/watchlist/count"),
                ("collections", "User/ReadCollectionsV1", "/api/v1/collections"),
                ("membership", "User/ReadCollectionMembershipV1", "/api/v1/collections/membership?workIds=1&workIds=301"),
                ("profile-media", "User/ReadProfileMediaV1", "/api/v1/profiles/101/media")
            };
            var timings = host.Services.GetRequiredService<ServiceTimings>();
            var failures = new List<string>();
            foreach (var item in cases)
            {
                var durations = new List<double>();
                for (var iteration = 0; iteration < samples + 2; iteration++)
                {
                    var before = timings.Read(100).SingleOrDefault(row => row.Service == item.Service)?.TotalMilliseconds ?? 0;
                    using var response = await host.SendAsync(HttpMethod.Get, item.Path);
                    var body = await response.Content.ReadAsStringAsync();
                    Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, item.Name + ": " + body);
                    var service = timings.Read(100).Single(row => row.Service == item.Service).TotalMilliseconds - before;
                    if (iteration >= 2) durations.Add(service);
                    if (iteration == 0 && item.Name is "watchlist-newest" or "watchlist-page")
                    {
                        using var json = JsonDocument.Parse(body);
                        Assert.AreEqual(2, json.RootElement.GetProperty("items").GetArrayLength(), item.Name);
                    }
                }

                durations.Sort();
                var p95 = durations[(int)Math.Ceiling(samples * .95) - 1];
                TestContext.WriteLine($"PERF {item.Name} ({catalogTitles} catalog titles): service median {durations[samples / 2]:F1} ms, p95 {p95:F1} ms");
                if (durations[samples / 2] >= budget) failures.Add($"{item.Name}: {durations[samples / 2]:F1} ms");
            }

            Assert.IsEmpty(failures, "Service median exceeded " + budget + " ms: " + string.Join("; ", failures));
        }

        [TestMethod]
        [TestCategory("Performance")]
        public async Task DiscoverAndWork_MixedInventory_ReportsWarmReadLatency()
        {
            if (Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_PERFORMANCE") != "1")
                Assert.Inconclusive("Opt in with JULARR_TEST_CATALOG_PERFORMANCE=1 on the isolated test server.");

            var cachedOnly = Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_CACHE_ONLY") == "1";
            var commands = new CommandLog();
            using var logs = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(commands));
            await using var host = await Host.CreateAsync(media: true, services: services =>
            {
                if (cachedOnly) services.ConfigureAll<HttpClientFactoryOptions>(options =>
                    options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = new NoProviderHandler()));
                services.Replace(ServiceDescriptor.Singleton(provider =>
                {
                    var configuration = provider.GetRequiredService<IConfiguration>();
                    var connection = new NpgsqlConnectionStringBuilder(configuration["JULARR_DB"]!) { Pooling = true };
                    return new SqlDatabase(new NpgsqlDataSourceBuilder(connection.ConnectionString).UseLoggerFactory(logs).Build());
                }));
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            await SeedInventoryAsync(host, 300, 411, false);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "InstanceModules" ("Key", "IsEnabled") VALUES ('DiscoverCache', TRUE), ('LocalDiscovery', TRUE)
                    ON CONFLICT ("Key") DO UPDATE SET "IsEnabled" = TRUE;
                INSERT INTO "ExternalWorkSyncs" ("Namespace", "RequestsPerMinute") VALUES ('openlibrary', 20);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'tmdb_movie', "Id"::text FROM "Works" WHERE "MediaTypeId" = 1;
                UPDATE "Works" SET "MediaSubtypeId" = 1 WHERE "MediaTypeId" = 2;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'anilist', ("Id" - 300)::text FROM "Works" WHERE "MediaTypeId" = 2;
                UPDATE "StoredFiles" f SET "MissingSince" = NULL FROM "MediaAssets" a WHERE a."Id" = f."MediaAssetId" AND a."WorkId" = 1;
                SELECT setval(pg_get_serial_sequence('"Works"', 'Id'), (SELECT max("Id") FROM "Works"));
                -- The catalogs as catalog Works: a library title is its own catalog entry, the others are minimal Works.
                CREATE TEMPORARY TABLE "CatalogSeed" AS
                SELECT 'tmdb_movie'::varchar(16) AS "Namespace", n::text AS "Value", 1::smallint AS "MediaTypeId", NULL::smallint AS "MediaSubtypeId", 'Catalog ' || lpad(n::text, 5, '0') AS "Title",
                    2026::smallint AS "ReleaseYear", current_date + (n % 100) - 50 AS "ReleasedOn", 'https://image.tmdb.org/t/p/w500/' || n || '.jpg' AS "ImageUrl",
                    (n % 100) / 10.0 AS "Rating", 1000 + (n % 10000) AS "Votes", {(cachedOnly ? "CASE WHEN n <= 20 THEN n END" : "n")} AS "TrendingRank", (n % 1000)::real AS "Popularity"
                FROM generate_series(1, 50000) n;
                INSERT INTO "CatalogSeed"
                SELECT 'anilist', "Value", 2, 1, "Title", "ReleaseYear", "ReleasedOn", "ImageUrl", "Rating", "Votes", "TrendingRank", "Popularity" FROM "CatalogSeed" WHERE "Namespace" = 'tmdb_movie';
                INSERT INTO "CatalogSeed" ("Namespace", "Value", "MediaTypeId", "Title", "ImageUrl", "TrendingRank")
                SELECT 'openlibrary', n::text, 3, 'Book ' || n, 'https://covers.openlibrary.org/b/id/' || n || '.jpg', {(cachedOnly ? "CASE WHEN n <= 20 THEN n END" : "n")} FROM generate_series(1, 10000) n;
                UPDATE "Works" AS work
                SET "CatalogNamespace" = seed."Namespace", "ReleasedOn" = seed."ReleasedOn", "ImageUrl" = seed."ImageUrl", "Rating" = seed."Rating", "Votes" = seed."Votes",
                    "TrendingRank" = seed."TrendingRank", "Popularity" = seed."Popularity", "FetchedAt" = now()
                FROM "CatalogSeed" AS seed
                    JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = seed."Namespace" AND identity."Value" = seed."Value"
                WHERE work."Id" = identity."WorkId";
                ALTER TABLE "CatalogSeed" ADD COLUMN "WorkId" bigint;
                UPDATE "CatalogSeed" AS seed SET "WorkId" = nextval(pg_get_serial_sequence('"Works"', 'Id'))
                WHERE NOT EXISTS (SELECT 1 FROM "WorkExternalIdentities" AS identity WHERE identity."Namespace" = seed."Namespace" AND identity."Value" = seed."Value");
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "ReleasedOn", "ImageUrl", "Rating", "Votes", "TrendingRank", "Popularity", "CatalogNamespace", "FetchedAt")
                SELECT "WorkId", "MediaTypeId", "MediaSubtypeId", "Title", "ReleaseYear", "ReleasedOn", "ImageUrl", "Rating", "Votes", "TrendingRank", "Popularity", "Namespace", now()
                FROM "CatalogSeed" WHERE "WorkId" IS NOT NULL;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "WorkId", "Namespace", "Value" FROM "CatalogSeed" WHERE "WorkId" IS NOT NULL;
                DROP TABLE "CatalogSeed";
                """);
            // Publish the catalog through its canonical completion owner, including its one-time statistics preparation.
            if (!cachedOnly)
            {
                await using var completion = new SqlContext(host.Services.GetRequiredService<SqlDatabase>().DataSource);
                await completion.BeginAsync(SqlAccessMode.ReadWrite);
                var context = new LogicContext(completion);
                foreach (var source in new[] { "tmdb_movie", "anilist", "openlibrary" }) await context.CompleteExternalWorkSyncAsync(source, default);
                await completion.CommitAsync();
            }
            if (Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_ANALYZE") != "0") await host.Fixture.RunSqlAsync("ANALYZE");
            if (cachedOnly)
            {
                await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'LocalDiscovery'");
                await using var write = new SqlContext(host.Fixture.Database);
                await write.BeginAsync(SqlAccessMode.ReadWrite);
                foreach (var feed in new[] { DiscoverFeedType.Top, DiscoverFeedType.New })
                {
                    var results = Enumerable.Range(1, 20).Select(n => new ExternalWorkData("anilist", n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        "Catalog " + n.ToString("D5", System.Globalization.CultureInfo.InvariantCulture), null, 2026, null, null,
                        "https://image.tmdb.org/t/p/w500/" + n + ".jpg", null, null)).ToArray();
                    await new LogicContext(write).SaveExternalFeedAsync(new ExternalFeedData("anilist", MediaType.Series, MediaSubtype.Anime, feed, 1, null, null), results, default);
                }
                await write.CommitAsync();
            }
            var samples = int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_SAMPLES"), out var count) ? count : 30;
            var budget = double.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_MAX_MS"), System.Globalization.CultureInfo.InvariantCulture, out var maximum) ? maximum : double.PositiveInfinity;
            var cases = new List<(string Name, string Service, string Path, object? Input)>
            {
                ("film", "User/ReadWorkV1", "/api/v1/works/1", null),
                ("series-present", "User/ReadWorkV1", "/api/v1/works/301", null),
                ("series-empty", "User/ReadWorkV1", "/api/v1/works/380", null)
            };
            foreach (var feed in Enum.GetValues<DiscoverFeedType>())
            {
                if (!cachedOnly || feed == DiscoverFeedType.Trending) cases.Add(("feed-" + feed, "User/ReadDiscoverFeedV1", "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, feed)));
                if (feed != DiscoverFeedType.Upcoming) cases.Add(("catalog-" + feed, "User/ReadDiscoverCatalogFeedV1", "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, feed, MediaSubtype.Anime)));
            }
            cases.Add(("catalog-books", "User/ReadDiscoverCatalogFeedV1", "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Book, DiscoverFeedType.Trending)));
            if (!cachedOnly)
            {
                cases.Add(("feed-page2", "User/ReadDiscoverFeedV1", "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending, 2)));
                cases.Add(("shelves", "User/ReadDiscoverShelvesV1", "/api/v1/discover/shelves", new ReadDiscoverShelvesDataV1()));
            }
            if (Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_CASE") is { } selected) cases.RemoveAll(item => item.Name != selected);
            Assert.IsNotEmpty(cases);
            var failures = new List<string>();
            foreach (var item in cases)
            {
                var durations = new List<double>();
                var httpDurations = new List<double>();
                for (var iteration = 0; iteration < samples + 2; iteration++)
                {
                    commands.Last = null;
                    commands.Executions.Clear();
                    var timings = host.Services.GetRequiredService<ServiceTimings>();
                    var before = timings.Read(100).SingleOrDefault(row => row.Service == item.Service)?.TotalMilliseconds ?? 0;
                    var started = Stopwatch.GetTimestamp();
                    using var response = await host.SendAsync(item.Input is null ? HttpMethod.Get : HttpMethod.Post, item.Path, item.Input);
                    var body = await response.Content.ReadAsStringAsync();
                    Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, body);
                    var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    var service = timings.Read(100).Single(row => row.Service == item.Service).TotalMilliseconds - before;
                    if (iteration >= 2) { durations.Add(service); httpDurations.Add(elapsed); }
                    if (iteration >= 2 && service >= 100)
                        TestContext.WriteLine($"{item.Name} sample {iteration - 1}: service {service:F1} ms, HTTP {elapsed:F1} ms, {commands.Executions.Count} SQL commands totaling {commands.Executions.Sum(command => command.Milliseconds):F1} ms");
                    if (iteration == 0)
                    {
                        TestContext.WriteLine($"{item.Name}: {commands.Executions.Count} SQL commands, {commands.Executions.Sum(command => command.Milliseconds):F1} ms SQL total");
                        foreach (var command in commands.Executions.OrderByDescending(command => command.Milliseconds).Take(5))
                            TestContext.WriteLine($"SQL {command.Milliseconds:F1} ms: " + command.Sql.Replace('\n', ' ')[..Math.Min(180, command.Sql.Length)]);
                        var path = Path.Combine(TestContext.TestResultsDirectory!, "catalog-" + item.Name + ".json");
                        await File.WriteAllTextAsync(path, body);
                        TestContext.AddResultFile(path);
                        using var json = JsonDocument.Parse(body);
                        if (item.Input is ReadDiscoverShelvesDataV1)
                            Assert.AreEqual(160, json.RootElement.EnumerateArray().Sum(shelf => shelf.GetProperty("items").GetArrayLength() + shelf.GetProperty("catalogItems").GetArrayLength()));
                        else if (item.Input is not null) Assert.AreEqual(20, json.RootElement.GetArrayLength());
                        if (!cachedOnly && (item.Name is "feed-Trending" or "catalog-Top" or "catalog-books") && Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_PLANS") == "1")
                        {
                            var catalog = item.Input as ReadDiscoverCatalogFeedDataV1;
                            var shelf = new ExternalWorkShelfData(0, catalog?.MediaTypeId == MediaType.Book ? "openlibrary" : catalog is not null ? "anilist" : "tmdb_movie",
                                catalog?.MediaTypeId ?? MediaType.Movie, catalog?.MediaSubtypeId, catalog?.DiscoverFeedTypeId ?? DiscoverFeedType.Trending);
                            await ExplainShelfAsync(host, commands, shelf, item.Name);
                        }
                    }
                }
                durations.Sort(); httpDurations.Sort();
                var p95 = durations[(int)Math.Ceiling(samples * .95) - 1];
                TestContext.WriteLine($"{item.Name}: service median {durations[samples / 2]:F1} ms, p95 {p95:F1} ms; HTTP p95 {httpDurations[(int)Math.Ceiling(samples * .95) - 1]:F1} ms");
                if (p95 >= budget) failures.Add($"{item.Name}: {p95:F1} ms");
            }
            Assert.IsEmpty(failures, "Service p95 exceeded budget: " + string.Join("; ", failures));
        }

        [TestMethod]
        [TestCategory("Performance")]
        public async Task SearchAndRequests_CatalogScale_ReportLatency()
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_SCALE"), out var catalogWorks) || catalogWorks <= 0)
                Assert.Inconclusive("Opt in with JULARR_TEST_CATALOG_SCALE=<number of catalog Works> on the isolated test server.");

            var providers = new SearchProviders { Delay = TimeSpan.FromMilliseconds(int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_PROVIDER_DELAY_MS"), out var delay) ? delay : 0) };
            var commands = new CommandLog();
            using var logs = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(commands));
            await using var host = await Host.CreateAsync(razor: true, media: true, services: services =>
            {
                services.AddHttpClient<Jularr.Integrations.Logic.Tmdb.TmdbClient>().ConfigurePrimaryHttpMessageHandler(() => providers);
                services.AddHttpClient<Jularr.Integrations.Logic.Tvdb.TvdbClient>().ConfigurePrimaryHttpMessageHandler(() => providers);
                services.Replace(ServiceDescriptor.Singleton(provider =>
                {
                    var configuration = provider.GetRequiredService<IConfiguration>();
                    var connection = new NpgsqlConnectionStringBuilder(configuration["JULARR_DB"]!) { Pooling = true };
                    return new SqlDatabase(new NpgsqlDataSourceBuilder(connection.ConnectionString).UseLoggerFactory(logs).Build());
                }));
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            foreach (var key in new[] { "tmdb", "tvdb" })
            {
                var provider = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = '{key}'"))!;
                using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1(SearchProviders.Token));
                Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            }

            // The kept TMDB film catalog: words from a small vocabulary, one title in 5000 is a Dune; TMDB's answer names two of them.
            await SeedInventoryAsync(host, 300, 411, false);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "InstanceModules" ("Key", "IsEnabled") VALUES ('DiscoverCache', TRUE), ('LocalDiscovery', TRUE) ON CONFLICT ("Key") DO UPDATE SET "IsEnabled" = TRUE;
                """);
            for (var from = 1; from <= catalogWorks; from += 5000)
            {
                var to = Math.Min(from + 4999, catalogWorks);
                await host.Fixture.RunSqlAsync($"""
                    INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ReleasedOn", "CatalogNamespace", "FetchedAt", "Popularity", "Rating", "Votes", "ImageUrl")
                    SELECT 1000000 + n, 1,
                        CASE WHEN n % 5000 = 0 THEN 'Dune ' || n ELSE
                            (ARRAY['The','Last','Dark','Blue','Night','Star','Love','War','Lost','Silent','Golden','Wild'])[1 + n % 12] || ' '
                            || (ARRAY['Road','Man','Shadow','City','River','Dream','Heart','Storm','Garden','Island','King','Code'])[1 + (n / 12) % 12] || ' ' || n END,
                        1980 + n % 45, current_date - (n % 4000), 'tmdb_movie', now() - (n % 60) * interval '1 day', (n % 1000)::real, (n % 100) / 10.0, n % 5000,
                        'https://image.tmdb.org/t/p/w500/' || n || '.jpg'
                    FROM generate_series({from}, {to}) AS n;
                    INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                    SELECT "Id", 'tmdb_movie', ("Id" - 1000000)::text FROM "Works" WHERE "Id" BETWEEN {1000000 + from} AND {1000000 + to};
                    """);
            }
            await host.Fixture.RunSqlAsync($"""
                SELECT setval(pg_get_serial_sequence('"Works"', 'Id'), (SELECT max("Id") FROM "Works"));
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                SELECT 1000000 + {catalogWorks} - n * 3, 101, 41, 1, 4, 41, now() FROM generate_series(1, 6) AS n;
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                SELECT n, 101, 41, 1, 6, 41, now() FROM generate_series(1, 4) AS n;
                """);
            await host.Fixture.RunSqlAsync("ANALYZE");

            using var browser = ((Microsoft.AspNetCore.TestHost.TestServer)host.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()).CreateClient();
            browser.DefaultRequestHeaders.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            var budget = double.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_LIBRARY_MAX_MS"), System.Globalization.CultureInfo.InvariantCulture, out var maximum) ? maximum : double.PositiveInfinity;
            var failures = new List<string>();
            foreach (var (name, path, limit) in new[]
            {
                ("search-api-all", "/api/v1/discover/search", 500.0),
                ("search-api-films", "/api/v1/discover/search", 500.0),
                ("search-page", "/?q=Dune", 500.0),
                ("requests-api", "/api/v1/requests", 300.0),
                ("requests-page", "/Requests", 300.0)
            })
            {
                var local = new List<double>();
                var total = new List<double>();
                var providerTime = new List<double>();
                for (var iteration = 0; iteration < 12; iteration++)
                {
                    commands.Executions.Clear();
                    providers.Elapsed = TimeSpan.Zero;
                    var begin = Stopwatch.GetTimestamp();
                    using var response = path.StartsWith("/api/v1/discover/search", StringComparison.Ordinal)
                        ? await host.SendAsync(HttpMethod.Post, path, new SearchDiscoverDataV1("Dune", name.EndsWith("films", StringComparison.Ordinal) ? MediaType.Movie : null))
                        : await browser.GetAsync(path);
                    var body = await response.Content.ReadAsStringAsync();
                    Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, name + body);
                    var elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                    if (iteration == 0 && name.StartsWith("search", StringComparison.Ordinal)) StringAssert.Contains(body, "Dune");
                    if (iteration == 3)
                        foreach (var command in commands.Executions.OrderByDescending(command => command.Milliseconds).Take(4))
                        {
                            var text = Regex.Replace(command.Sql, @"\s+", " ").Trim();
                            TestContext.WriteLine($"PERF   {name} SQL {command.Milliseconds:F1} ms: " + text[..Math.Min(200, text.Length)]);
                        }
                    if (iteration < 2) continue;
                    total.Add(elapsed);
                    providerTime.Add(providers.Elapsed.TotalMilliseconds);
                    local.Add(elapsed - providers.Elapsed.TotalMilliseconds);
                }
                local.Sort(); total.Sort(); providerTime.Sort();
                // The median is held to the budget; one slow sample on a busy machine only shows in the p95.
                var median = local[local.Count / 2];
                TestContext.WriteLine($"PERF {name} ({catalogWorks} catalog Works): local part median {median:F1} ms, p95 {local[(int)Math.Ceiling(local.Count * .95) - 1]:F1} ms; whole {total[total.Count / 2]:F1} ms; provider stub {providerTime[providerTime.Count / 2]:F1} ms");
                if (providers.Delay == TimeSpan.Zero && median >= Math.Min(limit, budget)) failures.Add($"{name}: {median:F1} ms");
            }
            Assert.IsEmpty(failures, "Local part exceeded its budget: " + string.Join("; ", failures));
        }

        // TMDB and TheTVDB answer Dune at once; the time spent answering is counted so a run can tell the provider part from the local one.
        private sealed class SearchProviders : HttpMessageHandler
        {
            public const string Token = "eyJ-search-token";
            public TimeSpan Elapsed { get; set; }

            // A provider's round trip, to see that the two searches wait together.
            public TimeSpan Delay { get; init; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                await Task.Delay(Delay, cancellationToken);
                var started = Stopwatch.GetTimestamp();
                var json = request.RequestUri!.AbsolutePath switch
                {
                    "/3/search/movie" => """{"results":[{"id":5000,"title":"Dune","original_title":"Dune","release_date":"2021-09-15","overview":"Paul.","poster_path":"/dune.jpg"},{"id":10000,"title":"Dune: Part Two","original_title":"Dune: Part Two","release_date":"2024-02-27","overview":"War.","poster_path":"/dune2.jpg"}]}""",
                    "/v4/login" => """{"data":{"token":"tvdb-test-token"}}""",
                    "/v4/search" => """{"data":[{"tvdb_id":"403245","name":"Dune: Prophecy","year":"2024","type":"series","primary_language":"eng","image_url":"https://artworks.thetvdb.com/banners/dune.jpg","translations":{"eng":"Dune: Prophecy"},"overviews":{"eng":"Sisters."}}]}""",
                    _ => null
                };
                var response = json is null ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
                lock (this) Elapsed += Stopwatch.GetElapsedTime(started);
                return response;
            }
        }

        private async Task ExplainShelfAsync(Host host, CommandLog commands, ExternalWorkShelfData shelf, string name)
        {
            Assert.IsNotNull(commands.Last);
            var sql = (string)commands.Last.Single(pair => pair.Key == "CommandText").Value!;
            var today = DateOnly.FromDateTime(host.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
            var query = new ExternalWorkShelfQueryData([shelf], 101, today);
            // Npgsql logs positional SQL. Recover the slots from their clauses so this explains the actual executed statement.
            var values = new Dictionary<int, object>();
            foreach (var (pattern, value) in new (string, object)[]
            {
                (@"jsonb_to_recordset\(\$(\d+)", query.Shelves), (@"LIMIT \$(\d+)", ExternalWorkLogic.ShelfSize), (@"LIMIT \$(\d+)\)\)\)", ExternalWorkLogic.TasteCandidates),
                (@"OFFSET \$(\d+)", query.Offset), ("\"Votes\" >= \\$(\\d+)", ExternalWorkLogic.TopVotes),
                (@"BETWEEN \$(\d+)", today.AddDays(-ExternalWorkLogic.NewWithinDays)), (@"BETWEEN \$\d+ AND \$(\d+)", today),
                (@"<= \$(\d+)", today.AddDays(ExternalWorkLogic.UpcomingWithinDays)), ("\"ProfileId\" = \\$(\\d+)", query.ProfileId)
            })
            {
                var match = Regex.Match(sql, pattern);
                Assert.IsTrue(match.Success, pattern);
                values.Add(int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), value);
            }
            await using var connection = await host.Fixture.Database.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            foreach (var jit in new[] { "on", "off" })
            {
                await using var configure = new NpgsqlCommand("SET LOCAL jit = " + jit, connection, transaction);
                await configure.ExecuteNonQueryAsync();
                await using var explain = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + sql, connection, transaction);
                foreach (var value in values.OrderBy(pair => pair.Key)) explain.Parameters.Add(new NpgsqlParameter { Value = value.Value });
                var plan = (string)(await explain.ExecuteScalarAsync())!;
                var path = Path.Combine(TestContext.TestResultsDirectory!, name + "-jit-" + jit + ".json");
                await File.WriteAllTextAsync(path, plan);
                TestContext.AddResultFile(path);
                using var parsed = JsonDocument.Parse(plan);
                var result = parsed.RootElement[0];
                TestContext.WriteLine($"{name} JIT {jit}: execution {result.GetProperty("Execution Time")} ms; " +
                    (result.TryGetProperty("JIT", out var timing) ? timing.GetRawText() : "no JIT compilation"));
            }
        }

        // The Work page reads its title through about a dozen services; their stored-page cost must not depend on the catalog's size.
        [TestMethod]
        [TestCategory("Performance")]
        public async Task WorkPage_CatalogScale_ServicesStayWithinBudget()
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_CATALOG_SCALE"), out var catalogWorks) || catalogWorks <= 0)
                Assert.Inconclusive("Opt in with JULARR_TEST_CATALOG_SCALE=<number of catalog Works> (500000 for the budget) on the isolated test server.");

            var commands = new CommandLog();
            using var logs = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(commands));
            await using var host = await Host.CreateAsync(razor: true, media: true, services: services =>
            {
                services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = new NoProviderHandler()));
                services.Replace(ServiceDescriptor.Singleton(provider =>
                {
                    var configuration = provider.GetRequiredService<IConfiguration>();
                    var connection = new NpgsqlConnectionStringBuilder(configuration["JULARR_DB"]!) { Pooling = true, CommandTimeout = 120 };
                    return new SqlDatabase(new NpgsqlDataSourceBuilder(connection.ConnectionString).UseLoggerFactory(logs).EnableParameterLogging().Build());
                }));
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            await SeedInventoryAsync(host, 300, 411, false);
            await RunSeedAsync(host, "UPDATE \"StoredFiles\" f SET \"MissingSince\" = NULL FROM \"MediaAssets\" a WHERE a.\"Id\" = f.\"MediaAssetId\" AND a.\"WorkId\" = 1;");
            await SeedCatalogAsync(host, catalogWorks);

            // Library titles with people, relations in both directions and a detailed catalog title with relations to catalog titles.
            await RunSeedAsync(host, """
                INSERT INTO "People" ("Name") SELECT 'Person ' || n FROM generate_series(1, 30) AS n;
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position")
                SELECT work."Id", person."Id", 1, (person."Id" % 30 + 1)::smallint FROM "Works" AS work CROSS JOIN "People" AS person WHERE work."Id" IN (1, 301, 1000050);
                INSERT INTO "WorkRelations" ("WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey")
                SELECT 301, 1000000 + n * 7, 1 + n % 7, 'tmdb' FROM generate_series(1, 12) AS n;
                INSERT INTO "WorkRelations" ("WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey")
                SELECT 1000000 + n * 11, 301, 1, 'tmdb' FROM generate_series(1, 4) AS n;
                INSERT INTO "WorkRelations" ("WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey")
                SELECT 1000050, 1000000 + n * 13, 1 + n % 7, 'tmdb' FROM generate_series(1, 12) AS n;
                """);
            foreach (var table in new[] { "Works", "WorkExternalIdentities", "WorkUnits", "WorkRelations", "WorkPeople", "People", "MediaAssets", "StoredFiles", "MediaProgress", "WorkTitles" })
                await RunSeedAsync(host, $"ANALYZE \"{table}\"");

            var interleaved = Convert.ToInt64(await host.ScalarAsync("SELECT min(\"WorkId\") FROM \"WorkUnits\" WHERE \"WorkId\" > 1000000"), System.Globalization.CultureInfo.InvariantCulture);
            var budget = double.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_DETAILS_MAX_MS"), System.Globalization.CultureInfo.InvariantCulture, out var maximum) ? maximum : 300;
            var failures = new List<string>();

            // What any page costs before its own reads, for comparison.
            var frame = new List<double>();
            for (var iteration = 0; iteration < 6; iteration++)
            {
                var frameBegin = Stopwatch.GetTimestamp();
                using var library = await host.SendAsync(HttpMethod.Get, "/Library");
                await library.Content.ReadAsStringAsync();
                if (iteration >= 2) frame.Add(Stopwatch.GetElapsedTime(frameBegin).TotalMilliseconds);
            }

            TestContext.WriteLine($"PERF library page for comparison: median {frame.Order().ElementAt(frame.Count / 2):F1} ms, fastest {frame.Min():F1} ms");
            foreach (var (name, id, series) in new[] { ("film", 1L, false), ("series", 301L, true), ("catalog-detailed", 1000050L, false), ("catalog-library-series", interleaved, true) })
            {
                var paths = new List<(string Name, HttpMethod Method, string Path)>
                {
                    ("open", HttpMethod.Post, $"/api/v1/works/{id}/open"),
                    ("work", HttpMethod.Get, $"/api/v1/works/{id}"),
                    ("availability", HttpMethod.Get, $"/api/v1/works/{id}/availability?pageSize=48&page=1"),
                    ("editions", HttpMethod.Get, $"/api/v1/works/{id}/editions"),
                    ("credits", HttpMethod.Get, $"/api/v1/works/{id}/credits"),
                    ("relations", HttpMethod.Get, $"/api/v1/works/{id}/relations"),
                    ("collections", HttpMethod.Get, $"/api/v1/works/{id}/collections"),
                    ("request-profiles", HttpMethod.Get, $"/api/v1/works/{id}/request-profiles"),
                    ("recommendations", HttpMethod.Post, $"/api/v1/works/{id}/recommendations")
                };
                if (series)
                {
                    paths.Insert(2, ("seasons", HttpMethod.Get, $"/api/v1/works/{id}/seasons"));
                    paths.Insert(3, ("episodes", HttpMethod.Get, $"/api/v1/works/{id}/seasons/1/episodes"));
                }

                var totals = new List<double>();
                var pages = new List<double>();
                var perCall = paths.ToDictionary(path => path.Name, _ => new List<double>());
                for (var iteration = 0; iteration < (int.TryParse(Environment.GetEnvironmentVariable("JULARR_TEST_DETAILS_ITERATIONS"), out var iterations) ? iterations : 12); iteration++)
                {
                    var total = 0.0;
                    foreach (var (callName, method, path) in paths)
                    {
                        commands.Executions.Clear();
                        commands.Parameterized.Clear();
                        var begin = Stopwatch.GetTimestamp();
                        using var response = await host.SendAsync(method, path, method == HttpMethod.Post ? new { } : null);
                        var elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                        if (callName is not ("recommendations" or "episodes")) Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, callName + " " + await response.Content.ReadAsStringAsync());
                        if (iteration < 2) continue;
                        perCall[callName].Add(elapsed);
                        if (callName != "recommendations") total += elapsed;
                        if (iteration == 2 && Environment.GetEnvironmentVariable("JULARR_TEST_DETAILS_PLANS") == "1" && elapsed >= 60) await ExplainSlowAsync(host, commands, name + "/" + callName);
                        if (iteration == 2 && elapsed >= 20)
                            foreach (var command in commands.Executions.OrderByDescending(command => command.Milliseconds).Take(2))
                            {
                                var text = command.Sql.Replace('\n', ' ').Replace("  ", " ");
                                TestContext.WriteLine($"PERF   {name}/{callName} SQL {command.Milliseconds:F1} ms: " + text[..Math.Min(160, text.Length)]);
                            }
                    }

                    if (iteration >= 2) totals.Add(total);

                    // The page itself: it asks together what does not wait for the Work; its provider suggestions are unavailable here.
                    commands.Executions.Clear();
                    var pageBegin = Stopwatch.GetTimestamp();
                    using var rendered = await host.SendAsync(HttpMethod.Get, $"/Details/{id}");
                    var html = await rendered.Content.ReadAsStringAsync();
                    Assert.AreEqual(HttpStatusCode.OK, rendered.StatusCode, html);
                    if (iteration >= 2) pages.Add(Stopwatch.GetElapsedTime(pageBegin).TotalMilliseconds);
                    if (iteration == 2)
                    {
                        TestContext.WriteLine($"PERF   {name}/page: {commands.Executions.Count} SQL commands totaling {commands.Executions.Sum(command => command.Milliseconds):F0} ms");
                        foreach (var command in commands.Executions.OrderByDescending(command => command.Milliseconds).Take(5))
                        {
                            var text = command.Sql.Replace('\n', ' ').Replace("  ", " ");
                            TestContext.WriteLine($"PERF   {name}/page SQL {command.Milliseconds:F1} ms: " + text[..Math.Min(140, text.Length)]);
                        }
                    }
                }

                totals.Sort();
                pages.Sort();
                foreach (var (callName, durations) in perCall) TestContext.WriteLine($"PERF {name}/{callName}: median {durations.Order().ElementAt(durations.Count / 2):F1} ms, fastest {durations.Min():F1} ms");
                var median = pages[pages.Count / 2];
                TestContext.WriteLine($"PERF {name}: one after the other median {totals[totals.Count / 2]:F1} ms; the page median {median:F1} ms, fastest {pages[0]:F1} ms, slowest {pages[^1]:F1} ms with {catalogWorks} catalog Works");

                // The fastest sample decides: other work on a shared server only ever adds time, a read of the whole catalog adds it every time.
                if (pages[0] >= budget) failures.Add($"{name}: {pages[0]:F1} ms");
            }

            Assert.IsEmpty(failures, "The Work page exceeded the budget: " + string.Join("; ", failures));
        }

        // The plan of every statement of the last call that took long, with the values it ran with.
        private async Task ExplainSlowAsync(Host host, CommandLog commands, string name)
        {
            var slow = commands.Executions.Zip(commands.Parameterized, (run, parameters) => (run.Sql, run.Milliseconds, parameters.Parameters)).Where(item => item.Milliseconds >= 100).ToArray();
            foreach (var (sql, milliseconds, parameters) in slow)
            {
                var shortSql = sql.Replace('\n', ' ');
                TestContext.WriteLine($"PLANSQL {name} {milliseconds:F0} ms, parameters {parameters?.GetType().Name ?? "none"}: {shortSql[..Math.Min(80, shortSql.Length)]}");
                if (parameters is not System.Collections.IEnumerable values || parameters is string) continue;
                await using var connection = await host.Fixture.Database.OpenConnectionAsync();
                await using var transaction = await connection.BeginTransactionAsync();
                await using var configure = new NpgsqlCommand("SET LOCAL jit = off", connection, transaction);
                await configure.ExecuteNonQueryAsync();
                await using var explain = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS, COSTS OFF, TIMING OFF) " + sql, connection, transaction) { CommandTimeout = 120 };
                foreach (var value in values) explain.Parameters.Add(new NpgsqlParameter { Value = value is null ? DBNull.Value : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Unknown });
                try
                {
                    await using var reader = await explain.ExecuteReaderAsync();
                    while (await reader.ReadAsync()) TestContext.WriteLine("PLAN " + reader.GetString(0));
                }
                catch (PostgresException exception)
                {
                    TestContext.WriteLine("PLAN failed: " + exception.MessageText + " with " + string.Join(" | ", values.Cast<object?>().Select(value => value?.GetType().Name + "=" + Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture))));
                }
            }
        }

        // A seed statement of a large catalog may take longer than the fixture's short command limit while other work shares the server.
        private static async Task RunSeedAsync(Host host, string sql)
        {
            await using var connection = await host.Fixture.Database.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 300 };
            await command.ExecuteNonQueryAsync();
        }

        private static async Task SeedCatalogAsync(Host host, int catalogWorks)
        {
            // Most catalog Works are minimal rows read 0 to 60 days ago; one in fifty has old details; 100 are trending; a feed lists 500.
            for (var from = 1; from <= catalogWorks; from += 5000)
            {
                var to = Math.Min(from + 4999, catalogWorks);
                await RunSeedAsync(host, $"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ReleasedOn", "CatalogNamespace", "FetchedAt", "Popularity", "Rating", "Votes", "TrendingRank", "DetailedAt", "ViewedAt")
                SELECT 1000000 + n, CASE WHEN n % 10 < 7 THEN 1 ELSE 2 END, 'Catalog ' || lpad(n::text, 7, '0'), 1980 + n % 45, current_date + (n % 400) - 200,
                    CASE WHEN n % 10 < 7 THEN 'tmdb_movie' WHEN n % 10 < 9 THEN 'tmdb_tv' ELSE 'anilist' END,
                    now() - (n % 60) * interval '1 day', (n % 1000)::real, (n % 100) / 10.0, n % 5000, CASE WHEN n <= 100 THEN n END,
                    CASE WHEN n % 50 = 0 THEN now() - interval '40 days' END, CASE WHEN n % 50 = 0 THEN now() - interval '40 days' END
                FROM generate_series({from}, {to}) AS n;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", "CatalogNamespace", ("Id" - 1000000)::text FROM "Works" WHERE "Id" BETWEEN {1000000 + from} AND {1000000 + to};
                """);
            }
            // Two hundred catalog ids, evenly spread through the catalog range, are library series with 35 episodes each: 7,000 progress rows (two thirds unfinished), files for the first twelve episodes.
            var spread = Math.Max(catalogWorks / 200, 1);
            await RunSeedAsync(host, $"""
                CREATE TEMPORARY TABLE "Interleaved" AS SELECT "Id" FROM "Works" WHERE "Id" > 1000000 AND ("Id" - 1000000) % {spread} = 0 AND "MediaTypeId" = 1 ORDER BY "Id" LIMIT 200;
                UPDATE "Works" SET "MediaTypeId" = 2 WHERE "Id" IN (SELECT "Id" FROM "Interleaved");
                INSERT INTO "WorkTitles" ("WorkId", "UiLocaleId", "Title", "IsManual") SELECT "Id", 1, "CanonicalTitle", TRUE FROM "Works" WHERE "Id" IN (SELECT "Id" FROM "Interleaved");
                INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Interleaved";
                INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM "WorkEditions" WHERE "WorkId" IN (SELECT "Id" FROM "Interleaved");
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") SELECT interleaved."Id", 2, number FROM "Interleaved" AS interleaved CROSS JOIN generate_series(1, 35) AS number;
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT unit."WorkId", version."Id", unit."Id", 1
                FROM "WorkUnits" AS unit JOIN "WorkVersions" AS version ON version."WorkId" = unit."WorkId" WHERE unit."WorkId" IN (SELECT "Id" FROM "Interleaved");
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT (SELECT min("Id") FROM "LibraryRoots"), 'interleaved/' || asset."Id" || '.mkv', 1000000, now(), now(), asset."Id"
                FROM "MediaAssets" AS asset JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId" WHERE asset."WorkId" IN (SELECT "Id" FROM "Interleaved") AND unit."Number" <= 12;
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt", "UpdatedAt")
                SELECT 101, "WorkId", "Id", 1, 500, 1000, "Number" % 3 = 0, CASE WHEN "Number" % 3 = 0 THEN now() END, now() - ("Id" % 5000) * interval '1 minute'
                FROM "WorkUnits" WHERE "WorkId" IN (SELECT "Id" FROM "Interleaved");
                DROP TABLE "Interleaved";
                """);
            await RunSeedAsync(host, """
                INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "DiscoverFeedTypeId", "Page") VALUES ('scale', 'tmdb_movie', 1, 2, 1);
                INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId") SELECT (SELECT "Id" FROM "ExternalWorkFeeds" WHERE "Key" = 'scale'), n, 1000000 + n * 10 FROM generate_series(1, 500) AS n;
                """);
        }

        private static async Task SeedInventoryAsync(Host host, int movies, int works, bool stress)
        {
            var mount = await LibraryTests.CreateMountAsync(host);
            var root = await LibraryTests.CreateRootAsync(host, mount, "Performance", MediaType.Series);

            // A mix of films and series, with missing files, real tracks and per-episode progress.
            await RunSeedAsync(host, $"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear")
                SELECT number, CASE WHEN number <= {movies} THEN 1 ELSE 2 END,
                    'Title ' || lpad(number::text, 5, '0'), 1980 + (number % 45)
                FROM generate_series(1, {works}) AS number;
                INSERT INTO "WorkTitles" ("WorkId", "UiLocaleId", "Title", "IsManual")
                SELECT "Id", 1, "CanonicalTitle", TRUE FROM "Works";
                INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works";
                INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM "WorkEditions";
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number")
                SELECT "Id", 1, 1 FROM "Works" WHERE "MediaTypeId" = 2;
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number")
                SELECT season."WorkId", season."Id", 2, number
                FROM "WorkUnits" AS season CROSS JOIN generate_series(1, 100) AS number;
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT version."WorkId", version."Id", unit."Id", 1
                FROM "WorkVersions" AS version
                    LEFT JOIN "WorkUnits" AS unit ON unit."WorkId" = version."WorkId" AND unit."WorkUnitTypeId" = 2;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "CreatedAt", "MissingSince")
                SELECT {root}, 'media/' || asset."Id" || '.mkv', 1000000, now(), now(), asset."Id",
                    timestamptz '2026-01-01' + asset."Id" * interval '1 second', CASE WHEN asset."Id" % 10 = 0 THEN now() END
                FROM "MediaAssets" AS asset
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                WHERE {(stress ? "TRUE" : $"asset.\"WorkId\" <= 56 OR asset.\"WorkId\" BETWEEN {movies + 1} AND {movies + 10} AND unit.\"Number\" <= 9")};
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt")
                SELECT {root}, 'unmatched/' || number || '.mkv', 1000000, now(), now()
                FROM generate_series(1, {(stress ? 0 : 3365)}) AS number;
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                SELECT file."Id", track.number, track.number + 1, CASE WHEN track.number = 1 THEN 'en' ELSE 'de' END, TRUE, FALSE
                FROM "StoredFiles" AS file CROSS JOIN generate_series(1, 2) AS track(number);
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt")
                SELECT 101, "WorkId", "Id", 1, 500, 1000, "Number" % 3 = 0, CASE WHEN "Number" % 3 = 0 THEN now() END
                FROM "WorkUnits" WHERE "WorkUnitTypeId" = 2;
                INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works";
                """);
        }

        private sealed class NoProviderHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                throw new InvalidOperationException("The warm-cache benchmark attempted a provider request.");
        }

        private sealed class CommandLog : ILoggerProvider, ILogger
        {
            public ConcurrentQueue<(string Sql, double Milliseconds)> Executions { get; } = new();
            public ConcurrentQueue<(string Sql, object? Parameters)> Parameterized { get; } = new();
            public IReadOnlyList<KeyValuePair<string, object?>>? Last { get; set; }
            public bool JitDisabled { get; set; }
            public ILogger CreateLogger(string categoryName) => this;
            public void Dispose() { }
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (state is IReadOnlyList<KeyValuePair<string, object?>> command
                    && command.FirstOrDefault(pair => pair.Key == "CommandText").Value is string text
                    && command.FirstOrDefault(pair => pair.Key == "DurationMs").Value is { } milliseconds)
                {
                    Executions.Enqueue((text, Convert.ToDouble(milliseconds, System.Globalization.CultureInfo.InvariantCulture)));
                    Parameterized.Enqueue((text, command.FirstOrDefault(pair => pair.Key == "Parameters").Value));
                }
                if (state is IReadOnlyList<KeyValuePair<string, object?>> settings
                    && settings.Any(pair => pair.Key == "CommandText" && pair.Value is "SET LOCAL jit = off")) JitDisabled = true;
                if (state is IReadOnlyList<KeyValuePair<string, object?>> values
                    && values.Any(pair => pair.Key == "CommandText" && pair.Value is string sql && sql.Contains("WITH ORDINALITY", StringComparison.Ordinal)))
                {
                    Last = values;
                }
            }
        }
    }
}
