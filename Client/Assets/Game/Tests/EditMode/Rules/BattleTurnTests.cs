using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Battle"), Category("Cards"), Category("Turns"), Category("Board"), Category("Combat")]
    [Category("Randomness"), Category("Movement"), Category("Targeting")]
    public sealed class BattleTurnTests
    {
        [TestCase(Facing.North)]
        [TestCase(Facing.East)]
        [TestCase(Facing.South)]
        [TestCase(Facing.West)]
        public void FacingCommandTraceResumesAfterTheFinalActionWithoutPayingTwice(Facing facing)
        {
            var game = AtTen();
            Trace(game.State, "Start");
            Play(game, Move(game.State.Current, 11, At("D5")), true);
            Play(game, ConfirmFacing(game.State.Current, facing), true);
            var final = Play(game, Move(game.State.Current, 8, At("D4")), true);
            var pending = game.State;
            Assert.That(pending.Phase, Is.EqualTo(BattlePhase.AwaitingFacing));
            Assert.That(pending.ActionsRemaining, Is.Zero);
            Assert.That(pending.Order.Max(t => t.RegistrationOrder), Is.EqualTo(4));
            Assert.That(final.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(18)));
            foreach (var command in new[] { Move(pending.Current, 5, At("E4")), Exchange(pending.Current, 5),
                         Wait(pending.Current), EndTurn(pending.Current) })
                Reject(game, command, CommandRejection.AwaitingFacing);
            game = new Battle(pending);
            var confirm = ConfirmFacing(pending.Current, facing);
            var confirmed = Play(game, confirm, true);
            Assert.That(confirmed.Cards, Is.Empty);
            Assert.That(confirmed.TimeCost, Is.EqualTo(BattleTime.Zero));
            Assert.That(confirmed.ActionsRemaining, Is.Zero);
            Assert.That(confirmed.Order, Is.EqualTo(final.Order));
            Assert.That(game.State.Setup.Combatants[0].Facing, Is.EqualTo(facing));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(18)));
            Assert.That(game.State.Order.Last().RegistrationOrder, Is.EqualTo(5));
            Reject(game, confirm, CommandRejection.StaleRevision);
        }

        [TestCase(3, 0, 2)]
        [TestCase(0, 1, 1)]
        [TestCase(3, 1, 1)]
        public void ExchangeCommandTraceChargesOnlyTheConfiguredCosts(int time, int actions, int left)
        {
            var game = AtTen(new TurnRules(exchangeCost: time, exchangeActions: actions));
            var before = game.State;
            var zones = before.Heroes["hero"];
            Trace(before, "Start");
            var command = Exchange(before.Current, 12);
            Trace(before, "Preview", game.Select(command));
            var plan = Play(game, command, true);
            var exchanged = game.State.Heroes["hero"];
            Assert.That(plan.TimeCost, Is.EqualTo(new BattleTime(time)));
            Assert.That(game.State.TurnCost, Is.EqualTo(new BattleTime(time)));
            Assert.That(game.State.ActionsRemaining, Is.EqualTo(left));
            Assert.That(game.State.ExchangesUsed, Is.EqualTo(1));
            Assert.That(exchanged.Hand, Is.EqualTo(zones.Hand.Take(3).Append(zones.DrawPile.Last())));
            Assert.That(exchanged.Graveyard.Last(), Is.SameAs(zones.Hand.Last()));
            Assert.That(exchanged.Exhausted, Is.Empty);
            Assert.That(plan.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(10 + time + (actions == 0 ? 3 : 0))));
            Reject(game, command, CommandRejection.StaleRevision);
            Reject(game, Exchange(game.State.Current, 5), CommandRejection.ExchangeLimit);
            var replacement = zones.DrawPile.Last();
            Play(game, Move(game.State.Current, replacement.InstanceId, At("D5")), true);
            Assert.That(game.State.Heroes["hero"].Graveyard.Last(), Is.SameAs(replacement));
            Play(game, ConfirmFacing(game.State.Current), true);
            if (actions == 0) Play(game, EndTurn(game.State.Current), true);
            Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(4));
            Assert.That(game.State.Heroes["hero"].DrawPile.Count, Is.EqualTo(5));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(18 + time)));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void ExchangeAfterMovementReplacesOneSlotBeforeAnyFinalRefill(int actionCost)
        {
            var game = Duel(new TurnRules(exchangeActions: actionCost));
            Play(game, Move(game.State.Current, 5, At("E5")));
            Play(game, ConfirmFacing(game.State.Current));
            var before = game.State.Heroes["hero"];
            var plan = Play(game, Exchange(game.State.Current, 11));
            Assert.That(plan.CompletesTurn, Is.EqualTo(actionCost == 1));
            var zones = game.State.Heroes["hero"];
            Assert.That(zones.Hand.Take(3), Is.EqualTo(new[] { before.Hand[0], before.DrawPile.Last(), before.Hand[2] }));
            Assert.That(zones.Hand.Count, Is.EqualTo(3 + actionCost));
            Assert.That(zones.Graveyard.Select(c => c.InstanceId), Is.EqualTo(new[] { 5, 11 }));
            if (actionCost == 0)
            {
                Assert.That(game.State.ActionsRemaining, Is.EqualTo(1));
                Reject(game, Exchange(game.State.Current, 8), CommandRejection.ExchangeLimit);
                Play(game, Move(game.State.Current, 8, At("D5")));
                Play(game, ConfirmFacing(game.State.Current));
                Assert.That(game.State.Heroes["hero"].Hand.Select(c => c.InstanceId), Is.EqualTo(new[] { 4, 12, 3, 6 }));
            }
            else Assert.That(zones.Hand.Last().InstanceId, Is.EqualTo(3));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(actionCost == 0 ? 12 : 7)));
        }

        [Test]
        public void BatchLimitAndTurnLimitAreIndependentAndInputsCannotChangeTheSelection()
        {
            var game = Duel(new TurnRules(maxExchanges: 2, maxCardsPerExchange: 2));
            var key = game.State.Current;
            Reject(game, Exchange(key), CommandRejection.InvalidCardCount);
            Reject(game, Exchange(key, null), CommandRejection.InvalidCardCount);
            Reject(game, Exchange(key, 5, 5), CommandRejection.DuplicateCard);
            Reject(game, Exchange(key, 5, -1), CommandRejection.InvalidCard);
            Reject(game, Exchange(key, 5, 12), CommandRejection.CardNotInHand);
            Reject(game, Exchange(key, 4, 5, 8), CommandRejection.InvalidCardCount);
            var ids = new[] { 8, 5 };
            var command = Exchange(key, ids);
            ids[0] = 4;
            Play(game, command);
            var zones = game.State.Heroes["hero"];
            Assert.That(zones.Hand.Select(c => c.InstanceId), Is.EqualTo(new[] { 4, 3, 11, 12 }));
            Assert.That(zones.Graveyard.Select(c => c.InstanceId), Is.EqualTo(new[] { 8, 5 }));
            Play(game, Exchange(game.State.Current, 12));
            Assert.That(game.State.ExchangesUsed, Is.EqualTo(2));
            Assert.That(game.State.TurnCost, Is.EqualTo(new BattleTime(6)));
            Reject(game, Exchange(game.State.Current, 4), CommandRejection.ExchangeLimit);
        }

        [Test]
        public void InsufficientSupplyOrActionsCannotPartiallyExchangeOrTriggerAReshuffle()
        {
            var rules = new TurnRules(exchangeActions: 2, maxCardsPerExchange: 2);
            var full = Duel(rules, handSize: 12);
            Reject(full, Exchange(full.State.Current, 4), CommandRejection.NoReplacement);
            var game = Duel(rules, handSize: 11);
            Reject(game, Exchange(game.State.Current, 4, 5), CommandRejection.NoReplacement);
            Play(game, Move(game.State.Current, 4, At("E5")));
            Play(game, ConfirmFacing(game.State.Current));
            Reject(game, Exchange(game.State.Current, 5), CommandRejection.InsufficientActions);
            var disabled = Duel(new TurnRules(maxExchanges: 0));
            Reject(disabled, Exchange(disabled.State.Current, 5), CommandRejection.ExchangeLimit);
        }

        [Test]
        public void ExchangeAcrossTheLastDrawRecyclesImmediatelyAndExcludesTheSelectedCopies()
        {
            var game = Duel(new TurnRules(maxExchanges: 2, maxCardsPerExchange: 2), handSize: 10);
            Play(game, Exchange(game.State.Current, 4));
            var before = game.State.Heroes["hero"];
            Assert.That(before.DrawPile.Count, Is.EqualTo(1));
            var random = game.State.Random.Serialize();
            var command = Exchange(game.State.Current, 5, 8);
            for (int i = 0; i < 50; i++)
            {
                game.Select(command);
                game.Cancel();
                Reject(game, Exchange(game.State.Current, 5, 5), CommandRejection.DuplicateCard);
            }
            Assert.That(game.State.Random.Serialize(), Is.EqualTo(random));
            Play(game, command);
            var zones = game.State.Heroes["hero"];
            Assert.That(zones.Hand[1], Is.SameAs(before.DrawPile.Single()));
            Assert.That(zones.Hand[3].InstanceId, Is.EqualTo(4));
            Assert.That(zones.Graveyard, Is.Empty);
            Assert.That(zones.DrawPile.Select(c => c.InstanceId), Is.EquivalentTo(new[] { 5, 8 }));
            Assert.That(game.State.Random.Serialize(), Is.Not.EqualTo(random));
        }

        [TestCase(3, false, 0, 13)]
        [TestCase(3, true, 0, 16)]
        [TestCase(3, false, 1, 14)]
        [TestCase(3, true, 1, 17)]
        [TestCase(3, false, 2, 19)]
        [TestCase(5, false, 0, 15)]
        [TestCase(5, true, 0, 18)]
        [TestCase(5, false, 1, 14)]
        [TestCase(5, true, 1, 17)]
        [TestCase(5, false, 2, 19)]
        public void Decision171CommandTrace(int wait, bool exchange, int actions, int ready)
        {
            var game = AtTen(new TurnRules(waitingCost: wait));
            Trace(game.State, "Start");
            if (exchange) Play(game, Exchange(game.State.Current, 12), true);
            var piles = Piles(game.State.Heroes["hero"]);
            var facing = game.State.Active.Facing;
            if (actions == 0)
            {
                var preview = game.Select(Wait(game.State.Current));
                Trace(game.State, "Preview", preview);
                Assert.That(preview.TimeCost, Is.EqualTo(new BattleTime(wait)));
                Assert.That(preview.NextTurn.Remaining, Is.EqualTo(new BattleTime(ready - 10)));
                Play(game, preview.Command, true);
                Assert.That(Piles(game.State.Heroes["hero"]), Is.EqualTo(piles));
                Assert.That(game.State.Setup.Combatants[0].Facing, Is.EqualTo(facing));
            }
            else
            {
                Play(game, Move(game.State.Current, 5, At("D5")), true);
                Play(game, ConfirmFacing(game.State.Current), true);
                if (actions == 1) Play(game, EndTurn(game.State.Current), true);
                else
                {
                    Play(game, Move(game.State.Current, 8, At("D4")), true);
                    Play(game, ConfirmFacing(game.State.Current), true);
                }
            }
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(ready)));
            Assert.That(game.State.Order.Last().RegistrationOrder, Is.EqualTo(5));
            Assert.That(game.State.Active.Id, Is.EqualTo("foe"));
        }

        [Test]
        public void OnlyTheLatestLiveWaitMayRegisterOnceAfterAnEnemyAlreadyReadyAtThirteen()
        {
            var game = AtTen();
            var before = game.State;
            var wait = Wait(before.Current);
            Assert.That(game.Execute(wait).Rejection, Is.EqualTo(CommandRejection.ConfirmationRequired));
            Assert.That(game.Confirm(null).Rejection, Is.EqualTo(CommandRejection.InactivePreview));
            for (int i = 0; i < 50; i++)
            {
                var old = game.Select(wait);
                game.Select(Move(before.Current, 5, At("D5")));
                Assert.That(game.Confirm(old).Applied, Is.False);
                var other = game.Select(wait);
                game.Select(Exchange(before.Current, 8));
                Assert.That(game.Confirm(other).Applied, Is.False);
                var cancelled = game.Select(wait);
                game.Cancel();
                Assert.That(game.Confirm(cancelled).Applied, Is.False);
            }
            var first = game.Select(wait);
            var second = game.Select(wait);
            Assert.That(game.Confirm(first).Applied, Is.False);
            Assert.That(new Battle(before).Confirm(second).Applied, Is.False);
            Assert.That(game.State, Is.SameAs(before));
            Assert.That(second.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(13)));
            Assert.That(second.QueuePosition, Is.EqualTo(2));
            Assert.That(second.Order[1].CombatantId, Is.EqualTo("foe"));
            Assert.That(game.Confirm(second).Applied, Is.True);
            Assert.That(game.Confirm(second).Applied, Is.False);
            Reject(game, wait, CommandRejection.StaleRevision);
            Assert.That(game.State.Active.Id, Is.EqualTo("foe"));
            Assert.That(game.State.Heroes, Is.SameAs(before.Heroes));
            Assert.That(game.State.Order.Select(t => t.RegistrationOrder), Is.EqualTo(new long[] { 4, 5 }));
            Assert.That(game.State.Random.Serialize(), Is.EqualTo(before.Random.Serialize()));
        }

        [Test]
        public void ExecutingAnExchangeOrMovementExpiresTheOldWaitAndSingleTapIsConfigurable()
        {
            var game = AtTen();
            var preview = game.Select(Wait(game.State.Current));
            Play(game, Exchange(game.State.Current, 8));
            Assert.That(game.Confirm(preview).Applied, Is.False);
            var next = game.Select(Wait(game.State.Current));
            Play(game, Move(game.State.Current, 5, At("D5")));
            Assert.That(game.Confirm(next).Applied, Is.False);
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(17)));
            game = AtTen(new TurnRules(waitingCost: 5, confirmWait: false));
            Play(game, Wait(game.State.Current));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(new BattleTime(15)));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ConsecutiveTurnsResetBudgetsWithoutDrawingTwice(int limit)
        {
            var game = AtTen(new TurnRules(actionLimit: limit), enemyCost: 50);
            Play(game, Exchange(game.State.Current, 12));
            var previous = game.State;
            for (int i = 0; i < limit; i++)
            {
                var id = game.State.Heroes["hero"].Hand[0].InstanceId;
                Play(game, Move(game.State.Current, id, new Cell(4, 3 - i)));
                Assert.That(game.State.ActionsRemaining, Is.EqualTo(limit - i - 1));
                Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(3 - i));
                previous = game.State;
                Play(game, ConfirmFacing(game.State.Current));
            }
            Assert.That(game.State.Active.Id, Is.EqualTo("hero"));
            Assert.That(game.State.ActionsRemaining, Is.EqualTo(limit));
            Assert.That(game.State.ExchangesUsed, Is.Zero);
            Assert.That(game.State.TurnCost, Is.EqualTo(BattleTime.Zero));
            Assert.That(game.State.Heroes["hero"].DrawPile.Count, Is.EqualTo(6 - limit));
            Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(4));
            Reject(game, ConfirmFacing(previous.Current), CommandRejection.StaleRevision);
            Play(game, Exchange(game.State.Current, game.State.Heroes["hero"].Hand[0].InstanceId));
        }

        [Test]
        public void BasicMoveUsesTheEnemyDefinitionAndDoesNotTouchHeroZones()
        {
            var game = Duel();
            Play(game, Wait(game.State.Current));
            var before = game.State;
            var key = before.Current;
            Reject(game, Move(key, 5, At("I8")), CommandRejection.WrongTeam);
            Reject(game, Exchange(key, 5), CommandRejection.WrongTeam);
            Reject(game, Wait(key), CommandRejection.WrongTeam);
            Reject(game, BasicMove(key, "hit", At("I8")), CommandRejection.NotBasicMove);
            Reject(game, BasicMove(key, null, At("I8")), CommandRejection.NotBasicMove);
            Reject(game, BasicMove(key, "step", At("I5")), CommandRejection.OutOfRange);
            var plan = Play(game, BasicMove(key, "step", At("I6")));
            Assert.That(plan.Cards, Is.Empty);
            Assert.That(plan.TimeCost, Is.EqualTo(new BattleTime(13)));
            Assert.That(game.State.Active.DefinitionId, Is.EqualTo("soldier"));
            Assert.That(game.State.Heroes, Is.SameAs(before.Heroes));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Heroes, Is.SameAs(before.Heroes));
        }

        [Test]
        public void InvalidSettingsAndRegistrationOverflowCannotPartiallyCommit()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new TurnRules(actionLimit: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TurnRules(waitingCost: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TurnRules(enemyWaitingCap: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TurnRules(exchangeActions: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TurnRules(maxExchanges: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TurnRules(maxCardsPerExchange: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MovementRules(6));
            Assert.Throws<ArgumentNullException>(() => new Battle(null));
            var game = Duel();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var revision = typeof(BattleState).GetField("<Revision>k__BackingField", flags);
            revision.SetValue(game.State, long.MaxValue - 1);
            Reject(game, Move(game.State.Current, 4, At("E5")), CommandRejection.CounterExhausted);
            revision.SetValue(game.State, long.MaxValue);
            Reject(game, Wait(game.State.Current), CommandRejection.CounterExhausted);
            game = Duel();
            var queue = typeof(BattleState).GetField("turns", flags).GetValue(game.State);
            typeof(TurnQueue).GetField("lastRegistration", flags).SetValue(queue, long.MaxValue);
            Reject(game, Exchange(game.State.Current, 4), CommandRejection.CounterExhausted);
            Reject(game, Move(game.State.Current, 4, At("E5")), CommandRejection.CounterExhausted);
            Reject(game, Wait(game.State.Current), CommandRejection.CounterExhausted);
        }

        [Test]
        public void ReplayWithExtraPreviewsAndCancellationsMatchesEveryCommittedRevision()
        {
            var game = Duel(speed: 173);
            var replay = Duel(speed: 173);
            string start = game.State.Random.Serialize();
            for (int i = 0; i < 100; i++)
            {
                var state = game.State;
                var key = state.Current;
                BattleCommand command;
                if (state.PendingFacing.HasValue) command = ConfirmFacing(key);
                else if (state.Active.Team == Team.Enemy)
                    command = BasicMove(key, "step", state.Active.Position.Equals(At("I9")) ? At("I8") : At("I9"));
                else if (state.ExchangesUsed == 0) command = Exchange(key, state.Heroes["hero"].Hand[0].InstanceId);
                else command = Move(key, state.Heroes["hero"].Hand[1].InstanceId,
                    state.Active.Position.Equals(At("E6")) ? At("E5") : At("E6"));

                var unchanged = replay.State;
                var random = unchanged.Random.Serialize();
                var order = unchanged.Order;
                var piles = Piles(unchanged.Heroes["hero"]);
                foreach (string cell in new[] { "E5", "F5", "F6", "E6", "I9" })
                {
                    replay.Select(Move(key, unchanged.Heroes["hero"].Hand[0].InstanceId, At(cell)));
                    replay.Cancel();
                    replay.Select(command);
                    replay.Cancel();
                }
                Assert.That(replay.State, Is.SameAs(unchanged));
                Assert.That(unchanged.Random.Serialize(), Is.EqualTo(random));
                Assert.That(unchanged.Order, Is.EqualTo(order));
                Assert.That(Piles(unchanged.Heroes["hero"]), Is.EqualTo(piles));
                Play(game, command);
                Play(replay, command);
                Assert.That(replay.State.Order, Is.EqualTo(game.State.Order));
                Assert.That(replay.State.Random.Serialize(), Is.EqualTo(game.State.Random.Serialize()));
                Assert.That(Piles(replay.State.Heroes["hero"]), Is.EqualTo(Piles(game.State.Heroes["hero"])));
                Assert.That(replay.State.Setup.Combatants.Select(c => (c.Id, c.Position, c.Facing)),
                    Is.EqualTo(game.State.Setup.Combatants.Select(c => (c.Id, c.Position, c.Facing))));
                Assert.That((replay.State.Current, replay.State.PendingFacing, replay.State.TurnCost,
                    replay.State.ActionsRemaining, replay.State.ExchangesUsed), Is.EqualTo((game.State.Current,
                    game.State.PendingFacing, game.State.TurnCost, game.State.ActionsRemaining, game.State.ExchangesUsed)));
            }
            Assert.That(game.State.Random.Serialize(), Is.Not.EqualTo(start));
        }
    }
}
