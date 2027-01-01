using System;
using System.Collections.Generic;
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
    public sealed class CombatPreviewTests
    {
        private static void RejectTarget(Battle game, BattleCommand command, TargetRejection reason)
        {
            var preview = game.Select(command);
            Assert.That(preview.TargetRejection, Is.EqualTo(reason));
            Assert.That(preview.Effects, Is.Empty);
            Assert.That(preview.Order, Is.Empty);
            Assert.That(game.Confirm(preview).Preview.TargetRejection, Is.EqualTo(reason));
            Reject(game, command, CommandRejection.TargetingFailed);
        }

        [Test]
        public void HeroCommandsRejectForeignMissingSpentAndMalformedSelections()
        {
            var game = Encounter(ally: Vitals.Full(100));
            var state = game.State;
            var key = state.Current;
            Reject(game, PlayCard(default, 1, "foe"), CommandRejection.WrongBattle);
            Reject(game, PlayCard(new CommandIdentity("other", "hero", 0), 1, "foe"), CommandRejection.WrongBattle);
            Reject(game, PlayCard(new CommandIdentity("test", "hero", -1), 1, "foe"), CommandRejection.StaleRevision);
            Reject(game, PlayCard(new CommandIdentity("test", "ally", 0), 9, "foe"), CommandRejection.WrongActor);
            Reject(game, PlayCard(new CommandIdentity("test", null, 0), 1, "foe"), CommandRejection.WrongActor);
            Reject(game, PlayCard(key, 0, "foe"), CommandRejection.InvalidCard);
            Reject(game, PlayCard(key, -1, "foe"), CommandRejection.InvalidCard);
            Reject(game, PlayCard(key, int.MaxValue, "foe"), CommandRejection.CardNotInHand);
            Reject(game, PlayCard(key, 9, "foe"), CommandRejection.WrongOwner);
            Reject(game, EnemyCard(key, "hit", "foe"), CommandRejection.WrongTeam);
            foreach (string target in new[] { null, "", " ", "missing", "FOE" })
                RejectTarget(game, PlayCard(key, 1, target), TargetRejection.UnknownTarget);
            RejectTarget(game, PlayCard(key, 1, "ally"), TargetRejection.WrongTeam);
            RejectTarget(game, PlayCard(key, 2, "foe"), TargetRejection.WrongTeam);
            RejectTarget(game, PlayCard(key, 8, "foe"), TargetRejection.TooClose);
            Assert.That(game.State, Is.SameAs(state));
            Play(game, PlayCard(key, 1, "foe"));
            Reject(game, PlayCard(game.State.Current, 1, "foe"), CommandRejection.CardNotInHand);
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(1));
            Assert.That(game.State.Setup.Find("foe").Vitals.Hp, Is.EqualTo(60));
            var hidden = Duel(foe: "F6");
            Reject(hidden, PlayCard(hidden.State.Current, 12, "foe"), CommandRejection.CardNotInHand);
            Play(hidden, PlayCard(hidden.State.Current, 5, "foe"));
            Reject(hidden, PlayCard(hidden.State.Current, 5, "foe"), CommandRejection.CardNotInHand);
            Assert.Throws<ArgumentOutOfRangeException>(() => Encounter(level: 3));
        }

        [Test]
        public void EnemyRequiresItsOwnFixedListAndUsesTheSameRangeSightAndTiming()
        {
            var game = Encounter();
            Play(game, Wait(game.State.Current));
            var state = game.State;
            var key = state.Current;
            Reject(game, PlayCard(key, 1, "hero"), CommandRejection.WrongTeam);
            RejectTarget(game, EnemyCard(key, "step", "hero"), TargetRejection.UnsupportedEffect);
            RejectTarget(game, EnemyCard(key, "cut", "hero"), TargetRejection.CardNotAllowed);
            RejectTarget(game, EnemyCard(key, "unlisted", "hero"), TargetRejection.CardNotAllowed);
            RejectTarget(game, EnemyCard(key, "hit", "foe"), TargetRejection.WrongTeam);
            RejectTarget(game, EnemyCard(key, "ward", "hero"), TargetRejection.WrongTeam);
            RejectTarget(game, EnemyCard(key, "hit", null), TargetRejection.UnknownTarget);
            foreach (var id in new[] { null, "", " ", "invalid" })
                RejectTarget(game, EnemyCard(key, id, "hero"), TargetRejection.UnknownCard);
            var fixedCards = state.Catalog.Units["bandit"].FixedCards.ToArray();
            var command = EnemyCard(key, "bolt", "hero");
            Play(game, command);
            Reject(game, command, CommandRejection.StaleRevision);
            var second = Play(game, EnemyCard(game.State.Current, "bolt", "hero"));
            Assert.That(second.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(8)));
            Assert.That(game.State.Setup.Find("hero").Vitals.Hp, Is.EqualTo(20));
            Assert.That(game.State.Heroes, Is.SameAs(state.Heroes));
            Assert.That(game.State.Random.Serialize(), Is.EqualTo(state.Random.Serialize()));
            Assert.That(game.State.Performance.PlayerCardPlays, Is.Zero);
            Assert.That(game.State.Catalog.Units["bandit"].FixedCards, Is.EqualTo(fixedCards));
        }

        [Test]
        public void TargetingConfigurationControlsBothTeamsAndTheShieldMinimum()
        {
            var game = Encounter(enemyCell: "F5", targeting: new TargetingRules(meleePattern: MeleePattern.Orthogonal),
                shieldMin: 1);
            RejectTarget(game, PlayCard(game.State.Current, 1, "foe"), TargetRejection.OutOfRange);
            RejectTarget(game, PlayCard(game.State.Current, 2, "hero"), TargetRejection.TooClose);
            var field = new Battlefield(10, 10, Array.Empty<Cell>(), new[] { At("E5") });
            game = Encounter(field: field, enemyCell: "E4");
            RejectTarget(game, PlayCard(game.State.Current, 4, "foe"), TargetRejection.BlockedSight);
            Play(game, Wait(game.State.Current));
            RejectTarget(game, EnemyCard(game.State.Current, "bolt", "hero"), TargetRejection.BlockedSight);
            RejectTarget(game, EnemyCard(game.State.Current, "hit", "hero"), TargetRejection.OutOfRange);
            game = Encounter(enemyCell: "J1");
            RejectTarget(game, PlayCard(game.State.Current, 4, "foe"), TargetRejection.OutOfRange);
        }

        [Test]
        public void OnlyTheLatestSelectionCanCommitItsExactTargetOnce()
        {
            var target = Vitals.Full(40).GrantShield(20);
            var game = Encounter(foe: target, other: target);
            var state = game.State;
            var rear = PlayCard(state.Current, 3, "other");
            var front = PlayCard(state.Current, 3, "foe");
            var a = game.Select(rear);
            var b = game.Select(front);
            var c = game.Select(rear);
            Assert.That(a.Effects.Single().ConditionMet, Is.True);
            Assert.That(a.Effects.Single().IsLethal, Is.True);
            Assert.That(b.Effects.Single().ConditionMet, Is.False);
            Assert.That(b.Effects.Single().After.Hp, Is.EqualTo(30));
            Assert.That(game.Confirm(a).Rejection, Is.EqualTo(CommandRejection.InactivePreview));
            Assert.That(game.Confirm(b).Applied, Is.False);
            game.Cancel();
            Assert.That(game.Confirm(c).Applied, Is.False);
            Assert.That(game.Confirm(state.Preview(rear)).Applied, Is.False);
            var attack = game.Select(rear);
            game.Select(Move(state.Current, 3, At("D6")));
            Assert.That(game.Confirm(attack).Applied, Is.False);
            Assert.That(game.State, Is.SameAs(state));
            Assert.That(state.Active.Facing, Is.EqualTo(Facing.West));
            Assert.That(state.Setup.Find("other").Vitals, Is.SameAs(target));
            Assert.That(state.Performance.PlayerCardPlays, Is.Zero);
            var selected = game.Select(rear);
            Assert.Throws<NotSupportedException>(() => ((IList<ResolvedEffect>)selected.Effects).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<Combatant>)state.Setup.Participants).Clear());
            Assert.That(new Battle(state).Confirm(selected).Applied, Is.False);
            var result = game.Confirm(selected);
            Assert.That(result.Applied, Is.True);
            Assert.That(result.State.Active.Facing, Is.EqualTo(Facing.East));
            Assert.That(result.State.Setup.Find("other"), Is.Null);
            Assert.That(result.State.Setup.Find("foe").Vitals, Is.SameAs(target));
            Assert.That(game.Confirm(selected).Applied, Is.False);
            Reject(game, rear, CommandRejection.StaleRevision);
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(1));
            Assert.That(game.State.Performance.DefeatedEnemies, Is.EqualTo(1));
            Assert.That(game.State.Revision, Is.EqualTo(1));
        }

        // Include all card zones, registration numbers, vitals, occupancy and every RNG stream in the comparison.
        private static string Snapshot(BattleState state)
        {
            var units = state.Setup.Participants.Select(c => $"{c.Id}/{c.DefinitionId}/{c.Team}/{c.Position}/" +
                $"{c.Facing}/{c.Vitals.Hp}/{c.Vitals.Shield}/{state.Setup.OccupantAt(c.Position, Team.Player)}");
            var turns = state.Order.Select(t => $"{t.CombatantId}@{t.ReadyAt}#{t.RegistrationOrder}");
            return $"{state.Revision} {state.Active?.Id} {state.Phase} {state.PendingFacing} {state.ActionsRemaining} " +
                $"{state.ExchangesUsed} {state.Now} {state.TurnCost} {state.Random.Serialize()} {state.Outcome} " +
                $"{state.Performance.PlayerCardPlays} {state.Performance.DefeatedEnemies} {string.Join(" ", units)} " +
                $"{string.Join(" ", turns)} {string.Join(" ", state.Heroes.Values.Select(Piles))}";
        }

        [Test]
        public void ReplayWithExtraPreviewsAndRejectionsMatchesThroughReshuffleAndVictory()
        {
            var direct = Encounter();
            var replay = Encounter();
            var initial = replay.State;
            var before = Snapshot(initial);
            var commands = new Func<CommandIdentity, BattleCommand>[]
            {
                key => PlayCard(key, 1, "foe"), key => PlayCard(key, 6, "foe"),
                key => EnemyCard(key, "ward", "foe"), key => EnemyCard(key, "bolt", "hero"),
                key => PlayCard(key, 1, "foe"), key => PlayCard(key, 6, "foe")
            };
            foreach (var make in commands)
            {
                var old = replay.State;
                var snapshot = Snapshot(old);
                var command = make(direct.State.Current);
                for (int i = 0; i < 25; i++)
                {
                    var cancelled = replay.Select(command);
                    replay.Cancel();
                    Assert.That(replay.Confirm(cancelled).Applied, Is.False);
                    replay.Select(old.Active.Team == Team.Player
                        ? PlayCard(old.Current, 2, "hero") : EnemyCard(old.Current, "hit", "hero"));
                    Reject(replay, old.Active.Team == Team.Player
                        ? PlayCard(old.Current, 2, "foe") : EnemyCard(old.Current, "bolt", "foe"),
                        CommandRejection.TargetingFailed);
                }
                Assert.That(Snapshot(old), Is.EqualTo(snapshot));
                Play(direct, command);
                var chosen = replay.Select(command);
                Assert.That(replay.Confirm(chosen).Applied, Is.True);
                Assert.That(Snapshot(replay.State), Is.EqualTo(Snapshot(direct.State)));
                Assert.That(Snapshot(old), Is.EqualTo(snapshot));
                Conserved(replay.State);
            }
            Assert.That(Snapshot(initial), Is.EqualTo(before));
            Assert.That(replay.State.Random.Serialize(), Is.Not.EqualTo(initial.Random.Serialize()));
            Assert.That(replay.State.Outcome, Is.EqualTo(BattleOutcome.Victory));
        }
    }
}
