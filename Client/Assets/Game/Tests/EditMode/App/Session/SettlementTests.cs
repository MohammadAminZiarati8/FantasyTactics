using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Game.Adapters;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("BackendContract"), Category("Persistence"), Category("Settlement")]
    public sealed class SettlementTests : SessionFixture
    {
        private const string Account = LocalGameBackend.TestAccountId;
        private static readonly DateTimeOffset StartTime = new(2027, 1, 1, 23, 59, 0, TimeSpan.Zero);
        private readonly BattleSaveJson codec = new();
        private DateTimeOffset now;
        private BattleContent scenario;
        private LocalGameBackend backend;
        private InMemoryBattleStore memory;
        private string battleId;
        private StoredBattle Latest
        {
            get
            {
                Assert.That(memory.Read(battleId, out var value), Is.EqualTo(StoreStatus.Success));
                return value;
            }
        }

        [SetUp]
        public void Open()
        {
            // Short, real commands on a P28 registration. No direct state or performance edits.
            scenario = ReadContent(s =>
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
            now = StartTime;
            memory = new InMemoryBattleStore();
            backend = new LocalGameBackend(scenario, () => now, () => 42, new BattleSettings(actionLimit: 4));
            Session = BattleSession.Start(memory, backend, Request("start-31")).Session;
            battleId = Key.BattleId;
        }

        private BattleStartRequest Request(string id) => scenario.PrepareDeployment("m1").Request(Account, id);

        private BattleRequest LastHit()
        {
            Apply(Key.Move(5, D5));
            Apply(Key.ConfirmFacing());
            Apply(Key.PlayCard(3, Enemy));
            Apply(Key.PlayCard(4, "m1_enemy_2"));
            return Key.PlayCard(11, "m1_enemy_3");
        }

        private PendingBattleResult OfflineVictory()
        {
            backend.Connected = false;
            Apply(LastHit());
            Assert.That(Latest.Status, Is.EqualTo(SettlementStatus.PendingResult));
            Assert.That(backend.Decisions, Is.Empty);
            return Latest.PendingResult;
        }

        [Test]
        public void VictoryFromOriginalConfigurationSettlesForTheStartDay()
        {
            var hit = LastHit();
            now = now.AddDays(4);
            backend.ReplaceContent(Content);
            Apply(hit);
            Assert.That(Latest.Status, Is.EqualTo(SettlementStatus.Settled));
            Assert.That(Session.Checkpoint, Is.SameAs(Latest));
            Assert.That(Latest.PendingResult, Is.Null);
            var decision = backend.Decisions.Single();
            Assert.That(Latest.Receipt, Is.SameAs(decision.Receipt));
            Assert.That(decision.Receipt.Decision, Is.EqualTo(BattleConclusion.Victory));
            Assert.That(decision.Receipt.GameDayId, Is.EqualTo("2027-01-01"));
            Assert.That(decision.ExperimentalEffect.Victories, Is.EqualTo(1));
            Assert.That(decision.ExperimentalEffect.PlayerCardPlays, Is.EqualTo(4));
            Assert.That(decision.ExperimentalEffect.DefeatedEnemies, Is.EqualTo(3));
            Assert.That(decision.ExperimentalEffect.GameDayId, Is.EqualTo("2027-01-01"));
        }

        [Test]
        public void DefeatKeepsPerformanceButHasNoVictoryCredit()
        {
            Apply(Key.PlayCard(5, "aldric"));
            Apply(Key.EndTurn());
            Apply(Key.BasicMove("blade_step", new CellPosition(3, 5)));
            Apply(Key.ConfirmFacing());
            foreach (var hero in new[] { "aldric", "lyra", "thorgar" }) Apply(Key.EnemyCard("bandit_cut", hero));
            Assert.That(Latest.Receipt.Decision, Is.EqualTo(BattleConclusion.Defeat));
            Assert.That(Latest.Receipt.CountsAsDefeat, Is.True);
            var effect = backend.Decisions.Single().ExperimentalEffect;
            Assert.That(effect.Victories, Is.Zero);
            Assert.That(effect.PlayerCardPlays, Is.EqualTo(1));
        }

        [Test]
        public void FinalWriteFailureNeverPublishesCompletionOrContactsBackend()
        {
            var selected = Session.Select(LastHit());
            var before = Latest;
            memory.FailNextWrite();
            Assert.That(Session.Confirm(selected).Storage, Is.EqualTo(StoreStatus.WriteFailed));
            Assert.That(Latest, Is.SameAs(before));
            Assert.That(Current, Is.SameAs(before.Snapshot));
            Assert.That(Latest.PendingResult, Is.Null);
            Assert.That(backend.Decisions, Is.Empty);
            backend.Connected = false;
            Assert.That(Session.Confirm(selected).Applied, Is.True);
            Assert.That(Latest.Revision, Is.EqualTo(before.Revision + 1));
            Assert.That(Latest.PendingResult, Is.Not.Null);
            Assert.That(Latest.Reports().Last().TargetId, Is.EqualTo("m1_enemy_3"));
            Assert.That(Session.Execute(Key.Wait()).Rejection, Is.EqualTo(Rejection.BattleCompleted));
            Assert.That(Session.Abandon(), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(BattleSession.Resume(memory, battleId).Session, Is.Null);
        }

        private static JObject Parse(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
            return JObject.Load(reader);
        }

        private static byte[] Bytes(JObject value) => Encoding.UTF8.GetBytes(value.ToString(Formatting.None));

        private static PendingBattleResult Copy(PendingBattleResult p, string payload = null, string account = null,
            string battle = null, string operation = null, string day = null) =>
            new(account ?? p.AccountId, battle ?? p.BattleId, operation ?? p.OperationId,
                payload ?? p.Payload, day ?? p.GameDayId, p.Conclusion);

        private void Restore(byte[] bytes)
        {
            Session?.Dispose();
            var read = codec.Deserialize(bytes);
            Assert.That(read.Compatibility, Is.EqualTo(SaveCompatibility.Compatible), read.Reason);
            Assert.That(read.CanResume || read.CanResolve, Is.False);
            memory = new InMemoryBattleStore();
            Assert.That(memory.Import(read), Is.EqualTo(StoreStatus.Success));
            Assert.That(BattleSession.Resume(memory, battleId).Session, Is.Null);
            Assert.That(codec.Serialize(Latest), Is.EqualTo(bytes));
        }

        private static string EvidencePath()
        {
#if UNITY_EDITOR
            var root = Path.Combine(UnityEngine.Application.dataPath, "../..");
#else
            var root = Path.Combine(AppContext.BaseDirectory, "../../../../..");
#endif
            return Directory.CreateDirectory(Path.Combine(root, "Artifacts", "Tests", "P31")).FullName;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SettlementTrace(bool reject)
        {
            string path = Path.Combine(EvidencePath(), reject ? "rejected" : "accepted");
            var log = new StringBuilder();
            var pending = OfflineVictory();
            if (reject)
            {
                // Model a malformed report in transit, persisted exactly as retried.
                var save = Parse(Encoding.UTF8.GetString(codec.Serialize(Latest)));
                var payload = Parse(pending.Payload);
                payload["State"]["Reports"][0]["Cost"] = "999";
                save["PendingResult"]["Payload"] = payload.ToString(Formatting.None);
                Restore(Bytes(save));
                pending = Latest.PendingResult;
                Session = null;
            }
            File.WriteAllText(path + "-payload.json", pending.Payload);
            log.AppendLine($"account={pending.AccountId} battle={battleId} operation={pending.OperationId} " +
                $"request={Latest.Start.RequestId} start={Latest.Start.StartedUtc:O} day={pending.GameDayId} " +
                $"seed={Latest.Start.Seed} revision={Latest.Revision} outcome={pending.Conclusion}");

            void Trace(string label)
            {
                var decisions = backend.Decisions;
                var receipt = decisions.SingleOrDefault()?.Receipt;
                var effect = decisions.SingleOrDefault()?.ExperimentalEffect;
                log.AppendLine($"{now:O} {label} connected={backend.Connected} client={Latest.Status} " +
                    $"pending={Latest.PendingResult?.OperationId ?? "-"} localReceipt={Latest.Receipt?.ReceiptId ?? "-"} " +
                    $"backend={receipt?.Decision} reason={receipt?.Reason} receipt={receipt?.ReceiptId} " +
                    $"receipts={decisions.Count} rejections={decisions.Count(d => d.Receipt.Decision == BattleConclusion.Rejected)} " +
                    $"effects={decisions.Count(d => d.ExperimentalEffect != null)} day={effect?.GameDayId} " +
                    $"wins={effect?.Victories} plays={effect?.PlayerCardPlays} kills={effect?.DefeatedEnemies}");
            }

            var sync = Session?.ResultSync ?? new BattleResultSync(memory, backend, Account);
            Assert.That(sync.LastResponse, Is.EqualTo(ResultStatus.Disconnected));
            Trace("attempt=1 offline completion");
            Assert.That(new BattleAccess(memory, Account).CanPerformEconomicOperations, Is.False);
            now = now.AddDays(3);
            backend.LoseNextResponse();
            backend.Connected = true;
            Trace("attempt=2 reconnected, response lost");
            Assert.That(sync.LastResponse, Is.EqualTo(ResultStatus.ResponseLost));
            Assert.That(Latest.Receipt, Is.Null);
            Assert.That(Latest.PendingResult.SameAs(pending), Is.True);
            Assert.That(BattleSession.Start(memory, backend, Request("blocked")).Status, Is.EqualTo(StartStatus.PendingResult));
            Assert.That(backend.Registered("blocked"), Is.Null);
            var original = backend.Decisions.Single().Receipt;
            Assert.That(original.OperationId, Is.EqualTo(pending.OperationId));
            Assert.That(original.GameDayId, Is.EqualTo("2027-01-01"));
            Assert.That(original.Decision, Is.EqualTo(reject ? BattleConclusion.Rejected : BattleConclusion.Victory));
            Assert.That(original.Reason, Is.EqualTo(reject ? ResultRejection.ReplayMismatch : ResultRejection.None));
            Assert.That(original.CountsAsDefeat, Is.False);
            File.WriteAllBytes(path + "-backend.json", backend.ExportState());
            sync.Dispose();

            for (int i = 0; i < 3; i++)
            {
                var bytes = codec.Serialize(Latest);
                File.WriteAllBytes(path + "-pending.json", bytes);
                now = now.AddDays(1);
                Restore(bytes);
                Assert.That(Latest.PendingResult.SameAs(pending), Is.True);
                Assert.That(Latest.Start.StartedUtc, Is.EqualTo(StartTime));
                Trace($"restored {i + 1}");
            }
            using var restored = new BattleResultSync(memory, backend, Account);
            Trace("attempt=3 automatic retry, receipt committed");
            Assert.That(restored.LastWrite, Is.EqualTo(StoreStatus.Success));
            Assert.That(Latest.Receipt, Is.SameAs(original));
            Assert.That(Latest.PendingResult, Is.Null);
            Assert.That(new BattleAccess(memory, Account).CanPerformEconomicOperations, Is.True);
            var settled = codec.Serialize(Latest);
            File.WriteAllBytes(path + "-final.json", settled);
            Restore(settled);
            using var idle = new BattleResultSync(memory, backend, Account);
            Assert.That(idle.LastResponse, Is.Null);
            Assert.That(Latest.Status, Is.EqualTo(reject ? SettlementStatus.Rejected : SettlementStatus.Settled));
            Assert.That(Latest.Receipt.ReceiptId, Is.EqualTo(original.ReceiptId));
            Assert.That(Latest.Receipt.Reason, Is.EqualTo(original.Reason));
            Assert.That(backend.SubmitResult(pending).Receipt, Is.SameAs(original));
            Assert.That(backend.Decisions.Count, Is.EqualTo(1));
            Assert.That(backend.Decisions.Count(d => d.ExperimentalEffect != null), Is.EqualTo(reject ? 0 : 1));
            Trace("final restore, direct duplicate returned original");
            Assert.That(BattleSession.Start(memory, backend, Request("allowed")).Session, Is.Not.Null);
            File.WriteAllText(path + "-trace.txt", log.ToString());
            TestContext.WriteLine(log.ToString());
        }

        [Test]
        public void ClosureIsNotAbandonmentAndOnlyExplicitAbandonmentCancelsProgress()
        {
            backend.Connected = false;
            Apply(Key.Move(5, D5));
            Session.Dispose();
            var saved = codec.Deserialize(codec.Serialize(Latest));
            Assert.That(saved.CanResume, Is.True);
            Assert.That(saved.PendingResult, Is.Null);
            memory = new InMemoryBattleStore();
            memory.Import(saved);
            Session = BattleSession.Resume(memory, battleId, backend).Session;
            Apply(Key.ConfirmFacing());
            Apply(Key.PlayCard(3, Enemy));
            Assert.That(Current.DefeatedEnemies, Is.EqualTo(1));
            var revision = Key.Revision;
            memory.FailNextWrite();
            Assert.That(Session.Abandon(), Is.EqualTo(StoreStatus.WriteFailed));
            Assert.That(Latest.Status, Is.EqualTo(SettlementStatus.Active));
            Assert.That(Session.Abandon(), Is.EqualTo(StoreStatus.Success));
            Assert.That(Latest.Revision, Is.EqualTo(revision));
            Assert.That(Latest.PendingResult.Conclusion, Is.EqualTo(BattleConclusion.Abandoned));
            Assert.That(Session.Select(Key.EndTurn()).IsValid, Is.False);
            Assert.That(Session.Execute(Key.EndTurn()).Rejection, Is.EqualTo(Rejection.BattleCompleted));
            Assert.That(Session.Abandon(), Is.EqualTo(StoreStatus.Conflict));
            Restore(codec.Serialize(Latest));
            backend.Connected = true;
            using var sync = new BattleResultSync(memory, backend, Account);
            Assert.That(Latest.Receipt.Decision, Is.EqualTo(BattleConclusion.Abandoned));
            Assert.That(Latest.Receipt.CountsAsDefeat, Is.False);
            Assert.That(backend.Decisions.Single().ExperimentalEffect, Is.Null);
            Restore(codec.Serialize(Latest));
        }

        [Test]
        public void ReceiptWriteFailureKeepsTheOriginalEnvelopeAndRestrictions()
        {
            var pending = OfflineVictory();
            memory.FailNextWrite();
            backend.Connected = true;
            Assert.That(Session.ResultSync.LastWrite, Is.EqualTo(StoreStatus.WriteFailed));
            var receipt = backend.Decisions.Single().Receipt;
            Assert.That(Latest.PendingResult, Is.SameAs(pending));
            Assert.That(Latest.Receipt, Is.Null);
            Assert.That(new BattleAccess(memory, Account).CanStartBattle, Is.False);
            Assert.That(BattleSession.Create(memory, Session.Confirmation).Session, Is.Null);
            Restore(codec.Serialize(Latest));
            using var sync = new BattleResultSync(memory, backend, Account);
            Assert.That(Latest.Receipt, Is.SameAs(receipt));
            Assert.That(memory.CommitReceipt(pending, receipt), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(backend.Decisions.Single().ExperimentalEffect.Victories, Is.EqualTo(1));
        }

        private sealed class UnreliableService : IGameBackend
        {
            private readonly IGameBackend backend;
            public ResultStatus? Failure;
            public Exception Interruption;
            public BattleReceipt Override;
            public int Attempts;
            public event Action Available;
            public void Signal() => Available?.Invoke();
            public UnreliableService(IGameBackend backend) => this.backend = backend;

            public (ResultStatus Status, BattleReceipt Receipt) SubmitResult(PendingBattleResult submission)
            {
                Attempts++;
                if (Interruption != null) throw Interruption;
                if (Failure.HasValue) return (Failure.Value, null);
                if (Override != null) return (ResultStatus.Definitive, Override);
                return backend.SubmitResult(submission);
            }

            public (StartStatus Status, ConfirmedBattle Confirmation) ConfirmStart(BattleStartRequest request)
                => backend.ConfirmStart(request);
        }

        [Test]
        public void RepeatedTimeoutsTemporaryErrorsAndUnrelatedReceiptsNeverCancelOrDequeue()
        {
            var pending = OfflineVictory();
            Session.Dispose();
            backend.Connected = true;
            var service = new UnreliableService(backend) { Failure = ResultStatus.Timeout };
            using var sync = new BattleResultSync(memory, service, Account);
            foreach (var failure in new[] { ResultStatus.Timeout, ResultStatus.TemporaryError })
            {
                service.Failure = failure;
                for (int i = 0; i < 10; i++)
                {
                    service.Signal();
                    Assert.That(sync.LastResponse, Is.EqualTo(failure));
                    Assert.That(Latest.PendingResult, Is.SameAs(pending));
                }
            }
            service.Failure = null;
            foreach (var error in new Exception[] { new TimeoutException(), new OperationCanceledException() })
            {
                service.Interruption = error;
                service.Signal();
                Assert.That(Latest.PendingResult, Is.SameAs(pending));
            }
            service.Interruption = null;
            foreach (string field in new[] { "version", "receipt", "account", "battle", "operation", "day", "reason" })
            {
                service.Override = new BattleReceipt(field == "version" ? 9 : 1, field == "receipt" ? "" : "receipt",
                    field == "account" ? "other" : Account, field == "battle" ? "other" : battleId,
                    field == "operation" ? "other" : pending.OperationId, field == "day" ? "2027-01-03" : pending.GameDayId,
                    BattleConclusion.Rejected, field == "reason" ? ResultRejection.None : ResultRejection.Malformed);
                service.Signal();
                Assert.That(sync.LastWrite, Is.Null, field);
                Assert.That(Latest.PendingResult, Is.SameAs(pending));
            }
            Assert.That(backend.Decisions, Is.Empty);
            service.Override = null;
            service.Signal();
            Assert.That(service.Attempts, Is.EqualTo(31));
            Assert.That(Latest.Receipt.Decision, Is.EqualTo(BattleConclusion.Victory));
            Assert.That(backend.Decisions.Single().Receipt.Reason, Is.EqualTo(ResultRejection.None));
            service.Signal();
            Assert.That(service.Attempts, Is.EqualTo(31));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ConcurrentSubmissionsAreOneDecisionAndCannotBeRebound(bool valid)
        {
            var original = OfflineVictory();
            Session.Dispose();
            backend.Connected = true;
            var submission = valid ? original : Copy(original, payload: "{");
            var responses = new BattleReceipt[32];
            Parallel.For(0, responses.Length, i =>
                responses[i] = backend.SubmitResult(Copy(submission)).Receipt);
            var first = backend.Decisions.Single();
            foreach (var response in responses) Assert.That(response, Is.SameAs(first.Receipt));
            Assert.That(first.Receipt.Decision, Is.EqualTo(valid ? BattleConclusion.Victory : BattleConclusion.Rejected));
            Assert.That(first.ExperimentalEffect != null, Is.EqualTo(valid));
            foreach (var changed in new[]
            {
                Copy(original, operation: "another-operation"), Copy(original, day: "2027-01-02"),
                Copy(original, payload: "{}"), Copy(original, payload: original.Payload + " ")
            })
            {
                var response = backend.SubmitResult(changed);
                Assert.That(response.Status, Is.EqualTo(ResultStatus.Conflict));
                Assert.That(response.Receipt, Is.Null);
            }
            Assert.That(backend.Decisions.Single(), Is.SameAs(first));
            Assert.That(backend.SubmitResult(submission).Receipt, Is.SameAs(first.Receipt));
        }

        [Test]
        public void InvalidEnvelopeCannotConsumeARegistrationOrSettleAnotherBattle()
        {
            var pending = OfflineVictory();
            Session.Dispose();
            backend.Connected = true;
            var second = backend.ConfirmStart(Request("second")).Confirmation;
            foreach (var other in new[]
            {
                null, Copy(pending, account: "another"), Copy(pending, battle: "unknown"),
                Copy(pending, operation: "some-operation"), Copy(pending, battle: second.BattleId)
            })
            {
                Assert.That(backend.SubmitResult(other).Status, Is.EqualTo(ResultStatus.InvalidIdentity));
                Assert.That(backend.Decisions, Is.Empty);
            }
            Assert.That(backend.SubmitResult(pending).Receipt.Decision, Is.EqualTo(BattleConclusion.Victory));
        }

        [TestCase("Version", 2)]
        [TestCase("OperationId", "other")]
        [TestCase("Start.GameDayId", "2027-01-02")]
        [TestCase("Start.StartedUtc", "2027-01-01T22:59:00.0000000+00:00")]
        [TestCase("Start.Request.AccountId", "other")]
        [TestCase("Start.Request.RequestId", "other")]
        [TestCase("Start.BattleId", "other")]
        [TestCase("Start.Seed", "43")]
        [TestCase("Start.Cards[0].Levels[0].TimeCost", 999)]
        [TestCase("Start.Inventory[1].Level", 2)]
        [TestCase("Start.Settings.ActionLimit", 5)]
        [TestCase("RngVersion", 2)]
        [TestCase("RulesVersion", 2)]
        [TestCase("AiVersion", 2)]
        [TestCase("Conclusion", "Defeat")]
        [TestCase("State.Outcome", "Defeat")]
        [TestCase("State.PlayerCardPlays", "99")]
        [TestCase("State.DefeatedEnemies", 2)]
        [TestCase("State.Random", "altered")]
        [TestCase("State.Participants[0].Hp", 119)]
        [TestCase("State.Reports[0].Instances[0]", 99)]
        [TestCase("State.Reports[0].Destination.X", 200)]
        [TestCase("State.Reports[0].Transfers[0].Slot", 7)]
        [TestCase("State.Reports[1].ActorId", "lyra")]
        [TestCase("State.Reports[2].HpAfter", 1)]
        [TestCase("State.Reports[2].TargetId", "unknown")]
        [TestCase("State.Reports[2].Action", "Unknown")]
        [TestCase("State.Reports[2].Cost", "1/0")]
        [TestCase("State.Heroes[0].DrawPile[0]", 99)]
        [TestCase("State.Step", "Move")]
        [TestCase("State.Now", 0)]
        public void ReplayRejectsChangesToOriginalInputsReportsAndFinalState(string path, object change)
        {
            var pending = OfflineVictory();
            var payload = Parse(pending.Payload);
            var token = payload.SelectToken(path, true);
            Assert.That(JToken.DeepEquals(token, JToken.FromObject(change)), Is.False);
            token.Replace(JToken.FromObject(change));
            RejectOnce(Copy(pending, payload.ToString(Formatting.None)));
        }

        [TestCase("Reward")]
        [TestCase("InventoryChanges")]
        [TestCase("Progress")]
        [TestCase("null-command")]
        [TestCase("truncated")]
        [TestCase("duplicate")]
        [TestCase("missing")]
        [TestCase("extra-command")]
        public void NoClientGrantsOrMalformedTranscripts(string attack)
        {
            var pending = OfflineVictory();
            var payload = Parse(pending.Payload);
            var reports = (JArray)payload["State"]["Reports"];
            switch (attack)
            {
                case "null-command": reports[0] = JValue.CreateNull(); break;
                case "truncated": reports.Last.Remove(); break;
                case "missing": reports[0]["Transfers"].Parent.Remove(); break;
                case "extra-command": reports.Add(reports[0].DeepClone()); break;
                case "duplicate":
                    RejectOnce(Copy(pending, "{\"Version\":1," + pending.Payload.Substring(1)));
                    return;
                default: payload[attack] = 100000; break;
            }
            RejectOnce(Copy(pending, payload.ToString(Formatting.None)));
        }

        private void RejectOnce(PendingBattleResult tampered)
        {
            Session.Dispose();
            backend.Connected = true;
            var first = backend.SubmitResult(tampered);
            Assert.That(first.Status, Is.EqualTo(ResultStatus.Definitive));
            Assert.That(first.Receipt.Decision, Is.EqualTo(BattleConclusion.Rejected));
            Assert.That(first.Receipt.Reason, Is.Not.EqualTo(ResultRejection.None));
            Assert.That(backend.SubmitResult(tampered).Receipt, Is.SameAs(first.Receipt));
            Assert.That(backend.Decisions.Single().ExperimentalEffect, Is.Null);
        }

        [TestCase("SaveSchema")]
        [TestCase("RulesVersion")]
        [TestCase("State")]
        public void IncompatibleOrDamagedBodyCannotHideOrRetireTheIndependentSubmission(string key)
        {
            var pending = OfflineVictory();
            Session.Dispose();
            var root = Parse(Encoding.UTF8.GetString(codec.Serialize(Latest)));
            root[key] = 42;
            var read = codec.Deserialize(Bytes(root));
            Assert.That(read.Battle, Is.Null);
            Assert.That(read.CanResume || read.CanResolve, Is.False);
            Assert.That(read.PendingResult.SameAs(pending), Is.True);
            Assert.Throws<InvalidOperationException>(() => read.Resolve(IncompatibleChoice.Abandon));
            var detached = new InMemoryBattleStore();
            Assert.That(detached.Import(read), Is.EqualTo(StoreStatus.Success));
            backend.Connected = true;
            detached.FailNextWrite();
            using var sync = new BattleResultSync(detached, backend, Account);
            Assert.That(detached.PendingFor(Account).SameAs(pending), Is.True);
            sync.Retry();
            Assert.That(detached.PendingFor(Account), Is.Null);
            Assert.That(detached.ReceiptFor(battleId), Is.SameAs(backend.Decisions.Single().Receipt));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void IndependentServiceAndClientRestartsKeepTheOriginalDecision(bool accept)
        {
            var pending = OfflineVictory();
            Session.Dispose();
            var before = backend.ExportState();
            now = now.AddDays(10);
            backend = LocalGameBackend.RestoreState(before, Content, () => now, () => 55);
            var same = backend.ConfirmStart(Request("start-31")).Confirmation;
            Assert.That(same.SameRegistration(Latest.Start), Is.True);
            Assert.That(backend.ExportState(), Is.EqualTo(before));
            var root = Parse(Encoding.UTF8.GetString(codec.Serialize(Latest)));
            if (!accept) root["PendingResult"]["Payload"] = "{}";
            Restore(Bytes(root));
            pending = Latest.PendingResult;
            backend.LoseNextResponse();
            using (var lost = new BattleResultSync(memory, backend, Account))
                Assert.That(lost.LastResponse, Is.EqualTo(ResultStatus.ResponseLost));
            var original = backend.Decisions.Single().Receipt;
            Assert.That(original.Decision, Is.EqualTo(accept ? BattleConclusion.Victory : BattleConclusion.Rejected));
            var service = backend.ExportState();
            Restore(codec.Serialize(Latest));
            backend = LocalGameBackend.RestoreState(service, Content, () => now, () => 56);
            using var retry = new BattleResultSync(memory, backend, Account);
            Assert.That(Latest.Receipt.ReceiptId, Is.EqualTo(original.ReceiptId));
            Assert.That(Latest.Receipt.Reason, Is.EqualTo(original.Reason));
            Assert.That(backend.SubmitResult(pending).Receipt, Is.SameAs(Latest.Receipt));
            Assert.That(backend.Decisions.Count(d => d.ExperimentalEffect != null), Is.EqualTo(accept ? 1 : 0));
            Assert.That(backend.ExportState(), Is.EqualTo(service));
            Assert.That(backend.ConfirmStart(Request("next")).Confirmation.FirstConfirmedM1Start, Is.False);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void SchemaTwoMigrationPreservesLegacyEnvelopesAndFillsMissingFinalPayloads(bool terminal, bool opaque)
        {
            if (terminal) OfflineVictory();
            var data = Parse(Encoding.UTF8.GetString(codec.Serialize(Latest)));
            data["SaveSchema"] = 2;
            data.Remove("Completion");
            data.Remove("Receipt");
            data.Remove("PreviousResult");
            data.Remove("PreviousReceipt");
            data["PendingResult"] = opaque ? new JObject
            {
                ["AccountId"] = Account, ["BattleId"] = terminal ? battleId : "previous",
                ["OperationId"] = "legacy-operation", ["Payload"] = "legacy opaque bytes"
            } : null;
            var bytes = Bytes(data);
            var migrated = codec.Deserialize(bytes);
            Assert.That(migrated.Compatibility, Is.EqualTo(SaveCompatibility.Migratable), migrated.Reason);
            Assert.That(Bytes(data), Is.EqualTo(bytes));
            var current = codec.Deserialize(migrated.MigratedBytes);
            Assert.That(current.Compatibility, Is.EqualTo(SaveCompatibility.Compatible), current.Reason);
            Assert.That(current.CanResume, Is.EqualTo(!terminal));
            Assert.That(Describe(current.Battle.State), Is.EqualTo(Describe(Latest.State)));
            if (opaque)
            {
                Assert.That(current.PendingResult.OperationId, Is.EqualTo("legacy-operation"));
                Assert.That(current.PendingResult.Payload, Is.EqualTo("legacy opaque bytes"));
            }
            else if (terminal)
            {
                Assert.That(current.PendingResult.SameAs(Latest.PendingResult), Is.True);
                Restore(migrated.MigratedBytes);
                backend.Connected = true;
                using var retry = new BattleResultSync(memory, backend, Account);
                Assert.That(Latest.Receipt.Decision, Is.EqualTo(BattleConclusion.Victory));
            }
            else Assert.That(current.PendingResult, Is.Null);
        }

        [Test]
        public void NoIncompleteOrInconsistentResultCanBeRestoredAsGameplay()
        {
            OfflineVictory();
            var pending = Parse(Encoding.UTF8.GetString(codec.Serialize(Latest)));
            pending["PendingResult"] = null;
            Assert.That(codec.Deserialize(Bytes(pending)).Battle, Is.Null);
            pending["Completion"] = null;
            Assert.That(codec.Deserialize(Bytes(pending)).Battle, Is.Null);
            backend.Connected = true;
            var settled = Parse(Encoding.UTF8.GetString(codec.Serialize(Latest)));
            var wrongId = (JObject)settled.DeepClone();
            wrongId["Receipt"]["BattleId"] = "other";
            Assert.That(codec.Deserialize(Bytes(wrongId)).Battle, Is.Null);
            settled.Remove("Receipt");
            Assert.That(codec.Deserialize(Bytes(settled)).Battle, Is.Null);
        }

        [Test]
        public void RejectionLeavesPriorConfirmedResultsAndInventoryUntouched()
        {
            Apply(LastHit());
            var prior = backend.Decisions.Single();
            var inventory = Latest.Start.Inventory.ToArray();
            var firstReceipt = Latest.Receipt;
            Session = BattleSession.Start(memory, backend, Request("next-start")).Session;
            battleId = Key.BattleId;
            backend.Connected = false;
            Assert.That(Session.Abandon(), Is.EqualTo(StoreStatus.Success));
            var changed = Parse(Encoding.UTF8.GetString(codec.Serialize(Latest)));
            changed["PendingResult"]["Payload"] = "{\"Reward\":100}";
            Restore(Bytes(changed));
            var original = Latest.PendingResult;
            backend.Connected = true;
            memory.FailNextWrite();
            using var sync = new BattleResultSync(memory, backend, Account);
            Assert.That(sync.LastWrite, Is.EqualTo(StoreStatus.WriteFailed));
            Assert.That(Latest.PendingResult, Is.SameAs(original));
            sync.Retry();
            Assert.That(Latest.Status, Is.EqualTo(SettlementStatus.Rejected));
            Assert.That(Latest.Receipt.CountsAsDefeat, Is.False);
            Assert.That(backend.SubmitResult(original).Receipt, Is.SameAs(Latest.Receipt));
            Assert.That(backend.Decisions.Single(d => d.ExperimentalEffect != null), Is.SameAs(prior));
            Assert.That(backend.Decisions.Count(d => d.Receipt.Decision == BattleConclusion.Rejected), Is.EqualTo(1));
            Assert.That(prior.Receipt, Is.SameAs(firstReceipt));
            var next = BattleSession.Start(memory, backend, Request("retry-stage")).Session;
            Assert.That(next.Confirmation.Inventory, Is.EqualTo(inventory));
            Assert.That(next.Confirmation.BattleId, Is.Not.EqualTo(battleId));
        }

        [Test]
        public void ExplicitAbandonmentCannotRaceAStaleCommandAtTheSameRevision()
        {
            var second = BattleSession.Resume(memory, battleId).Session;
            var selected = second.Select(Key.Move(5, D5));
            backend.Connected = false;
            Assert.That(Session.Abandon(), Is.EqualTo(StoreStatus.Success));
            Assert.That(second.Confirm(selected).Storage, Is.EqualTo(StoreStatus.Conflict));
            Assert.That(second.Abandon(), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(Latest.Revision, Is.Zero);
            Assert.That(Latest.PendingResult.Conclusion, Is.EqualTo(BattleConclusion.Abandoned));
            backend.Connected = true;
            Assert.That(backend.Decisions.Single().Receipt, Is.SameAs(Session.Checkpoint.Receipt));
        }

        [Test]
        public void IndependentResultOnAnotherCheckpointStillBlocksStartsAndSettlesExactlyOnce()
        {
            var pending = OfflineVictory();
            Session.Dispose();
            var other = new InMemoryBattleStore();
            var active = Content.SampleM1("active", 31, false);
            var holder = BattleSession.Create(other, active).Session.Checkpoint;
            var bytes = codec.Serialize(holder, pending);
            var imported = new InMemoryBattleStore();
            Assert.That(imported.Import(codec.Deserialize(bytes)), Is.EqualTo(StoreStatus.Success));
            Assert.That(new BattleAccess(imported, Account).CanStartBattle, Is.False);
            var another = new InMemoryBattleStore();
            another.Import(codec.Deserialize(bytes));
            Assert.That(BattleSession.Resume(another, active.BattleId).Session.Abandon(), Is.EqualTo(StoreStatus.Success));
            another.Read(active.BattleId, out var closed);
            var future = Parse(Encoding.UTF8.GetString(codec.Serialize(closed)));
            future["SaveSchema"] = 99;
            var detached = new InMemoryBattleStore();
            Assert.That(detached.Import(codec.Deserialize(Bytes(future))), Is.EqualTo(StoreStatus.Success));
            Assert.That(detached.PendingFor(Account).SameAs(pending), Is.True);
            Assert.That(detached.PendingFor(active.AccountId).Conclusion, Is.EqualTo(BattleConclusion.Abandoned));
            backend.Connected = true;
            imported.FailNextWrite();
            using var sync = new BattleResultSync(imported, backend, Account);
            Assert.That(imported.PendingFor(Account).SameAs(pending), Is.True);
            Assert.That(imported.ReceiptFor(battleId), Is.Null);
            sync.Retry();
            Assert.That(imported.ReceiptFor(battleId), Is.SameAs(backend.Decisions.Single().Receipt));
            Assert.That(imported.PendingFor(Account), Is.Null);
            var restored = BattleSession.Resume(imported, active.BattleId).Session;
            int card = restored.Current.Heroes["aldric"].Hand[0].InstanceId.Value;
            Assert.That(restored.Execute(restored.Current.Key.Exchange(card)).Applied, Is.True);
            var read = codec.Deserialize(codec.Serialize(restored.Checkpoint));
            Assert.That(read.CanResume, Is.True);
            Assert.That(read.PendingResult, Is.Null);
            Assert.That(read.Battle.PreviousReceipt.ReceiptId, Is.EqualTo(imported.ReceiptFor(battleId).ReceiptId));
        }
    }
}
