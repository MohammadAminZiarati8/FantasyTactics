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
    public sealed class EnemyBehaviorTests
    {
        private static Battlefield Wall(int width, int height, params string[] blocked)
        {
            var cells = blocked.Select(At).ToArray();
            return new Battlefield(width, height, cells, cells);
        }

        private static void EmptyShield(JObject json)
        {
            json["enemies"][1]["shieldPercent"] = 0;
            ((JArray)json["enemies"][1]["fixedCards"]).Add("bandit_guard");
        }

        [Test]
        public void WastedShieldCannotPreventForcedWaitOrConsumeTimeAfterAMove()
        {
            var blocked = Bow("C1", field: Wall(3, 1, "B1"), configure: EmptyShield);
            var trapped = blocked.State.EvaluateEnemyActions();
            Assert.That(trapped.Scores.Single().Preview.Effects.Single().ShieldGained, Is.Zero);
            Assert.That(trapped.Candidates, Is.Empty);
            Assert.That(trapped.Forced.Command.Kind, Is.EqualTo(CommandKind.ForcedWait));
            var report = blocked.State.SelectEnemyAction(diagnostics: true).Diagnostics;
            Assert.That(report.ExclusionOf(report.Scores.Single()), Is.EqualTo(EnemyExclusion.NoBenefit));
            Assert.That(report.Selected.Kind, Is.EqualTo(CommandKind.ForcedWait));
            Assert.That(Play(blocked, trapped.Forced.Command).TimeCost, Is.EqualTo(new BattleTime(3)));

            var game = Bow(field: Wall(4, 1, "C1"), configure: EmptyShield);
            var advance = game.State.ScoreEnemyActions().Single();
            Assert.That(advance.Preview.Destination, Is.EqualTo(At("B1")));
            Play(game, advance.Preview.Command);
            Play(game, ConfirmFacing(game.State.Current));
            var after = game.State.EvaluateEnemyActions();
            Assert.That(after.Scores, Has.Count.EqualTo(2));
            Assert.That(after.Candidates, Is.Empty);
            Assert.That(after.Forced.Command.Kind, Is.EqualTo(CommandKind.EndTurn));
            Assert.That(Play(game, after.Forced.Command).TimeCost, Is.EqualTo(BattleTime.Zero));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(5)));
        }

        [TestCase(1, "A1")]
        [TestCase(2, "B2")]
        public void ReturnIsKeptForOnlyExitAndDroppedForEqualAlternative(int rows, string expected)
        {
            var wall = Enumerable.Range(1, rows).Select(i => "C" + i).ToArray();
            var game = Bow(field: Wall(4, rows, wall));
            Play(game, BasicMove(game.State.Current, "bow_step", At("B1")));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            var state = game.State;
            Assert.That(state.MovementHistory("archer").LastOrigin, Is.EqualTo(At("A1")));
            Assert.That(state.ScoreEnemyActions().Single().Preview.Destination, Is.EqualTo(At(expected)));
        }

        [Test]
        public void CancelRejectedMoveAndOtherArcherDoNotChangeMovementHistory()
        {
            var game = Bow(secondBow: "A3");
            var state = game.State;
            var move = BasicMove(state.Current, "bow_step", At("B1"));
            var selection = game.Select(move);
            game.State.EvaluateEnemyActions();
            game.Cancel();
            Assert.That(game.Confirm(selection).Rejection, Is.EqualTo(CommandRejection.InactivePreview));
            Reject(game, BasicMove(state.Current, "bow_step", At("A3")), CommandRejection.Occupied);
            Assert.That(game.State.MovementHistory("archer").LastOrigin, Is.Null);
            Play(game, move);
            Assert.That(game.State.ScoreEnemyActions(), Is.Empty);
            Reject(game, ConfirmFacing(game.State.Current, Facing.West), CommandRejection.InvalidFacing);
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Active.Id, Is.EqualTo("other"));
            Assert.That(game.State.MovementHistory("other").LastOrigin, Is.Null);
            game = new Battle(game.State);
            Play(game, BasicMove(game.State.Current, "bow_step", At("B3")));
            Assert.That(state.MovementHistory("archer").LastOrigin, Is.Null);
            Assert.That(game.State.MovementHistory("archer").LastOrigin, Is.EqualTo(At("A1")));
            Assert.That(game.State.MovementHistory("other").LastOrigin, Is.EqualTo(At("A3")));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ConsecutiveSafetyOnlyRetreatNeedsNoEffectiveAlternative(bool heroFollows)
        {
            // The hero can fire through the wall. The archer cannot. A1 -> A2 raises safety 0 -> 50.
            var game = Bow("C1", field: Wall(3, 3, "B1", "B2", "B3"),
                rules: new TurnRules(waitingCost: heroFollows ? 2 : 40), configure: json =>
                {
                    json["heroes"][0]["movementRange"] = 1;
                    json["heroes"][0]["publicAttacks"] = JArray.Parse(
                        "[{minRange:1,maxRange:2,requiresLineOfSight:false}]");
                });
            var first = game.State.ScoreEnemyActions().Single(s => s.Preview.Destination.Equals(At("A2")));
            Assert.That(first.IsRetreat, Is.True);
            Assert.That(first.Safety, Is.EqualTo((Ratio)50));
            var before = game.State;
            Play(game, first.Preview.Command);
            Play(game, ConfirmFacing(game.State.Current));
            Assert.That(game.State.MovementHistory("archer").RetreatedThisTurn, Is.True);
            Assert.That(before.MovementHistory("archer").RetreatedThisTurn, Is.False);
            Play(game, EndTurn(game.State.Current));
            if (heroFollows)
            {
                Play(game, Move(game.State.Current, 5, At("C2")));
                Play(game, ConfirmFacing(game.State.Current));
                Play(game, EndTurn(game.State.Current));
            }
            var state = new Battle(game.State).State;
            Assert.That(state.Active.Id, Is.EqualTo("archer"));
            Assert.That(state.MovementHistory("archer").RetreatedLastTurn, Is.True);
            Assert.That(state.MovementHistory("archer").RetreatedThisTurn, Is.False);
            var evaluation = state.EvaluateEnemyActions();
            var next = evaluation.Scores.Single(s => s.Preview.Destination.Equals(At("A3")));
            Assert.That(next.IsRetreat, Is.True);
            Assert.That(evaluation.Candidates.Contains(next), Is.EqualTo(heroFollows));
            if (!heroFollows)
            {
                var report = state.SelectEnemyAction(diagnostics: true).Diagnostics;
                var retreat = report.Scores.Single(s => s.Preview.Destination.Equals(At("A3")));
                Assert.That(report.ExclusionOf(retreat), Is.EqualTo(EnemyExclusion.RepeatedRetreat));
                var advance = evaluation.Candidates.Single();
                Assert.That(advance.Preview.Destination, Is.EqualTo(At("A1")));
                Play(game, advance.Preview.Command);
                Play(game, ConfirmFacing(game.State.Current));
                Play(game, EndTurn(game.State.Current));
                Assert.That(game.State.MovementHistory("archer").RetreatedLastTurn, Is.False);
            }
        }

        [TestCase(1, false)]
        [TestCase(2, true)]
        public void OnlyTheSoleReachableFiringPositionOpensTheWayForAnAlly(int minimum, bool opens)
        {
            var game = Bow("C1", secondBow: "A2", field: Wall(3, 2), configure: json =>
            {
                foreach (var arrow in json["cards"].Where(c => (string)c["id"] == "heavy_arrow" ||
                    (string)c["id"] == "bandit_arrow"))
                {
                    arrow["minRange"] = minimum;
                    arrow["maxRange"] = 2;
                }
            });
            var evaluation = game.State.EvaluateEnemyActions();
            var step = evaluation.Scores.Single(s => s.Preview.Destination.Equals(At("B2")));
            Assert.That(step.EffectValue.IsZero, Is.True);
            Assert.That(step.Move.OpensWay, Is.EqualTo(opens));
            Assert.That(evaluation.Candidates.Contains(step), Is.EqualTo(opens));
        }

        [Test]
        public void AllImmediateWinsTakePriorityEvenAtZeroEffectAndWithoutAForcedEnd()
        {
            var game = Bow(configure: json => json["heroes"][0]["hp"] = 13);
            var evaluation = game.State.EvaluateEnemyActions(new EnemyScoringRules(lethalValue: 0));
            Assert.That(evaluation.Scores.Any(s => s.Move != null), Is.True);
            Assert.That(evaluation.Candidates.Select(s => s.Preview.Command.FixedCardId),
                Is.EqualTo(new[] { "bandit_arrow", "heavy_arrow" }));
            Assert.That(evaluation.Candidates.All(s => s.EffectValue.IsZero), Is.True);
            Play(game, evaluation.Candidates[0].Preview.Command);
            Assert.That(game.State.Outcome, Is.EqualTo(BattleOutcome.Defeat));
            Assert.That(game.State.EvaluateEnemyActions().Forced, Is.Null);
            Assert.That(game.State.ScoreEnemyActions(), Is.Empty);
        }

        [Test]
        public void KillingOneOfTwoHeroesSuppressesRecoveryBonusWithoutForcingVictory()
        {
            var game = Bow(secondHero: true, configure: json =>
            {
                json["heroes"][0]["hp"] = 13;
                ((JArray)json["enemies"][1]["fixedCards"]).Add("bandit_guard");
                json["enemies"][1]["keyCards"] = new JArray("bandit_guard");
                json["cards"].Single(c => (string)c["id"] == "bandit_guard")["cooldown"] = 3;
            });
            Play(game, EnemyCard(game.State.Current, "bandit_guard", "archer"));
            var options = game.State.ScoreEnemyActions(new EnemyScoringRules(lethalValue: 0));
            Assert.That(options.Any(s => s.Preview.Effects.Any(e => e.Removed)), Is.True);
            Assert.That(options.Any(s => s.Preview.Command.TargetId == "lyra"), Is.True);
            var end = options.Single(s => s.Preview.Command.Kind == CommandKind.EndTurn);
            Assert.That(end.ReadyBonus.IsZero, Is.True);
        }

        [Test]
        public void FillingOneFiringPositionToVacateAnotherDoesNotHelpTheAlly()
        {
            var game = Bow("C1", secondBow: "A2", field: Wall(3, 2, "B2", "C2"), configure: json =>
            {
                foreach (var arrow in json["cards"].Where(c => (string)c["effect"] == "Ranged" &&
                    (string)c["access"] == "Enemy"))
                {
                    arrow["minRange"] = 1;
                    arrow["maxRange"] = 2;
                }
            });
            var step = game.State.EvaluateEnemyActions().Scores.Single(s => s.Move != null);
            Assert.That(step.Move.OpensWay, Is.False);
        }

        [Test]
        public void BetterReturnIsKeptButAnEquallyGoodAlternativePreventsBacktracking()
        {
            var game = Bow("E1", field: Wall(5, 2), configure: json =>
            {
                json["heroes"][0]["movementRange"] = 1;
                json["heroes"][0]["publicAttacks"] = JArray.Parse(
                    "[{minRange:1,maxRange:2,requiresLineOfSight:true}]");
            });
            Play(game, BasicMove(game.State.Current, "bow_step", At("C1")));
            Play(game, ConfirmFacing(game.State.Current));
            // A1 and A2 are equally safe and both recover the progress just lost.
            var tied = game.State.EvaluateEnemyActions();
            Assert.That(tied.Candidates.Any(s => s.Preview.Destination.Equals(At("A2"))), Is.True);
            Assert.That(tied.Candidates.Any(s => s.Preview.Destination.Equals(At("A1"))), Is.False);
            var report = game.State.SelectEnemyAction(diagnostics: true).Diagnostics;
            var back = report.Scores.Single(s => s.Preview.Destination.Equals(At("A1")));
            Assert.That(report.ExclusionOf(back), Is.EqualTo(EnemyExclusion.ReturnWithoutBenefit));

            var corridor = Bow("E1", field: Wall(5, 1), configure: json =>
            {
                json["heroes"][0]["movementRange"] = 1;
                json["heroes"][0]["publicAttacks"] = JArray.Parse(
                    "[{minRange:1,maxRange:2,requiresLineOfSight:true}]");
            });
            Play(corridor, BasicMove(corridor.State.Current, "bow_step", At("C1")));
            Play(corridor, ConfirmFacing(corridor.State.Current));
            var best = corridor.State.ScoreEnemyActions().Single(s => s.Preview.Destination.Equals(At("A1")));
            Assert.That(best.Safety, Is.EqualTo((Ratio)100));
        }

        [Test]
        public void NearestHeroTieUsesQueueThenShortestRotationEvenOnFinalStep()
        {
            // C1 is a diagonal away from both heroes. Lyra is ready first.
            var game = Bow("B2", secondHero: true, rules: new TurnRules(actionLimit: 1, waitingCost: 40),
                configure: json => json["enemies"][1]["facing"] = "North");
            var step = game.State.EvaluateEnemyActions().Scores.Single(s => s.Preview.Destination.Equals(At("C1")));
            Assert.That(step.Preview.SuggestedFacing, Is.EqualTo(Facing.East));
            Play(game, step.Preview.Command);
            Play(game, ConfirmFacing(game.State.Current));
            Assert.That(game.State.Setup.Find("archer").Facing, Is.EqualTo(Facing.East));
            Assert.That(game.State.Active.Id, Is.EqualTo("lyra"));
        }

        [Test]
        public void SeveralKeyCardsGiveJustOneBonusAndAlreadyReadyCardsGiveNone()
        {
            var game = Bow(rules: new TurnRules(3, waitingCost: 40), configure: json =>
            {
                ((JArray)json["enemies"][1]["fixedCards"]).Add("bandit_guard");
                ((JArray)json["enemies"][1]["keyCards"]).Add("bandit_guard");
                json["cards"].Single(c => (string)c["id"] == "heavy_arrow")["cooldown"] = 12;
            });
            Play(game, EnemyCard(game.State.Current, "heavy_arrow", "aldric"));
            Assert.That(game.State.ScoreEnemyActions().Last().ReadyBonus.IsZero, Is.True);
            Play(game, EnemyCard(game.State.Current, "bandit_guard", "archer"));
            var end = game.State.ScoreEnemyActions().Last();
            Assert.That(end.ReadyBonus, Is.EqualTo((Ratio)20));
            Assert.That(end.EffectValue, Is.EqualTo(20 - end.BestForgoneValue));
            Play(game, end.Preview.Command);
            Play(game, EnemyCard(game.State.Current, "bandit_arrow", "aldric"));
            Assert.That(game.State.ScoreEnemyActions().Last().ReadyBonus.IsZero, Is.True);
        }
    }
}
