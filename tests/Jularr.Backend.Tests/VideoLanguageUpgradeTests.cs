using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;

namespace Jularr.Backend.Tests
{
    // A film or series file replaces another by language before quality: a release with more of the chains' first languages, or one in an earlier step, replaces it (through the feed);
    // one that serves the chains worse never does. A Multi release with all first languages wins among the releases of a search.
    [TestClass]
    public sealed class VideoLanguageUpgradeTests
    {
        private const string Definition = """{"AllowedQualities":["Bluray-1080p","WEBDL-1080p"],"QualityOrder":["Bluray-1080p","WEBDL-1080p"],"UpgradeAllowed":true,"UpgradeCutoffQuality":"Bluray-1080p"}""";

        private static string File(string name) =>
            "[{\"Quality\":\"WEBDL-1080p\",\"WorkUnitId\":null,\"Facts\":{\"ReleaseName\":\"" + name + "\",\"SizeBytes\":4000000000,\"IndexerFlags\":[],\"Movie\":true,\"OriginalLanguage\":\"ja\",\"Year\":2020,\"MediaTypeId\":1}}]";

        private static WantedTargetData Target(string installed, params string[] chains) =>
            new(1, 1, MediaType.Movie, null, "Example Movie", 2020, [], 1, "Movies", Definition, [], false, true, false, 0, [], [], null, null, null, installed, originalLanguage: "ja", languageChains: chains);

        private static ReleaseOffer Offer(string title) =>
            new(title, 1, "Indexer", 0, title, new Uri("https://example.org/" + Uri.EscapeDataString(title)), null, 4_000_000_000, null, ["feed"]);

        private static SelectionResult Select(WantedTargetData target, params string[] titles) =>
            AcquisitionSelectionLogic.Select(AcquisitionSelectionLogic.ReadProfile(target), target, AcquisitionKind.Movie, null, titles.Select(Offer), automatic: true);

        private static CandidateEvaluation Row(SelectionResult result, string title) => result.Ranked.Single(evaluation => evaluation.Candidate.Parsed?.RawTitle == title);

        private const string Original = "Example.Movie.2020.1080p.WEB-DL.H264-AAA";
        private const string German = "Example.Movie.2020.German.1080p.WEB-DL.H264-BBB";

        [TestMethod]
        public void FileInTheOriginalLanguage_IsReplacedByAReleaseInTheFirstLanguage_OnlyThroughTheFeedDecision()
        {
            var target = Target(File(Original), "de||1");

            var result = Select(target, German, "Example.Movie.2020.1080p.WEB-DL.H264-CCC");

            Assert.AreEqual(German, result.Winner!.Candidate.Parsed!.RawTitle);
            Assert.AreEqual(SelectionDecision.Eligible, Row(result, German).Decision);
            // The same audio again is no upgrade.
            Assert.IsNull(Select(target, "Example.Movie.2020.1080p.WEB-DL.H264-CCC").Winner);
            Assert.IsTrue(AcquisitionSelectionLogic.NeedsUpgrade(AcquisitionSelectionLogic.ReadProfile(target), AcquisitionSelectionLogic.Installed(AcquisitionSelectionLogic.ReadProfile(target), target)!.Value));
        }

        // The file's own evidence may be poor (a name without the release's words); the library still never takes the release it holds again.
        [TestMethod]
        public void ReleaseTheLibraryHolds_IsNeverTakenAgain_ByItsNameOnTheFileOrByAnImportOfIt()
        {
            // The file is named like the original; the German release would be a language upgrade of it.
            var poor = File("Example Movie (2020) WEBDL-1080p.mkv");
            Assert.AreEqual(German, Select(Target(poor, "de||1"), German).Winner!.Candidate.Parsed!.RawTitle);

            // An import of that release is no upgrade, whatever the evidence says; a person can still take it.
            var identity = Offer(German).Identity;
            var target = new WantedTargetData(1, 1, MediaType.Movie, null, "Example Movie", 2020, [], 1, "Movies", Definition, [], false, true, false, 0, [], [], null, null, null, poor,
                originalLanguage: "ja", languageChains: ["de||1"], importedReleaseIdentities: [identity]);
            var result = Select(target, German);
            Assert.IsNull(result.Winner);
            Assert.AreEqual((SelectionDecision.ManualReview, "AlreadyInLibrary"), (Row(result, German).Decision, Row(result, German).Reasons[^1].Code));

            // Its own name on the file counts the same: the Bluray named on a file stored as WEB-DL would be a quality upgrade of it.
            const string bluray = "Example.Movie.2020.1080p.BluRay.H264-AAA";
            Assert.AreEqual(bluray, Select(Target(poor, "de||1"), bluray).Winner!.Candidate.Parsed!.RawTitle);
            var named = Target(File(bluray), "de||1");
            Assert.IsNull(Select(named, bluray).Winner);

            // Another release of the film is still judged by the profile: a better quality replaces the file.
            Assert.AreEqual("Example.Movie.2020.German.1080p.BluRay.H264-FFF", Select(target, German, "Example.Movie.2020.German.1080p.BluRay.H264-FFF").Winner!.Candidate.Parsed!.RawTitle);
        }

        // A season pack that was imported but had no file for an episode is not the answer for that episode: taken again, it would bring the others a second time.
        [TestMethod]
        public void ImportedPackWithoutTheMissingEpisode_IsNotTakenAgain()
        {
            const string pack = "Example.Show.S01.1080p.WEB-DL.H264-GRP";
            var installed = File(pack).Replace("\"WorkUnitId\":null", "\"WorkUnitId\":11", StringComparison.Ordinal);
            var units = new[] { new UnitStateData(11, 1, 1, true, true, false, null, null, false), new UnitStateData(12, 1, 2, true, false, false, null, null, false) };
            SelectionResult Search(string files, params string[] imported)
            {
                var target = new WantedTargetData(1, 1, MediaType.Series, null, "Example Show", 2020, [], 1, "Series", Definition, [], false, true, false, 0, [], [], null, null, null, files,
                    importedReleaseIdentities: imported);
                return AcquisitionSelectionLogic.Select(AcquisitionSelectionLogic.ReadProfile(target), target, AcquisitionKind.Tv, AcquisitionSelectionLogic.ReadUnitScope(units, 1, 2), [Offer(pack)], automatic: true);
            }

            var identity = Offer(pack).Identity;
            var taken = Search(installed, identity);
            Assert.IsNull(taken.Winner);
            Assert.AreEqual("AlreadyInLibrary", Row(taken, pack).Reasons[^1].Code);

            // Never imported, or imported with no file of it left, it can be taken.
            Assert.IsNotNull(Search(installed).Winner);
            Assert.IsNotNull(Search("[]", identity).Winner);
        }

        [TestMethod]
        public void FileInTheFirstLanguage_IsNeverReplacedByABetterQualityInAnotherLanguage()
        {
            var target = Target(File(German), "de||1");

            var result = Select(target, "Example.Movie.2020.1080p.BluRay.H264-AAA");

            Assert.IsNull(result.Winner);
            Assert.AreEqual("NotAnUpgrade", Row(result, "Example.Movie.2020.1080p.BluRay.H264-AAA").Reasons[^1].Code);
            // A file that covers every first language needs no upgrade for its language.
            Assert.IsFalse(AcquisitionSelectionLogic.NeedsUpgrade(AcquisitionSelectionLogic.ReadProfile(Target(File(German), "de||1")), ("Bluray-1080p", 0, ["de"], false)));
        }

        [TestMethod]
        public void SeveralFirstLanguages_AMultiReleaseWins_AndReplacesTheFileOfOneLanguage()
        {
            var target = Target(File(German), "de||1", "id||1");
            var multi = "Example.Movie.2020.German.Indonesian.1080p.WEB-DL.H264-DDD";

            var result = Select(target, multi, "Example.Movie.2020.Indonesian.1080p.WEB-DL.H264-EEE");

            Assert.AreEqual(multi, result.Winner!.Candidate.Parsed!.RawTitle);
            // The file with one first language is open for the other; a release of the other alone is taken as a second version beside it.
            Assert.IsTrue(AcquisitionSelectionLogic.NeedsUpgrade(AcquisitionSelectionLogic.ReadProfile(target), ("WEBDL-1080p", 0, ["de"], false)));
            Assert.IsNotNull(Select(target, "Example.Movie.2020.Indonesian.1080p.WEB-DL.H264-EEE").Winner);

            // In a search without a file, the Multi release also ranks before either single language.
            var fresh = Select(Target(null!, "de||1", "id||1"), German, multi, "Example.Movie.2020.Indonesian.1080p.WEB-DL.H264-EEE");
            Assert.AreEqual(multi, fresh.Winner!.Candidate.Parsed!.RawTitle);
            Assert.AreEqual("PreferredLanguage", fresh.WinnerReason!.Code);
        }

        private const string Indonesian = "Example.Movie.2020.Indonesian.1080p.WEB-DL.H264-EEE";
        private const string Multi = "Example.Movie.2020.German.Indonesian.1080p.WEB-DL.H264-DDD";
        private const string German720 = "Example.Movie.2020.German.720p.WEB-DL.H264-GGG";

        private const string Definition720 = """{"AllowedQualities":["Bluray-1080p","WEBDL-1080p","WEBDL-720p"],"QualityOrder":["Bluray-1080p","WEBDL-1080p","WEBDL-720p"],"UpgradeAllowed":true,"UpgradeCutoffQuality":"Bluray-1080p"}""";

        // One present file per (quality, release name), for the chains de and id.
        private static string Files(params (string Quality, string Name)[] files) =>
            "[" + string.Join(",", files.Select(file => File(file.Name)[1..^1].Replace("WEBDL-1080p", file.Quality, StringComparison.Ordinal))) + "]";

        private static WantedTargetData Household(string installed, string definition = Definition) =>
            new(1, 1, MediaType.Movie, null, "Example Movie", 2020, [], 1, "Movies", definition, [], false, true, false, 0, [], [], null, null, null, installed, originalLanguage: "ja",
                languageChains: ["de||1", "id||1"]);

        private static void Taken(WantedTargetData target, string title) => Assert.AreEqual(title, Select(target, title).Winner?.Candidate.Parsed!.RawTitle);

        private static void Kept(WantedTargetData target, string title)
        {
            var result = Select(target, title);
            Assert.IsNull(result.Winner);
            Assert.AreEqual("NotAnUpgrade", Row(result, title).Reasons[^1].Code);
        }

        [TestMethod]
        public void SecondVersion_IndonesianOnlyBesideGerman_IsTaken() => Taken(Household(File(German)), Indonesian);

        [TestMethod]
        public void SecondVersion_OnceThere_IsNotTakenAgain() =>
            Kept(Household(Files(("WEBDL-1080p", German), ("WEBDL-1080p", Indonesian))), "Example.Movie.2020.Indonesian.1080p.WEB-DL.H264-FFF");

        [TestMethod]
        public void SecondVersion_SameGermanQualityBesideGermanAndIndonesian_IsNotTaken() =>
            Kept(Household(Files(("WEBDL-1080p", German), ("WEBDL-1080p", Indonesian))), "Example.Movie.2020.German.1080p.WEB-DL.H264-HHH");

        [TestMethod]
        public void SecondVersion_BetterGermanBesideGermanAndIndonesianInOneFile_IsNotTaken() =>
            Kept(Household(File(Multi)), "Example.Movie.2020.German.1080p.BluRay.H264-HHH");

        [TestMethod]
        public void SecondVersion_BetterGermanBesideOneFilePerLanguage_IsAnUpgrade() =>
            Taken(Household(Files(("WEBDL-1080p", German), ("WEBDL-1080p", Indonesian))), "Example.Movie.2020.German.1080p.BluRay.H264-HHH");

        [TestMethod]
        public void SecondVersion_BothLanguagesBesideGerman_IsTaken() => Taken(Household(File(German)), Multi);

        [TestMethod]
        public void SecondVersion_BothLanguagesBesideOneFilePerLanguage_IsTaken() =>
            Taken(Household(Files(("WEBDL-1080p", German), ("WEBDL-1080p", Indonesian))), Multi);

        [TestMethod]
        public void SecondVersion_TheOriginalLanguageBesideGerman_IsNeverTaken() => Kept(Household(File(German)), "Example.Movie.2020.1080p.BluRay.H264-AAA");

        [TestMethod]
        public void SecondVersion_TheSameGermanBesideABetterOriginal_IsNotTaken() =>
            Kept(Household(Files(("Bluray-1080p", "Example.Movie.2020.1080p.BluRay.H264-AAA"), ("WEBDL-720p", German720)), Definition720), "Example.Movie.2020.German.720p.WEB-DL.H264-III");

        [TestMethod]
        public void SecondVersion_OnlyIndonesianSubtitles_IsNotTaken()
        {
            const string subbed = "Example.Movie.2020.1080p.BluRay.Indonesian.Subbed.H264-SSS";

            var result = Select(Household(File(German)), subbed);

            Assert.IsNull(result.Winner);
            CollectionAssert.Contains(Row(result, subbed).Candidate.SubtitleLanguages.Select(language => language.ToUpperInvariant()).ToArray(), "ID");
            Assert.IsFalse(UpgradePolicy.Carries(Row(result, subbed).Candidate.Languages, "id"));
        }

        [TestMethod]
        public void SecondVersion_WithUpgradesOff_IsNotTaken() =>
            Kept(Household(File(German), Definition.Replace("\"UpgradeAllowed\":true", "\"UpgradeAllowed\":false", StringComparison.Ordinal)), Indonesian);

        private static bool Open(WantedTargetData target)
        {
            var profile = AcquisitionSelectionLogic.ReadProfile(target);
            return AcquisitionSelectionLogic.NeedsUpgrade(profile, AcquisitionSelectionLogic.Installed(profile, target)!.Value);
        }

        [TestMethod]
        public void Openness_OneFilePerFirstLanguage_LeavesNothingOpen()
        {
            Assert.IsTrue(Open(Household(Files(("Bluray-1080p", German)))));
            Assert.IsFalse(Open(Household(Files(("Bluray-1080p", German), ("WEBDL-1080p", Indonesian)))));
        }

        [TestMethod]
        public void Openness_AFileWithUnknownAudio_LeavesNothingOpenForLanguage() =>
            Assert.IsFalse(Open(Household(Files(("Bluray-1080p", German), ("WEBDL-1080p", "Example Movie")).Replace("\"OriginalLanguage\":\"ja\"", "\"OriginalLanguage\":null", StringComparison.Ordinal))));

        // A feed's season pack for a season of two episodes; each given file belongs to its episode.
        private static SelectionResult Pack(string pack, params (int Episode, string Name)[] files) => Episodes(pack, null, files);

        // The same for one searched episode.
        private static SelectionResult Episodes(string release, int? searched, params (int Episode, string Name)[] files)
        {
            var installed = "[" + string.Join(",", files.Select(file => File(file.Name)[1..^1].Replace("\"WorkUnitId\":null", "\"WorkUnitId\":" + (10 + file.Episode), StringComparison.Ordinal))) + "]";
            var target = new WantedTargetData(1, 1, MediaType.Series, null, "Example Show", 2020, [], 1, "Series", Definition, [], false, true, false, 0, [], [], null, null, null, installed,
                originalLanguage: "ja", languageChains: ["de||1", "id||1"]);
            var profile = AcquisitionSelectionLogic.ReadProfile(target);
            var units = AcquisitionSelectionLogic.ReassessUnits(profile, target, [.. Enumerable.Range(1, 2).Select(number =>
                new UnitStateData(10 + number, 1, number, true, files.Any(file => file.Episode == number), false, null, null, false))]);
            return AcquisitionSelectionLogic.Select(profile, target, AcquisitionKind.Tv, AcquisitionSelectionLogic.ReadUnitScope(units, 1, searched), [Offer(release)], automatic: true);
        }

        private static readonly (int, string)[] GermanSeason = [(1, "Example.Show.S01E01.German.1080p.WEB-DL.H264-BBB"), (2, "Example.Show.S01E02.German.1080p.WEB-DL.H264-BBB")];
        private const string GermanPack = "Example.Show.S01.German.1080p.WEB-DL.H264-PPP";

        [TestMethod]
        public void SeasonPack_GermanBesideAGermanSeason_IsNotTaken()
        {
            var result = Pack(GermanPack, GermanSeason);

            Assert.IsNull(result.Winner);
            Assert.AreEqual("NotAnUpgrade", Row(result, GermanPack).Reasons[^1].Code);
        }

        [TestMethod]
        public void SeasonPack_BothLanguagesBesideAGermanSeason_IsTaken() =>
            Assert.IsNotNull(Pack("Example.Show.S01.German.Indonesian.1080p.WEB-DL.H264-PPP", GermanSeason).Winner);

        [TestMethod]
        public void SeasonPack_IndonesianBesideAGermanSeason_IsTaken() =>
            Assert.IsNotNull(Pack("Example.Show.S01.Indonesian.1080p.WEB-DL.H264-PPP", GermanSeason).Winner);

        [TestMethod]
        public void SeasonPack_BesideASeasonWithAMissingEpisode_IsTaken() => Assert.IsNotNull(Pack(GermanPack, GermanSeason[0]).Winner);

        // Episode 1 has both languages in the best quality, so only episode 2 is searched for: what would leave a second file for episode 1 is not taken.
        private const string FinishedEpisode = "Example.Show.S01E01.German.Indonesian.1080p.BluRay.H264-BBB";

        private static void KeptBeside(SelectionResult result)
        {
            Assert.IsNull(result.Winner);
            Assert.AreEqual("NotAnUpgrade", result.Ranked.Single().Reasons[^1].Code);
        }

        [TestMethod]
        public void SeasonPack_WithAnEpisodeThatHasBothLanguages_IsNotTakenForTheOthers()
        {
            KeptBeside(Pack("Example.Show.S01.German.1080p.BluRay.H264-PPP", (1, FinishedEpisode), GermanSeason[1]));
            KeptBeside(Pack("Example.Show.S01.Indonesian.1080p.WEB-DL.H264-PPP", (1, FinishedEpisode), GermanSeason[1]));
        }

        [TestMethod]
        public void DoubleEpisode_WithAnEpisodeThatHasBothLanguages_IsNotTakenForTheOther()
        {
            KeptBeside(Episodes("Example.Show.S01E01E02.Indonesian.1080p.WEB-DL.H264-PPP", 2, (1, FinishedEpisode), GermanSeason[1]));
            Assert.IsNotNull(Episodes("Example.Show.S01E02.Indonesian.1080p.WEB-DL.H264-PPP", 2, (1, FinishedEpisode), GermanSeason[1]).Winner);
            Assert.IsNotNull(Episodes("Example.Show.S01E01E02.Indonesian.1080p.WEB-DL.H264-PPP", 2, GermanSeason).Winner);
        }

        // The only file has both languages in a quality the profile no longer allows: a release in one of them would lie beside it, one with both replaces it.
        [TestMethod]
        public void QualityNoLongerAllowed_BothLanguagesInOneFile_AreNotJoinedByOne()
        {
            var target = Household(Files(("WEBDL-720p", "Example.Movie.2020.German.Indonesian.720p.WEB-DL.H264-DDD")));
            var profile = AcquisitionSelectionLogic.ReadProfile(target);
            Assert.IsTrue(AcquisitionSelectionLogic.Installed(profile, target)!.Value.NeedsReplacement);

            Kept(target, German);
            Taken(target, Multi);
            Taken(Household(Files(("WEBDL-720p", German720))), German);
        }

        private static string Heard(string installed, params string[] codes) =>
            installed.Replace("\"MediaTypeId\":1", "\"MediaTypeId\":1,\"Audio\":[" + string.Join(",", codes.Select(code => "\"" + code + "\"")) + "]", StringComparison.Ordinal);

        // The sound tracks read from a file count beside its name, so a language that is there is never downloaded again.
        [TestMethod]
        public void SoundTracks_ALanguageTheNameDoesNotState_IsThere()
        {
            Kept(Household(Heard(File(German), "ger", "ind")), Indonesian);
            Kept(Household(Heard(File(Original), "deu", "id")), Indonesian);
            Taken(Household(Heard(File(German), "ger", "und")), Indonesian);

            // A name without a language is the original only while the tracks do not tell.
            string[] Languages(string name, params string[] codes) =>
                [.. StoredFileFormatLogic.AudioLanguages(new StoredReleaseEvidence(name, 1, [], true, "ja", 2020, MediaType.Movie, codes))];
            CollectionAssert.AreEqual(new[] { "DE" }, Languages(Original, "ger"));
            CollectionAssert.AreEqual(new[] { "JA" }, Languages(Original, "ger", "und"));
            CollectionAssert.AreEqual(new[] { "JA" }, Languages(Original));
            CollectionAssert.AreEqual(new[] { "DE", "EN" }, Languages(German, "eng"));
        }

        // While the search for wanted titles is paused, the feed brings no second version; one file with everything, or a wanted language instead of the original, still comes.
        [TestMethod]
        public void WithoutSecondVersions_OnlyWhatReplacesTheFileIsTaken()
        {
            string? Winner(string installed, string title)
            {
                var target = Household(installed);
                return AcquisitionSelectionLogic.Select(AcquisitionSelectionLogic.ReadProfile(target), target, AcquisitionKind.Movie, null, [Offer(title)], automatic: true, secondVersions: false)
                    .Winner?.Candidate.Parsed!.RawTitle;
            }

            const string better = "Example.Movie.2020.Indonesian.1080p.BluRay.H264-EEE";
            Assert.IsNull(Winner(File(German), Indonesian));
            Assert.IsNull(Winner(File(German), better));
            Assert.IsNull(Winner(Files(("WEBDL-1080p", Original), ("WEBDL-1080p", German)), better));
            Assert.AreEqual(Multi, Winner(File(German), Multi));
            Assert.AreEqual(German, Winner(File(Original), German));
        }

        // A file whose name has no quality is never replaced, but what it has is not fetched again.
        [TestMethod]
        public void FileWithoutAKnownQuality_CountsForItsLanguages()
        {
            var installed = Files(("WEBDL-1080p", "Film (2020).German.mkv")).Replace("\"Quality\":\"WEBDL-1080p\"", "\"Quality\":null", StringComparison.Ordinal);
            var target = Household(installed);

            Kept(target, German);
            Taken(target, Indonesian);
            Assert.IsNull(AcquisitionSelectionLogic.Installed(AcquisitionSelectionLogic.ReadProfile(target), target));
        }

        [TestMethod]
        public void Replacement_AtImport_GoesByTheTracks_NotByTheName()
        {
            var profile = AcquisitionSelectionLogic.ReadProfile(Household(File(German), Definition720));
            const string named = "Example.Movie.2020.Indonesian.720p.WEB-DL.H264-EEE";
            string Facts(string name) => "{\"ReleaseName\":\"" + name + "\",\"SizeBytes\":1,\"IndexerFlags\":[],\"Movie\":true,\"OriginalLanguage\":\"ja\",\"Year\":2020,\"MediaTypeId\":1,\"Audio\":[\"ger\"]}";
            const string german = "[{\"RelativePath\":\"a.mkv\",\"IsSubtitle\":false,\"IsProbed\":true,\"Audio\":[\"ger\"],\"Subtitles\":[]}]";
            var file = new ReplacedFileData(1, 2, 1, "/films", "a.mkv", "Bluray-1080p", 1, "WEBDL-720p", 1, Facts(German), Facts(named), german, german);

            Assert.IsFalse(ReplacementLogic.Replaces(profile, [("de", null, true), ("id", null, true)], [], file));
        }

        // An imported pack would bring its other episodes a second time, whichever indexer offers it now.
        [TestMethod]
        public void ImportedPack_IsNotTakenAgain_FromAnotherIndexer()
        {
            var installed = "[" + File(GermanSeason[0].Item2)[1..^1].Replace("\"WorkUnitId\":null", "\"WorkUnitId\":11", StringComparison.Ordinal) + "]";
            var units = new[] { new UnitStateData(11, 1, 1, true, true, false, null, null, false), new UnitStateData(12, 1, 2, true, false, false, null, null, false) };
            SelectionResult Search(string files, string release)
            {
                var target = new WantedTargetData(1, 1, MediaType.Series, null, "Example Show", 2020, [], 1, "Series", Definition, [], false, true, false, 0, [], [], null, null, null, files,
                    importedReleaseIdentities: ["other-indexer-guid"], importedReleaseTitles: [GermanPack]);
                return AcquisitionSelectionLogic.Select(AcquisitionSelectionLogic.ReadProfile(target), target, AcquisitionKind.Tv, AcquisitionSelectionLogic.ReadUnitScope(units, 1, 2), [Offer(release)], automatic: true);
            }

            Assert.AreEqual("AlreadyInLibrary", Row(Search(installed, GermanPack), GermanPack).Reasons[^1].Code);
            Assert.IsNull(Search(installed, GermanPack).Winner);
            // With no file left it may come again.
            Assert.IsNotNull(Search("[]", GermanPack).Winner);
        }

        [TestMethod]
        public void Order_GermanIn720p_GoesBeforeIndonesianIn1080p()
        {
            var result = Select(Household(null!, Definition720), Indonesian, German720);

            Assert.AreEqual(German720, result.Winner!.Candidate.Parsed!.RawTitle);
            Assert.AreEqual("PreferredLanguage", result.WinnerReason!.Code);
        }

        [TestMethod]
        public void FileWithoutRecordedAudio_CoversEveryLanguage()
        {
            var target = Target("[{\"Quality\":\"WEBDL-1080p\",\"WorkUnitId\":null,\"Facts\":{\"ReleaseName\":\"Example Movie\",\"SizeBytes\":1,\"IndexerFlags\":[],\"Movie\":true,\"OriginalLanguage\":null,\"Year\":2020,\"MediaTypeId\":1}}]", "de||1");
            var profile = AcquisitionSelectionLogic.ReadProfile(target);

            Assert.IsFalse(AcquisitionSelectionLogic.NeedsUpgrade(profile, ("Bluray-1080p", 0, [], false)));
            Assert.IsFalse(UpgradePolicy.IsBetterLanguage(profile, [], ["ja"]));
        }

        [TestMethod]
        public void Replacement_AtImport_PutsTheLanguageBeforeTheQuality()
        {
            var profile = AcquisitionSelectionLogic.ReadProfile(Target(File(Original), "de||1"));
            ReplacedFileData Replaced(string earlierName, string earlierQuality, string newName, string newQuality) => new(1, 2, 1, "/films", "a.mkv", earlierQuality, 1, newQuality, 2, Facts(earlierName), Facts(newName));
            string Facts(string name) => "{\"ReleaseName\":\"" + name + "\",\"SizeBytes\":4000000000,\"IndexerFlags\":[],\"Movie\":true,\"OriginalLanguage\":\"ja\",\"Year\":2020,\"MediaTypeId\":1}";

            // A lower quality in the first language replaces the original-language file; a better quality in the original language does not replace the file in the first.
            Assert.IsTrue(ReplacementLogic.IsBetter(profile, Replaced(Original, "Bluray-1080p", German, "WEBDL-1080p")));
            Assert.IsFalse(ReplacementLogic.IsBetter(profile, Replaced(German, "WEBDL-1080p", "Example.Movie.2020.1080p.BluRay.H264-AAA", "Bluray-1080p")));
        }
    }
}
