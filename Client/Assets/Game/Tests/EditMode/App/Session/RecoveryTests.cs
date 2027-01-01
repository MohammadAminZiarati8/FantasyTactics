using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static Game.App.ChangeKind;

namespace Game.App.Tests
{
    public sealed class RecoveryTests : SessionFixture
    {
        private ConfirmedBattle With(BattleSettings settings) => Content.BindConfirmed(Id, "m1", "lyra",
            Input.TeamOrder, Input.Inventory, 42, true, settings);

        private CommittedChanges FailAndRetry(BattleRequest request, bool direct = false)
        {
            var before = Current;
            var stored = Store.Latest;
            var snapshot = Describe(State);
            int writes = Store.Writes;
            var selected = direct ? null : Session.Select(request);
            Submission Submit() => direct ? Session.Execute(request) : Session.Confirm(selected);
            var expected = new Rules.Battle(State);
            Assert.That(expected.Confirm(expected.Select(request.Command)).Applied, Is.True);
            Store.Memory.FailNextWrite();
            var failed = Submit();
            Assert.That(failed.Storage, Is.EqualTo(StoreStatus.WriteFailed));
            Assert.That(failed.Changes, Is.Null);
            Assert.That(Current, Is.SameAs(before));
            Assert.That(Store.Latest, Is.SameAs(stored));
            Assert.That(Describe(State), Is.EqualTo(snapshot));
            Assert.That(Store.Writes, Is.EqualTo(writes));
            Assert.That(Session.Selection, Is.SameAs(selected));
            Assert.That(Resume().Current, Is.SameAs(before));
            TestContext.WriteLine($"{request.Action} expected={request.Key.Revision} {failed.Storage} " +
                $"public={Current.Revision} restored={Store.Latest.Revision} rng={State.Random.Serialize()}");
            var success = Submit();
            Assert.That(success.Applied, Is.True);
            Assert.That(Describe(State), Is.EqualTo(Describe(expected.State)));
            Assert.That(Current.Revision, Is.EqualTo(before.Revision + 1));
            Assert.That(Submit().Changes, Is.Null);
            Assert.That(Store.Writes, Is.EqualTo(writes + 1));
            Assert.That(Store.Latest.Snapshot, Is.SameAs(Current));
            Conserved(State);
            TestContext.WriteLine($"retry {success.Storage} r{Current.Revision} rng={State.Random.Serialize()} " +
                string.Join(" ", success.Changes.Ordered.Select(c => c.Kind)));
            return success.Changes;
        }

        [Test]
        public void RecoveryTraceAtEveryRealFirstTurnWriteIncludingRefill()
        {
            Start();
            FailAndRetry(Key.Move(5, D5));
            Session = Resume();
            FailAndRetry(Key.ConfirmFacing(Facing.North), true);
            var attack = FailAndRetry(Key.PlayCard(3, Enemy));
            Assert.That(attack.Ordered.Count(c => c.Kind == Refilled), Is.EqualTo(2));
            Assert.That((Current.Revision, Store.Writes, Store.Attempts, Hand(Current)),
                Is.EqualTo((3L, 3, 6, "a04 a11 a08 a12")));
            Assert.That(State.Random.Serialize(), Is.EqualTo(Dealt));
            FailAndRetry(Key.EnemyCard("bandit_cut", "aldric"), true);
            FailAndRetry(Key.EndTurn(), true);
        }

        [Test]
        [Category("AI")]
        public void EnemyCooldownIsPublishedOnlyAfterSuccessfulWriteAndSurvivesResume()
        {
            Start();
            Apply(Key.Wait());
            var before = Current;
            var guard = Session.LegalEnemyActions().Single(p => p.Request.FixedCardId == "bandit_guard");
            Assert.That(Session.Selection, Is.Null);
            Assert.That(guard.Cards.Single().Cooldown, Is.EqualTo(8));
            Reject(Session.Execute(Key.ForcedWait()), Rejection.ActionsAvailable);
            var changes = FailAndRetry(guard.Request, true);
            Session = Resume();
            CardView Guard(BattleSnapshot snapshot, string id) =>
                snapshot.EnemyCards[id].Single(c => c.BaseId == "bandit_guard");
            Assert.That(Guard(before, Enemy).ReadyAt.ToString(), Is.EqualTo("0"));
            Assert.That(Guard(Current, Enemy).ReadyAt.ToString(), Is.EqualTo("8"));
            Assert.That(Guard(Current, "m1_enemy_2").ReadyAt.ToString(), Is.EqualTo("0"));
            Assert.That(changes.After, Is.SameAs(Current));
            Assert.That(Session.LegalEnemyActions().Any(p => p.Request.FixedCardId == "bandit_guard"), Is.False);
            Reject(Session.Execute(Key.EnemyCard("bandit_guard", Enemy)), Rejection.CardOnCooldown);
            Reject(Session.Execute(guard.Request), Rejection.StaleRevision);
            Assert.That(Current.Revision, Is.EqualTo(before.Revision + 1));
        }

        [Test]
        public void RecoveryTraceDuringExchangeImmediateShuffleAndWait()
        {
            Start(With(new BattleSettings(handSize: 10, maxCardsPerExchange: 2)));
            var prior = State.Random.Serialize();
            var exchange = FailAndRetry(Key.Exchange(5, 3), true);
            Assert.That(State.Random.Serialize(), Is.Not.EqualTo(prior));
            Assert.That(exchange.Ordered.Select(c => c.Kind), Is.EqualTo(new[]
                { Exchanged, Replaced, Discarded, Discarded, Replaced, Reshuffled, CostPaid }));
            Assert.That(exchange.Ordered.Single(c => c.Kind == Reshuffled).Count, Is.EqualTo(2));
            Assert.That(Current.ExchangesUsed, Is.EqualTo(1));
            Assert.That(Current.CanExchange, Is.False);
            Assert.That(Current.Heroes["aldric"].GraveyardCount, Is.Zero);
            Assert.That(Current.Heroes["aldric"].DrawCount, Is.EqualTo(2));
            Assert.That(FailAndRetry(Key.Wait()).Action.NextTurn.ReadyAt.ToString(), Is.EqualTo("6"));
        }

        [Test]
        public void MidExchangeRecyclePrecedesTransferOfSelectedCopies()
        {
            Start(With(new BattleSettings(handSize: 11, maxCardsPerExchange: 2)));
            Apply(Key.PlayCard(5, "aldric"));
            var exchange = FailAndRetry(Key.Exchange(3, 4), true);
            Assert.That(exchange.Ordered.Select(c => c.Kind), Is.EqualTo(new[]
                { Exchanged, Replaced, Reshuffled, Discarded, Discarded, Replaced, Reshuffled, CostPaid }));
            Assert.That(exchange.Ordered.Where(c => c.Kind == Reshuffled).Select(c => c.Count), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(exchange.Ordered.Where(c => c.Kind == Discarded).Select(c => c.HandSlot),
                Is.EqualTo(new int?[] { 0, 1 }));
            Assert.That(Current.Heroes["aldric"].Hand[1].CopyId, Is.EqualTo("a05"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RecoveryTraceShieldAndEarlyEnd(bool exhaust)
        {
            var start = exhaust ? ReadContent(s => s.Replace("\"id\": \"guard\"",
                "\"id\": \"guard\", \"afterUse\": \"Exhaust\"")).SampleM1(Id, 42, true) : Input;
            Start(start);
            var shield = FailAndRetry(Key.PlayCard(5, "aldric"));
            Assert.That(shield.Ordered.Select(c => c.Kind), Does.Contain(exhaust ? Exhausted : Discarded));
            Assert.That(Current.Heroes["aldric"].ExhaustedCount, Is.EqualTo(exhaust ? 1 : 0));
            Assert.That(Current.Field.CellAt(D7).Occupant.Shield, Is.EqualTo(20));
            Assert.That(shield.Ordered.Single(c => c.Kind == ShieldChanged).Effect.ShieldGained, Is.EqualTo(20));
            FailAndRetry(Key.EndTurn(), true);
            Assert.That(Current.Heroes["aldric"].Hand.Count, Is.EqualTo(4));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RecoveryTraceLethalAndTerminal(bool terminal)
        {
            // A private fixture uses the same content reader and a one-enemy deployment for the last kill.
            var low = ReadContent(s => s.Replace("\"hp\": 64", "\"hp\": 20")).SampleM1(Id, 42, false);
            var field = low.Deployment;
            var units = field.Combatants.Where(c => !terminal || c.Team == Team.Player || c.Id == Enemy).ToArray();
            var definition = new BattlefieldDefinition(field.Id, field.LayoutId, field.ContentVersion, 8, 8,
                Content.Campaign.Field(field.Id).Terrain, units);
            Start(new ConfirmedBattle(Id, low.Request, low.StartedUtc, BattlefieldReader.Convert(definition),
                low.Inventory, 42, false, low.Settings, low.CatalogVersion, low.Initialize().Catalog, null));
            Apply(Key.Move(5, D5));
            Apply(Key.ConfirmFacing(), true);
            var result = FailAndRetry(Key.PlayCard(4, Enemy));
            Assert.That(result.Action.Effects.Single().Removed, Is.True);
            Assert.That(Current.DefeatedEnemies, Is.EqualTo(1));
            Assert.That(Current.Field.CellAt(new CellPosition(3, 3)).Occupant, Is.Null);
            Assert.That(Current.Field.Participants.Single(c => c.Id == Enemy).IsAlive, Is.False);
            Assert.That(Current.Order.Any(t => t.ActorId == Enemy), Is.False);
            Assert.That(Current.Outcome, Is.EqualTo(terminal ? BattleOutcome.Victory : BattleOutcome.Ongoing));
            Assert.That(result.Ordered.Select(c => c.Kind), Does.Contain(Removed));
            if (terminal)
            {
                Assert.That(result.Ordered.Last().Kind, Is.EqualTo(BattleCompleted));
                Assert.That(Current.Order, Is.Empty);
                Assert.That(Current.ActiveId, Is.Null);
                Assert.That(Current.Heroes["aldric"].Hand.Count, Is.EqualTo(2));
            }
        }

        [Test]
        public void ReplayWithQueriesRejectionsCancellationAndResumeIsIdentical()
        {
            Start();
            var uninterrupted = BattleSession.Create(new Adapters.InMemoryBattleStore(), Input).Session;
            foreach (var request in new Func<BattleKey, BattleRequest>[]
                { k => k.Move(5, D5), k => k.ConfirmFacing(), k => k.PlayCard(3, Enemy),
                  k => k.EnemyCard("bandit_guard", Enemy), k => k.EndTurn() })
            {
                var command = request(Key);
                var other = uninterrupted.Confirm(uninterrupted.Select(command));
                Session.Preview(command);
                var cancelled = Session.Select(command);
                Session.Cancel();
                Reject(Session.Confirm(cancelled), Rejection.InactivePreview);
                Reject(Session.Execute(new BattleKey(Id, "invalid", Key.Revision).Wait()), Rejection.WrongActor);
                Session = Resume();
                var result = Apply(command);
                Assert.That(result.Ordered.Select(c => (c.Kind, c.ParticipantId, c.Card?.CopyId)),
                    Is.EqualTo(other.Changes.Ordered.Select(c => (c.Kind, c.ParticipantId, c.Card?.CopyId))));
                Assert.That(Current.Order.Select(e => (e.ActorId, e.ReadyAt, e.RegistrationOrder)),
                    Is.EqualTo(uninterrupted.Current.Order.Select(e => (e.ActorId, e.ReadyAt, e.RegistrationOrder))));
                Assert.That(State.Random.Serialize(), Is.EqualTo(Dealt));
            }
        }

        [Test]
        public void SavedSlotsCopiesAndDeploymentAreIndependentOfDefinitionOrderAndLeader()
        {
            var lyra = Input.TeamOrder[1];
            var knight = Input.TeamOrder[0];
            var heroes = new[]
            {
                new SavedHero("ranger", "lyra", D7, lyra.Facing, lyra.Deck.Reverse()),
                new SavedHero("knight", "aldric", lyra.Position, Facing.West, knight.Deck), Input.TeamOrder[2]
            };
            var inventory = Input.Inventory.Select(c => c.BaseId == "quick_shot"
                ? new OwnedCard(c.CopyId, c.BaseId, 2) : c);
            Start(Content.BindConfirmed(Id, "m1", "knight", heroes, inventory, 42, true));
            Assert.That(Current.LeaderId, Is.EqualTo("knight"));
            Assert.That(Current.ActiveId, Is.EqualTo("ranger"));
            Assert.That(Current.Field.CellAt(D7).Occupant.DefinitionId, Is.EqualTo("lyra"));
            Assert.That(Current.Field.CellAt(new CellPosition(3, 3)).Occupant.DefinitionId, Is.EqualTo("blade"));
            Assert.That(Current.Opening.CandidateId, Is.EqualTo("ranger_shot"));
            var card = Current.Opening.Attack.Cards.Single();
            Assert.That(card.Level, Is.EqualTo(2));
            Assert.That(card.CopyId, Is.EqualTo(heroes[0].Deck.First(id => inventory.Single(c => c.CopyId == id).BaseId == "quick_shot")));
            Apply(Current.Opening.Movement.Request);
            Apply(Key.ConfirmFacing(), true);
            var result = Apply(Key.PlayCard(card.InstanceId.Value, Enemy));
            Assert.That(result.Action.Effects[0].Effect, Is.EqualTo(CardEffect.Ranged));
            Conserved(State);
        }

        [Test]
        public void OrdinaryDealTraversalAndFractionalSpeedSurviveResume()
        {
            var catalog = ReadContent(s => s.Replace("\"speed\": 100", "\"speed\": 150"));
            Start(catalog.BindConfirmed(Id, "m1", "lyra", Input.TeamOrder, Input.Inventory, 42, false,
                new BattleSettings(traversal: new Dictionary<string, (bool?, bool?)> { ["aldric"] = (false, null) })));
            Assert.That(Hand(Current), Is.EqualTo("a04 a05 a11 a08"));
            Assert.That(Current.Opening.Fallback, Is.EqualTo(OpeningFallback.NotRequested));
            var cell = new CellPosition(1, 6);
            Assert.That(Current.Field.MovementFor(Key.ActorId, 3).Destinations, Has.No.Member(cell));
            Assert.That(Session.Preview(Key.Move(5, cell)).IsValid, Is.False);
            Apply(Key.Move(5, D5));
            Session = Resume();
            Assert.That(Current.TurnCost.ToString(), Is.EqualTo("8/3"));
            Apply(Key.ConfirmFacing(), true);
            Apply(Key.EndTurn(), true);
            Assert.That(Current.Order.Single(o => o.ActorId == "aldric").ReadyAt.ToString(), Is.EqualTo("8/3"));
        }
    }
}
