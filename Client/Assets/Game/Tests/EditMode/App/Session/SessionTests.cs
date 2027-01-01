using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static Game.App.ChangeKind;

namespace Game.App.Tests
{
    public sealed class SessionTests : SessionFixture
    {
        [TestCase(Facing.North)]
        [TestCase(Facing.East)]
        [TestCase(Facing.South)]
        [TestCase(Facing.West)]
        public void SessionTrace(Facing facing)
        {
            void Log(string message) => TestContext.WriteLine(message);
            Store.Trace = Log;
            Start();
            var initial = Current;
            var reference = new Rules.Battle(Input.Initialize());
            var opening = initial.Opening;
            Log($"{Id}/{initial.MissionId}/{initial.Field.LayoutId} versions={initial.Field.ContentVersion}/" +
                $"{initial.CatalogVersion}/{opening.ConfigVersion} first={Input.FirstConfirmedM1Start} " +
                $"candidate={opening.CandidateId} hand={Hand(initial)}\n{Describe(State)}");
            Assert.That((initial.MissionId, initial.CatalogVersion, initial.Field.ContentVersion, initial.TutorialVersion.Value),
                Is.EqualTo(("m1", 1, 1, 1)));
            Assert.That((initial.Revision, initial.ActiveId, initial.LeaderId, initial.ActionsRemaining),
                Is.EqualTo((0L, "aldric", "lyra", 2)));
            Assert.That((initial.Now.ToString(), initial.TurnCost.ToString(), initial.Outcome),
                Is.EqualTo(("0", "0", BattleOutcome.Ongoing)));
            Assert.That(initial.Field.Combatants.Select(c => c.Position.ToString()),
                Is.EqualTo(new[] { "D7", "C7", "E7", "D4", "B2", "G2" }));
            Assert.That(initial.Order.Select(t => t.ActorId),
                Is.EqualTo(new[] { "aldric", Enemy, "lyra", "m1_enemy_2", "thorgar", "m1_enemy_3" }));
            Assert.That(initial.Order.Select(t => t.RegistrationOrder), Is.EqualTo(Enumerable.Range(1, 6)));
            Assert.That(initial.Order.All(t => !t.IsProjected && t.ReadyAt.ToString() == "0"), Is.True);
            Assert.That(opening.Identity, Is.EqualTo(Key));
            Assert.That(opening.Requested && opening.Found && !opening.UsedOrdinaryDeal, Is.True);
            Assert.That((opening.CandidateId, opening.EvaluatedCount), Is.EqualTo(("knight_cut", 1)));
            Assert.That(opening.Attack.Effects.Single().HpAfter, Is.EqualTo(40));
            Assert.That(opening.Movement.Cards.Single().InstanceId, Is.EqualTo(5));
            Assert.That(opening.Attack.Cards.Single().CopyId, Is.EqualTo("a03"));
            Assert.That(Hand(initial), Is.EqualTo("a05 a03 a04 a11"));
            Assert.That(Cards(State.Heroes["aldric"].DrawPile.Reverse()), Is.EqualTo("a08 a12 a06 a01 a07 a09 a10 a02"));
            Assert.That(State.Random.Serialize(), Is.EqualTo(Dealt));
            Reject(Session.Confirm(opening.Movement), Rejection.InactivePreview);
            Store.BeforeCommit = () =>
            {
                Assert.That(Current, Is.SameAs(Store.Latest.Snapshot));
                Log($"before write public r{Current.Revision} actor={Current.ActiveId} hand={Hand(Current)}");
            };

            void Commit(ActionPreview preview, params ChangeKind[] expected)
            {
                var cmd = preview.Request;
                Log($"select {cmd.Key.ActorId} r{cmd.Key.Revision} {cmd.Action} {cmd.Direction} " +
                    $"{string.Join(" ", preview.Cards.Select(c => $"{c.InstanceId}/{c.CopyId}"))} " +
                    $"{string.Join(">", preview.Path)} {cmd.TargetId}@{preview.TargetPosition} " +
                    $"cost={preview.TimeCost} ready={preview.NextTurn.ReadyAt} valid={preview.IsValid}");
                var plan = reference.Select(cmd.Command);
                Assert.That(preview.TimeCost.ToString(), Is.EqualTo(plan.TimeCost.ToString()));
                Assert.That(preview.Path, Is.EqualTo(plan.Path.Select(CellPosition.From)));
                Assert.That(preview.Order.Select(t => t.ActorId), Is.EqualTo(plan.Order.Select(t => t.CombatantId)));
                Assert.That(reference.Confirm(plan).Applied, Is.True);
                var result = Session.Confirm(preview);
                Assert.That(result.Applied, Is.True);
                var changes = result.Changes;
                Assert.That(changes.Ordered.Select(c => c.Kind), Is.EqualTo(expected));
                Assert.That(changes.ActorId, Is.EqualTo(cmd.Key.ActorId));
                Assert.That(changes.ActiveAfter, Is.EqualTo(Current.ActiveId));
                Assert.That(Describe(State), Is.EqualTo(Describe(reference.State)));
                Assert.That(State.Random.Serialize(), Is.EqualTo(Dealt));
                Assert.That(Current.Revision, Is.EqualTo(cmd.Key.Revision + 1));
                Conserved(State);
                Log($"published r{changes.Revision} {changes.ActorId}->{changes.ActiveAfter} " +
                    string.Join(" ", changes.Ordered.Select(c => $"{c.Kind}/{c.ParticipantId}/{c.Card?.CopyId}")) +
                    $"\n{Describe(State)}");
                var duplicate = Session.Confirm(preview);
                Reject(duplicate, Rejection.InactivePreview);
                Reject(Session.Execute(cmd), Rejection.StaleRevision);
                Log($"duplicate={duplicate.Rejection} public r{Current.Revision}");
            }

            var discarded = Session.Select(Key.Wait());
            Session.Cancel();
            Log("select Wait, cancel");
            Reject(Session.Confirm(discarded), Rejection.InactivePreview);
            var step = Session.Select(Key.Move(5, D5));
            Assert.That(step.Path.Select(p => p.ToString()), Is.EqualTo(new[] { "D7", "D6", "D5" }));
            Assert.That(step.Destinations, Does.Contain(D5));
            Assert.That((step.TimeCost.ToString(), step.NextTurn.ReadyAt.ToString(), step.SuggestedFacing.Value),
                Is.EqualTo(("4", "4", Facing.North)));
            Assert.That(step.Effects, Is.Empty);
            Assert.That(Current, Is.SameAs(initial));
            Assert.That(Store.Attempts, Is.Zero);
            Commit(step, Consumed, Discarded, Vacated, Moved, Occupied, CostPaid, PerformanceChanged);
            var moved = Current;
            Assert.That(moved.Phase, Is.EqualTo(BattlePhase.AwaitingFacing));
            Assert.That(moved.Field.CellAt(D5).Occupant.Shield, Is.Zero);
            Assert.That(moved.Field.CellAt(D7).Occupant, Is.Null);
            Assert.That(Hand(moved), Is.EqualTo("a03 a04 a11"));
            Assert.That(moved.Heroes["aldric"].DrawCount, Is.EqualTo(8));
            Assert.That(Cards(State.Heroes["aldric"].Graveyard), Is.EqualTo("a05"));
            Assert.That((moved.ActionsRemaining, moved.TurnCost.ToString(), moved.PlayerCardPlays),
                Is.EqualTo((1, "4", 1L)));
            Assert.That(moved.Order[0].RegistrationOrder, Is.EqualTo(1));
            var old = Session.Select(Key.ConfirmFacing());
            Session = Resume();
            Log($"resumed r{Current.Revision} {Current.Phase} {Current.PendingFacing} {State.Random.Serialize()}");
            Reject(Session.Confirm(old), Rejection.InactivePreview);
            Reject(Session.Execute(Key.EndTurn()), Rejection.AwaitingFacing);
            Commit(Session.Select(Key.ConfirmFacing(facing)), facing == Facing.North
                ? new[] { FacingConfirmed } : new[] { Rotated, FacingConfirmed });
            Assert.That(Current.Field.CellAt(D5).Occupant.Facing, Is.EqualTo(facing));
            Assert.That((Current.Phase, Current.ActionsRemaining, Current.TurnCost.ToString(), Hand(Current)),
                Is.EqualTo((BattlePhase.AwaitingCommand, 1, "4", Hand(moved))));
            var attack = Session.Select(Key.PlayCard(3, Enemy));
            var hit = attack.Effects.Single();
            Log($"preview HP={hit.HpBefore}->{hit.HpAfter} shield={hit.ShieldBefore}->{hit.ShieldAfter}");
            Assert.That((hit.HpDamage, hit.HpBefore, hit.HpAfter, hit.ShieldBefore, hit.ShieldAfter),
                Is.EqualTo((24, 64, 40, 0, 0)));
            Assert.That(attack.TargetPosition.ToString(), Is.EqualTo("D4"));
            Assert.That((attack.TimeCost.ToString(), attack.TotalTurnCost.ToString(), attack.NextTurn.ReadyAt.ToString()),
                Is.EqualTo(("5", "9", "9")));
            Assert.That(attack.NextTurn.IsProjected && attack.CompletesTurn, Is.True);
            Assert.That(attack.ActionsRemaining, Is.Zero);
            Assert.That(Current.Field.CellAt(hit.TargetPosition).Occupant.Hp, Is.EqualTo(64));
            var order = new List<ChangeKind> { Consumed, Discarded };
            if (facing != Facing.North) order.Add(Rotated);
            order.AddRange(new[] { Damaged, CostPaid, PerformanceChanged, TurnCompleted, Refilled, Refilled, Registered, TurnStarted });
            Commit(attack, order.ToArray());
            Assert.That(Current.Field.CellAt(hit.TargetPosition).Occupant.Hp, Is.EqualTo(40));
            Assert.That((Current.Order[0].ActorId, Current.Order[0].RegistrationOrder), Is.EqualTo((Enemy, 2L)));
            var next = Current.Order.Single(t => t.ActorId == "aldric");
            Assert.That((next.ReadyAt.ToString(), next.RegistrationOrder, Current.Now.ToString()), Is.EqualTo(("9", 7L, "0")));
            Assert.That((Current.PlayerCardPlays, Current.DefeatedEnemies, Current.Outcome), Is.EqualTo((2L, 0, BattleOutcome.Ongoing)));
            Assert.That(Zones(State.Heroes["aldric"]), Is.EqualTo("H[a04 a11 a08 a12] D[a06 a01 a07 a09 a10 a02] G[a05 a03] X[]"));
            Assert.That(Current.Opening, Is.SameAs(opening));
            Assert.That(initial.Field.CellAt(D7).Occupant.Id, Is.EqualTo("aldric"));
            Assert.That(Hand(initial), Is.EqualTo("a05 a03 a04 a11"));
            foreach (var id in new[] { "lyra", "thorgar" }) Assert.That(Hand(Current, id), Is.EqualTo(Hand(initial, id)));
            Assert.That((Store.Creates, Store.Attempts, Store.Writes, Current.Revision), Is.EqualTo((1, 3, 3, 3L)));
        }
    }
}
