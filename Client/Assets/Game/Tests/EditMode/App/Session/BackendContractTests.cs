using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Game.Adapters;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("BackendContract")]
    public sealed class BackendContractTests : SessionFixture
    {
        private const string Account = LocalGameBackend.TestAccountId;
        private static readonly DateTimeOffset Midnight = new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);

        private static string Roster(IEnumerable<SavedHero> heroes) => string.Join(" ", heroes.Select(h =>
            $"{h.Id}/{h.DefinitionId}@{h.Position}/{h.Facing}[{string.Join(",", h.Deck)}]"));

        [Test]
        public void MidnightStartTraceReturnsTheOriginalRegistrationAfterResponseLoss()
        {
            var now = Midnight.AddMinutes(-1);
            int seeds = 0;
            var backend = new LocalGameBackend(Content, () => now, () => (ulong)++seeds + 41);
            BattleStartRequest Request() => Content.PrepareDeployment("m1").Swap("lyra", "thorgar")
                .Request(Account, "attempt-001");
            var request = Request();
            TestContext.WriteLine($"request v{request.Version} {request.AccountId}/{request.RequestId} " +
                $"{request.MissionId} leader={request.LeaderId} {Roster(request.TeamOrder)}");
            backend.LoseNextResponse();
            var lost = BattleSession.Start(Store, backend, request);
            Assert.That(lost.Status, Is.EqualTo(StartStatus.ResponseLost));
            Assert.That(lost.Confirmation, Is.Null);
            Assert.That(lost.Session, Is.Null);
            Assert.That(Store.Creates, Is.Zero);

            var registered = backend.Registered(request.RequestId);
            void Trace(string step, ConfirmedBattle c) => TestContext.WriteLine(
                $"{step} {now:O} {c.AccountId}/{c.RequestId} battle={c.BattleId} start={c.StartedUtc:O} " +
                $"day={c.GameDayId} {c.MissionId}/{c.Deployment.LayoutId} leader={c.LeaderId} " +
                $"field/catalog/tutorial/settings={c.Deployment.ContentVersion}/{c.CatalogVersion}/" +
                $"{c.TutorialVersion}/{c.Settings.Version} seed={c.Seed} first={c.FirstConfirmedM1Start} " +
                Roster(c.TeamOrder));
            Trace("registered, response lost", registered);
            Assert.That(Store.Read(registered.BattleId, out _), Is.EqualTo(StoreStatus.Missing));
            now = Midnight.AddMinutes(1);
            var retry = BattleSession.Start(Store, backend, Request());
            var receipt = retry.Confirmation;
            Trace("retry", receipt);
            Assert.That(retry.Status, Is.EqualTo(StartStatus.Confirmed));
            Assert.That(receipt, Is.SameAs(registered));
            Assert.That(receipt.AccountId, Is.EqualTo(Account));
            Assert.That(receipt.RequestId, Is.EqualTo(request.RequestId));
            Assert.That(receipt.MissionId, Is.EqualTo("m1"));
            Assert.That(receipt.StartedUtc, Is.EqualTo(Midnight.AddMinutes(-1)));
            Assert.That(receipt.GameDayId, Is.EqualTo("2027-01-01"));
            Assert.That(receipt.FirstConfirmedM1Start, Is.True);
            Assert.That(receipt.Seed, Is.EqualTo(42UL));
            Assert.That(receipt.LeaderId, Is.EqualTo(request.LeaderId));
            Assert.That(Roster(receipt.TeamOrder), Is.EqualTo(Roster(request.TeamOrder)));
            Assert.That(receipt.Deployment.CellAt(new CellPosition(2, 6)).Occupant.Id, Is.EqualTo("thorgar"));
            Assert.That(seeds, Is.EqualTo(1));
            Assert.That(Store.Read(receipt.BattleId, out var saved), Is.EqualTo(StoreStatus.Success));
            Assert.That(saved.Start, Is.SameAs(receipt));
            Assert.That(saved.Snapshot, Is.SameAs(retry.Session.Current));
            Assert.That(saved.Revision, Is.Zero);
            Assert.That(saved.State.Random.Serialize(), Is.EqualTo(Dealt));
            Assert.That(Hand(saved.Snapshot), Is.EqualTo("a05 a03 a04 a11"));
            TestContext.WriteLine(string.Join(" ", receipt.Inventory.Select(c => $"{c.CopyId}/{c.BaseId}/L{c.Level}")));
            TestContext.WriteLine(Describe(saved.State));
            Conserved(saved.State);
            var next = backend.ConfirmStart(Content.PrepareDeployment("m1").Request(Account, "attempt-002")).Confirmation;
            Assert.That(next.BattleId, Is.Not.EqualTo(receipt.BattleId));
            Assert.That(next.GameDayId, Is.EqualTo("2027-01-02"));
            Assert.That(next.Seed, Is.EqualTo(43UL));
            Assert.That(next.FirstConfirmedM1Start, Is.False);
        }

        [Test]
        public void ConfirmationFreezesCardLevelsVersionsAndUtcDayInTheStoredBattle()
        {
            var cards = Input.Inventory.Select(c => c.CopyId == "a03" ? new OwnedCard(c.CopyId, c.BaseId, 2) : c).ToArray();
            var instant = Midnight.AddMinutes(-1).ToOffset(TimeSpan.FromHours(5));
            var settings = new BattleSettings(handSize: 5, version: 7);
            var backend = new LocalGameBackend(Content, () => instant, () => ulong.MaxValue, settings, cards);
            var request = Content.PrepareDeployment("m1").Request(Account, "upgraded");
            var receipt = backend.ConfirmStart(request).Confirmation;
            Array.Clear(cards, 0, cards.Length);
            var retry = BattleSession.Start(Store, backend, request);
            Assert.That(retry.Confirmation, Is.SameAs(receipt));
            Assert.That(receipt.StartedUtc.Offset, Is.EqualTo(TimeSpan.Zero));
            Assert.That(receipt.GameDayId, Is.EqualTo("2027-01-01"));
            Assert.That(receipt.Deployment.LayoutId, Is.EqualTo("narvan_m1"));
            Assert.That(receipt.Deployment.ContentVersion, Is.EqualTo(1));
            Assert.That(receipt.CatalogVersion, Is.EqualTo(1));
            Assert.That(receipt.TutorialVersion, Is.EqualTo(1));
            Assert.That(receipt.Settings.Version, Is.EqualTo(7));
            Assert.That(receipt.Inventory.Single(c => c.CopyId == "a03").Level, Is.EqualTo(2));
            var opening = retry.Session.Current.Opening;
            Assert.That(opening.Attack.Cards.Single().BaseId, Is.EqualTo("sword_cut"));
            Assert.That(opening.Attack.Cards.Single().Level, Is.EqualTo(2));
            Assert.That(retry.Session.Current.Heroes["aldric"].Hand.Count, Is.EqualTo(5));
            Store.Read(receipt.BattleId, out var saved);
            Assert.That(receipt.Seed, Is.EqualTo(ulong.MaxValue));
            Assert.That(saved.State.Setup.Find("aldric").Position, Is.EqualTo(new Rules.Cell(3, 6)));
            Assert.That(saved.State.Random.Serialize(), Does.StartWith("1:1:1:ffffffffffffffff:"));
        }

        [Test]
        public void ConnectionLostDuringRegistrationDoesNotClaimTheFirstOpening()
        {
            LocalGameBackend backend = null;
            bool cut = true;
            backend = new LocalGameBackend(Content, () =>
            {
                if (cut) backend.Connected = false;
                return Midnight;
            });
            var request = Content.PrepareDeployment("m1").Request(Account, "interrupted");
            var failed = BattleSession.Start(Store, backend, request);
            Assert.That(failed.Status, Is.EqualTo(StartStatus.Disconnected));
            Assert.That(failed.Session, Is.Null);
            Assert.That(backend.Registered(request.RequestId), Is.Null);
            Assert.That(Store.Creates, Is.Zero);
            cut = false;
            backend.Connected = true;
            var retry = BattleSession.Start(Store, backend, request);
            Assert.That(retry.Confirmation.FirstConfirmedM1Start, Is.True);
            Assert.That(retry.Session.Current.Opening.CandidateId, Is.EqualTo("knight_cut"));
        }

        [TestCase(null, "start")]
        [TestCase(" ", "start")]
        [TestCase("test", null)]
        [TestCase("test", " ")]
        public void MissingIdentifiersAreRejectedBeforeRegistration(string account, string requestId)
        {
            var backend = new LocalGameBackend(Content);
            var plan = Content.PrepareDeployment("m1");
            var result = BattleSession.Start(Store, backend, plan.Request(account, requestId));
            Assert.That(result.Status, Is.EqualTo(StartStatus.InvalidRequest));
            Assert.That(result.Session, Is.Null);
            Assert.That(Store.Creates, Is.Zero);
            Assert.That(backend.ConfirmStart(plan.Request("test", "start")).Confirmation.FirstConfirmedM1Start, Is.True);
        }

        [Test]
        public void StorageConflictRequiresTheSameRegistrationEvenWhenTheBattleIdMatches()
        {
            Start();
            var copy = Content.SampleM1(Id, 42, true);
            var backend = new Stub { Receipt = copy };
            Assert.That(BattleSession.Start(Store, backend, copy.Request).Session.Current, Is.SameAs(Current));
            backend.Receipt = Content.SampleM1(Id, 17, true);
            var collision = BattleSession.Start(Store, backend, copy.Request);
            Assert.That(collision.Storage, Is.EqualTo(StoreStatus.Conflict));
            Assert.That(collision.Session, Is.Null);
            Assert.That(Store.Creates, Is.EqualTo(1));
        }

        [Test]
        public void StorageFailureAndOfflineResumeNeverRedealOrRewindAnAcceptedStart()
        {
            var backend = new LocalGameBackend(Content, seed: () => 42);
            var request = Content.PrepareDeployment("m1").Request(Account, "start");
            Store.Memory.FailNextWrite();
            var failed = BattleSession.Start(Store, backend, request);
            Assert.That(failed.Storage, Is.EqualTo(StoreStatus.WriteFailed));
            Assert.That(failed.Session, Is.Null);
            var receipt = failed.Confirmation;
            Assert.That(BattleSession.Resume(Store, receipt.BattleId).Session, Is.Null);
            var retry = BattleSession.Start(Store, backend, request);
            Assert.That(retry.Confirmation, Is.SameAs(receipt));
            Session = retry.Session;
            Assert.That(Hand(Current), Is.EqualTo("a05 a03 a04 a11"));
            Assert.That(Current.Opening.CandidateId, Is.EqualTo("knight_cut"));
            backend.Connected = false;
            Apply(Key.Exchange(5), true);
            var resumed = BattleSession.Resume(Store, receipt.BattleId).Session;
            Assert.That(resumed.Current, Is.SameAs(Current));
            Assert.That(resumed.Confirmation, Is.SameAs(receipt));
            Assert.That(resumed.Current.ExchangesUsed, Is.EqualTo(1));
            Assert.That(Hand(resumed.Current), Is.Not.EqualTo("a05 a03 a04 a11"));
            backend.Connected = true;
            var duplicate = BattleSession.Start(Store, backend, request);
            Assert.That(duplicate.Session.Current, Is.SameAs(Current));
            Assert.That(Store.Creates, Is.EqualTo(1));
            Assert.That(Store.Writes, Is.EqualTo(1));

            var replay = new InMemoryBattleStore();
            var freshCopy = BattleSession.Start(replay, backend, request).Session;
            Assert.That(freshCopy.Execute(freshCopy.Current.Key.Exchange(5)).Applied, Is.True);
            replay.Read(receipt.BattleId, out var replayed);
            Store.Read(receipt.BattleId, out var stored);
            Assert.That(Describe(replayed.State), Is.EqualTo(Describe(stored.State)));
        }

        private sealed class Stub : IGameBackend
        {
            public ConfirmedBattle Receipt;
            public event Action Available { add { } remove { } }
            public (ResultStatus Status, BattleReceipt Receipt) SubmitResult(PendingBattleResult submission)
                => (ResultStatus.Disconnected, null);
            public (StartStatus Status, ConfirmedBattle Confirmation) ConfirmStart(BattleStartRequest request)
                => (StartStatus.Confirmed, Receipt);
        }

        [Test]
        public void DisconnectionAndMissingOrMismatchedConfirmationsCannotOpenASession()
        {
            var backend = new LocalGameBackend(Content, seed: () => 42) { Connected = false };
            var request = Content.PrepareDeployment("m1").Request(Account, "new");
            var result = BattleSession.Start(Store, backend, request);
            Assert.That(result.Status, Is.EqualTo(StartStatus.Disconnected));
            Assert.That(result.Session, Is.Null);
            Assert.That(result.Storage, Is.Null);
            foreach (var stub in new[] { new Stub(), new Stub { Receipt = Input } })
            {
                var invalid = BattleSession.Start(Store, stub, request);
                Assert.That(invalid.Status, Is.EqualTo(StartStatus.Unconfirmed));
                Assert.That(invalid.Session, Is.Null);
            }
            Assert.That(Store.Creates, Is.Zero);
            backend.Connected = true;
            var first = BattleSession.Start(Store, backend, request);
            Assert.That(first.Confirmation.FirstConfirmedM1Start, Is.True);
            Assert.That(Hand(first.Session.Current), Is.EqualTo("a05 a03 a04 a11"));
        }

        [Test]
        public void EligibilityIsScopedToTheAccountAndFirstM1RegistrationIncludingLostReplies()
        {
            var backend = new LocalGameBackend(Content, seed: () => 42);
            var plan = Content.PrepareDeployment("m1");
            var other = Content.PrepareDeployment("m2").Request(Account, "other");
            Assert.That(BattleSession.Start(Store, backend, other).Session.Current.Opening.Requested, Is.False);
            backend.LoseNextResponse();
            Assert.That(backend.ConfirmStart(plan.Request(Account, "a")).Status, Is.EqualTo(StartStatus.ResponseLost));
            var fresh = BattleSession.Start(Store, backend, plan.Request(Account, "b"));
            Assert.That(fresh.Confirmation.FirstConfirmedM1Start, Is.False);
            Assert.That(fresh.Session.Current.Opening.Fallback, Is.EqualTo(OpeningFallback.NotRequested));
            Assert.That(Hand(fresh.Session.Current), Is.EqualTo("a04 a05 a11 a08"));
            var original = BattleSession.Start(Store, backend, plan.Request(Account, "a"));
            var second = BattleSession.Start(Store, backend, plan.Request("another-account", "c"));
            foreach (var opened in new[] { original, second })
            {
                Assert.That(opened.Confirmation.FirstConfirmedM1Start, Is.True);
                Assert.That(Hand(opened.Session.Current), Is.EqualTo("a05 a03 a04 a11"));
            }
            Assert.That(original.Confirmation.BattleId, Is.Not.EqualTo(second.Confirmation.BattleId));
        }

        [Test]
        public void ConcurrentSubmissionsGrantExactlyOneTutorialAndOneBattlePerRequest()
        {
            var backend = new LocalGameBackend(Content);
            var plan = Content.PrepareDeployment("m1");
            var receipts = new ConfirmedBattle[24];
            Parallel.For(0, receipts.Length, i =>
                receipts[i] = backend.ConfirmStart(plan.Request(Account, $"r{i % 3}")).Confirmation);
            Assert.That(receipts.Distinct().Count(), Is.EqualTo(3));
            Assert.That(receipts.Select(r => r.BattleId).Distinct().Count(), Is.EqualTo(3));
            Assert.That(receipts.Distinct().Count(c => c.FirstConfirmedM1Start), Is.EqualTo(1));
        }

        [Test]
        public void ChangedPayloadConflictsEvenWhenTheOriginalReplyWasLost()
        {
            var backend = new LocalGameBackend(Content);
            var plan = Content.PrepareDeployment("m1");
            const string id = "shared";
            var heroes = plan.TeamOrder.ToArray();
            var request = new BattleStartRequest(Account, id, "m1", "lyra", heroes);
            backend.LoseNextResponse();
            backend.ConfirmStart(request);
            var hero = heroes[0];
            heroes[0] = new SavedHero(hero.Id, hero.DefinitionId, hero.Position, hero.Facing, hero.Deck.Reverse());
            foreach (var changed in new[]
            {
                plan.Swap("aldric", "lyra").Request(Account, id),
                plan.WithLeader("thorgar").Request(Account, id),
                plan.Reorder("thorgar", "lyra", "aldric").Request(Account, id),
                plan.Request("other", id),
                Content.PrepareDeployment("m2").Request(Account, id),
                new BattleStartRequest(Account, id, "m1", "lyra", heroes)
            })
            {
                var conflict = BattleSession.Start(Store, backend, changed);
                Assert.That(conflict.Status, Is.EqualTo(StartStatus.Conflict));
                Assert.That(conflict.Confirmation, Is.Null);
                Assert.That(conflict.Session, Is.Null);
            }
            var accepted = backend.ConfirmStart(plan.Request(Account, id)).Confirmation;
            Assert.That(accepted.FirstConfirmedM1Start, Is.True);
            Assert.That(accepted.TeamOrder[0].Deck, Is.EqualTo(hero.Deck));
            Assert.That(Store.Creates, Is.Zero);
        }
    }
}
