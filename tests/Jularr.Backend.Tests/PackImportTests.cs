using Jularr.Backend.Service.Core;
using Microsoft.Extensions.DependencyInjection;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Integrations.Data.Storage;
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
        private sealed record Video(string Name, int[] Episodes, string Quality, params string?[] Sound)
        {
            public string? File { get; init; }
            // The release the file was imported as; files of one import share it.
            public string? Release { get; init; }
            // The transaction of the import that recorded the file.
            public string? ImportedAt { get; init; }
            public long? DurationMs { get; init; } = 2_400_000;
            // The size the database has, when the storage holds another; NotThere: the storage has no file.
            public long? RecordedSize { get; init; }
            public bool NotThere { get; init; }
            // The size of the picture as the file itself says.
            public (int Width, int Height)? Picture { get; init; }
            public string?[] SubtitleTracks { get; init; } = [];
            public string[] Beside { get; init; } = [];
            // The index of a sound track and its title.
            public (int Track, string Title)[] Titles { get; init; } = [];
        }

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

        // Two files of one import are parts or an extra and its episode, not versions: neither goes, also not when they are analysed one scan after the other.
        [TestMethod]
        public async Task FilesOfOneImport_AreNeverComparedWithEachOther()
        {
            const string release = "Example.Show.S01.German.1080p.WEB-DL.H264-GRP";
            await CaseAsync([new("part1", [1], Web, "ger") { Release = release }], [new("part2", [1], Web, "ger") { Release = release }], "part1", "part2");
            await CaseAsync([new("part1", [1], Web, "ger") { Release = release }], [new("part2", [1], BluRay, "ger") { Release = release }], "part1", "part2");
            await CaseAsync([new("part1", [1], Web, "ger") { ImportedAt = "2020-01-02T00:00:00Z" }], [new("part2", [1], BluRay, "ger") { ImportedAt = "2020-01-02T00:00:00Z" }], "part1", "part2");
            await CaseAsync([new("part1", [1], Web, "ger") { Release = release, ImportedAt = "2020-01-02T00:00:00Z" }],
                [new("part2", [1], BluRay, "ger") { Release = "Other", ImportedAt = "2020-01-03T00:00:00Z" }], "part2");
        }

        // The file that stays holds at least nine tenths of the other's length, both read from the files.
        [TestMethod]
        public async Task ShorterFile_OrUnknownLength_BothStay()
        {
            await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "ger") { DurationMs = 1_900_000 }], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger") { DurationMs = 1_900_000 }], [new("pack", [1], Web, "ger")], "pack", "old");
            await CaseAsync([new("old", [1], Web, "ger") { DurationMs = null }], [new("pack", [1], BluRay, "ger")], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "ger") { DurationMs = null }], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "ger") { DurationMs = 2_160_000 }], "pack");
        }

        // A name that promises at least the same resolution over a much smaller picture: both stay. An honest lower name is the profile's choice.
        [TestMethod]
        public async Task SmallerPictureUnderABetterName_BothStay()
        {
            await CaseAsync([new("old", [1], Web, "ger") { Picture = (1920, 800) }], [new("pack", [1], BluRay, "ger") { Picture = (1280, 720) }], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger") { Picture = (1920, 1080) }], [new("pack", [1], BluRay, "ger") { Picture = (1920, 800) }], "pack");
            await CaseAsync([new("old", [1], Web, "ger") { Picture = (1280, 720) }], [new("pack", [1], BluRay, "ger") { Picture = (1920, 1080) }], "pack");
            await CaseAsync([new("old", [1], Web, "ger") { Picture = (1920, 1080) }], [new("pack", [1], BluRay, "ger")], "pack");
        }

        // The file that takes the place is looked up in the storage: it is there with its recorded size.
        [TestMethod]
        public async Task StayingFile_NotInStorageOrOfAnotherSize_NothingGoes()
        {
            await CaseAsync([new("old", [1], Web, "ger") { NotThere = true }], [new("pack", [1], Web, "ger")], "pack");
            await CaseAsync([new("old", [1], BluRay, "ger") { RecordedSize = 999 }], [new("pack", [1], Web, "ger")], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "ger") { RecordedSize = 999 }], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "ger") { NotThere = true }], "old");
        }

        // A name with a mark of an episode that is not recorded for the file holds more than the library knows.
        [TestMethod]
        public async Task EpisodeMarksBeyondTheRecordedUnits_NothingGoes()
        {
            await CaseAsync([new("Show.S01E01E02", [1], Web, "ger")], [new("pack", [1], BluRay, "ger")], "Show.S01E01E02", "pack");
            await CaseAsync([new("old", [1], Web, "ger")], [new("Show.S01E01-02", [1], BluRay, "ger")], "old", "Show.S01E01-02");
            await CaseAsync([new("old", [1], BluRay, "ger")], [new("Show - S01E01 + S01E03", [1], Web, "ger")], "old", "Show - S01E01 + S01E03");
            await CaseAsync([new("Show - S02E01", [1], Web, "ger")], [new("pack", [1], BluRay, "ger")], "Show - S02E01", "pack");
            await CaseAsync([new("Show.S01E01-E02.720p-GRP", [1, 2], Web, "ger")], [new("Show.S01E01E02.1080p", [1, 2], BluRay, "ger")], "Show.S01E01E02.1080p");
        }

        // A subtitle of no known language could be a wanted one.
        [TestMethod]
        public async Task SubtitlesOfNoKnownLanguage_GoOnlyWhereTheStayingFileHasAsMany()
        {
            await CaseAsync([new("old", [1], Web, "ger") { SubtitleTracks = [null] }], [new("pack", [1], BluRay, "ger")], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger") { Beside = ["old.srt"] }], [new("pack", [1], BluRay, "ger")], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger") { SubtitleTracks = [null], Beside = ["old.srt"] }], [new("pack", [1], BluRay, "ger") { SubtitleTracks = [null] }], "old", "pack");
            await CaseAsync([new("old", [1], Web, "ger") { SubtitleTracks = [null] }], [new("pack", [1], BluRay, "ger") { Beside = ["pack.srt"] }], "pack");
            await CaseAsync([new("old", [1], Web, "ger") { Beside = ["old.forced.srt"] }], [new("pack", [1], BluRay, "ger")], "pack");
        }

        [TestMethod]
        public async Task SameNameAndSize_ThroughTwoPlaces_BothStay()
        {
            await CaseAsync([new("old", [1], Web, "ger") { File = "a/Show.S01E01.mkv" }], [new("old", [1], BluRay, "ger") { File = "b/Show.S01E01.mkv" }], "a/Show.S01E01", "b/Show.S01E01");
        }

        [TestMethod]
        public async Task CommentaryTrack_IsNoSoundOfItsLanguageForTheStayingFile()
        {
            foreach (var title in new[] { "Director's Commentary", "Kommentar", "Audio Description", "Descriptive", "Hörfassung", "Audiodeskription" })
            {
                await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "eng", "ger") { Titles = [(1, title)] }], "old", "pack");
            }

            await CaseAsync([new("old", [1], Web, "ger")], [new("pack", [1], BluRay, "eng", "ger") { Titles = [(1, "Stereo")] }], "pack");
        }

        [TestMethod]
        public void ExtrasOfAPack_AreNeverPlaced()
        {
            var files = new[] { "Extras/Title.S01E01.mkv", "Title.S01E01.mkv", "Title.S01E02-trailer.mkv", "Title.S01E02.mkv", "Zz/Featurettes/Title.S01E02.mkv" };
            var units = new[] { new TargetUnit(1, 1, 1, false), new TargetUnit(2, 1, 2, false) };
            var plan = ImportPlacementLogic.Plan(MediaType.Series, null, "Title", 2020, null, [.. files.Select(file => new StorageFile(file, 100, DateTime.UnixEpoch))],
                new NamingSet(new Dictionary<(MediaType, MediaSubtype?), string> { [(MediaType.Series, null)] = "{Title}/{Title} S{Season:00}E{Episode:00}" }), null, episodes: units);

            CollectionAssert.AreEquivalent(new[] { "Title.S01E01.mkv", "Title.S01E02.mkv" }, plan.Select(placement => placement.SourcePath).ToArray());
        }

        [TestMethod]
        public void FileOfAPackThatStatesItsOwnQuality_IsNamedByIt()
        {
            var files = new[] { "Title.S01E01.720p.HDTV.x264-GRP.mkv", "Title.S01E02.mkv" };
            var units = new[] { new TargetUnit(1, 1, 1, false), new TargetUnit(2, 1, 2, false) };
            var plan = ImportPlacementLogic.Plan(MediaType.Series, null, "Title", 2020, "Bluray-1080p", [.. files.Select(file => new StorageFile(file, 100, DateTime.UnixEpoch))],
                new NamingSet(new Dictionary<(MediaType, MediaSubtype?), string> { [(MediaType.Series, null)] = "{Title}/{Title} S{Season:00}E{Episode:00} [{Quality}]" }), null, episodes: units);

            CollectionAssert.AreEqual(new[] { "Title/Title S01E01 [HDTV-720p]", "Title/Title S01E02 [Bluray-1080p]" },
                plan.OrderBy(placement => placement.SourcePath, StringComparer.Ordinal).Select(placement => placement.TargetStem).ToArray());
        }

        [DataTestMethod]
        [DataRow("Show.S01E01E02E03.1080p", 1, 3)]
        [DataRow("Show.S01E01-E02-E03.1080p", 1, 3)]
        [DataRow("Show.S01E01.E02.1080p", 1, 2)]
        [DataRow("Show.S01E01-S01E02.1080p", 1, 2)]
        [DataRow("Show.S01E01-E02.1080p", 1, 2)]
        [DataRow("Show.S01E01-S02E02.1080p", 1, 1)]
        [DataRow("Show.S01E03.E02.1080p", 3, 3)]
        [DataRow("Show.S01E01.1080p.E02", 1, 1)]
        public void SeveralEpisodeMarks_AreTheWholeRange(string name, int first, int last)
        {
            var parsed = ReleaseParser.Parse(name);

            Assert.AreEqual(((int?)first, (int?)last), (parsed.EpisodeStart, parsed.EpisodeEnd));
        }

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
            var paths = new List<(string Path, bool Exists, int Beside)>();
            foreach (var (video, isBrought) in present.Select(video => (video, false)).Concat(pack.Select(video => (video, true))))
            {
                id++;
                var path = video.File ?? video.Name + ".mkv";
                if (!video.NotThere)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
                    await File.WriteAllTextAsync(Path.Combine(folder, path), video.Name);
                }

                paths.Add((path, !video.NotThere, video.Beside.Length));
                var size = video.RecordedSize ?? video.Name.Length;
                var duration = video.DurationMs?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "NULL";
                var release = video.Release is { } released ? "'" + released + "'" : "NULL";
                await host.Fixture.RunSqlAsync($"""
                    INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES ({900 + id}, 901, 901);
                    INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES ({id}, 901, {900 + id}, {900 + video.Episodes[0]}, 1);
                    INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ProbedAt", "QualityKey", "DurationMs", "ReleaseName")
                        VALUES ({id}, {rootId}, '{path}', {size}, now(), {id}, now(), now(), '{video.Quality}', {duration}, {release});
                    """);
                foreach (var further in video.Episodes.Skip(1))
                {
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "MediaAssetAdditionalUnits" ("MediaAssetId", "WorkId", "WorkUnitId") VALUES ({id}, 901, {900 + further});""");
                }

                for (var index = 0; index < video.Sound.Length; index++)
                {
                    var language = video.Sound[index] is { } named ? "'" + named + "'" : "NULL";
                    var title = video.Titles.FirstOrDefault(item => item.Track == index).Title is { } text ? "'" + text.Replace("'", "''") + "'" : "NULL";
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "Title", "IsDefault", "IsForced") VALUES ({id}, {index + 1}, 2, {language}, {title}, FALSE, FALSE);""");
                }

                if (video.Picture is { } picture)
                {
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Width", "Height", "IsDefault", "IsForced") VALUES ({id}, 0, 1, {picture.Width}, {picture.Height}, TRUE, FALSE);""");
                }

                for (var index = 0; index < video.SubtitleTracks.Length; index++)
                {
                    var language = video.SubtitleTracks[index] is { } named ? "'" + named + "'" : "NULL";
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced") VALUES ({id}, {20 + index}, 3, {language}, FALSE, FALSE);""");
                }

                for (var index = 0; index < video.Beside.Length; index++)
                {
                    await File.WriteAllTextAsync(Path.Combine(folder, video.Beside[index]), "1");
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES ({id * 100 + index}, {rootId}, '{video.Beside[index]}', 1, now(), {id}, now());""");
                }

                if (video.ImportedAt is { } at)
                {
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "ActivityEvents" ("ActivityEventTypeId", "OccurredAt", "StoredFileId", "WorkTitle") VALUES (3, '{at}', {id}, 'Example Show');""");
                }

                if (isBrought)
                {
                    await host.Fixture.RunSqlAsync($"""INSERT INTO "PendingReplacements" ("MediaAssetId", "IsFromCollection") VALUES ({id}, TRUE);""");
                }
            }

            var seededFiles = (long)(await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""))!;
            var seededEvents = (long)(await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\""))!;
            await using (var scope = host.Services.CreateAsyncScope())
            {
                await using var sql = new SqlContext(host.Fixture.Database);
                var context = new LogicContext(sql);
                context.SetTransactionalAccessCheck((_, _, _) => Task.CompletedTask);
                await scope.ServiceProvider.GetRequiredService<LibraryReplacements>().ReplaceProbedAsync(context, rootId, default);
            }

            var left = paths.Where(item => File.Exists(Path.Combine(folder, item.Path))).Select(item => item.Path[..^".mkv".Length]).ToArray();
            // A file the storage never had is not counted among those left.
            CollectionAssert.AreEquivalent(stays, left, "files");
            var gone = paths.Count(item => item.Exists) - left.Length;
            // Every file that went was recorded and its row is gone, also the subtitles beside a video that went; the wish is as it was.
            var goneBeside = paths.Where(item => item.Exists && !left.Contains(item.Path[..^".mkv".Length])).Sum(item => item.Beside);
            Assert.AreEqual(seededEvents + gone + goneBeside, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\""));
            Assert.AreEqual(paths.Count - gone, (int)(long)(await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%.mkv'"))!);
            Assert.AreEqual(seededFiles - gone - goneBeside, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\" WHERE \"NextSearchAt\" IS NOT NULL"));
        }
    }
}
