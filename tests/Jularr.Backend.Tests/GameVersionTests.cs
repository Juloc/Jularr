using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Game.V1;

namespace Jularr.Backend.Tests
{
    // The versions of one game: each present file of it, what its name says, whether the browser plays it and the profile's own saves and play time.
    public sealed partial class GameSaveTests
    {
        private const string Europe = "Example Quest (Europe) (En,De) (Rev 1).gba";
        private const string Japan = "Example Quest (Japan).chd";

        [TestMethod]
        public async Task Versions_NameTheirRelease_AndCarryTheOwnSaveSetOnly()
        {
            await using var games = await Games.StartAsync();
            var (asset, work, gba, disc) = await ThreeVersionsAsync(games);
            await games.SaveAsync(asset, Memory);
            await games.Host.Fixture.RunSqlAsync("INSERT INTO \"MediaProgress\" (\"ProfileId\", \"WorkId\", \"ProgressPositionTypeId\", \"PositionMs\") SELECT \"ProfileId\", " + work + ", 3, 90000 FROM \"GameSaves\"");

            var versions = await VersionsAsync(games, work);

            CollectionAssert.AreEqual(new[] { asset, gba, disc }, versions.Select(version => version.MediaAssetId).ToArray());
            CollectionAssert.AreEqual(new[] { "eq.sfc", Europe, Japan }, versions.Select(version => version.FileName).ToArray());
            CollectionAssert.AreEqual(new[] { "Super Nintendo", "Game Boy Advance", "PlayStation" }, versions.Select(version => version.System).ToArray());
            CollectionAssert.AreEqual(new[] { "snes9x", "mgba", null }, versions.Select(version => version.Emulator).ToArray());
            // the verified dump names the release of eq.sfc, whose own name says nothing
            CollectionAssert.AreEqual(new[] { "USA", "Europe", "Japan" }, versions.Select(version => string.Join(',', version.Regions)).ToArray());
            CollectionAssert.AreEqual(new[] { "", "En,De", "" }, versions.Select(version => string.Join(',', version.Languages)).ToArray());
            CollectionAssert.AreEqual(new[] { null, "Rev 1", null }, versions.Select(version => version.Revision).ToArray());
            Assert.IsTrue(versions[0] is { GameSaveId: not null, SavedAt: not null, IsSaveLinked: true });
            Assert.IsTrue(versions.Skip(1).All(version => version is { GameSaveId: null, SavedAt: null, IsSaveLinked: false }));
            Assert.IsTrue(versions.All(version => version.PlayedMs == 90000 && version.PlayedAt is not null));

            // another profile's saves and play time are not the person's
            const string other = "(SELECT profile.\"Id\" FROM \"Profiles\" AS profile WHERE profile.\"Id\" <> @Old ORDER BY profile.\"Id\" LIMIT 1)";
            await games.Host.Fixture.RunSqlAsync("UPDATE \"GameSaves\" SET \"ProfileId\" = " + other.Replace("@Old", "\"GameSaves\".\"ProfileId\""));
            await games.Host.Fixture.RunSqlAsync("UPDATE \"MediaProgress\" SET \"ProfileId\" = " + other.Replace("@Old", "\"MediaProgress\".\"ProfileId\""));
            var foreign = await VersionsAsync(games, work);
            Assert.AreEqual(3, foreign.Length);
            Assert.IsTrue(foreign.All(version => version is { GameSaveId: null, SavedAt: null, IsSaveLinked: false, PlayedMs: 0, PlayedAt: null }));

            await games.Host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaTypeId\", \"IsBlocked\") SELECT \"Id\", 7, TRUE FROM \"Profiles\"");
            Assert.AreEqual(0, (await VersionsAsync(games, work)).Length);
        }

        [TestMethod]
        public async Task Versions_AFileWithoutAPlatform_IsPlayedByItsExtension_AndAMissingFileIsNoVersion()
        {
            await using var games = await Games.StartAsync();
            var (_, work, gba, disc) = await ThreeVersionsAsync(games);
            await games.Host.Fixture.RunSqlAsync("DELETE FROM \"GameReleases\"; DELETE FROM \"GameRoms\"");

            var versions = await VersionsAsync(games, work);

            CollectionAssert.AreEqual(new string?[] { null, null, null }, versions.Select(version => version.System).ToArray());
            CollectionAssert.AreEqual(new[] { "snes9x", "mgba", null }, versions.Select(version => version.Emulator).ToArray());

            await games.Host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" SET \"MissingSince\" = now() WHERE \"MediaAssetId\" = " + gba);
            CollectionAssert.DoesNotContain((await VersionsAsync(games, work)).Select(version => version.MediaAssetId).ToList(), gba);
            Assert.AreEqual(2, (await VersionsAsync(games, work)).Length);
            Assert.AreNotEqual(gba, disc);
        }

        // The scanned eq.sfc, known to a dump list as a USA release, and two more files of the same game.
        private static async Task<(long Asset, long Work, long Gba, long Disc)> ThreeVersionsAsync(Games games)
        {
            var asset = await games.AssetAsync("eq.sfc");
            var work = await games.WorkAsync(asset);
            await games.Host.Fixture.RunSqlAsync($"""
                INSERT INTO "GamePlatforms" ("IgdbId", "Name") VALUES (19, 'Super Nintendo'), (24, 'Game Boy Advance'), (7, 'PlayStation') ON CONFLICT ("IgdbId") DO UPDATE SET "Name" = EXCLUDED."Name";
                INSERT INTO "GameRoms" ("Sha1", "GameRomCatalogId", "Name")
                SELECT '{Convert.ToHexStringLower(SHA1.HashData(Rom))}', min("Id"), 'Example Quest (USA)' FROM "GameRomCatalogs";
                INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId")
                SELECT asset."WorkVersionId", platform."Id" FROM "MediaAssets" AS asset CROSS JOIN "GamePlatforms" AS platform WHERE asset."Id" = {asset} AND platform."IgdbId" = 19
                ON CONFLICT ("WorkVersionId") DO UPDATE SET "GamePlatformId" = EXCLUDED."GamePlatformId";
                """);

            async Task<long> AddAsync(string fileName, int igdbId)
            {
                await games.Host.Fixture.RunSqlAsync($"""
                    WITH version AS (
                        INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId")
                        SELECT first."WorkId", first."WorkEditionId" FROM "WorkVersions" AS first JOIN "MediaAssets" AS asset ON asset."WorkVersionId" = first."Id" WHERE asset."Id" = {asset}
                        RETURNING "Id", "WorkId"
                    ), released AS (
                        INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId") SELECT version."Id", platform."Id" FROM version CROSS JOIN "GamePlatforms" AS platform WHERE platform."IgdbId" = {igdbId}
                    ), added AS (
                        INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "WorkId", "Id", 5 FROM version RETURNING "Id"
                    )
                    INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                    SELECT file."LibraryRootId", 'Retro/{fileName}', 1, now(), added."Id", now() FROM added CROSS JOIN "StoredFiles" AS file WHERE file."MediaAssetId" = {asset};
                    """);
                return await games.AssetAsync(fileName);
            }

            return (asset, work, await AddAsync(Europe, 24), await AddAsync(Japan, 7));
        }

        private static async Task<GameVersionV1[]> VersionsAsync(Games games, long work)
        {
            using var response = await games.Host.SendAsync(HttpMethod.Get, "/api/v1/games/works/" + work + "/versions");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return [.. (await response.Content.ReadFromJsonAsync<BaseDataList<GameVersionV1>>())!];
        }
    }
}
