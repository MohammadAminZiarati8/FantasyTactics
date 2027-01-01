using System;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.EnemyScoringTests;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("AI"), Category("Randomness"), Category("Battle"), Category("Movement"), Category("Board")]
    [Category("Cards"), Category("Combat"), Category("Targeting"), Category("Turns")]
    public sealed class EnemySelectionTests
    {
        // A frontline unit approaches melee range down a single row. Score movement by safety
        // alone and the other cards by effect alone, using real P23 previews and P25 restrictions.
        private static BattleState Lane(int destinations = 3, bool reverse = false, int? attack = 90,
            int? shield = 85, ThreatWeights threat = null, BattleRandomState random = null)
        {
            int distance = destinations + 1;
            var cards = new[]
            {
                new CardDefinition("move", CardAccess.Enemy, null, null, CardEffect.Move, 0, 0, false,
                    new[] { new CardLevel(4, 0) }),
                new CardDefinition("melee", CardAccess.Enemy, null, null, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(4, 10) }),
                new CardDefinition("attack", CardAccess.Enemy, null, null, CardEffect.Ranged, 1, distance, true,
                    new[] { new CardLevel(4, attack ?? 1) }),
                new CardDefinition("shield", CardAccess.Enemy, null, null, CardEffect.Shield, 0, 0, false,
                    new[] { new CardLevel(4, shield ?? 1) }),
                new CardDefinition("guard", CardAccess.Universal, null, CardRarity.Common, CardEffect.Shield,
                    0, 0, false, new[] { new CardLevel(4, 1) })
            };
            if (reverse) Array.Reverse(cards);
            var fixedCards = cards.Where(c => c.Access == CardAccess.Enemy &&
                (attack.HasValue || c.Id != "attack") && (shield.HasValue || c.Id != "shield"));
            var effect = new ScoreWeights(1, 0, 0);
            var scoring = new EnemyScoringRules(ScoringRole.Frontline, attack: effect, shield: effect,
                shieldGrantWeight: 1, shieldThreatWeight: 0, move: new ScoreWeights(0, 1, 0),
                threat: threat ?? new ThreatWeights(immediate: 20, afterMove: 15, unreachable: 12));
            var enemy = new UnitDefinition("enemy", Team.Enemy, Facing.East, 200, movementRange: destinations,
                fixedCards: fixedCards.Select(c => c.Id), basicMoveId: "move", scoring: scoring);
            var hero = new UnitDefinition("hero", Team.Player, Facing.West, 100, movementRange: 1);
            var catalog = new BattleCatalog(cards, new[] { enemy, hero }, deckSize: 1);
            var units = new[]
            {
                new Combatant(enemy.Id, enemy.Team, At("A1"), enemy.Facing, enemy.Vitals),
                new Combatant(hero.Id, hero.Team, new Cell(distance, 0), hero.Facing, hero.Vitals)
            };
            if (reverse) Array.Reverse(units);
            var setup = new BattleSetup(new Battlefield(distance + 1, 1, Array.Empty<Cell>(), Array.Empty<Cell>()), units);
            var deck = new HeroDeck(hero.Id, new[] { new CardCopy("copy", "guard", 1) });
            var game = new Battle(new BattleState("lane", setup, catalog, new[] { deck }, deck.Cards,
                random ?? BattleRandom.FromSeed(42).Capture(), handSize: 1));
            Play(game, Wait(game.State.Current));
            return game.State;
        }

        private static EnemySelectionRules Window(Ratio window) =>
            new(battle: new EnemySelectionOverrides(choiceWindow: window));

        [Test]
        public void Decision212TraceUsesTheSharedBoundaryAndBothStrictCumulativeComparisons()
        {
            var state = Lane();
            var before = Snapshot(state);
            var selection = state.SelectEnemyAction(diagnostics: true);
            var report = selection.Diagnostics;
            TestContext.WriteLine(report.ToString());
            Assert.That(report.LowerBound, Is.EqualTo((Ratio)81));
            var cards = report.Cards;
            Assert.That(cards.Top, Is.EqualTo((Ratio)90));
            Assert.That(cards.Entries.Select(e => e.Option.FinalScore), Is.EqualTo(new Ratio[] { 90, 88, 85 }));
            Assert.That(cards.Entries.Select(e => e.Weight), Is.EqualTo(new Ratio[] { 10, 8, 5 }));
            Assert.That(cards.TotalWeight, Is.EqualTo((Ratio)23));
            Assert.That(cards.Roll, Is.EqualTo((Ratio)10));
            Assert.That(cards.Selected.Preview.Command.FixedCardId, Is.EqualTo("move"));
            var targets = report.Targets;
            Assert.That(targets.Top, Is.EqualTo((Ratio)88));
            Assert.That(targets.Entries.Select(e => e.Option.Preview.Destination), Is.EqualTo(new[] { At("B1"), At("C1") }));
            Assert.That(targets.Entries.Select(e => e.Weight), Is.EqualTo(new Ratio[] { 10, new Ratio(43, 7) }));
            Assert.That(targets.Entries.Select(e => e.Weight / targets.TotalWeight),
                Is.EqualTo(new[] { new Ratio(70, 113), new Ratio(43, 113) }));
            Assert.That(targets.Roll, Is.EqualTo((Ratio)10));
            Assert.That(report.ToString(), Does.Contain("score=80 excluded=BelowBound"));
            Assert.That(selection.Command.Destination, Is.EqualTo(At("C1")));
            Assert.That(selection.Command.Identity, Is.EqualTo(state.Current));
            Assert.That(state.Preview(selection.Command).IsValid, Is.True);

            var control = BattleRandom.Restore(state.Random);
            Assert.That(control.Ai.NextBelow(23), Is.EqualTo(10));
            Assert.That(control.Ai.NextBelow(113), Is.EqualTo(70));
            Assert.That(selection.ProvisionalRandom.Serialize(), Is.EqualTo(control.Capture().Serialize()));
            foreach (var replay in new[] { state, Lane(reverse: true) })
            {
                var silent = replay.SelectEnemyAction();
                Assert.That(silent.Diagnostics, Is.Null);
                Assert.That(silent.Command.FixedCardId, Is.EqualTo(selection.Command.FixedCardId));
                Assert.That(silent.Command.Destination, Is.EqualTo(selection.Command.Destination));
                Assert.That(silent.ProvisionalRandom.Serialize(), Is.EqualTo(selection.ProvisionalRandom.Serialize()));
                Assert.That(replay.SelectEnemyAction(diagnostics: true).Diagnostics.ToString(), Is.EqualTo(report.ToString()));
            }
            Assert.That(Snapshot(state), Is.EqualTo(before));
        }

        [TestCase(1)]
        [TestCase(5)]
        [TestCase(10)]
        public void EquivalentDestinationsDoNotBuyMoreCardProbability(int count)
        {
            var state = Lane(count, shield: null, threat: new ThreatWeights(12, 12, 12));
            var decision = state.SelectEnemyAction(diagnostics: true);
            var cards = decision.Diagnostics.Cards;
            Assert.That(cards.Entries.Count, Is.EqualTo(2));
            Assert.That(cards.Entries[1].Weight / cards.TotalWeight, Is.EqualTo(new Ratio(4, 9)));
            Assert.That(decision.Command.FixedCardId, Is.EqualTo("move"));
            var targets = decision.Diagnostics.Targets;
            Assert.That(targets.Entries.Count, Is.EqualTo(count));
            Assert.That(targets.Entries.All(e => (e.Weight / targets.TotalWeight).Equals(new Ratio(1, count))), Is.True);
            var control = BattleRandom.Restore(state.Random);
            control.Ai.NextBelow(18);
            if (count > 1) control.Ai.NextBelow((uint)(count * 10));
            Assert.That(decision.ProvisionalRandom.Serialize(), Is.EqualTo(control.Capture().Serialize()));
        }

        [Test]
        public void ResumeUsesTheCurrentAiStreamAndTheBestDestinationEvenWhenLast()
        {
            var trial = BattleRandom.FromSeed(42);
            trial.Ai.NextUInt32();
            trial.Effects.NextUInt32();
            var snapshot = trial.Capture();
            var threat = new ThreatWeights(12, 15, 20);
            var state = Lane(threat: threat, random: snapshot);
            var replay = Lane(reverse: true, threat: threat, random: BattleRandomState.Deserialize(snapshot.Serialize()));
            var decision = state.SelectEnemyAction(diagnostics: true);
            var movement = decision.Diagnostics.Cards.Entries[1];
            Assert.That(movement.Option.Preview.Destination, Is.EqualTo(At("D1")));
            Assert.That(movement.Weight, Is.EqualTo((Ratio)8));
            Assert.That(decision.Diagnostics.Cards.Roll, Is.EqualTo((Ratio)19));
            Assert.That(decision.Command.FixedCardId, Is.EqualTo("shield"));
            Assert.That(decision.Diagnostics.Targets.Roll, Is.Null);
            trial.Ai.NextUInt32();
            Assert.That(decision.ProvisionalRandom.Serialize(), Is.EqualTo(trial.Capture().Serialize()));
            var again = replay.SelectEnemyAction();
            Assert.That(again.Command.FixedCardId, Is.EqualTo(decision.Command.FixedCardId));
            Assert.That(again.Command.TargetId, Is.EqualTo(decision.Command.TargetId));
            Assert.That(again.ProvisionalRandom.Serialize(), Is.EqualTo(decision.ProvisionalRandom.Serialize()));
        }

        [Test]
        public void MovementDrawOrdersByRowThenColumnAndCountsEachDestinationOnce()
        {
            var state = EnemyFixture.Bow("G3").State;
            var report = state.SelectEnemyAction(Window(1), diagnostics: true).Diagnostics;
            var cells = report.Targets.Entries.Select(e => e.Option.Preview.Destination.Value).ToArray();
            Assert.That(cells, Has.Member(At("C1")));
            Assert.That(cells, Has.Member(At("B2")));
            Assert.That(cells, Is.Unique);
            Assert.That(cells, Is.EqualTo(cells.OrderBy(c => c.Y).ThenBy(c => c.X)));
            Assert.That(report.Targets.Entries.Single(e => e.Option.Preview.Destination.Equals(At("B2"))).Option.Preview.Path,
                Is.EqualTo(new[] { At("A1"), At("B1"), At("B2") }));
        }

        [Test]
        public void RecomputeAfterRemovingTheBestAndSkipTheSingleCardDraw()
        {
            var state = Lane(attack: null, shield: null);
            var selection = state.SelectEnemyAction(diagnostics: true);
            Assert.That(selection.Diagnostics.LowerBound, Is.EqualTo(new Ratio(396, 5)));
            Assert.That(selection.Diagnostics.Cards.Roll, Is.Null);
            Assert.That(selection.Diagnostics.Targets.Entries.Count, Is.EqualTo(3));
            var control = BattleRandom.Restore(state.Random);
            control.Ai.NextUInt32();
            Assert.That(selection.ProvisionalRandom.Serialize(), Is.EqualTo(control.Capture().Serialize()));
        }

        [Test]
        public void ExactBoundaryIsInclusiveAndNoPrecisionIsLostBelowIt()
        {
            Ratio boundary = new Ratio(513, 10);
            var threat = new ThreatWeights(100 - boundary + new Ratio(1, BigInteger.Pow(10, 60)), 100 - boundary, 43);
            var state = Lane(attack: null, shield: null, threat: threat);
            var report = state.SelectEnemyAction(diagnostics: true).Diagnostics;
            Assert.That(report.LowerBound, Is.EqualTo(boundary));
            Assert.That(report.Targets.Entries.Select(e => e.Weight), Is.EqualTo(new Ratio[] { 10, 1 }));
            Assert.That(report.Targets.Entries[1].Option.FinalScore, Is.EqualTo(boundary));
        }

        [Test]
        public void ExactFractionalWeightsBeyondUInt64DoNotRoundToTies()
        {
            var epsilon = new Ratio(1, BigInteger.One << 80);
            var threat = new ThreatWeights(21, 12 + epsilon, 12);
            var state = Lane(attack: null, shield: null, threat: threat);
            var selection = state.SelectEnemyAction(diagnostics: true);
            var targets = selection.Diagnostics.Targets;
            Assert.That(targets.Entries.Count, Is.EqualTo(2));
            var weight = 10 - 9 * epsilon / new Ratio(44, 5);
            Assert.That(weight.Denominator, Is.GreaterThan(new BigInteger(ulong.MaxValue)));
            Assert.That(targets.Entries[1].Weight, Is.EqualTo(weight));
            var trial = BattleRandom.Restore(state.Random);
            var roll = trial.Ai.NextBelow(10 * weight.Denominator + weight.Numerator);
            Assert.That(targets.Roll, Is.EqualTo(new Ratio(roll, weight.Denominator)));
            Assert.That(selection.ProvisionalRandom.Serialize(), Is.EqualTo(trial.Capture().Serialize()));
        }

        [Test]
        public void Decision215BothActionsSelectAWithoutDrawingOrCommitting()
        {
            var game = Example();
            foreach (var lower in new[] { new Ratio(513, 10), new Ratio(378, 5) })
            {
                var state = game.State;
                var before = Snapshot(state);
                var decision = state.SelectEnemyAction(diagnostics: true);
                var report = decision.Diagnostics;
                TestContext.WriteLine(report.ToString());
                Assert.That(report.LowerBound, Is.EqualTo(lower));
                Assert.That(report.Time, Is.EqualTo(new BattleTime(10)));
                Assert.That(report.Cards.Entries.Count, Is.EqualTo(1));
                Assert.That(report.Targets.Entries.Count, Is.EqualTo(1));
                Assert.That(report.Cards.Roll, Is.Null);
                Assert.That(report.Targets.Roll, Is.Null);
                Assert.That(decision.Command.TargetId, Is.EqualTo("A"));
                Assert.That(decision.Command.FixedCardId, Is.EqualTo("attack"));
                Assert.That(decision.ProvisionalRandom.Serialize(), Is.EqualTo(state.Random.Serialize()));
                Assert.That(Snapshot(state), Is.EqualTo(before));
                Play(game, decision.Command);
            }
            Assert.That(game.State.Setup.Find("A"), Is.Null);
            Assert.That(game.State.Order.Select(t => (t.CombatantId, t.ReadyAt)),
                Is.EqualTo(new[] { ("E", new BattleTime(18)), ("B", new BattleTime(22)) }));
        }

        private static EnemyScoringRules SafetyOnly()
        {
            var safety = new ScoreWeights(0, 1, 0);
            return new EnemyScoringRules(attack: safety, shield: safety, endTurn: safety);
        }

        [TestCase(42, CommandKind.EnemyCard)]
        [TestCase(0, CommandKind.EndTurn)]
        public void EffectiveZeroScoresTieAndOptionalEndIsLastWithNoTargetDraw(int seed, CommandKind expected)
        {
            var game = Example(seed: seed);
            Play(game, EnemyCard(game.State.Current, "attack", "A"));
            var state = game.State;
            var result = state.SelectEnemyAction(scoring: SafetyOnly(), diagnostics: true);
            var cards = result.Diagnostics.Cards;
            Assert.That(cards.Entries.Select(e => e.Option.Preview.Command.FixedCardId),
                Is.EqualTo(new[] { "attack", "shield", null }));
            Assert.That(cards.Entries.Select(e => e.Option.FinalScore), Is.All.EqualTo((Ratio)0));
            Assert.That(cards.Entries.Select(e => e.Weight), Is.All.EqualTo((Ratio)10));
            Assert.That(result.Command.Kind, Is.EqualTo(expected));
            var control = BattleRandom.Restore(state.Random);
            control.Ai.NextBelow(30);
            if (expected == CommandKind.EndTurn)
            {
                Assert.That(result.Diagnostics.Targets, Is.Null);
                Assert.That(state.Preview(result.Command).TimeCost, Is.EqualTo(BattleTime.Zero));
            }
            else
            {
                var targets = result.Diagnostics.Targets;
                Assert.That(targets.Entries.Select(e => e.Option.Preview.Command.TargetId),
                    Is.EqualTo(new[] { "A", "B" }));
                Assert.That(targets.Entries.Select(e => e.Weight), Is.All.EqualTo((Ratio)10));
                Assert.That(result.Command.TargetId, Is.EqualTo("B"));
                control.Ai.NextBelow(20);
            }
            Assert.That(result.ProvisionalRandom.Serialize(), Is.EqualTo(control.Capture().Serialize()));
        }

        [Test]
        public void HiddenCardsCannotChangeEitherDrawOrTheReport()
        {
            var swords = Example(seed: 2).State;
            var guards = Example(hidden: "guard", seed: 2).State;
            Assert.That(swords.Heroes["A"].Hand[0].Copy.BaseId, Is.Not.EqualTo(guards.Heroes["A"].Hand[0].Copy.BaseId));
            var first = swords.SelectEnemyAction(scoring: SafetyOnly(), diagnostics: true);
            var second = guards.SelectEnemyAction(scoring: SafetyOnly(), diagnostics: true);
            Assert.That(first.Diagnostics.Targets.Roll, Is.Not.Null);
            Assert.That(first.Diagnostics.ToString(), Is.EqualTo(second.Diagnostics.ToString()));
            Assert.That(first.Command.FixedCardId, Is.EqualTo(second.Command.FixedCardId));
            Assert.That(first.Command.TargetId, Is.EqualTo(second.Command.TargetId));
            Assert.That(first.ProvisionalRandom.Serialize(), Is.EqualTo(second.ProvisionalRandom.Serialize()));
        }

        [Test]
        public void ExplicitZeroWindowKeepsOnlyTiedBestCardsAndTargets()
        {
            var state = Lane(threat: new ThreatWeights(12, 10, 10));
            var result = state.SelectEnemyAction(Window(0), diagnostics: true);
            Assert.That(result.Diagnostics.LowerBound, Is.EqualTo((Ratio)90));
            foreach (var draw in new[] { result.Diagnostics.Cards, result.Diagnostics.Targets })
            {
                Assert.That(draw.Entries.Count, Is.EqualTo(2));
                Assert.That(draw.Entries.Select(e => e.Option.FinalScore), Is.All.EqualTo((Ratio)90));
                Assert.That(draw.Entries.Select(e => e.Weight / draw.TotalWeight), Is.All.EqualTo(new Ratio(1, 2)));
            }
        }

        [Test]
        public void WhenTheLocalTopEqualsTheLowerBoundAllTiedDestinationsHaveMaximumWeight()
        {
            var state = Lane(shield: null, threat: new ThreatWeights(19, 19, 19),
                random: BattleRandom.FromSeed(0).Capture());
            var report = state.SelectEnemyAction(diagnostics: true).Diagnostics;
            Assert.That(report.Cards.Entries[1].Weight, Is.EqualTo((Ratio)1));
            Assert.That(report.Targets.Entries.Count, Is.EqualTo(3));
            Assert.That(report.Targets.Top, Is.EqualTo(report.LowerBound));
            Assert.That(report.Targets.Entries.Select(e => e.Weight), Is.All.EqualTo((Ratio)10));
        }

        [Test]
        public void ExplicitLayersOverrideOnlyTheirOwnValuesAndDoNotChangeDefaults()
        {
            var state = Lane();
            var battle = new EnemySelectionOverrides(new Ratio(1, 4), 2, 20);
            var easy = new EnemySelectionRules(battle, difficulty: EnemySelectionOverrides.Easy);
            var easyReport = state.SelectEnemyAction(easy, diagnostics: true).Diagnostics;
            Assert.That(easyReport.LowerBound, Is.EqualTo(new Ratio(153, 2)));
            Assert.That(easyReport.Scores.All(s => easyReport.ExclusionOf(s) == EnemyExclusion.None), Is.True);
            var role = new EnemySelectionOverrides(new Ratio(7, 100), minWeight: 3);
            var type = new EnemySelectionOverrides(new Ratio(1, 20), maxWeight: 21);
            var unit = new EnemySelectionOverrides(new Ratio(1, 50), minWeight: 4);
            var phase = new EnemySelectionOverrides(choiceWindow: 0);
            var config = new EnemySelectionRules(battle, EnemySelectionOverrides.Easy, role, type, unit, phase, version: 9);
            Assert.That(config.MinWeight, Is.EqualTo((Ratio)4));
            Assert.That(config.MaxWeight, Is.EqualTo((Ratio)21));
            Assert.That(config.ChoiceWindow, Is.EqualTo((Ratio)0));
            var single = state.SelectEnemyAction(config, diagnostics: true);
            Assert.That(single.Diagnostics.Rules.Version, Is.EqualTo(9));
            Assert.That(single.ProvisionalRandom.Serialize(), Is.EqualTo(state.Random.Serialize()));
            var perType = new EnemySelectionRules(battle, EnemySelectionOverrides.Easy, role, type);
            Assert.That(state.SelectEnemyAction(perType, diagnostics: true).Diagnostics.LowerBound,
                Is.EqualTo(new Ratio(171, 2)));
            var doubled = new EnemySelectionRules(new EnemySelectionOverrides(minWeight: 2, maxWeight: 20));
            var cards = state.SelectEnemyAction(doubled, diagnostics: true).Diagnostics.Cards;
            Assert.That(cards.Entries.Select(e => e.Weight), Is.EqualTo(new Ratio[] { 20, 16, 10 }));
            Assert.That(state.SelectEnemyAction(diagnostics: true).Diagnostics.LowerBound, Is.EqualTo((Ratio)81));
        }

        [Test]
        public void InvalidEffectiveParametersAreRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Window(new Ratio(101, 100)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EnemySelectionOverrides(minWeight: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EnemySelectionOverrides(maxWeight: 0));
            Assert.Throws<ArgumentException>(() => new EnemySelectionRules(
                new EnemySelectionOverrides(minWeight: 4), phase: new EnemySelectionOverrides(maxWeight: 4)));
            Assert.Throws<ArgumentException>(() => new EnemySelectionRules(new EnemySelectionOverrides(minWeight: 11)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EnemySelectionRules(version: 0));
        }

        [Test]
        public void ZeroWindowStillGivesAnOptionalEndItsOwnChanceToSetTheGlobalBest()
        {
            var game = Example();
            Play(game, EnemyCard(game.State.Current, "attack", "A"));
            var safety = new ScoreWeights(0, 1, 0);
            var rules = new EnemyScoringRules(attack: safety, shield: safety, endTurn: new ScoreWeights(0, 0, 1));
            var selection = game.State.SelectEnemyAction(Window(0), rules, diagnostics: true);
            Assert.That(selection.Diagnostics.LowerBound, Is.EqualTo((Ratio)80));
            Assert.That(selection.Diagnostics.Cards.Roll, Is.Null);
            Assert.That(selection.Diagnostics.Targets, Is.Null);
            Assert.That(selection.Command.Kind, Is.EqualTo(CommandKind.EndTurn));
            Assert.That(selection.ProvisionalRandom.Serialize(), Is.EqualTo(game.State.Random.Serialize()));
        }

        [Test]
        public void FullWindowDoesNotRestoreNonWinningActionsOrIssueACommandAfterVictory()
        {
            var game = EnemyFixture.Bow(configure: json => json["heroes"][0]["hp"] = 13);
            var selection = game.State.SelectEnemyAction(Window(1),
                new EnemyScoringRules(attack: new ScoreWeights(1, 0, 0), lethalValue: 0), diagnostics: true);
            var report = selection.Diagnostics;
            Assert.That(report.Cards.Entries.Count, Is.EqualTo(2));
            Assert.That(report.Cards.Top, Is.EqualTo((Ratio)0));
            Assert.That(report.Scores.Where(s => s.Move != null).Select(report.ExclusionOf),
                Is.Not.Empty.And.All.EqualTo(EnemyExclusion.WinningActionAvailable));
            Assert.That(game.State.Preview(selection.Command).Outcome, Is.EqualTo(BattleOutcome.Defeat));
            Play(game, selection.Command);
            Assert.That(game.State.SelectEnemyAction().Command, Is.Null);
        }

        [Test]
        public void NoActiveDecisionForcedWaitAndFreeEndNeverDraw()
        {
            var blocked = new Battlefield(7, 1, new[] { At("B1") }, Array.Empty<Cell>());
            var game = EnemyFixture.Bow("G1", field: blocked);
            var shot = game.State.SelectEnemyAction();
            Assert.That(shot.Command.FixedCardId, Is.EqualTo("heavy_arrow"));
            Play(game, shot.Command);
            foreach (var kind in new[] { CommandKind.EndTurn, CommandKind.ForcedWait })
            {
                var state = game.State;
                var selection = state.SelectEnemyAction(diagnostics: true);
                Assert.That(selection.Command.Kind, Is.EqualTo(kind));
                Assert.That(selection.Diagnostics.Cards, Is.Null);
                Assert.That(selection.Diagnostics.Targets, Is.Null);
                Assert.That(selection.ProvisionalRandom, Is.SameAs(state.Random));
                Assert.That(Play(game, selection.Command).TimeCost,
                    Is.EqualTo(kind == CommandKind.EndTurn ? BattleTime.Zero : new BattleTime(3)));
            }

            var player = Duel();
            Assert.That(player.State.SelectEnemyAction().Command, Is.Null);
            var archer = EnemyFixture.Bow();
            Play(archer, BasicMove(archer.State.Current, "bow_step", At("B1")));
            Assert.That(archer.State.SelectEnemyAction().Command, Is.Null);
        }
    }
}
