using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.EnemyFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("AI"), Category("Movement"), Category("Battle"), Category("Board"), Category("Cards")]
    [Category("Combat"), Category("Targeting"), Category("Turns"), Category("Randomness")]
    public sealed class EnemyMovementTests
    {
        private static JToken Card(JObject json, string id) => json["cards"].Single(c => (string)c["id"] == id);

        private static EnemyActionScore Step(BattleState state, string cell, EnemyScoringRules rules = null) =>
            state.EvaluateEnemyActions(rules).Scores.Single(s => s.Preview.Destination.Equals(At(cell)));

        private static void MoveEnemy(Battle game, string destination)
        {
            var id = game.State.Catalog.Units[game.State.Active.DefinitionId].BasicMoveId;
            Play(game, BasicMove(game.State.Current, id, At(destination)));
            Play(game, ConfirmFacing(game.State.Current));
        }

        [TestCase(2, 55)]
        [TestCase(1, 25)]
        [TestCase(3, 55)]
        public void Decision205CountsJustOneNewDirectEffect(int actions, int value)
        {
            var game = Bow("J1", field: new Battlefield(10, 1, Array.Empty<Cell>(), Array.Empty<Cell>()),
                rules: new TurnRules(actionLimit: actions, waitingCost: 40), configure: json =>
                {
                    json["heroes"][0]["hp"] = 100;
                    Card(json, "heavy_arrow")["levels"][0]["amount"] = 60;
                });
            var state = game.State;
            var before = Snapshot(state);
            var step = Step(state, "D1");
            TestContext.WriteLine(step.ToString());
            Assert.That((step.Move.DistanceBefore, step.Move.DistanceAfter), Is.EqualTo((3, 0)));
            Assert.That(step.Move.Opportunity, Is.EqualTo((Ratio)(actions > 1 ? 60 : 0)));
            Assert.That(step.EffectValue, Is.EqualTo((Ratio)value));
            Assert.That(step.Weights, Is.SameAs(state.Catalog.Units["bow"].Scoring.Move));
            Assert.That(step.FinalScore, Is.EqualTo(new Ratio(6 * value + 375, 10)));
            Assert.That(Step(state, "B1").EffectValue, Is.EqualTo(new Ratio(25, 3)));
            Assert.That(step.Preview.SuggestedFacing, Is.EqualTo(Facing.East));
            Assert.That(Snapshot(game.State), Is.EqualTo(before));
            Assert.That(state.ScoreEnemyActions().Any(s => s.Preview.Command.Kind == CommandKind.EndTurn), Is.False);
            MoveEnemy(game, "D1");
            Assert.That(game.State.Setup.Find("archer").Facing, Is.EqualTo(Facing.East));
            if (actions == 1) return;
            var fresh = game.State.ScoreEnemyActions();
            Assert.That(fresh.Single(s => s.Preview.Command.FixedCardId == "heavy_arrow").EffectValue,
                Is.EqualTo(step.Move.BestAfter));
            Assert.That(fresh.Last().Preview.Command.Kind, Is.EqualTo(CommandKind.EndTurn));
            Assert.That(fresh.All(s => s.Preview.Command.Identity.Equals(game.State.Current)), Is.True);
        }

        [TestCase(3, 8, 12)]
        [TestCase(4, 8, 12)]
        [TestCase(5, 8, 0)]
        [TestCase(3, 30, 0)]
        public void Decision206UsesCurrentTurnCostAndBestForgoneEffect(int cooldown, int damage, int value)
        {
            var game = Bow(rules: new TurnRules(waitingCost: 16), configure: json =>
            {
                json["heroes"][0]["hp"] = 100;
                json["enemies"][1]["fixedCards"][2] = "bandit_guard";
                json["enemies"][1]["keyCards"] = new JArray("bandit_guard");
                Card(json, "bandit_guard")["cooldown"] = cooldown;
                Card(json, "bandit_arrow")["levels"][0]["amount"] = damage;
            });
            MoveEnemy(game, "B1");
            MoveEnemy(game, "A1");
            Play(game, EnemyCard(game.State.Current, "bandit_guard", "archer"));
            var state = game.State;
            Assert.That(state.Now, Is.EqualTo(new BattleTime(10)));
            var end = state.ScoreEnemyActions().Single(s => s.Preview.Command.Kind == CommandKind.EndTurn);
            TestContext.WriteLine(end.ToString());
            Assert.That(end.Preview.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(14)));
            Assert.That(end.Preview.TimeCost, Is.EqualTo(BattleTime.Zero));
            Assert.That(end.BestForgoneValue, Is.EqualTo((Ratio)damage));
            Assert.That(end.EffectValue, Is.EqualTo((Ratio)value));
            Assert.That(end.Timing, Is.EqualTo((Ratio)80));
            Assert.That(end.FinalScore, Is.EqualTo(new Ratio(7 * value + 210, 10)));
            Assert.That(Step(state, "B1").Timing, Is.EqualTo((Ratio)5));
            Assert.That(state.ScoreEnemyActions().Single(s => s.Preview.Command.FixedCardId == "bandit_arrow").Timing,
                Is.EqualTo((Ratio)10));
            Play(game, end.Preview.Command);
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(14)));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void TreeBlocksShotsUntilTheArcherMovesAndRechecks(int actions)
        {
            var tree = new[] { At("B1") };
            var game = Bow(field: new Battlefield(4, 3, tree, tree), rules: new TurnRules(actions, waitingCost: 40));
            var state = game.State;
            var shot = EnemyCard(state.Current, "bandit_arrow", "aldric");
            Assert.That(state.Preview(shot).TargetRejection, Is.EqualTo(TargetRejection.BlockedSight));
            Assert.That(state.ScoreEnemyActions().All(s => s.Move != null), Is.True);
            var step = Step(state, "A2");
            Assert.That(step.Move.DistanceAfter, Is.Zero);
            Assert.That(step.Move.Opportunity.IsZero, Is.EqualTo(actions == 1));
            Assert.That(step.Move.BestBefore.IsZero, Is.True);
            MoveEnemy(game, "A2");
            Reject(game, shot, CommandRejection.StaleRevision);
            var fresh = game.State.ScoreEnemyActions();
            Assert.That(fresh.Any(s => s.Preview.Command.FixedCardId == "bandit_arrow"), Is.True);
            Assert.That(fresh.Any(s => s.Preview.Command.Kind == CommandKind.EndTurn), Is.EqualTo(actions == 2));
        }

        [Test]
        public void MeleeDetourFirstMovesAwayFromHeroAndOutOfDeadEnd()
        {
            var walls = new[] { "B1", "C1", "D1", "E1", "E2", "E3", "D3", "C3", "B3" }.Select(At).ToArray();
            var game = Duel(field: new Battlefield(7, 4, walls, walls), hero: "G2", foe: "B2");
            Play(game, Wait(game.State.Current));
            var state = game.State;
            var escape = Step(state, "A2");
            Assert.That((escape.Move.DistanceBefore, escape.Move.DistanceAfter), Is.EqualTo((9, 8)));
            Assert.That(Step(state, "D2").Move.DistanceAfter, Is.EqualTo(11));
            Assert.That(state.ScoreEnemyActions().Select(s => s.Preview.Destination),
                Is.EquivalentTo(new[] { At("A2"), At("A3"), At("A4") }));
            Assert.That(Step(state, "A4").Move.Progress, Is.EqualTo((Ratio)1));
        }

        [TestCase(true, 3, 2)]
        [TestCase(false, 1, 0)]
        public void AllyCannotBeAGoalAndBlockedApproachUsesClosestReachableCell(bool pass, int before, int after)
        {
            var game = Bow("I1", secondBow: "C1", field: new Battlefield(9, 1, Array.Empty<Cell>(), Array.Empty<Cell>()),
                movement: new MovementRules(passAllies: pass));
            var step = Step(game.State, "B1");
            Assert.That((step.Move.DistanceBefore, step.Move.DistanceAfter), Is.EqualTo((before, after)));
            Assert.That(step.Preview.Destinations, Has.No.Member(At("C1")));
            Assert.That(step.Preview.Destinations.Contains(At("D1")), Is.EqualTo(pass));
        }

        [TestCase(RangeMetric.Euclidean, 1)]
        [TestCase(RangeMetric.Manhattan, 0)]
        [TestCase(RangeMetric.Chebyshev, 1)]
        public void ShooterUsesUnroundedMidpointAndStillScoresNearShots(RangeMetric metric, int after)
        {
            var game = Bow(configure: json =>
            {
                foreach (var id in new[] { "bandit_arrow", "heavy_arrow" })
                {
                    var arrow = Card(json, id);
                    arrow["minRange"] = 1;
                    arrow["maxRange"] = 4;
                    arrow["rangeMetric"] = metric.ToString();
                }
            });
            var step = Step(game.State, "B2");
            Assert.That(step.Move.DistanceBefore, Is.Zero);
            Assert.That(step.Move.DistanceAfter, Is.EqualTo(after));
            Assert.That(step.Move.BestAfter, Is.EqualTo(step.Move.BestBefore));
            Assert.That(step.Move.BestAfter.IsZero, Is.False);
            Assert.That(step.EffectValue.IsZero, Is.True);
        }

        [Test]
        public void ShooterFallsBackToNearShotsAndNeverCountsTheSameOpportunityTwice()
        {
            var game = Bow("C1", field: new Battlefield(3, 1, Array.Empty<Cell>(), Array.Empty<Cell>()));
            var step = Step(game.State, "B1");
            Assert.That((step.Move.DistanceBefore, step.Move.DistanceAfter), Is.EqualTo((0, 0)));
            Assert.That(step.Move.BestBefore.CompareTo(step.Move.BestAfter), Is.Positive);
            Assert.That(step.Move.Opportunity.IsZero, Is.True);
            Assert.That(game.State.ScoreEnemyActions().Any(s => s.Move != null), Is.False);
        }

        [Test]
        public void CoolingRoleCardGuidesApproachButMovementAt22CannotReadyItAt25()
        {
            var game = Bow("E1", configure: json =>
            {
                json["enemies"][1]["fixedCards"] = new JArray("bow_step", "bandit_cut", "heavy_arrow", "bandit_guard");
                Card(json, "bandit_guard")["cooldown"] = 20;
            });
            MoveEnemy(game, "B1");
            MoveEnemy(game, "A1");
            Play(game, EnemyCard(game.State.Current, "heavy_arrow", "aldric"));
            Play(game, EnemyCard(game.State.Current, "bandit_guard", "archer"));
            var state = game.State;
            Assert.That(state.Now, Is.EqualTo(new BattleTime(22)));
            Assert.That(state.CardReadyAt("archer", "heavy_arrow"), Is.EqualTo(new BattleTime(25)));
            var step = Step(state, "A2");
            Assert.That(step.Move.DistanceBefore, Is.Zero);
            Assert.That(step.Move.BestAfter.IsZero, Is.True);
            Assert.That(step.Preview.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(27)));
            MoveEnemy(game, "A2");
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(22)));
            Assert.That(game.State.ScoreEnemyActions().Any(s => s.Preview.Command.FixedCardId == "heavy_arrow"), Is.False);
        }

        [Test]
        public void MovementCoefficientsAreIndependentAndCappedWithoutFilteringRealProgress()
        {
            var game = Bow("H1", field: new Battlefield(8, 1, Array.Empty<Cell>(), Array.Empty<Cell>()));
            var rules = new EnemyScoringRules(ScoringRole.Shooter, move: new ScoreWeights(1, 0, 0),
                progressValue: 0, opportunityWeight: 0);
            var step = game.State.ScoreEnemyActions(rules).Single(s => s.Preview.Destination.Equals(At("B1")));
            Assert.That(step.Move.Progress, Is.EqualTo((Ratio)1));
            Assert.That(step.Move.Opportunity.IsZero, Is.False);
            Assert.That(step.FinalScore.IsZero, Is.True);
            Assert.That(Step(game.State, "B1", new EnemyScoringRules(progressValue: 80, opportunityWeight: 10))
                .EffectValue, Is.EqualTo((Ratio)100));
        }

        // Fixed commands exercise real turn boundaries without a selector or random draw.
        [TestCase("blade", "D4", "D7", "D6", "bandit_cut", 9)]
        [TestCase("bow", "G2", "G7", "E2", "heavy_arrow", 13)]
        [Category("Campaign")]
        public void TwoTurnTraceOnM1Terrain(string role, string start, string hero, string destination,
            string attack, int next)
        {
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var field = CampaignTests.TutorialDeployment(catalog, team).Field;
            var unit = catalog.Units[role];
            var setup = new BattleSetup(field, new[]
            {
                new Combatant("aldric", Team.Player, At(hero), Facing.North, catalog.Units["aldric"].Vitals),
                new Combatant("enemy", Team.Enemy, At(start), unit.Facing, unit.Vitals, role)
            });
            var game = new Battle(new BattleState("trace", setup, catalog, team.Decks.Take(1).ToArray(),
                team.Inventory, BattleRandom.FromSeed(42).Capture(), new TurnRules(waitingCost: 40)));
            Play(game, Wait(game.State.Current));
            var random = game.State.Random.Serialize();

            void Inspect(string card, string cell = null)
            {
                var state = game.State;
                TestContext.WriteLine($"{role} t={state.Now} actions={state.ActionsRemaining} heroHP={state.Setup.Find("aldric").Vitals.Hp}");
                var scores = state.ScoreEnemyActions();
                var expected = scores.Single(s => s.Preview.Command.FixedCardId == card &&
                    (cell == null || s.Preview.Destination.Equals(At(cell))));
                foreach (var score in scores)
                    TestContext.WriteLine((score == expected ? "* " : "  ") + score);
                Assert.That(expected.FinalScore, Is.EqualTo(scores.Max(s => s.FinalScore)));
                Play(game, expected.Preview.Command);
                if (cell != null) Play(game, ConfirmFacing(game.State.Current));
            }

            Inspect(unit.BasicMoveId, destination);
            Inspect(attack);
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(next)));
            if (role == "blade")
            {
                Inspect("bandit_cut");
                Inspect("bandit_cut");
            }
            else
            {
                Inspect("bow_step", "E3");
                Inspect("bandit_arrow");
            }
            Assert.That(game.State.Random.Serialize(), Is.EqualTo(random));
        }

        [Test]
        public void FollowUpShieldUsesTheProjectedQueueIncludingMovementCost()
        {
            var wall = new[] { At("B1"), At("B2") };
            var game = Bow("C1", field: new Battlefield(3, 2, wall, wall), rules: new TurnRules(waitingCost: 8),
                configure: json =>
                {
                    ((JArray)json["enemies"][1]["fixedCards"]).Add("bandit_guard");
                    json["heroes"][0]["publicAttacks"] = JArray.Parse(
                        "[{minRange:1,maxRange:4,requiresLineOfSight:false}]");
                });
            var step = Step(game.State, "A2");
            // The hero acts at 8, after the shield alone (4) but before move + shield (9).
            Assert.That(step.Move.BestBefore, Is.EqualTo(new Ratio(45, 8)));
            Assert.That(step.Move.BestAfter, Is.EqualTo(new Ratio(15, 2)));
            Assert.That(step.Move.Opportunity, Is.EqualTo(new Ratio(15, 8)));
            Assert.That(step.EffectValue, Is.EqualTo(new Ratio(15, 16)));
            MoveEnemy(game, "A2");
            var shield = game.State.ScoreEnemyActions().Single(s => s.Preview.Command.FixedCardId == "bandit_guard");
            Assert.That(shield.Preview.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(9)));
            Assert.That(shield.EffectValue, Is.EqualTo(step.Move.BestAfter));
        }

        [Test]
        public void HeroClosingInMakesReturningToThePreviousOriginUsefulAgain()
        {
            var game = Bow("E1", rules: new TurnRules(waitingCost: 2));
            MoveEnemy(game, "B1");
            Play(game, EndTurn(game.State.Current));
            Play(game, Move(game.State.Current, 5, At("D1")));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            var scores = game.State.ScoreEnemyActions();
            var back = scores.Single(s => s.Preview.Destination.Equals(At("A1")));
            var alternate = scores.Single(s => s.Preview.Destination.Equals(At("A2")));
            Assert.That(back.Move.Progress, Is.EqualTo((Ratio)1));
            Assert.That(back.FinalScore, Is.EqualTo(alternate.FinalScore));
        }

        [TestCase(4, 4)]
        [TestCase(8, 3)]
        public void ReverseDistancesObeyTheSameDiagonalCornerRulesAsActualMoves(int directions, int distance)
        {
            BattleState Position(params string[] blocked)
            {
                var walls = blocked.Select(At).ToArray();
                var game = Duel(field: new Battlefield(5, 3, walls, walls), hero: "E3", foe: "A1",
                    movement: new MovementRules(directions));
                Play(game, Wait(game.State.Current));
                return game.State;
            }
            var move = Step(Position("B1"), "B2").Move;
            Assert.That((move.DistanceBefore, move.DistanceAfter), Is.EqualTo((distance, 2)));
            var trapped = Position("B1", "A2").EvaluateEnemyActions();
            Assert.That(trapped.Candidates, Is.Empty);
            Assert.That(trapped.Forced.Command.Kind, Is.EqualTo(CommandKind.ForcedWait));
        }
    }
}
