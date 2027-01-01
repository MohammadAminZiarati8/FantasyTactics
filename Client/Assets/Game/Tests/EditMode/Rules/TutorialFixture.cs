using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    internal sealed class TutorialFixture
    {
        internal BattleCatalog Catalog { get; }
        internal BattleSetup Setup { get; set; }
        internal HeroDeck[] Decks { get; }
        internal IEnumerable<CardCopy> Inventory { get; set; }
        internal TutorialConfig Config { get; set; }
        internal TutorialStart First => new("m1", true, Config);

        internal TutorialFixture(JObject catalogData = null)
        {
            var (catalog, team) = CatalogFixture.Read(catalogData ?? CatalogFixture.Json());
            Catalog = catalog;
            Setup = CampaignTests.TutorialDeployment(catalog, team);
            Decks = team.Decks.ToArray();
            Inventory = team.Inventory;
            Config = CatalogFixture.ReadTutorial(CatalogFixture.Json("Tutorial-Opening.json"));
        }

        internal BattleState Start(TutorialStart tutorial = null, ulong seed = 42, string leader = "lyra",
            int hand = 4, int actions = 2, TargetingRules targeting = null, MovementRules movement = null) =>
            new("battle1", Setup, Catalog, Decks, Inventory, BattleRandom.FromSeed(seed).Capture(),
                new TurnRules(actionLimit: actions), movement, hand, targeting, leader, tutorial);

        internal static TutorialCandidate Option(string id = "alternate", string move = "guard",
            string attack = "sword_cut", string destination = "D5", string target = "m1_enemy_1", string hero = null) =>
            new(id, move, attack, At(destination), target, hero);

        internal void Configure(params TutorialCandidate[] candidates) =>
            Config = new TutorialConfig("m1", 2, candidates);

        internal void Update(string id, string cell = null, string deployment = null,
            Facing? facing = null, Vitals vitals = null)
        {
            Setup = new BattleSetup(Setup.Field, Setup.Combatants.Select(c => c.Id != id ? c :
                new Combatant(deployment ?? c.Id, c.Team, cell == null ? c.Position : At(cell),
                    facing ?? c.Facing, vitals ?? c.Vitals, c.DefinitionId)).ToArray());
        }

        internal static string Ids(IEnumerable<BattleCard> pile) => string.Join(" ", pile.Select(c => c.Copy.CopyId));

        internal static void Ordinary(BattleState actual, BattleState expected, TutorialFallback reason)
        {
            var opening = actual.Opening;
            Assert.That(opening.Identity, Is.EqualTo(actual.Current));
            Assert.That(opening.Requested, Is.EqualTo(reason != TutorialFallback.NotRequested));
            Assert.That(opening.Found, Is.False);
            Assert.That(opening.UsedOrdinaryDeal, Is.True);
            Assert.That(opening.Fallback, Is.EqualTo(reason));
            Assert.That(opening.Candidate, Is.Null);
            Assert.That(opening.Movement, Is.Null);
            Assert.That(opening.Attack, Is.Null);
            Assert.That(Snapshot(actual), Is.EqualTo(Snapshot(expected)));
            Conserved(actual);
            Play(new Battle(actual), BattleCommand.Wait(actual.Current));
        }
    }
}
