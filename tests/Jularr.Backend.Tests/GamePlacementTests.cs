using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Integrations.Data.Storage;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class GamePlacementTests
    {
        private const string Pc = "PC (Microsoft Windows)";
        private const string MegaDrive = "Sega Mega Drive/Genesis";

        private static StorageFile[] Files(params (string Path, long Size)[] files) => [.. files.Select(file => new StorageFile(file.Path, file.Size, DateTime.UnixEpoch))];

        private static IReadOnlyList<Data.Logic.Acquisition.ImportPlacementData> Plan(string? platform, params (string Path, long Size)[] files) =>
            ImportPlacementLogic.Plan(MediaType.Game, null, "Quest", 2000, null, Files(files), NamingPatternTests.Defaults, null, platform: platform);

        [TestMethod]
        public void Game_PcInstallerWithDataParts_IsPlacedAsOneRelease()
        {
            var placed = Plan(Pc, ("setup.exe", 10), ("setup-1.bin", 900), ("Redist/redist.exe", 500), ("unins000.exe", 600), ("readme.txt", 5), ("quest.nfo", 1));
            Assert.AreEqual("setup.exe", placed.Single(placement => placement.IsMedia).SourcePath);
            CollectionAssert.AreEquivalent(new[] { "setup.exe", "setup-1.bin", "Redist/redist.exe", "unins000.exe", "readme.txt" }, placed.Select(placement => placement.SourcePath).ToArray());
            var folders = placed.Where(placement => !placement.SourcePath.Contains('/')).Select(placement => Path.GetDirectoryName(placement.TargetStem)).Distinct().ToArray();
            Assert.AreEqual(1, folders.Length);
            Assert.IsTrue(placed.Single(placement => placement.SourcePath == "setup-1.bin").TargetStem.EndsWith("/setup-1", StringComparison.Ordinal));
        }

        [TestMethod]
        public void Game_PcMainFile_IsInstallerThenLargestExecutableThenLargestOther()
        {
            Assert.AreEqual("quest.iso", Plan(Pc, ("quest.iso", 100)).Single().SourcePath);
            Assert.AreEqual("big.exe", Plan(Pc, ("disc.iso", 900), ("big.exe", 20), ("small.exe", 10)).Single(placement => placement.IsMedia).SourcePath);
            Assert.AreEqual("install.msi", Plan(Pc, ("data.bin", 900), ("install.msi", 5), ("big.exe", 20)).Single(placement => placement.IsMedia).SourcePath);
            Assert.AreEqual("data.bin", Plan("PC", ("data.bin", 900), ("notes.pdf", 5)).Single(placement => placement.IsMedia).SourcePath);
        }

        [TestMethod]
        public void Game_MegaDriveRom_IsPlacedButNoReadme()
        {
            Assert.AreEqual(".md", Plan(MegaDrive, ("Quest (Europe).md", 100)).Single().Extension);
            Assert.AreEqual(0, Plan(MegaDrive, ("README.md", 100)).Count);
            Assert.AreEqual("quest.md", Plan(MegaDrive, ("README.md", 900), ("quest.md", 100)).Single(placement => placement.IsMedia).SourcePath);
        }

        [TestMethod]
        public void Game_PlatformFilesForAnotherPlatform_AreNotPlaced()
        {
            foreach (var platform in new[] { "Super Nintendo Entertainment System", "Nintendo Switch", null })
            {
                Assert.AreEqual(0, Plan(platform, ("setup.exe", 10), ("setup-1.bin", 900), ("quest.md", 100)).Count, platform);
            }
        }

        [TestMethod]
        public void Game_ChosenByHand_BecomesOneRelease()
        {
            var files = Files(("Quest/start.dat", 10), ("Quest/more.dat", 900), ("Quest/readme.txt", 1), ("Other/other.dat", 5), ("quest.nfo", 1));
            IReadOnlyList<Data.Logic.Acquisition.ImportPlacementData> Chosen(params string[] paths) => ImportPlacementLogic.PlanChosen(MediaType.Game, null, "Quest", 2000, files,
                [.. paths.Select(path => (path, (int?)null, (int?)null))], NamingPatternTests.Defaults, [], platform: "Nintendo Switch");

            var one = Chosen("Quest/start.dat");
            Assert.AreEqual("Quest/start.dat", one.Single(placement => placement.IsMedia).SourcePath);
            CollectionAssert.AreEquivalent(new[] { "Quest/start.dat", "Quest/more.dat", "Quest/readme.txt" }, one.Select(placement => placement.SourcePath).ToArray());
            Assert.IsTrue(one.All(placement => placement.TargetStem.StartsWith("Nintendo Switch/", StringComparison.Ordinal) && !placement.TargetStem.Contains("/Quest/", StringComparison.Ordinal)));

            var two = Chosen("Quest/start.dat", "Quest/more.dat");
            Assert.AreEqual("Quest/more.dat", two.Single(placement => placement.IsMedia).SourcePath);
            Assert.AreEqual(3, two.Count);
            Assert.AreEqual(4, Chosen("Quest/start.dat", "Other/other.dat").Count);
            Assert.AreEqual(0, Chosen("quest.nfo").Count);
            Assert.AreEqual(0, Chosen("missing.dat").Count);
        }

        [TestMethod]
        public void Game_FileSet_TheStartIsTheGameWhateverIsLargest()
        {
            var discs = Plan("PlayStation", ("Quest (Disc 1).chd", 10), ("Quest (Disc 2).chd", 900), ("readme.txt", 1));
            Assert.AreEqual("Quest (Disc 1).chd", discs.Single(placement => placement.IsMedia).SourcePath);
            CollectionAssert.AreEqual(new int?[] { 1, 2 }, discs.Where(placement => placement.IsSetFile).Select(placement => placement.PartNumber).ToArray());

            // A sheet whose tracks are not named like it needs its text; a playlist and a gdi sheet are started although their names say no game.
            var files = Files(("Quest.gdi", 1), ("track01.bin", 900), ("track02.bin", 900));
            var sheets = new Dictionary<string, string> { ["Quest.gdi"] = "2\n1 0 4 2352 track01.bin 0\n2 450 0 2352 track02.bin 0\n" };
            var placed = ImportPlacementLogic.Plan(MediaType.Game, null, "Quest", 2000, null, files, NamingPatternTests.Defaults, null, platform: "Dreamcast", gameSheets: sheets);
            Assert.AreEqual("Quest.gdi", placed.Single(placement => placement.IsMedia).SourcePath);
            Assert.AreEqual(3, placed.Count(placement => placement.IsSetFile));

            var chosen = ImportPlacementLogic.PlanChosen(MediaType.Game, null, "Quest", 2000, Files(("Quest.cue", 1), ("Quest.bin", 900)), [("Quest.bin", null, null)],
                NamingPatternTests.Defaults, [], platform: "PlayStation");
            Assert.AreEqual("Quest.cue", chosen.Single(placement => placement.IsMedia).SourcePath);
        }
    }
}
