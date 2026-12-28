using Jularr.Backend.Tests.Infrastructure;
using System.Reflection;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Localization;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Localization;
using Jularr.Backend.Data.Public.Localization.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Localization;
using Jularr.Backend.Service.Core.Localization;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Localization.V1;
using Jularr.Backend.Service.User.Localization.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Fixture = Jularr.Backend.Tests.ProfileReferenceVerticalTests.ProfileFixture;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class UiLocalizationTests
    {
        [TestMethod]
        public async Task Synchronization_Idempotent_PreservesManualContextAndTranslations()
        {
            await using var fixture = await Fixture.CreateAsync();
            await SynchronizeAsync(fixture, new UiTextResource("greeting", "Hello {name}"));
            var id = await ScalarAsync<long>(fixture, "SELECT \"Id\" FROM \"UiTranslationMessages\" WHERE \"Key\" = 'greeting'");
            await MutateAsync(fixture, context => context.UpdateUiDescriptionAsync(
                new UiDescriptionUpdateData(id, 1, "Friendly greeting. Preserve the name placeholder."), default));
            await MutateAsync(fixture, context => context.SaveUiTranslationAsync(
                new UiTranslationSaveData(1, id, 2, "Hallo {name}", UiTranslationStatusType.Manual), default));
            var version = await ScalarAsync<long>(fixture, "SELECT \"CatalogVersion\" FROM \"UiLocales\" WHERE \"Id\" = 1");

            await SynchronizeAsync(fixture, new UiTextResource("greeting", "Hello {name}"));
            Assert.AreEqual(version, await ScalarAsync<long>(fixture, "SELECT \"CatalogVersion\" FROM \"UiLocales\" WHERE \"Id\" = 1"));
            await SynchronizeAsync(fixture, new UiTextResource("greeting", "Welcome {name}"));
            await MutateAsync(fixture, context => context.SaveUiTranslationAsync(
                new UiTranslationSaveData(1, id, 3, "Willkommen {name}", UiTranslationStatusType.Generated), default));
            Assert.AreEqual("Hallo {name}", await ScalarAsync<string>(fixture, "SELECT \"Text\" FROM \"UiTranslations\""));
            Assert.AreEqual("Friendly greeting. Preserve the name placeholder.",
                await ScalarAsync<string>(fixture, "SELECT \"Description\" FROM \"UiTranslationMessages\" WHERE \"Key\" = 'greeting'"));

            // A stale administrator edit must not silently overwrite another edit.
            await Assert.ThrowsExactlyAsync<DataValidationException>(() => MutateAsync(fixture,
                context => context.UpdateUiDescriptionAsync(new UiDescriptionUpdateData(id, 1, "Stale edit"), default)));
            Assert.AreEqual(3L, await ScalarAsync<long>(fixture, "SELECT \"Version\" FROM \"UiTranslationMessages\" WHERE \"Key\" = 'greeting'"));
        }

        [TestMethod]
        public async Task Bundle_ExactParentEnglish_RefreshesVersionsAndSkipsOutdated()
        {
            await using var fixture = await Fixture.CreateAsync();
            await SynchronizeAsync(fixture, new UiTextResource("a", "English A"),
                new UiTextResource("b", "English B"), new UiTextResource("c", "English C"));
            await fixture.RunSqlAsync(
                """
                INSERT INTO "UiLocales" ("Id", "Locale", "Name") VALUES (4, 'de', 'Deutsch'), (5, 'de-CH', 'Schweiz');
                INSERT INTO "UiTranslations" ("UiLocaleId", "UiTranslationMessageId", "Text", "UiTranslationStatusTypeId", "MessageVersion")
                SELECT 4, "Id", 'Parent A', 3, "Version" FROM "UiTranslationMessages" WHERE "Key" = 'a';
                INSERT INTO "UiTranslations" ("UiLocaleId", "UiTranslationMessageId", "Text", "UiTranslationStatusTypeId", "MessageVersion")
                SELECT 5, "Id", 'Exact B', 4, "Version" FROM "UiTranslationMessages" WHERE "Key" = 'b';
                """);
            var time = new CatalogClock();
            using var cache = new UiLocalizationCache(time);
            var runtime = new ServiceRuntime(new SqlDatabase(fixture.Database),
                new ServiceGate(new SessionAuthentication(new SqlDatabase(fixture.Database)), new HttpContextAccessor(), new UserActivity(TimeProvider.System)), new ServiceTimings(TimeProvider.System));
            var service = runtime.Create(new ReadUiTextsV1(cache));
            var bundle = await service.ExecuteAsync<ReadUiTextsResultV1>(new ReadUiTextsParametersV1(5));
            Assert.AreEqual("Parent A", bundle["a"]);
            Assert.AreEqual("Exact B", bundle["b"]);
            Assert.AreEqual("English C", bundle["c"]);
            Assert.AreEqual("unregistered.key", bundle["unregistered.key"]);
            var requests = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                service.ExecuteAsync<ReadUiTextsResultV1>(new ReadUiTextsParametersV1(5))));
            Assert.IsTrue(requests.All(result => ReferenceEquals(bundle, result)));

            await SynchronizeAsync(fixture, new UiTextResource("a", "Changed A"));
            Assert.AreEqual((short)UiTranslationStatusType.Outdated,
                await ScalarAsync<short>(fixture, "SELECT \"UiTranslationStatusTypeId\" FROM \"UiTranslations\" WHERE \"UiLocaleId\" = 4"));
            time.Advance();
            var refreshed = await service.ExecuteAsync<ReadUiTextsResultV1>(new ReadUiTextsParametersV1(5));
            Assert.AreNotEqual(bundle.Version, refreshed.Version);
            Assert.AreEqual("Changed A", refreshed["a"]);
            Assert.AreEqual("Exact B", refreshed["b"]);

            await fixture.RunSqlAsync("UPDATE \"UiLocales\" SET \"IsEnabled\" = FALSE WHERE \"Id\" = 5");
            time.Advance();
            Assert.AreEqual("de", (await service.ExecuteAsync<ReadUiTextsResultV1>(new ReadUiTextsParametersV1(5))).Locale);
            Assert.AreEqual("en", (await service.ExecuteAsync<ReadUiTextsResultV1>(new ReadUiTextsParametersV1(999))).Locale);

            // A warm Public read needs no connection, but still applies canonical parameter validation.
            await using var unavailable = new NpgsqlDataSourceBuilder(
                "Host=127.0.0.1;Port=1;Username=unused;Database=unused;Timeout=1").Build();
            var offlineRuntime = new ServiceRuntime(new SqlDatabase(unavailable),
                new ServiceGate(new SessionAuthentication(new SqlDatabase(unavailable)), new HttpContextAccessor(), new UserActivity(TimeProvider.System)), new ServiceTimings(TimeProvider.System));
            var offlineService = offlineRuntime.Create(new ReadUiTextsV1(cache));
            Assert.AreEqual("English C", (await offlineService.ExecuteAsync<ReadUiTextsResultV1>(new ReadUiTextsParametersV1(999)))["c"]);
            await Assert.ThrowsExactlyAsync<DataValidationException>(() =>
                offlineService.ExecuteAsync<ReadUiTextsResultV1>(new ReadUiTextsParametersV1(0)));

            // The API adapter exposes the same services and JSON contract without authentication.
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Configuration["JULARR_DB"] = fixture.ConnectionString;
            builder.Services.AddJularrServices(builder.Configuration).WithTestInstalledSchema(fixture.ConnectionString);
            builder.Services.AddJularrLocalization([]);
            await using var app = builder.Build();
            app.UseExceptionHandler();
            app.UseRateLimiter();
            app.MapJularrServices();
            await app.StartAsync();
            using var client = app.GetTestClient();
            var response = await client.GetFromJsonAsync<ReadUiTextsResultV1>("/api/v1/localization/texts/5");
            Assert.AreEqual("de", response!.Locale);
            Assert.AreEqual("Changed A", response["a"]);
            var narrowed = await client.GetFromJsonAsync<ReadUiTextsResultV1>("/api/v1/localization/texts/5?prefix=a");
            CollectionAssert.AreEquivalent(new[] { "a" }, narrowed!.Texts.Keys.ToArray());
            var locales = await client.GetFromJsonAsync<BaseDataList<UiLocaleDetailsV1>>("/api/v1/localization/locales");
            Assert.IsNotNull(locales);
            Assert.IsTrue(locales.Any(locale => locale.Locale == "en"));
            Assert.IsFalse(locales.Any(locale => locale.Id == 5));
            Assert.AreEqual(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/localization/texts/0")).StatusCode);
        }

        [TestMethod]
        public async Task CurrentTexts_FollowTheProfileLanguage_AndAPrefixKeepsOnlyItsKeys()
        {
            await using var fixture = await Fixture.CreateAsync();
            await SynchronizeAsync(fixture, new UiTextResource("tv.play", "Play"), new UiTextResource("tv.back", "Back"),
                new UiTextResource("web.title", "Library"));
            // Profile A speaks de-DE (locale 1): the TV gets its German text, an untranslated key in English.
            await fixture.RunSqlAsync(
                """
                INSERT INTO "UiTranslations" ("UiLocaleId", "UiTranslationMessageId", "Text", "UiTranslationStatusTypeId", "MessageVersion")
                SELECT 1, "Id", 'Abspielen', 4, "Version" FROM "UiTranslationMessages" WHERE "Key" = 'tv.play';
                """);
            using var cache = new UiLocalizationCache(new CatalogClock());
            var service = new ServiceRuntime(new SqlDatabase(fixture.Database), fixture.NewGate(), new ServiceTimings(TimeProvider.System))
                .Create(new ReadCurrentUiTextsV1(cache));

            var tv = await service.ExecuteAsync<ReadUiTextsResultV1>(new ReadCurrentUiTextsParametersV1("tv."));
            Assert.AreEqual("de-DE", tv.Locale);
            CollectionAssert.AreEquivalent(new[] { "tv.back", "tv.play" }, tv.Texts.Keys.ToArray());
            Assert.AreEqual("Abspielen", tv["tv.play"]);
            Assert.AreEqual("Back", tv["tv.back"]);

            var all = await service.ExecuteAsync<ReadUiTextsResultV1>(new ReadCurrentUiTextsParametersV1());
            Assert.AreEqual("Library", all["web.title"]);
        }

        [TestMethod]
        public async Task Translation_PlaceholderFailure_RollsBackAndConstraintsRejectDuplicates()
        {
            await using var fixture = await Fixture.CreateAsync();
            await SynchronizeAsync(fixture, new UiTextResource("named", "Hello {name}"));
            var id = await ScalarAsync<long>(fixture, "SELECT \"Id\" FROM \"UiTranslationMessages\" WHERE \"Key\" = 'named'");
            await Assert.ThrowsExactlyAsync<DataValidationException>(() => MutateAsync(fixture, async context =>
            {
                await context.UpdateUiDescriptionAsync(new UiDescriptionUpdateData(id, 1, "Greeting"), default);
                await context.SaveUiTranslationAsync(new UiTranslationSaveData(1, id, 2, "Hallo", UiTranslationStatusType.Manual), default);
            }));
            Assert.AreEqual(1L, await ScalarAsync<long>(fixture, "SELECT \"Version\" FROM \"UiTranslationMessages\" WHERE \"Key\" = 'named'"));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => fixture.RunSqlAsync(
                "INSERT INTO \"UiTranslationMessages\" (\"Key\", \"EnglishText\") VALUES ('named', 'Duplicate')"));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => fixture.RunSqlAsync(
                "INSERT INTO \"UiTranslations\" (\"UiLocaleId\", \"UiTranslationMessageId\", \"MessageVersion\", \"UiTranslationStatusTypeId\") VALUES (1, 999, 1, 99)"));
            Assert.ThrowsExactly<InvalidOperationException>(() => new ServiceCollection().AddJularrLocalization(
                [new UiTextResource("same.key", "First"), new UiTextResource("same.key", "Conflicting")]));
        }

        [TestMethod]
        public async Task ShippedLanguages_RenewTheirTexts_ButNeverWhatSomeoneWrote()
        {
            await using var fixture = await Fixture.CreateAsync();
            UiTextResource[] resources = [new("greet", "Hello {name}"), new("bye", "Bye"), new("count", "{0} titles")];
            UiTextCatalog Catalog(string locale, bool reviewed, string greeting) => new(locale, "Shipped " + locale, false, reviewed, true, new Dictionary<string, (string, string)>
            {
                ["greet"] = ("Hello {name}", greeting), ["bye"] = ("Goodbye", "Tschüss"), ["count"] = ("{0} titles", "Titel"), ["gone"] = ("Gone", "Weg")
            });

            // A reviewed language arrives with the texts made for the current English and with its placeholders; the rest stays missing.
            await SynchronizeAsync(fixture, [Catalog("xx", true, "Hallo {name}")], resources);
            var locale = await ScalarAsync<long>(fixture, "SELECT \"Id\" FROM \"UiLocales\" WHERE \"Locale\" = 'xx'");
            Assert.AreEqual("greet=Hallo {name}:3", await ScalarAsync<string>(fixture, $"""
                SELECT string_agg(message."Key" || '=' || translation."Text" || ':' || translation."UiTranslationStatusTypeId", ',')
                FROM "UiTranslations" AS translation JOIN "UiTranslationMessages" AS message ON message."Id" = translation."UiTranslationMessageId"
                WHERE translation."UiLocaleId" = {locale}
                """));

            // A reviewed text follows the next shipped one although its English stayed the same.
            await SynchronizeAsync(fixture, [Catalog("xx", true, "Hi {name}")], resources);
            Assert.AreEqual("Hi {name}:3", await ScalarAsync<string>(fixture, $"""
                SELECT "Text" || ':' || "UiTranslationStatusTypeId" FROM "UiTranslations" WHERE "UiLocaleId" = {locale}
                """));

            // What someone wrote stays; a machine-made text follows the next shipped one.
            await fixture.RunSqlAsync($"UPDATE \"UiTranslations\" SET \"Text\" = 'Servus {{name}}', \"UiTranslationStatusTypeId\" = 4 WHERE \"UiLocaleId\" = {locale}");
            await SynchronizeAsync(fixture, [Catalog("xx", true, "Grüß dich {name}"), Catalog("yy", false, "Hei {name}")], resources);
            await SynchronizeAsync(fixture, [Catalog("yy", false, "Hej {name}")], resources);
            Assert.AreEqual("xx:Servus {name}:4,yy:Hej {name}:2", await ScalarAsync<string>(fixture, """
                SELECT string_agg(locale."Locale" || ':' || translation."Text" || ':' || translation."UiTranslationStatusTypeId", ',' ORDER BY locale."Locale")
                FROM "UiTranslations" AS translation JOIN "UiLocales" AS locale ON locale."Id" = translation."UiLocaleId"
                JOIN "UiTranslationMessages" AS message ON message."Id" = translation."UiTranslationMessageId" WHERE message."Key" = 'greet'
                """));
        }

        [TestMethod]
        public void GermanCatalog_ErrorsGenresAndCatalogFields_FollowTheCurrentEnglish()
        {
            var german = Jularr.Frontend.Localization.UiCatalogs.Load().Single(catalog => catalog.Locale == "de").Texts;
            var sources = ServiceErrorResources.English.Concat(Jularr.Frontend.Localization.UiResources.English)
                .Where(resource => resource.Key.StartsWith("errors.", StringComparison.Ordinal) || resource.Key.StartsWith("genre.", StringComparison.Ordinal) || resource.Key == "admin.catalog.requestsPerMinute")
                .ToArray();

            Assert.IsTrue(sources.Any(resource => resource.Key == "errors.health_degraded") && sources.Any(resource => resource.Key == "genre.comedy"));
            var wrong = sources.Where(resource => !german.TryGetValue(resource.Key, out var text) || text.Item1 != resource.EnglishText || string.IsNullOrWhiteSpace(text.Item2) || text.Item2 == text.Item1 && resource.Key.StartsWith("errors.", StringComparison.Ordinal))
                .Select(resource => resource.Key).ToArray();
            Assert.AreEqual(0, wrong.Length, "Missing or outdated German texts: " + string.Join(", ", wrong));
            Assert.AreEqual("Komödie", german["genre.comedy"].Item2);
        }

        // The wanted pages show a target's last outcome by its key; a key without a text breaks them.
        [TestMethod]
        [DataRow("acquisition_rate_limited")]
        [DataRow("in_use")]
        [DataRow("search_failed")]
        public void AcquisitionOutcome_KeysTheSearchRecords_HaveEnglishAndGermanTexts(string key)
        {
            var german = Jularr.Frontend.Localization.UiCatalogs.Load().Single(catalog => catalog.Locale == "de").Texts;
            Assert.IsTrue(Jularr.Frontend.Localization.UiResources.English.Any(resource => resource.Key == "acquisition.outcome." + key));
            Assert.IsTrue(german.TryGetValue("acquisition.outcome." + key, out var text) && !string.IsNullOrWhiteSpace(text.Item2));
        }

        [TestMethod]
        public void GermanCatalog_EveryText_FollowsTheCurrentEnglish()
        {
            // An entry whose English no longer matches the code is ignored, and the page shows English in the German interface.
            var german = Jularr.Frontend.Localization.UiCatalogs.Load().Single(catalog => catalog.Locale == "de").Texts;
            var outdated = Jularr.Frontend.Localization.UiResources.English
                .Where(resource => german.TryGetValue(resource.Key, out var text) && text.Item1 != resource.EnglishText)
                .Select(resource => resource.Key).ToArray();
            Assert.AreEqual(0, outdated.Length, "German texts that follow an older English: " + string.Join(", ", outdated));
        }

        // The catalogs that have every text of the iPhone and iPad app, beside the English of UiResources. A further language
        // needs its texts in its catalog and its locale here.
        private static readonly string[] AppleAppLanguages = ["de", "id"];

        [TestMethod]
        public void AppleAppKeys_EveryAppLanguage_HasThemForTheCurrentEnglishWithTheSamePlaceholders()
        {
            var keys = AppleAppKeys();
            var english = Jularr.Frontend.Localization.UiResources.English.ToDictionary(resource => resource.Key, resource => resource.EnglishText, StringComparer.Ordinal);
            var catalogs = Jularr.Frontend.Localization.UiCatalogs.Load();
            static string Placeholders(string text) => string.Join(',', Regex.Matches(text, @"\{\d+\}").Select(match => match.Value).Order(StringComparer.Ordinal));

            Assert.IsTrue(keys.Length > 0 && keys.Distinct(StringComparer.Ordinal).Count() == keys.Length);
            var wrong = keys.Where(key => !english.ContainsKey(key)).Select(key => "en " + key)
                .Concat(AppleAppLanguages.Select(locale => catalogs.Single(catalog => catalog.Locale == locale)).SelectMany(catalog => keys.Where(key => english.ContainsKey(key)
                        && (!catalog.Texts.TryGetValue(key, out var text) || text.Item1 != english[key] || string.IsNullOrWhiteSpace(text.Item2)
                            || Placeholders(text.Item2) != Placeholders(english[key])))
                    .Select(key => catalog.Locale + " " + key)))
                .ToArray();
            Assert.AreEqual(0, wrong.Length, "Missing, outdated or broken Apple app texts: " + string.Join(", ", wrong));
        }

        [TestMethod]
        public void TvPhoneAndMediaKeys_Indonesian_HasEveryGermanKeyWithTheSamePlaceholders()
        {
            var catalogs = Jularr.Frontend.Localization.UiCatalogs.Load();
            var german = catalogs.Single(catalog => catalog.Locale == "de").Texts;
            var indonesian = catalogs.Single(catalog => catalog.Locale == "id").Texts;
            static bool Covered(string key) => key.StartsWith("tv.", StringComparison.Ordinal) || key.StartsWith("mobile.", StringComparison.Ordinal)
                || key.StartsWith("media.", StringComparison.Ordinal);
            static string Placeholders(string text) => string.Join(',', Regex.Matches(text, @"\{\d+\}").Select(match => match.Value).Order(StringComparer.Ordinal));

            var keys = german.Keys.Where(Covered).ToArray();
            Assert.IsTrue(keys.Length > 0);
            var wrong = keys.Where(key => !indonesian.TryGetValue(key, out var text) || string.IsNullOrWhiteSpace(text.Item2)
                || Placeholders(text.Item2) != Placeholders(german[key].Item1)).ToArray();
            Assert.AreEqual(0, wrong.Length, "Missing or broken Indonesian texts: " + string.Join(", ", wrong));
        }

        // Every key the Apple app shows, one per line.
        private static string[] AppleAppKeys()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jularr.sln")))
            {
                directory = directory.Parent;
            }

            return File.ReadAllLines(Path.Combine(directory!.FullName, "src", "Jularr.Frontend", "Localization", "apple-keys.txt"));
        }

        private static Task SynchronizeAsync(Fixture fixture, params UiTextResource[] resources) => SynchronizeAsync(fixture, [], resources);

        private static async Task SynchronizeAsync(Fixture fixture, UiTextCatalog[] catalogs, params UiTextResource[] resources)
        {
            var services = new ServiceCollection();
            services.AddSingleton(new SqlDatabase(fixture.Database));
            services.AddKeyedSingleton(SqlLane.Worker, new SqlDatabase(fixture.Database, SqlLane.Worker));
            services.AddJularrLocalization(resources, catalogs);
            // The fixture retains ownership of its data source; this provider is registration-only.
            using var provider = services.BuildServiceProvider();
            foreach (var hosted in provider.GetServices<IHostedService>())
            {
                await hosted.StartAsync(default);
            }
        }

        private static async Task MutateAsync(Fixture fixture, Func<LogicContext, Task> action)
        {
            await using var sql = new SqlContext(fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadWrite);
            var context = (LogicContext)Activator.CreateInstance(typeof(LogicContext),
                BindingFlags.Instance | BindingFlags.NonPublic, null, [sql], null)!;
            await action(context);
            await sql.CommitAsync();
        }

        private static async Task<T> ScalarAsync<T>(Fixture fixture, string statement)
        {
            await using var connection = await fixture.Database.OpenConnectionAsync();
            await using var sql = new NpgsqlCommand(statement, connection);
            return (T)(await sql.ExecuteScalarAsync())!;
        }

        private sealed class CatalogClock : TimeProvider
        {
            private DateTimeOffset _now = DateTimeOffset.UtcNow;
            public override DateTimeOffset GetUtcNow() => _now;
            public void Advance() => _now = _now.AddSeconds(31);
        }
    }
}
