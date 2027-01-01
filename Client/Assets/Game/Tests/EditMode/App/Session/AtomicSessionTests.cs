using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game.Adapters;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class AtomicSessionTests : SessionFixture
    {
        [Test]
        public void CreationIsConditionalAndCannotReplaceOrCrossBattle()
        {
            Store.Memory.FailNextWrite();
            var failed = BattleSession.Create(Store, Input);
            Assert.That(failed.Status, Is.EqualTo(StoreStatus.WriteFailed));
            Assert.That(failed.Session, Is.Null);
            Assert.That(BattleSession.Resume(Store, Id).Status, Is.EqualTo(StoreStatus.Missing));
            Start();
            var zero = Store.Latest;
            Apply(Key.Move(5, D5));
            var duplicate = BattleSession.Create(Store, Content.SampleM1(Id, 8, false));
            Assert.That(duplicate.Status, Is.EqualTo(StoreStatus.Conflict));
            Assert.That(duplicate.Session, Is.Null);
            Assert.That(Store.Memory.Create(zero), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(Store.Memory.Commit("missing", 0, Store.Latest), Is.EqualTo(StoreStatus.Missing));
            var other = new InMemoryBattleStore();
            BattleSession.Create(other, Input);
            Assert.That(other.Commit(Id, 0, Store.Latest), Is.EqualTo(StoreStatus.Conflict));
            BattleSession.Create(other, Content.SampleM1("other", 42, true));
            Assert.That(other.Commit("other", 0, Store.Latest), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(Store.Memory.Commit(Id, 1, zero), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(Resume().Current.Revision, Is.EqualTo(1));
        }

        [TestCase("same")]
        [TestCase("different")]
        [TestCase("resumed")]
        public void OneWinnerAtOneRevision(string scenario)
        {
            Start();
            var first = Session.Select(Key.Move(5, D5));
            var second = scenario == "resumed" ? Resume() : Session;
            var exchange = Key.Exchange(3);
            using var barrier = new Barrier(2);
            Task<Submission> Race(Func<Submission> submit) => Task.Run(() =>
            {
                if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                return submit();
            });
            var left = Race(() => Session.Confirm(first));
            var right = Race(() => scenario == "same" ? second.Confirm(first) : second.Execute(exchange));
            var results = Task.WhenAll(left, right).GetAwaiter().GetResult();
            var winner = results.Single(r => r.Applied);
            var loser = results.Single(r => !r.Applied);
            Assert.That(winner.Changes.After, Is.SameAs(Store.Latest.Snapshot));
            Assert.That(loser.Changes, Is.Null);
            if (scenario == "resumed") Assert.That(loser.Storage, Is.EqualTo(StoreStatus.Conflict));
            Assert.That((Store.Writes, State.Revision), Is.EqualTo((1, 1L)));
            Conserved(State);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CurrentAndQueriesStayCommittedDuringStoreCall(bool fail)
        {
            Start();
            var initial = Current;
            using var started = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            Store.BeforeCommit = () =>
            {
                started.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            };
            if (fail) Store.Memory.FailNextWrite();
            var plan = Session.Select(Key.Move(5, D5));
            var work = Task.Run(() => Session.Confirm(plan));
            try
            {
                Assert.That(started.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(Current, Is.SameAs(initial));
                Assert.That(Session.Preview(plan.Request).IsValid, Is.True);
                Assert.That(Resume().Current, Is.SameAs(initial));
            }
            finally { release.Set(); }
            var result = work.GetAwaiter().GetResult();
            Assert.That(result.Applied, Is.EqualTo(!fail));
            Assert.That(Current.Revision, Is.EqualTo(fail ? 0 : 1));
        }

        [Test]
        public void SelectionIsSessionLocalAndIdentityBasedEvenAcrossABAA()
        {
            Start();
            var initial = Current;
            var move = Key.Move(5, D5);
            Reject(Session.Execute(move), Rejection.ConfirmationRequired);
            Reject(Session.Execute(Key.PlayCard(5, "aldric")), Rejection.ConfirmationRequired);
            Reject(Session.Execute(Key.Wait()), Rejection.ConfirmationRequired);
            Reject(Session.Execute(new BattleKey("other", Key.ActorId, 0).Wait()), Rejection.WrongBattle);
            Reject(Session.Execute(new BattleKey(Id, "lyra", 0).Wait()), Rejection.WrongActor);
            Reject(Session.Execute(null), Rejection.InvalidCommand);
            var wrong = Session.Preview(Key.PlayCard(3, Enemy));
            Assert.That(wrong.TargetRejection, Is.EqualTo(TargetRejection.OutOfRange));
            Assert.That(Session.Preview(Key.Move(5, D7)).Rejection, Is.EqualTo(Rejection.Origin));
            for (int i = 0; i < 4; i++)
            {
                var old = Session.Select(Key.Wait());
                var a = Session.Select(move);
                var b = Session.Select(Key.Move(5, new CellPosition(3, 5)));
                var a2 = Session.Select(move);
                Reject(Session.Confirm(old), Rejection.InactivePreview);
                Reject(Session.Confirm(a), Rejection.InactivePreview);
                Reject(Session.Confirm(b), Rejection.InactivePreview);
                Reject(Session.Confirm(Session.Preview(move)), Rejection.InactivePreview);
                Assert.That(Session.Selection, Is.SameAs(a2));
                Reject(Resume().Confirm(a2), Rejection.InactivePreview);
                Session.Cancel();
                Reject(Session.Confirm(a2), Rejection.InactivePreview);
                old = Session.Select(move);
                Session.Select(Key.Move(3, D5));
                Reject(Session.Confirm(old), Rejection.InactivePreview);
                var shield = Session.Select(Key.PlayCard(5, "aldric"));
                Session.Select(Key.PlayCard(5, Enemy));
                Reject(Session.Confirm(shield), Rejection.InactivePreview);
            }
            Assert.That(Store.Attempts, Is.Zero);
            Assert.That(State.Random.Serialize(), Is.EqualTo(Dealt));
            Assert.That(Current, Is.SameAs(initial));
            var last = Session.Select(move);
            Assert.That(Session.Confirm(last).Applied, Is.True);
            Reject(Session.Confirm(last), Rejection.InactivePreview);
            Assert.That(Store.Writes, Is.EqualTo(1));
        }

        [Test]
        public void ADelayedSelectionAndAnEarlierTurnCannotChargeTheActorAgain()
        {
            Start();
            var old = Key.Wait();
            var selection = Session.Select(old);
            Apply(Key.Exchange(5), true);
            Reject(Session.Confirm(selection), Rejection.InactivePreview);
            Reject(Session.Execute(Key.Exchange(3)), Rejection.ExchangeLimit);
            Apply(Key.Wait());
            for (int i = 0; Current.ActiveId != "aldric" && i < 12; ++i)
            {
                if (State.Active.Team == Rules.Team.Player) Apply(Key.Wait());
                else
                {
                    var card = Current.EnemyCards[Key.ActorId].Single(c => c.SupportsMove);
                    var cell = Current.Field.MovementFor(Key.ActorId, card.MovementRange).Destinations.First();
                    Apply(Key.BasicMove(card.BaseId, cell), true);
                    Apply(Key.ConfirmFacing(), true);
                    Apply(Key.EndTurn(), true);
                }
            }
            Assert.That(Current.ActiveId, Is.EqualTo("aldric"));
            var now = Current;
            Reject(Session.Execute(old), Rejection.StaleRevision);
            Reject(Session.Confirm(selection), Rejection.InactivePreview);
            Assert.That(Current, Is.SameAs(now));
        }

        [Test]
        public void PublicCollectionsAreReadOnly()
        {
            Start();
            void Frozen<T>(IReadOnlyList<T> list) => Assert.Throws<NotSupportedException>(() => ((IList<T>)list).Clear());
            Frozen(Current.Heroes["aldric"].Hand);
            Frozen(Current.Field.Participants);
            Frozen(Current.Order);
            Frozen(Current.Opening.Movement.Path);
            Frozen(Current.Opening.Attack.Effects);
            Frozen(Current.Opening.Attack.Cards);
            Frozen(Current.EnemyCards[Enemy]);
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, HandView>)Current.Heroes).Clear());
            var ids = new[] { 5 };
            var command = Key.Exchange(ids);
            ids[0] = 3;
            Frozen(command.InstanceIds);
            var result = Apply(command, true);
            Frozen(result.Ordered);
            Assert.That(result.Action.Cards[0].InstanceId, Is.EqualTo(5));
        }
    }
}
