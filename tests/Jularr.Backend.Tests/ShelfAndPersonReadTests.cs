using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Npgsql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // The two reads whose statement shape carries their speed: they still answer with the right titles.
    [TestClass]
    public sealed class ShelfAndPersonReadTests
    {
        [TestMethod]
        public async Task Shelves_WithSeveralScopesAndArrayFilters_EachReadTheirOwnTitlesInOrder()
        {
            await using var host = await Host.CreateAsync(media: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "Popularity", "ImageUrl", "GenreIds", "TagIds") VALUES
                    (10, 1, 'Cedar', 'tmdb_movie', 10, 'https://images.example.com/10.jpg', '{1,2}', '{5}'),
                    (11, 1, 'Birch', 'tmdb_movie', 20, 'https://images.example.com/11.jpg', '{1}', '{6}'),
                    (12, 1, 'Aspen', 'tmdb_movie', 5, 'https://images.example.com/12.jpg', '{2}', '{}');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (10, 'tmdb_movie', '10'), (11, 'tmdb_movie', '11'), (12, 'tmdb_movie', '12');
                """);

            ExternalWorkShelfData Shelf(int number, DiscoverSort? sort = null, DiscoverFeedType? feed = null) => new(number, "tmdb_movie", MediaType.Movie, null, feed, sort);
            var shelves = new[]
            {
                Shelf(0, DiscoverSort.Popularity),
                new ExternalWorkShelfData(1, "tmdb_movie", MediaType.Movie, null, sort: DiscoverSort.Title) { Genres = [2] },
                Shelf(2, feed: DiscoverFeedType.Popular),
                new ExternalWorkShelfData(3, "tmdb_movie", MediaType.Movie, null, sort: DiscoverSort.Popularity) { Tags = [5] },
                new ExternalWorkShelfData(4, "tmdb_movie", MediaType.Movie, null, sort: DiscoverSort.Popularity) { AnyGenres = [1, 2] },
                new ExternalWorkShelfData(5, "anilist", MediaType.Movie, null, sort: DiscoverSort.Popularity)
            };
            var statement = ExternalWorkLogic.ShelfStatement(new ExternalWorkShelfQueryData(shelves, 101, new DateOnly(2026, 1, 1)));

            var read = new List<(int Shelf, long Work)>();
            await using var connection = await host.Fixture.Database.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(statement.Statement, connection);
            command.Parameters.AddRange(SqlExecutor.Bind(statement));
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    read.Add((reader.GetInt32(reader.GetOrdinal("Shelf")), reader.GetInt64(reader.GetOrdinal("WorkId"))));
                }
            }

            CollectionAssert.AreEqual(new[]
            {
                (0, 11L), (0, 10L), (0, 12L),
                (1, 12L), (1, 10L),
                (2, 11L), (2, 10L), (2, 12L),
                (3, 10L),
                // Both genres first, then by popularity.
                (4, 10L), (4, 11L), (4, 12L)
            }, read);
        }

        [TestMethod]
        public async Task PersonWorks_ListEachCreditedTitleOnce_PageByPage()
        {
            await using var host = await Host.CreateAsync(media: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (10, 1, 'Later', 2020), (11, 1, 'Earlier', 2001), (12, 1, 'Without them', 1999);
                INSERT INTO "People" ("Id", "Name") VALUES (1, 'Person One'), (2, 'Person Two');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 1, 1, 1), (10, 1, 2, 1), (11, 1, 1, 1), (12, 2, 1, 1);
                """);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());

            foreach (var (query, expected) in new[] { ("", new[] { 11L, 10L }), ("?page=1&pageSize=1", new[] { 11L }), ("?page=2&pageSize=1", new[] { 10L }) })
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/people/1/works" + query);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                CollectionAssert.AreEqual(expected, (await response.Content.ReadFromJsonAsync<PageResult<LibraryItemV1>>())!.Items.Select(item => item.Id).ToArray(), query);
            }
        }
    }
}
