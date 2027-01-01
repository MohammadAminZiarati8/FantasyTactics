using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Adapters;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("Persistence")]
    public sealed class PersistenceTests : SessionFixture
    {
        private readonly BattleSaveJson codec = new();

        private static string EvidencePath()
        {
#if UNITY_EDITOR
            var root = Path.Combine(UnityEngine.Application.dataPath, "../..");
#else
            var root = Path.Combine(AppContext.BaseDirectory, "../../../../..");
#endif
            return Directory.CreateDirectory(Path.Combine(root, "Artifacts", "Tests", "P29")).FullName;
        }

        private BattleSession Cycle(InMemoryBattleStore memory, string id, string label = null)
        {
            Assert.That(memory.Read(id, out var before), Is.EqualTo(StoreStatus.Success));
            var bytes = codec.Serialize(before);
            var result = codec.Deserialize(bytes);
            Assert.That(result.Compatibility, Is.EqualTo(SaveCompatibility.Compatible), result.Reason);
            var after = result.Battle;
            Assert.That(Describe(after.State), Is.EqualTo(Describe(before.State)));
            Assert.That(after.Start.SameRegistration(before.Start), Is.True);
            Assert.That(after.Step, Is.EqualTo(before.Step));
            Assert.That(after.State.Opening.AttackCard?.InstanceId, Is.EqualTo(before.State.Opening.AttackCard?.InstanceId));
            Assert.That(SavedState.Capture(after).NextRegistration, Is.EqualTo(SavedState.Capture(before).NextRegistration));
            Assert.That(after.State.Random.Serialize(), Is.EqualTo(before.State.Random.Serialize()));
            Assert.That(codec.Serialize(after), Is.EqualTo(bytes));
            Conserved(after.State);
            var next = new Probe();
            Assert.That(next.Memory.Import(result), Is.EqualTo(StoreStatus.Success));
            Assert.That(next.Memory.Import(result), Is.EqualTo(StoreStatus.Conflict));
            Store = next;
            var resumed = BattleSession.Resume(Store, id);
            if (result.CanResume)
            {
                Session = resumed.Session;
                Assert.That(Session.Selection, Is.Null);
            }
            else
            {
                Assert.That(resumed.Session, Is.Null);
                Assert.That(after.PendingResult.Payload, Is.EqualTo(before.PendingResult.Payload));
            }
            if (label != null)
            {
                string dir = EvidencePath();
                File.WriteAllBytes(Path.Combine(dir, label + ".json"), bytes);
                string row = $"{label} {bytes.Length} bytes, logical and byte equality, 36 copies\n{Describe(after.State)}\n";
                File.WriteAllText(Path.Combine(dir, label + ".txt"), row);
                TestContext.WriteLine(row);
            }
            return Session;
        }

        private void Cycle(string label = null) => Cycle(Store.Memory, Id, label);

        [Test, Category("BackendContract")]
        public void ConfirmedStartAndLostResponseRemainOneRegistrationAcrossDailyResets()
        {
            var clock = new DateTimeOffset(2027, 1, 1, 23, 59, 59, TimeSpan.Zero).AddTicks(1234567);
            var started = clock;
            int seeds = 0;
            var backend = new LocalGameBackend(Content, () => clock, () => { seeds++; return ulong.MaxValue; });
            var request = Content.PrepareDeployment("m1").Swap("lyra", "thorgar")
                .Request("9223372036854775808", "18446744073709551615");
            backend.LoseNextResponse();
            Assert.That(BattleSession.Start(Store, backend, request).Status, Is.EqualTo(StartStatus.ResponseLost));
            clock = clock.AddMinutes(2);
            var accepted = BattleSession.Start(Store, backend, request).Session;
            string id = accepted.Current.BattleId;
            clock = clock.AddDays(14);
            backend.Connected = false;
            Cycle(Store.Memory, id);
            Assert.That(Session.Confirmation.StartedUtc, Is.EqualTo(started));
            Assert.That(Session.Confirmation.GameDayId, Is.EqualTo("2027-01-01"));
            Assert.That(Session.Confirmation.RequestId, Is.EqualTo(request.RequestId));
            Assert.That(Session.Confirmation.Seed, Is.EqualTo(ulong.MaxValue));
            Assert.That(Session.Confirmation.FirstConfirmedM1Start && Current.Opening.Found, Is.True);
            Apply(Key.Move(Current.Opening.Movement.Cards[0].InstanceId.Value, D5));
            Cycle(Store.Memory, id);
            backend.Connected = true;
            var retry = BattleSession.Start(Store, backend, request);
            Assert.That(retry.Session.Current.Revision, Is.EqualTo(1));
            Assert.That(retry.Session.Current.BattleId, Is.EqualTo(id));
            Assert.That(retry.Session.Step, Is.EqualTo(TutorialStep.Facing));
            Assert.That(seeds, Is.EqualTo(1));
            var later = backend.ConfirmStart(Content.PrepareDeployment("m1").Request(request.AccountId, "new"));
            Assert.That(later.Confirmation.FirstConfirmedM1Start, Is.False);
        }

        [Test, Category("AI")]
        public void DeterministicReplaySaveTraceContinuesAtEveryBoundaryWithoutRepeatingEffects()
        {
            Start();
            var otherStore = new InMemoryBattleStore();
            var other = BattleSession.Create(otherStore, Input).Session;
            Session.Select(Key.Move(5, D5));
            Cycle("00-confirmed");
            Assert.That(Session.Step, Is.EqualTo(TutorialStep.Move));
            void Commit(BattleRequest command, string label)
            {
                var response = other.Confirm(other.Select(command));
                Assert.That(response.Applied, Is.True, response.Rejection.ToString());
                Apply(command);
                Cycle(label);
                Cycle();
                Assert.That(Session.Execute(command).Applied, Is.False);
                otherStore.Read(Id, out var expected);
                Assert.That(codec.Serialize(Store.Latest), Is.EqualTo(codec.Serialize(expected)), label);
            }
            Commit(Key.Exchange(4), "01-exchange");
            Commit(Key.Move(5, D5), "02-facing");
            Assert.That(Current.ActionsRemaining, Is.EqualTo(1));
            Assert.That(Current.TurnCost.ToString(), Is.EqualTo("7"));
            Assert.That(Current.CanExchange, Is.False);
            Assert.That(Current.PendingFacing, Is.EqualTo(Facing.North));
            Assert.That(Session.Step, Is.EqualTo(TutorialStep.Facing));
            Commit(Key.ConfirmFacing(), "03-confirmed-facing");
            Assert.That(Session.Step, Is.EqualTo(TutorialStep.Attack));
            Session.Select(Key.PlayCard(3, Enemy));
            Cycle();
            Assert.That(Current.Field.Participants.Single(p => p.Id == Enemy).Hp, Is.EqualTo(64));
            Commit(Key.PlayCard(3, Enemy), "04-hit");
            Assert.That(Current.Field.Participants.Single(p => p.Id == Enemy).Hp, Is.EqualTo(40));
            Assert.That(Session.Step, Is.EqualTo(TutorialStep.Finished));
            var pending = State.SelectEnemyAction(diagnostics: true);
            Cycle();
            Assert.That(State.SelectEnemyAction().ProvisionalRandom.Serialize(), Is.EqualTo(pending.ProvisionalRandom.Serialize()));
            Commit(Key.EnemyCard("bandit_guard", Enemy), "05-shield");
            Assert.That(State.CardReadyAt(Enemy, "bandit_guard").ToString(), Is.EqualTo("8"));
            Assert.That(State.CardReadyAt("m1_enemy_2", "bandit_guard").ToString(), Is.EqualTo("0"));
            Commit(Key.EnemyCard("bandit_cut", "aldric"), "06-enemy");
            Commit(Key.Wait(), "07-wait");
            var move = Session.LegalEnemyActions().First(a => a.Request.Action == BattleAction.BasicMove);
            Commit(move.Request, "08-enemy-move");
            Assert.That(State.MovementHistory("m1_enemy_2").LastOrigin, Is.EqualTo(new Rules.Cell(1, 1)));
            Assert.That(State.MovementHistory("m1_enemy_2").RetreatedThisTurn, Is.True);
            Commit(Key.ConfirmFacing(), "09-enemy-facing");
            Commit(Key.EndTurn(), "10-end");
            Assert.That(State.MovementHistory("m1_enemy_2").RetreatedLastTurn, Is.True);
            Assert.That(State.MovementHistory("m1_enemy_2").RetreatedThisTurn, Is.False);
        }

        [Test, Category("BackendContract"), Category("AI")]
        public void UndrawnCardAndAiWeightsBelongToTheirOwnConfirmedStart()
        {
            Start();
            Assert.That(State.Heroes["aldric"].DrawPile.Last().InstanceId, Is.EqualTo(8));
            var before = codec.Serialize(Store.Latest);
            var revised = ReadContent(s => s.Replace("\"amount\": 30", "\"amount\": 25")
                .Replace("\"Frontline\"", "\"Shooter\""));
            var newBackend = new LocalGameBackend(revised, seed: () => 42);
            var registration = newBackend.ConfirmStart(revised.PrepareDeployment("m1").Request("fixture", "after"));
            var old = codec.Deserialize(before);
            Assert.That(old.Compatibility, Is.EqualTo(SaveCompatibility.Compatible), old.Reason);
            foreach (bool updated in new[] { false, true })
            {
                Store = new Probe();
                if (updated) Start(registration.Confirmation);
                else
                {
                    Assert.That(Store.Memory.Import(old), Is.EqualTo(StoreStatus.Success));
                    Session = BattleSession.Resume(Store, Id).Session;
                }
                Apply(Key.Exchange(4));
                int damage = updated ? 25 : 30;
                Assert.That(Current.Heroes["aldric"].Hand[2].Amount, Is.EqualTo(damage));
                Apply(Key.Move(5, D5));
                Apply(Key.ConfirmFacing());
                var hit = Apply(Key.PlayCard(8, Enemy));
                Assert.That(hit.Action.Effects.Single().HpDamage, Is.EqualTo(damage));
                Assert.That(Current.Field.Participants.Single(p => p.Id == Enemy).Hp, Is.EqualTo(64 - damage));
                Store.Read(Key.BattleId, out var saved);
                var score = saved.State.ScoreEnemyActions().First(s => s.Preview.Command.FixedCardId == "bandit_cut");
                Assert.That(score.Weights.Effect.ToString(), Is.EqualTo(updated ? "65" : "75"));
            }
        }

        [Test]
        public void DifferentLeaderDeckOrderAndUpgradedCopiesKeepTheirExactIdentities()
        {
            var ranger = Input.TeamOrder[1];
            var knight = Input.TeamOrder[0];
            var team = new[]
            {
                new SavedHero("ranger", "lyra", D7, ranger.Facing, ranger.Deck.Reverse()),
                new SavedHero("knight", "aldric", ranger.Position, Facing.West, knight.Deck), Input.TeamOrder[2]
            };
            var copies = Input.Inventory.Select(c => c.BaseId == "quick_shot"
                ? new OwnedCard(c.CopyId, c.BaseId, 2) : c);
            Start(Content.BindConfirmed(Id, "m1", "knight", team, copies, 42, true));
            Cycle();
            Assert.That(Current.LeaderId, Is.EqualTo("knight"));
            Assert.That(Current.ActiveId, Is.EqualTo("ranger"));
            Assert.That(Current.Opening.CandidateId, Is.EqualTo("ranger_shot"));
            var attack = Current.Opening.Attack.Cards.Single();
            Assert.That(attack.Level, Is.EqualTo(2));
            Assert.That(attack.CopyId, Is.EqualTo("l04"));
            Assert.That(attack.InstanceId, Is.EqualTo(9));
            Apply(Current.Opening.Movement.Request);
            Cycle();
            Apply(Key.ConfirmFacing());
            Apply(Key.PlayCard(attack.InstanceId.Value, Enemy));
            Cycle();
            Assert.That(Current.Opening.Attack.Cards[0].CopyId, Is.EqualTo("l04"));
        }

        [Test]
        public void FractionalReadinessAndExhaustionSurviveLastActionAndEarlyEnd()
        {
            var custom = ReadContent(s => s.Replace("\"speed\": 100", "\"speed\": 137")
                .Replace("\"id\": \"guard\"", "\"id\": \"guard\", \"afterUse\": \"Exhaust\""));
            Start(custom.BindConfirmed(Id, "m1", "lyra", Input.TeamOrder, Input.Inventory, 42, false,
                new BattleSettings(traversal: new Dictionary<string, (bool?, bool?)> { ["aldric"] = (false, null) },
                    version: 7)));
            Apply(Key.PlayCard(5, "aldric"));
            Cycle();
            Assert.That(Current.Opening.Fallback, Is.EqualTo(OpeningFallback.NotRequested));
            Assert.That(Current.Field.CellAt(D7).Occupant.Shield, Is.EqualTo(20));
            Assert.That(State.Heroes["aldric"].Exhausted.Single().Copy.CopyId, Is.EqualTo("a05"));
            Assert.That(Current.TurnCost.ToString(), Is.EqualTo("400/137"));
            Assert.That(Session.Preview(Key.Move(4, new CellPosition(1, 6))).IsValid, Is.False);
            Apply(Key.Move(4, D5));
            Cycle("11-fractional");
            Assert.That(Current.ActionsRemaining, Is.Zero);
            Assert.That(Current.TurnCost.ToString(), Is.EqualTo("900/137"));
            Apply(Key.ConfirmFacing(Facing.West));
            Cycle();
            Assert.That(Current.Order.Single(o => o.ActorId == "aldric").ReadyAt.ToString(), Is.EqualTo("900/137"));
            Apply(Key.EnemyCard("bandit_guard", Enemy));
            Apply(Key.EndTurn());
            Cycle();
            Assert.That(Current.Order.Single(o => o.ActorId == Enemy).ReadyAt.ToString(), Is.EqualTo("400/137"));
        }

        [Test, Category("Randomness")]
        public void MidExchangeReshuffleAndAllThreeAdvancedStreamsResumeExactly()
        {
            Start(Content.BindConfirmed(Id, "m1", "lyra", Input.TeamOrder, Input.Inventory, 42, true,
                new BattleSettings(handSize: 10, maxCardsPerExchange: 2)));
            Apply(Key.Exchange(5, 3));
            Assert.That(State.Random.Serialize(), Is.Not.EqualTo(Dealt));
            Cycle();
            var streams = Rules.BattleRandom.Restore(State.Random);
            streams.Effects.NextUInt32();
            streams.Ai.NextUInt32();
            var data = BattleSave.Capture(Store.Latest, null);
            data.State.Random = streams.Capture().Serialize();
            data.State.Progress = new BattleProgress
            {
                PendingOperationIds = new[] { "pending-1", "pending-2" }, SeenTopicIds = new[] { "topic-1" }
            };
            var fixture = data.Restore();
            var read = codec.Deserialize(codec.Serialize(fixture));
            Assert.That(read.Compatibility, Is.EqualTo(SaveCompatibility.Compatible), read.Reason);
            var restored = Rules.BattleRandom.Restore(read.Battle.State.Random);
            Assert.That(read.Battle.Progress.PendingOperationIds, Is.EqualTo(data.State.Progress.PendingOperationIds));
            Assert.That(read.Battle.Progress.SeenTopicIds, Is.EqualTo(data.State.Progress.SeenTopicIds));
            for (int i = 0; i < 10; i++)
            {
                Assert.That(restored.Shuffle.NextUInt32(), Is.EqualTo(streams.Shuffle.NextUInt32()));
                Assert.That(restored.Effects.NextUInt32(), Is.EqualTo(streams.Effects.NextUInt32()));
                Assert.That(restored.Ai.NextUInt32(), Is.EqualTo(streams.Ai.NextUInt32()));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CompletedBattlesRetainDefeatedParticipantsWithoutOccupancyOrASecondAction(bool victory)
        {
            var content = ReadContent(s =>
            {
                var catalog = JObject.Parse(s);
                foreach (var enemy in catalog["enemies"]) enemy["hp"] = 10;
                catalog["cards"].Single(c => (string)c["id"] == "bandit_cut")["levels"][0]["amount"] = 999;
                return catalog.ToString();
            }, s =>
            {
                var campaign = JObject.Parse(s);
                var enemies = campaign["fields"][0]["initial"];
                enemies[1]["cell"] = "C5";
                enemies[2]["cell"] = "E5";
                return campaign.ToString();
            });
            Start(content.BindConfirmed(Id, "m1", "lyra", Input.TeamOrder, Input.Inventory, 42, false,
                new BattleSettings(actionLimit: 4)));
            if (victory)
            {
                Apply(Key.Move(5, D5));
                Apply(Key.ConfirmFacing());
                Apply(Key.PlayCard(4, Enemy));
                Cycle();
                Assert.That(State.Setup.Find(Enemy), Is.Null);
                Assert.That(Current.DefeatedEnemies, Is.EqualTo(1));
                Apply(Key.PlayCard(8, "m1_enemy_2"));
                Apply(Key.PlayCard(11, "m1_enemy_3"));
            }
            else
            {
                Apply(Key.Wait());
                Apply(Key.BasicMove("blade_step", new CellPosition(3, 5)));
                Apply(Key.ConfirmFacing());
                Apply(Key.EnemyCard("bandit_cut", "aldric"));
                Cycle();
                Apply(Key.EnemyCard("bandit_cut", "lyra"));
                Apply(Key.EnemyCard("bandit_cut", "thorgar"));
            }
            Cycle(victory ? "12-victory" : "13-defeat");
            Assert.That(Current.Outcome, Is.EqualTo(victory ? BattleOutcome.Victory : BattleOutcome.Defeat));
            Assert.That(Current.ActiveId, Is.Null);
            Assert.That(Current.Order, Is.Empty);
            Assert.That(Current.Field.Participants.Count, Is.EqualTo(6));
            Assert.That(Current.Field.Combatants.Count, Is.EqualTo(3));
            foreach (var dead in Current.Field.Participants.Where(p => !p.IsAlive))
                Assert.That(Current.Field.CellAt(dead.Position).Occupant, Is.Null);
            Reject(Session.Execute(Key.EndTurn()), Rejection.BattleCompleted);
            var result = Store.Latest.PendingResult;
            var read = codec.Deserialize(codec.Serialize(Store.Latest));
            Assert.Throws<ArgumentException>(() => codec.Serialize(Store.Latest,
                new PendingBattleResult(Input.AccountId, Id, "attempt1", "pending")));
            Assert.That(read.CanResume, Is.False);
            Assert.That(read.CanResolve, Is.False);
            Assert.That(read.PendingResult.OperationId, Is.EqualTo(result.OperationId));
        }

        [Test]
        public void HistoricalTutorialHitMayRemoveAnEnemyWithoutCompletingTheMission()
        {
            Start(ReadContent(s => s.Replace("\"hp\": 64", "\"hp\": 20")).SampleM1(Id, 42, true));
            Cycle();
            Assert.That(Current.Opening.Attack.Effects.Single().Removed, Is.True);
            Assert.That(Current.Opening.Attack.Order.Any(t => t.ActorId == Enemy), Is.False);
            Apply(Current.Opening.Movement.Request);
            Apply(Key.ConfirmFacing());
            Apply(Current.Opening.Attack.Request);
            Cycle();
            Assert.That(Current.Outcome, Is.EqualTo(BattleOutcome.Ongoing));
            Assert.That(Current.Field.Participants.Single(c => c.Id == Enemy).Hp, Is.Zero);
            Assert.That(Current.Opening.Attack.TargetPosition, Is.EqualTo(new CellPosition(3, 3)));
            Assert.That(Current.Opening.Attack.Effects.Single().ExcessDamage, Is.EqualTo(4));
            Assert.That(Session.Step, Is.EqualTo(TutorialStep.Finished));
        }

        [Test]
        public void ASecondMissionAndSmallHandFallbackNeedNoNewTutorialChoice()
        {
            var request = Content.PrepareDeployment("m2").Request("account", "mission-2");
            var result = BattleSession.Start(Store, new LocalGameBackend(Content), request);
            Assert.That(result.Status, Is.EqualTo(StartStatus.Confirmed));
            Cycle(Store.Memory, result.Confirmation.BattleId);
            Assert.That(Current.TutorialVersion, Is.Null);
            Assert.That(Session.Step, Is.EqualTo(TutorialStep.Free));
            Start(Content.BindConfirmed(Id, "m1", "lyra", Input.TeamOrder, Input.Inventory, 42, true,
                new BattleSettings(handSize: 1)));
            Cycle();
            Assert.That(Current.Opening.Fallback, Is.EqualTo(OpeningFallback.HandTooSmall));
            Assert.That(Session.Confirmation.FirstConfirmedM1Start, Is.True);
        }

        [Test, Category("AI")]
        public void NonDefaultSelectionAndFullWidthRatiosStayEffectiveAfterSeveralCycles()
        {
            var selection = new Rules.EnemySelectionRules(new Rules.EnemySelectionOverrides(
                new Rules.Ratio(2, 7), new Rules.Ratio(9007199254740993L, 9007199254740992L), 25), version: 17);
            Start(new ConfirmedBattle(Id, Input.Request, Input.StartedUtc, Input.Deployment, Input.Inventory,
                42, true, Input.Settings, Input.CatalogVersion, Input.Catalog, Input.Tutorial, selection: selection));
            Apply(Key.Wait());
            var expected = State.SelectEnemyAction(diagnostics: true);
            Cycle();
            Cycle();
            var actual = State.SelectEnemyAction(diagnostics: true);
            Assert.That(actual.Diagnostics.Rules.Version, Is.EqualTo(17));
            Assert.That(actual.Diagnostics.Rules.ChoiceWindow.ToString(), Is.EqualTo("2/7"));
            Assert.That(actual.Diagnostics.Rules.MinWeight.ToString(), Is.EqualTo("9007199254740993/9007199254740992"));
            Assert.That(actual.Diagnostics.ToString(), Is.EqualTo(expected.Diagnostics.ToString()));
            Assert.That(actual.ProvisionalRandom.Serialize(), Is.EqualTo(expected.ProvisionalRandom.Serialize()));
            Assert.That(State.Random.Serialize(), Is.EqualTo(Dealt));
        }

        [Test, Category("AI")]
        public void NonzeroClockAndTiedRegistrationsSurviveAnotherFullRound()
        {
            var content = ReadContent(s => s.Replace("\"speed\": 100", "\"speed\": 137"));
            Start(content.SampleM1(Id, 42, true));
            Apply(Key.PlayCard(5, "aldric"));
            Apply(Key.EndTurn());
            Apply(Key.EnemyCard("bandit_guard", Enemy));
            Apply(Key.EndTurn());
            Apply(Key.Wait());
            Apply(Key.EnemyCard("bandit_guard", "m1_enemy_2"));
            Apply(Key.EndTurn());
            Apply(Key.Wait());
            Apply(Session.LegalEnemyActions().First(a => a.Request.Action == BattleAction.BasicMove).Request);
            Apply(Key.ConfirmFacing());
            Apply(Key.EndTurn());
            Cycle("14-second-round");
            Assert.That(Current.Now.ToString(), Is.EqualTo("400/137"));
            Assert.That(Current.Order.Take(3).Select(t => t.RegistrationOrder), Is.EqualTo(new long[] { 7, 8, 10 }));
            Assert.That(Current.ActiveId, Is.EqualTo("aldric"));
            Apply(Key.Wait());
            Cycle();
            Assert.That(Current.ActiveId, Is.EqualTo(Enemy));
            Assert.That(Current.Now.ToString(), Is.EqualTo("400/137"));
            Assert.That(Current.Order.Single(o => o.ActorId == "aldric").RegistrationOrder, Is.EqualTo(13));
            Assert.That(Session.Preview(Key.EnemyCard("bandit_guard", Enemy)).Rejection, Is.EqualTo(Rejection.CardOnCooldown));
        }
    }
}
