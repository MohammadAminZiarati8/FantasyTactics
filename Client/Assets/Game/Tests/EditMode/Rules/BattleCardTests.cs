using System;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.CombatFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Combat"), Category("Battle"), Category("Cards"), Category("Turns"), Category("Board")]
    [Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class BattleCardTests
    {
        [Test, Category("Campaign")]
        public void M1SwordCommandTraceGuardMovesThenSwordCutHitsTheFirstBandit()
        {
            var game = Tutorial();
            var initial = game.State;
            var z = initial.Heroes["aldric"];
            Assert.That(initial.Setup.Combatants.Select(c => c.Position), Is.EqualTo(new[]
                { At("D7"), At("C7"), At("E7"), At("D4"), At("B2"), At("G2") }));
            Assert.That(initial.Active.Id, Is.EqualTo("aldric"));
            Assert.That(initial.ActionsRemaining, Is.EqualTo(2));
            Assert.That(z.Hand.Count, Is.EqualTo(4));
            var guard = z.Hand.Single(c => c.InstanceId == 5);
            var cut = z.Hand.Single(c => c.InstanceId == 4);
            Assert.That((guard.Copy.CopyId, guard.Copy.BaseId), Is.EqualTo(("a05", "guard")));
            Assert.That((cut.Copy.CopyId, cut.Copy.BaseId, cut.Copy.Level), Is.EqualTo(("a04", "sword_cut", 1)));
            Trace(initial, "Start");
            var move = Play(game, Move(initial.Current, 5, At("D5")), true);
            Assert.That(move.Path, Is.EqualTo(new[] { At("D7"), At("D6"), At("D5") }));
            Assert.That(move.TimeCost, Is.EqualTo(new BattleTime(4)));
            Assert.That(move.Effects, Is.Empty);
            Assert.That(move.SuggestedFacing, Is.EqualTo(Facing.North));
            var pending = game.State;
            Assert.That(pending.Active.Vitals.Shield, Is.Zero);
            Assert.That(pending.Performance.PlayerCardPlays, Is.EqualTo(1));
            Assert.That(pending.Heroes["aldric"].Hand.Count, Is.EqualTo(3));
            Assert.That(pending.Heroes["aldric"].DrawPile.Count, Is.EqualTo(8));
            Reject(game, PlayCard(pending.Current, 4, "m1_enemy_1"), CommandRejection.AwaitingFacing);
            game = new Battle(pending);
            Play(game, ConfirmFacing(pending.Current, Facing.North), true);
            var ready = game.State;
            Assert.That(ready.Heroes, Is.SameAs(pending.Heroes));
            Assert.That(ready.Performance.PlayerCardPlays, Is.EqualTo(1));
            Assert.That(ready.Active.Facing, Is.EqualTo(Facing.North));
            var attack = PlayCard(ready.Current, 4, "m1_enemy_1");
            Trace(ready, "Preview", game.Select(attack));
            var plan = Play(game, attack, true);
            var effect = plan.Effects.Single();
            Assert.That(effect.Instance, Is.SameAs(cut));
            Assert.That((effect.Before.Hp, effect.Amount, effect.After.Hp), Is.EqualTo((64, 24, 40)));
            Assert.That(effect.Side, Is.EqualTo(AttackSide.Front));
            Assert.That(effect.ConditionMet, Is.False);
            Assert.That(effect.BypassShield, Is.False);
            Assert.That(plan.TimeCost, Is.EqualTo(new BattleTime(5)));
            Assert.That(ready.TurnCost + plan.TimeCost, Is.EqualTo(new BattleTime(9)));
            Assert.That(plan.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(9)));
            var done = game.State;
            Assert.That(done.Active.Id, Is.EqualTo("m1_enemy_1"));
            Assert.That(done.Active.Position, Is.EqualTo(At("D4")));
            Assert.That(done.Active.Vitals.Hp, Is.EqualTo(40));
            Assert.That(done.Now, Is.EqualTo(BattleTime.Zero));
            Assert.That(done.Order.Last().CombatantId, Is.EqualTo("aldric"));
            Assert.That(done.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(9)));
            Assert.That(done.Order.Last().RegistrationOrder, Is.EqualTo(7));
            Assert.That(done.Performance.PlayerCardPlays, Is.EqualTo(2));
            Assert.That(done.Performance.DefeatedEnemies, Is.Zero);
            Assert.That(done.Outcome, Is.EqualTo(BattleOutcome.Ongoing));
            var zones = done.Heroes["aldric"];
            Assert.That(zones.Hand, Is.EqualTo(z.Hand.Skip(2).Concat(z.DrawPile.Reverse().Take(2))));
            Assert.That(zones.DrawPile.Count, Is.EqualTo(6));
            Assert.That(zones.Graveyard, Is.EqualTo(new[] { guard, cut }));
            Assert.That(zones.Exhausted, Is.Empty);
            foreach (var id in new[] { "lyra", "thorgar" })
                Assert.That(done.Heroes[id], Is.SameAs(initial.Heroes[id]));
            Assert.That(done.Setup.Find("m1_enemy_2").Vitals.Hp, Is.EqualTo(64));
            Assert.That(done.Random.Serialize(), Is.EqualTo(initial.Random.Serialize()));
            Reject(game, attack, CommandRejection.StaleRevision);

            var response = Play(game, EnemyCard(done.Current, "bandit_cut", "aldric"), true);
            Assert.That(response.Effects.Single().HpDamage, Is.EqualTo(16));
            Assert.That(response.TimeCost, Is.EqualTo(new BattleTime(5)));
            var shield = Play(game, EnemyCard(game.State.Current, "bandit_guard", "m1_enemy_1"), true);
            Assert.That(shield.Effects.Single().ShieldGained, Is.EqualTo(10));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(9)));
            Assert.That(game.State.Order.Last().RegistrationOrder, Is.EqualTo(8));
            Assert.That(game.State.Heroes, Is.SameAs(done.Heroes));
            Assert.That(game.State.Performance, Is.EqualTo(done.Performance));
        }

        [TestCase(0, 14)]
        [TestCase(3, 18)]
        [TestCase(4, 22)]
        public void AttackCommandTraceAtTenAfterEarlyEndOrMovementAndExchange(int moveCost, int expected)
        {
            var game = AtTen(adjacent: true);
            var start = game.State;
            Trace(start, "Start");
            if (moveCost > 0)
            {
                Play(game, Move(game.State.Current, moveCost == 3 ? 11 : 5, At("E4")), true);
                Play(game, ConfirmFacing(game.State.Current), true);
                if (moveCost == 4) Play(game, Exchange(game.State.Current, 12), true);
            }
            int id = moveCost == 0 ? 5 : 8;
            var cut = Play(game, PlayCard(game.State.Current, id, "foe"), true);
            Assert.That(cut.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(expected)));
            if (moveCost == 0) Play(game, EndTurn(game.State.Current), true);
            var state = game.State;
            Assert.That(state.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(expected)));
            Assert.That(state.Heroes["hero"].Exhausted.Single().InstanceId, Is.EqualTo(id));
            Assert.That(state.Heroes["hero"].Graveyard.Count, Is.EqualTo(moveCost == 0 ? 1 : moveCost == 3 ? 2 : 3));
            Assert.That(state.Performance.PlayerCardPlays - start.Performance.PlayerCardPlays,
                Is.EqualTo(moveCost == 0 ? 1 : 2));
            Assert.That(state.Heroes["hero"].Hand.Count, Is.EqualTo(4));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void PrimaryThenFinalMovementWaitsForFacingAndNeverCountsTheMoveTwice(int card)
        {
            var game = Encounter();
            Play(game, PlayCard(game.State.Current, card, card == 1 ? "foe" : "hero"));
            Assert.That(game.State.Phase, Is.EqualTo(BattlePhase.AwaitingCommand));
            var last = Play(game, Move(game.State.Current, 5, At("D6")));
            var pending = game.State;
            Assert.That(pending.ActionsRemaining, Is.Zero);
            Assert.That(pending.Active.Id, Is.EqualTo("hero"));
            Assert.That(pending.Phase, Is.EqualTo(BattlePhase.AwaitingFacing));
            Assert.That(pending.TurnCost, Is.EqualTo(new BattleTime(7)));
            Assert.That(pending.Heroes["hero"].Hand.Count, Is.EqualTo(6));
            Assert.That(pending.Performance.PlayerCardPlays, Is.EqualTo(2));
            Assert.That(pending.Order.Count, Is.EqualTo(2));
            game = new Battle(pending);
            Reject(game, PlayCard(pending.Current, 6, "foe"), CommandRejection.AwaitingFacing);
            Play(game, ConfirmFacing(pending.Current));
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(2));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(last.NextTurn.ReadyAt));
            Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(8));
            Assert.That(game.State.Heroes["hero"].Graveyard, Is.Empty);
        }

        [TestCase(100, 6, 1)]
        [TestCase(125, 24, 5)]
        [TestCase(173, 600, 173)]
        public void ExchangeThenUpgradedExhaustAttackUsesOnlyTheSelectedCopy(int speed, int n, int d)
        {
            var game = Duel(new TurnRules(exchangeCost: 2, exchangeActions: 1), level: 2, speed: speed, foe: "F6");
            Play(game, Exchange(game.State.Current, 5));
            var exchanged = game.State;
            Assert.That(exchanged.Performance.PlayerCardPlays, Is.Zero);
            var plan = Play(game, PlayCard(exchanged.Current, 12, "foe"));
            var hit = plan.Effects.Single();
            Assert.That((hit.Level, hit.HpDamage, hit.After.Hp), Is.EqualTo((2, 60, 40)));
            Assert.That(plan.TimeCost, Is.EqualTo(new BattleTime(n, d)));
            Assert.That(plan.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(2) + plan.TimeCost));
            Assert.That(game.State.Heroes["hero"].Exhausted.Single(), Is.SameAs(hit.Instance));
            Assert.That(game.State.Heroes["hero"].Graveyard.Single().InstanceId, Is.EqualTo(5));
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(1));
            var movement = new Battle(exchanged);
            Play(movement, Move(exchanged.Current, 12, At("D6")));
            Assert.That(movement.State.Heroes["hero"].Graveyard.Last(), Is.SameAs(hit.Instance));
            Assert.That(movement.State.Heroes["hero"].Exhausted, Is.Empty);
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ActionLimitAppliesToPrimaryCardsEvenWhenTheSameHeroActsAgain(int limit)
        {
            var game = AtTen(new TurnRules(actionLimit: limit), enemyCost: 50, adjacent: true);
            var key = game.State.Current;
            Play(game, PlayCard(key, 5, "foe"));
            if (limit > 1)
            {
                Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(3));
                Play(game, Move(game.State.Current, 11, At("E4")));
                Play(game, ConfirmFacing(game.State.Current));
            }
            if (limit == 3)
            {
                Play(game, Move(game.State.Current, 8, At("D4")));
                Play(game, ConfirmFacing(game.State.Current));
            }
            Assert.That(game.State.Active.Id, Is.EqualTo("hero"));
            Assert.That(game.State.ActionsRemaining, Is.EqualTo(limit));
            Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(4));
            Reject(game, PlayCard(key, 12, "foe"), CommandRejection.StaleRevision);
        }

        [Test]
        public void TwoAttacksReshuffleImmediatelyAndRejectThirdActionFromPreviousTurn()
        {
            var game = Encounter();
            var random = game.State.Random.Serialize();
            Play(game, PlayCard(game.State.Current, 1, "foe"));
            var middle = game.State;
            Assert.That(middle.Heroes["hero"].Hand.Count, Is.EqualTo(7));
            Assert.That(middle.Random.Serialize(), Is.EqualTo(random));
            Play(game, PlayCard(middle.Current, 6, "foe"));
            Assert.That(game.State.Active.Vitals.Hp, Is.EqualTo(20));
            Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(8));
            Assert.That(game.State.Random.Serialize(), Is.Not.EqualTo(random));
            Reject(game, PlayCard(middle.Current, 3, "foe"), CommandRejection.StaleRevision);
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(2));
        }

        [Test]
        public void ShieldPersistsAcrossMovementExchangeWaitAndConsecutiveTurns()
        {
            var game = AtTen(enemyCost: 50, adjacent: true);
            var before = game.State.Active.Vitals;
            Assert.That(before.Shield, Is.EqualTo(7));
            Play(game, Exchange(game.State.Current, 12));
            Play(game, Wait(game.State.Current));
            Play(game, Wait(game.State.Current));
            Play(game, Move(game.State.Current, 5, At("E4")));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Active.Vitals, Is.SameAs(before));
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(2));
        }
    }
}
