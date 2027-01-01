using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("AI"), Category("Battle"), Category("Cards"), Category("Turns"), Category("Board")]
    [Category("Combat"), Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class EnemyThreatTests
    {
        private static JObject Shot(int min = 1, int max = 4, bool sight = true) => new()
        {
            ["minRange"] = min, ["maxRange"] = max, ["requiresLineOfSight"] = sight
        };

        private static void AddShield(JObject json)
        {
            ((JArray)json["enemies"][1]["fixedCards"]).Add("bandit_guard");
            json["cards"].Single(c => (string)c["id"] == "bandit_guard")["maxRange"] = 2;
        }

        private static EnemyActionScore Shield(Battle game, EnemyScoringRules rules = null, string target = "archer") =>
            game.State.ScoreEnemyActions(rules).Single(s => s.Preview.Command.FixedCardId == "bandit_guard" &&
                s.Preview.Command.TargetId == target);

        [TestCase(true, true, 2, 50, 25)]
        [TestCase(true, true, 1, 100, 0)]
        [TestCase(true, false, 1, 0, 50)]
        [TestCase(false, true, 2, 0, 50)]
        public void OneNormalMoveCanOpenSightOnlyWithEnoughActions(bool wall, bool requiresSight, int actions,
            int safety, int threat)
        {
            var walls = wall ? new[] { At("B1") } : Array.Empty<Cell>();
            var game = EnemyFixture.Bow("C1", field: new Battlefield(4, 2, walls, walls),
                rules: new TurnRules(actionLimit: actions, waitingCost: 40), configure: json =>
                {
                    AddShield(json);
                    json["heroes"][0]["publicAttacks"] = new JArray(Shot(sight: requiresSight));
                });
            var score = Shield(game);
            Assert.That(score.Safety, Is.EqualTo((Ratio)safety));
            Assert.That(score.RecipientThreat, Is.EqualTo((Ratio)threat));
        }

        [Test]
        public void TheVacatedCellNoLongerBlocksSightFromAnEstimatedDestination()
        {
            var field = new Battlefield(3, 1, Array.Empty<Cell>(), Array.Empty<Cell>());
            var game = EnemyFixture.Bow("B1", field: field, targeting: new TargetingRules(combatantsBlockSight: true),
                configure: json =>
                {
                    AddShield(json);
                    json["heroes"][0]["publicAttacks"] = new JArray(Shot(2, 2));
                });
            var before = Snapshot(game.State);
            var score = Shield(game);
            Assert.That(score.Safety, Is.EqualTo((Ratio)50));
            Assert.That(score.RecipientThreat, Is.EqualTo((Ratio)25));
            Assert.That(Snapshot(game.State), Is.EqualTo(before));
        }

        [Test]
        public void MultipleProfilesAndPathsContributeOnlyOnceAndImmediateReachWins()
        {
            var game = EnemyFixture.Bow(configure: json =>
            {
                AddShield(json);
                ((JArray)json["heroes"][0]["publicAttacks"]).Add(Shot());
                ((JArray)json["heroes"][0]["publicAttacks"]).Add(Shot(3, 5));
            });
            var tuned = new EnemyScoringRules(threat: new ThreatWeights(immediate: 80, afterMove: 60,
                enemyFirst: new Ratio(1, 4)));
            var score = Shield(game, tuned);
            Assert.That(score.Safety, Is.EqualTo((Ratio)20));
            Assert.That(score.RecipientThreat, Is.EqualTo((Ratio)20));
            Assert.That(score.EffectValue, Is.EqualTo(new Ratio(9, 2)));
        }

        [Test]
        public void RemovingTheDirectAttackerOpensItsCellToASurvivorAndChangesTheOrder()
        {
            // Lyra can reach the only striking cell B1 in three steps once the first hero is gone.
            var walls = new[] { At("A2"), At("B2"), At("C2") };
            var game = EnemyFixture.Bow("B1", secondHero: true, field: new Battlefield(4, 2, walls, walls),
                configure: json =>
                {
                    AddShield(json);
                    json["heroes"][0]["hp"] = 13;
                    json["heroes"][1]["publicAttacks"] = new JArray(new JObject { ["meleePattern"] = "Adjacent" });
                });
            var attack = game.State.ScoreEnemyActions().Single(s => s.Preview.Command.FixedCardId == "bandit_arrow" &&
                s.Preview.Command.TargetId == "aldric");
            Assert.That(Shield(game).Safety, Is.EqualTo((Ratio)0));
            Assert.That(attack.Safety, Is.EqualTo((Ratio)50));
            Assert.That(attack.OrderScore, Is.EqualTo((Ratio)0));
            Assert.That(attack.Preview.Order.Any(t => t.CombatantId == "aldric"), Is.False);
            Play(game, attack.Preview.Command);
            Assert.That(game.State.ActionsRemaining, Is.EqualTo(1));
            Assert.That(Shield(game).Safety, Is.EqualTo((Ratio)50));
            Assert.That(Shield(game).RecipientThreat, Is.EqualTo((Ratio)50));
            Assert.That(game.State.ScoreEnemyActions().Any(s => s.Preview.Command.TargetId == "aldric"), Is.False);
        }

        [Test]
        public void TwoMobileHeroesUseHighestPlusWeightedRemainderWithSeparateTurnFactors()
        {
            var game = EnemyFixture.Bow(secondHero: true, configure: json =>
            {
                AddShield(json);
                // Old definitions without a profile fall back to melee for each hero.
                foreach (var hero in json["heroes"].Children<JObject>()) hero.Remove("publicAttacks");
            });
            var score = Shield(game);
            Assert.That(score.Safety, Is.EqualTo((Ratio)25));
            Assert.That(score.RecipientThreat, Is.EqualTo(new Ratio(125, 2)));
            var onlyBest = Shield(game, new EnemyScoringRules(threat: new ThreatWeights(additionalThreatWeight: 0)));
            Assert.That(onlyBest.Safety, Is.EqualTo((Ratio)50));
            Assert.That(onlyBest.RecipientThreat, Is.EqualTo((Ratio)50));
            var tuned = Shield(game, new EnemyScoringRules(threat: new ThreatWeights(afterMove: 60,
                heroFirst: 2, additionalThreatWeight: 1)));
            Assert.That(tuned.Safety, Is.EqualTo((Ratio)0));
            Assert.That(tuned.RecipientThreat, Is.EqualTo((Ratio)100));
        }

        [Test]
        public void AllyShieldUsesRecipientQueueAndOnlyTheCastersSafety()
        {
            // Ally at A2 acts at 0, Aldric at 3 and the caster at 4. Only the ally is adjacent.
            var game = EnemyFixture.Bow("B3", secondBow: "A2", rules: new TurnRules(1, waitingCost: 3),
                configure: AddShield);
            var rules = new EnemyScoringRules(ScoringRole.Protector);
            var ally = Shield(game, rules, "other");
            var self = Shield(game, rules);
            Assert.That(ally.Safety, Is.EqualTo((Ratio)100));
            Assert.That(self.Safety, Is.EqualTo(ally.Safety));
            Assert.That(ally.RecipientThreat, Is.EqualTo((Ratio)50));
            Assert.That(self.RecipientThreat, Is.EqualTo((Ratio)0));
            Assert.That(ally.EffectValue, Is.EqualTo(new Ratio(45, 8)));
            Assert.That(self.EffectValue, Is.EqualTo((Ratio)3));
        }

        [Test]
        public void EqualReadinessOfHeroAndAllyUsesTheirOriginalFifoPositions()
        {
            var game = EnemyFixture.Bow("G1", secondBow: "A2", secondHero: true,
                rules: new TurnRules(1, waitingCost: 40), configure: AddShield);
            var ally = Shield(game, target: "other");
            Assert.That(ally.Preview.Order.Skip(1).Take(2).Select(t => t.CombatantId),
                Is.EqualTo(new[] { "lyra", "other" }));
            Assert.That(ally.RecipientThreat, Is.EqualTo((Ratio)100));
        }

        [Test]
        public void CatalogProfilesAndRoleArePublicAndCanBeOverriddenPerDefinition()
        {
            var game = EnemyFixture.Bow();
            var hit = game.State.ScoreEnemyActions().First();
            Assert.That(hit.Weights.Combine(80, 60, 90), Is.EqualTo(new Ratio(155, 2)));
            var catalog = game.State.Catalog;
            foreach (var hero in catalog.Units.Values.Where(u => u.Team == Team.Player))
                Assert.That(hero.PublicAttacks, Is.Not.Empty, $"Missing public attack profile for {hero.Id}");
            Assert.That(catalog.Units["aldric"].PublicAttacks.Single().Pattern, Is.EqualTo(MeleePattern.Adjacent));
            Assert.That(catalog.Units["lyra"].PublicAttacks.Single().MaxRange, Is.EqualTo(4));
            Assert.That(catalog.Units["thorgar"].PublicAttacks.Single().MaxRange, Is.EqualTo(3));
            Assert.That(catalog.Units["blade"].Scoring.Attack.Combine(80, 60, 90), Is.EqualTo(new Ratio(159, 2)));
            var standard = EnemyFixture.Bow(configure: json => ((JObject)json["enemies"][1]).Remove("scoringRole"));
            Assert.That(standard.State.ScoreEnemyActions().First().Weights.Effect, Is.EqualTo((Ratio)75));
            Assert.That(hit.Weights.Effect, Is.EqualTo((Ratio)65));
        }

        [Test, Category("Campaign")]
        public void ThreeHeroesInM1CountOneHighestThreatInFull()
        {
            var game = Tutorial(rules: new TurnRules(waitingCost: 20));
            Play(game, BattleCommand.Wait(game.State.Current));
            // Lyra and Thorgar are ready now. Aldric's reach is discounted because he acts after the bandit.
            var rules = new EnemyScoringRules(threat: new ThreatWeights(immediate: 50));
            var guard = Shield(game, rules, "m1_enemy_1");
            Assert.That(guard.RecipientThreat, Is.EqualTo(new Ratio(175, 2)));
            Assert.That(guard.Safety, Is.EqualTo((Ratio)0));
        }

        [TestCase(4, 100)]
        [TestCase(8, 50)]
        public void MovementUsesTheConfiguredDirectionsAndRange(int directions, int safety)
        {
            var game = EnemyFixture.Bow("C3", movement: new MovementRules(directions), configure: json =>
            {
                AddShield(json);
                json["heroes"][0]["movementRange"] = 1;
            });
            Assert.That(Shield(game).Safety, Is.EqualTo((Ratio)safety));
        }

        [TestCase("heroes[0].publicAttacks[0]", "null")]
        [TestCase("heroes[1].publicAttacks[0].minRange", "5")]
        [TestCase("heroes[1].publicAttacks[0].rangeMetric", "'Unknown'")]
        [TestCase("heroes[2].publicAttacks[0].requiresLineOfSight", "'false'")]
        [TestCase("enemies[1].scoringRole", "'Unknown'")]
        public void RejectsMalformedPublicProfilesAndRole(string path, string value)
        {
            var json = CatalogFixture.Json();
            json.SelectToken(path, true).Replace(JToken.Parse(value));
            Assert.Catch<ArgumentException>(() => CatalogFixture.Read(json));
        }
    }
}
