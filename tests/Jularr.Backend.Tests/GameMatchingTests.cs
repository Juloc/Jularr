using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Igdb;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class GameMatchingTests
    {
        private const int Snes = 19;
        private const int Gba = 24;

        [TestMethod]
        public void Decide_TheOneEqualNameOnThePlatform_IsClear_WhateverElseIsFound()
        {
            var match = GameMatching.Decide("Example Quest", [Snes], [Game(1, "Example Quest II", Snes), Game(2, "Example Quest", Gba), Game(3, "Example Quest", Snes)]);

            Assert.AreEqual(3, match.Clear?.Id);
            Assert.AreEqual(0, match.Proposed.Count);
        }

        [TestMethod]
        public void Decide_TwoEqualNames_AreProposedFirst_AndAtMostFive()
        {
            var match = GameMatching.Decide("Example Quest", [Snes], [Game(1, "Example Quest II", Snes), Game(2, "Example Quest", Snes, "Other"), Game(3, "Example Quest", Snes),
                Game(4, "A", Snes), Game(5, "B", Snes), Game(6, "C", Snes), Game(7, "D", Gba)]);

            Assert.IsNull(match.Clear);
            CollectionAssert.AreEqual(new[] { 2, 3, 1, 4, 5 }, match.Proposed.Select(game => game.Id).ToArray());
        }

        [TestMethod]
        public void Decide_AnEqualNameOnAnotherPlatformOnly_IsNothing_AndWithoutAPlatformItIsOnlyProposed()
        {
            var other = Game(1, "Example Quest", Gba);

            Assert.IsTrue(GameMatching.Decide("Example Quest", [Snes], [other]) is { Clear: null, Proposed.Count: 0 });
            var unknown = GameMatching.Decide("Example Quest", [], [other, Game(2, "Unrelated", Snes), Game(3, "The Example Quest II", Snes)]);
            Assert.IsNull(unknown.Clear);
            CollectionAssert.AreEqual(new[] { 1, 3 }, unknown.Proposed.Select(game => game.Id).ToArray());
        }

        [TestMethod]
        public void Decide_AnAlternativeName_CountsOnlyWhenNoNameIsEqual()
        {
            var alternative = Game(1, "Quest of Examples", Snes, "Example Quest");

            Assert.AreEqual(1, GameMatching.Decide("Example Quest", [Snes], [alternative]).Clear?.Id);
            Assert.AreEqual(2, GameMatching.Decide("Example Quest", [Snes], [alternative, Game(2, "Example Quest", Snes)]).Clear?.Id);
            Assert.IsNull(GameMatching.Decide("Example Quest", [Snes], [alternative, Game(3, "Another", Snes, "Example Quest")]).Clear);
        }

        [TestMethod]
        public void Decide_AccentsAndAndSign_DoNotSetNamesApart()
        {
            Assert.AreEqual(1, GameMatching.Decide("Pokemon Gold and Silver", [Gba], [Game(1, "Pokémon Gold & Silver", Gba)]).Clear?.Id);
            Assert.AreNotEqual(GameMatching.Key("か"), GameMatching.Key("が"));
        }

        [TestMethod]
        public void Decide_NothingFound_OrATitleWithoutLetters_IsNothing()
        {
            Assert.IsTrue(GameMatching.Decide("Example Quest", [Snes], []) is { Clear: null, Proposed.Count: 0 });
            Assert.IsTrue(GameMatching.Decide("!!", [Snes], [Game(1, "??", Snes)]) is { Clear: null, Proposed.Count: 0 });
        }

        private static IgdbGame Game(int id, string name, int platform, params string[] alternatives) =>
            new(id, name, 1991, null, null, [new IgdbPlatform(platform, "Platform", null)], [], alternatives);
    }
}
