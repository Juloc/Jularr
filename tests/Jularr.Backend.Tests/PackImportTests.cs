using Jularr.Backend.Service.Core;
using Microsoft.Extensions.DependencyInjection;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Infrastructure.Sql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // After a season pack or multi-episode release, only the best version of each episode stays: the pack's file replaces the present one, goes again beside a present one that is as
    // good, or both stay. The title wants German, then Indonesian.
    [TestClass]
    public sealed class PackImportTests
    {
        private const string Web = "WEBDL-1080p";
        private const string BluRay = "Bluray-1080p";

        // A video of the series: the episodes it holds and the languages of its sound tracks (null: a track without one).
        private sealed record Video(string Name, int[] Episodes, string Quality, params string?[] Sound);

        [TestMethod]
        public Task PackBetter_ReplacesThePresentFile() => CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "ger")], "pack");

        [TestMethod]
        public Task PackEqual_GoesAgain() => CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], Web, "ger")], "old");

        [TestMethod]
        public Task PackWorse_GoesAgain() => CaseAsync([new("old", [1], BluRay, "ger")], [new("pack", [1], Web, "ger")], "old");

        [TestMethod]
        public Task WantedLanguageOnlyInThePresentFile_ThePackFileGoes() => CaseAsync([new("old", [1], Web, "ger", "ind")], [new("pack", [1], Web, "ger")], "old");

        [TestMethod]
        public Task WantedLanguageOnlyInThePackFile_BothStay() => CaseAsync([new("old", [1], BluRay, "ger")], [new("pack", [1], Web, "ind")], "old", "pack");

        [TestMethod]
        public async Task UnknownSoundTrack_OnEitherSide_BothStay()
        {
            await CaseAsync([new("old", [1], Web, "ger", null)], [new("pack", [1], BluRay, "ger")], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "ger", null)], "old", "pack");
        }

        [TestMethod]
        public async Task SeveralEpisodeFileOfThePack_GoesOnlyWhenPresentFilesHoldEveryEpisode()
        {
            await CaseAsync([new("one", [1], BluRay, "ger")], [new("pack", [1, 2], Web, "ger")], "one", "pack");
            await CaseAsync([new("one", [1], BluRay, "ger"), new("two", [2], BluRay, "ger")], [new("pack", [1, 2], Web, "ger")], "one", "two");
        }

        [TestMethod]
        public Task PresentFileWithSeveralEpisodes_NeverGoesForOneOfThem() => CaseAsync([new("both", [1, 2], Web, "ger")], [new("pack", [1], BluRay, "ger")], "both", "pack");

        [TestMethod]
        public Task KeepsSeveralReleases_NothingGoes() => CaseAsync([new("old", [1], BluRay, "ger")], [new("pack", [1], Web, "ger")], true, "old", "pack");

        // The pack's file of an episode that had none stays; the others are compared.
        [TestMethod]
        public Task EpisodeThatWasMissing_KeepsThePackFile() => CaseAsync([new("old", [1], BluRay, "ger")], [new("pack1", [1], Web, "ger"), new("pack2", [2], Web, "ger")], "old", "pack2");

        private static Task CaseAsync(Video[] present, Video[] pack, params string[] stays) => CaseAsync(present, pack, false, stays);

        private static async Task CaseAsync(Video[] present, Video[] pack, bool keepsReleases, params string[] stays)
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var mountId = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            var folder = Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Series")).FullName;
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync($"""
                UPDATE "InstanceSettings" SET "KeepsReleases" = {(keepsReleases ? "TRUE" : "FALSE")};
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 2, 'Example Show');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (901, 901);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (900, 901, 1, 1);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") VALUES (901, 901, 900, 2, 1), (902, 901, 900, 2, 2);
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (701, 901);
                INSERT INTO "WantedItemLanguageChains" ("WantedItemId", "FirstLanguage", "SecondLanguage", "UsesOriginal") VALUES (701, 'de', 'id', TRUE);
                """);

            var id = 0;
            foreach (var (video, isBrought) in present.Select(video => (video, false)).Concat(pack.Select(video => (video, true))))
            {
                id++;
                var path = video.Name + ".mkv";
                await File.WriteAllTextAsync(Path.Combine(folder, path), video.Name);
                await host.Fixture.RunSqlAsync($"""
                    INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES ({900 + id}, 901, 901);
                    INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES ({id}, 901, {900 + id}, {900 + video.Episodes[0]}, 1);
                    INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ProbedAt", "QualityKey")
                        VALUES ({id}, {rootId}, '{path}', 1, now(), {id}, now(), now(), '{video.Quality}');
                    """);
                foreach (var further in video.Episodes.Skip(1))
                {
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "MediaAssetAdditionalUnits" ("MediaAssetId", "WorkId", "WorkUnitId") VALUES ({id}, 901, {900 + further});""");
                }

                for (var index = 0; index < video.Sound.Length; index++)
                {
                    var language = video.Sound[index] is { } named ? "'" + named + "'" : "NULL";
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced") VALUES ({id}, {index + 1}, 2, {language}, FALSE, FALSE);""");
                }

                if (isBrought)
                {
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "PendingReplacements" ("MediaAssetId", "IsFromCollection") VALUES ({id}, TRUE);""");
                }
            }

            await using (var scope = host.Services.CreateAsyncScope())
            {
                await using var sql = new SqlContext(host.Fixture.Database);
                var context = new LogicContext(sql);
                context.SetTransactionalAccessCheck((_, _, _) => Task.CompletedTask);
                await scope.ServiceProvider.GetRequiredService<LibraryReplacements>().ReplaceProbedAsync(context, rootId, default);
            }

            var videos = present.Concat(pack).Select(video => video.Name).ToArray();
            CollectionAssert.AreEquivalent(stays, videos.Where(name => File.Exists(Path.Combine(folder, name + ".mkv"))).ToArray(), "files");
            Assert.AreEqual(stays.Length, (int)(long)(await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""))!);
            // A file that went was recorded, and the wish is as it was.
            Assert.AreEqual((long)(videos.Length - stays.Length), await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\" WHERE \"NextSearchAt\" IS NOT NULL"));
        }
    }
}
