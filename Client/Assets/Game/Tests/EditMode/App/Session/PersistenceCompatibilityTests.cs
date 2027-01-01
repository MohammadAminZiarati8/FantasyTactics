using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Game.Adapters;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("Persistence")]
    public sealed class PersistenceCompatibilityTests : SessionFixture
    {
        private readonly BattleSaveJson codec = new();
        private static readonly PendingBattleResult Pending = new("fixture", "previous", "result-01", "رسید 00123");

        private static JObject Parse(byte[] bytes)
        {
            using var reader = new JsonTextReader(new StringReader(Encoding.UTF8.GetString(bytes)))
                { DateParseHandling = DateParseHandling.None };
            return JObject.Load(reader);
        }

        private static byte[] Bytes(JObject value) => Encoding.UTF8.GetBytes(value.ToString(Formatting.None));

        // Frozen schema 1 fixture. P16 seed 42, m1, exchange a04 then move a05 to D5.
        // The last issued registration is 6. Schema 2 stores the next number, 7.
        // This fixture never uses the current writer, catalog or campaign files.
        private static byte[] Legacy()
        {
#if UNITY_EDITOR
            var root = Path.Combine(UnityEngine.Application.dataPath, "../../DotNet/App.Tests");
#else
            var root = AppContext.BaseDirectory;
#endif
            return File.ReadAllBytes(Path.Combine(root, "Fixtures", "BattleSave.v1.json"));
        }

        [Test]
        public void ValidatedMigrationOffersIndependentReplacementAndResumesAtUnconfirmedFacing()
        {
            var bytes = Legacy();
            var migrated = codec.Deserialize(bytes);
            Assert.That(migrated.Compatibility, Is.EqualTo(SaveCompatibility.Migratable), migrated.Reason);
            Assert.That(bytes, Is.EqualTo(Legacy()));
            var read = codec.Deserialize(migrated.MigratedBytes);
            Assert.That(read.Compatibility, Is.EqualTo(SaveCompatibility.Compatible), read.Reason);
            Assert.That(read.CanResume, Is.True);
            Assert.That(read.MigratedBytes, Is.Null);
            Assert.That(Store.Memory.Import(read), Is.EqualTo(StoreStatus.Success));
            Session = BattleSession.Resume(Store, Id).Session;
            Assert.That(Current.Phase, Is.EqualTo(BattlePhase.AwaitingFacing));
            Assert.That(Current.TurnCost.ToString(), Is.EqualTo("7"));
            Assert.That(Current.Field.CellAt(D5).Occupant.Hp, Is.EqualTo(120));
            Assert.That(Session.Confirmation.GameDayId, Is.EqualTo("1970-01-01"));
            Assert.That(Hand(Current), Is.EqualTo("a03 a08 a11"));
            Assert.That(State.Random.Serialize(), Is.EqualTo(Dealt));
            Apply(Key.ConfirmFacing());
            Apply(Key.PlayCard(3, Enemy));
            Assert.That(Current.Order.Single(o => o.ActorId == "aldric").RegistrationOrder, Is.EqualTo(7));
        }

        [TestCase("State.LastRegistration", "18446744073709551615")]
        [TestCase("State.LastRegistration", "0")]
        [TestCase("State.Heroes[0].Hand[0]", 8)]
        [TestCase("Start.Request.LeaderId", "ghost")]
        public void BadMigrationDoesNotReplaceAnyProgress(string path, object value)
        {
            Start();
            var original = Store.Latest;
            var legacy = Parse(Legacy());
            legacy.SelectToken(path).Replace(JToken.FromObject(value));
            var source = Bytes(legacy);
            var result = codec.Deserialize(source);
            Assert.That(result.Compatibility, Is.EqualTo(SaveCompatibility.Corrupted));
            Assert.That(result.MigratedBytes, Is.Null);
            Assert.That(source, Is.EqualTo(Bytes(legacy)));
            Assert.That(Store.Memory.Import(result), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(Store.Latest, Is.SameAs(original));
        }

        [TestCase("SaveSchema")]
        [TestCase("RulesVersion")]
        [TestCase("ContentVersion")]
        [TestCase("AiVersion")]
        [TestCase("RngVersion")]
        [TestCase("ApiVersion")]
        [TestCase("Start.SeedDerivationVersion")]
        [TestCase("Start.CatalogVersion")]
        [TestCase("Start.Tutorial.Version")]
        public void FutureDependencyNeedsExplicitResolutionAndLeavesIndependentResultIntact(string path)
        {
            Start();
            var data = Parse(codec.Serialize(Store.Latest, Pending));
            data.SelectToken(path).Replace(42);
            var read = codec.Deserialize(Bytes(data));
            Assert.That(read.Compatibility, Is.EqualTo(SaveCompatibility.Incompatible));
            Assert.That(read.Reason, Does.Contain("42"));
            Assert.That(read.Battle, Is.Null);
            Assert.That(read.CanResolve, Is.True);
            Assert.That(read.PendingResult.OperationId, Is.EqualTo(Pending.OperationId));
            Assert.That(read.PendingResult.Payload, Is.EqualTo(Pending.Payload));
            var abandon = read.Resolve(IncompatibleChoice.Abandon);
            var restart = read.Resolve(IncompatibleChoice.RestartMission);
            Assert.That(abandon.RestartMissionId, Is.Null);
            Assert.That(restart.RestartMissionId, Is.EqualTo("m1"));
            foreach (var choice in new[] { abandon, restart })
            {
                Assert.That(choice.AccountId, Is.EqualTo(Input.AccountId));
                Assert.That(choice.RetiredBattleId, Is.EqualTo(Id));
                Assert.That(choice.PreservesAccountProgress, Is.True);
                Assert.That(choice.GrantsRewards || choice.ConsumesAttempt || choice.CountsAsDefeat, Is.False);
            }
        }

        [Test]
        public void CorruptOrIncompleteCurrentSaveIsNeverPlayableOrAnInvitationToRestart()
        {
            Start();
            Apply(Key.Move(5, D5));
            var original = codec.Serialize(Store.Latest, Pending);
            void Damage(string path, JToken replacement = null)
            {
                var data = Parse(original);
                var token = data.SelectToken(path, true);
                if (replacement == null) token.Parent.Remove();
                else token.Replace(replacement);
                var read = codec.Deserialize(Bytes(data));
                Assert.That(read.Compatibility, Is.EqualTo(SaveCompatibility.Corrupted), path);
                Assert.That(read.Battle, Is.Null);
                Assert.That(read.CanResolve, Is.False);
                Assert.That(read.PendingResult.Payload, Is.EqualTo(Pending.Payload));
                Assert.Throws<InvalidOperationException>(() => read.Resolve(IncompatibleChoice.RestartMission));
            }

            foreach (string key in new[] { "SaveSchema", "State", "State.Now", "State.Order", "State.ExchangesUsed",
                "State.Opening", "State.Opening.Path", "State.Reports[0].Instances", "State.Reports[0].Transfers",
                "State.Progress", "State.Progress.PendingOperationIds", "State.Participants[0].Cooldowns",
                "Start.Inventory", "Start.Request", "Start.Request.TeamOrder[0].Deck", "Start.Settings.Traversal",
                "State.Heroes[0].Exhausted", "State.Reports", "Start.Settings.PassEnemies", "Start.Seed",
                "Start.Request.AccountId", "Start.Units[1].Scoring.Threat.HeroFirst", "Start.Cards[0].Cooldown" })
                Damage(key);
            Damage("SaveSchema", "2");
            Damage("State.Random", "1:1");
            Damage("State.Random", Dealt.Replace("002a:", "0000:"));
            Damage("State.TurnCost", "4/0");
            Damage("State.TurnCost", "5");
            Damage("State.Phase", "Completed");
            Damage("State.PendingFacing", "South");
            Damage("State.ActiveId", Enemy);
            Damage("State.Outcome", "Victory");
            Damage("State.Step", "Move");
            Damage("State.Opening.AttackInstance", 22);
            Damage("State.ActionsRemaining", 0);
            Damage("State.Order[0].Registration", "3");
            Damage("State.Order[1].ActorId", "aldric");
            Damage("State.Order[1].ReadyAt", "3");
            Damage("State.NextRegistration", "2");
            Damage("State.Heroes[0].DrawPile[0]", 21);
            Damage("State.Heroes[0].Graveyard", new JArray());
            Damage("State.Reports[0].Transfers", new JArray());
            Damage("State.Heroes[0].Hand", new JArray(3, 4, 11, 5));
            Damage("State.Participants[1].Position", new JObject { ["X"] = 3, ["Y"] = 4 });
            Damage("State.Participants[3].Hp", -1);
            Damage("State.Participants[3].Cooldowns[0].ReadyAt", "42");
            Damage("State.Participants[3].LastOrigin", new JObject { ["X"] = 1, ["Y"] = 2 });
            Damage("State.Participants[4]", JValue.CreateNull());
            Damage("State.Reports[0].Instances[0]", 13);
            Damage("Start.Inventory[0].Level", 99);
            Damage("Start.Request.TeamOrder[1].Deck[0]", "a01");
            Damage("Start.GameDayId", "2027-01-01");
            Damage("Start.Settings.HandSize", 0);
            Damage("Start.Settings.Traversal", new JArray(new JObject
                { ["ActorId"] = "stranger", ["Allies"] = true, ["Enemies"] = false }));
            Damage("Start.Deployment.Combatants[0].Id", "unknown");
            Damage("Start.Cards[0].Levels", new JArray());
            Damage("Start.Units[1].Scoring.Attack.Effect", "-1");
            Damage("Start.Request.AccountId", 42);
            Assert.That(codec.Serialize(Store.Latest, Pending), Is.EqualTo(original));
        }

        [Test]
        public void StrictUtf8SingleDocumentAndDuplicatePropertyChecks()
        {
            foreach (var bytes in new[] { null, Array.Empty<byte>(), new byte[] { 0xff }, Encoding.UTF8.GetBytes("{"),
                Encoding.UTF8.GetBytes("{}{}"), Encoding.UTF8.GetBytes("{\"SaveSchema\":2,\"SaveSchema\":3}"),
                Encoding.UTF8.GetBytes("{'SaveSchema':2}"), Encoding.UTF8.GetBytes("{\"SaveSchema\":2,}") })
                Assert.That(codec.Deserialize(bytes).Compatibility, Is.EqualTo(SaveCompatibility.Corrupted));
        }

        [Test]
        public void EveryPropertyCanBeReorderedAndApplicationVersionAndLocaleCanChange()
        {
            var backup = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fa-IR");
                Start();
                Apply(Key.Move(5, D5));
                var bytes = codec.Serialize(Store.Latest, Pending);
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                var root = Parse(bytes);
                root["ApplicationVersion"] = "900.0.0";
                foreach (var obj in root.DescendantsAndSelf().OfType<JObject>().Reverse().ToArray())
                    obj.ReplaceAll(obj.Properties().Reverse().ToArray());
                var read = codec.Deserialize(Bytes(root));
                Assert.That(read.Compatibility, Is.EqualTo(SaveCompatibility.Compatible), read.Reason);
                Assert.That(read.CanResolve, Is.False);
                Assert.That(codec.Serialize(read.Battle), Is.EqualTo(bytes));
            }
            finally { CultureInfo.CurrentCulture = backup; }
        }

        [Test]
        public void PendingResultTravelsAcrossFurtherCommitsAndFailedImportsPreserveTheLiveBranch()
        {
            Start();
            var read = codec.Deserialize(codec.Serialize(Store.Latest, Pending));
            var fresh = new InMemoryBattleStore();
            fresh.FailNextWrite();
            Assert.That(fresh.Import(read), Is.EqualTo(StoreStatus.WriteFailed));
            Assert.That(fresh.Read(Id, out _), Is.EqualTo(StoreStatus.Missing));
            Assert.That(fresh.Import(read), Is.EqualTo(StoreStatus.Success));
            var restored = BattleSession.Resume(fresh, Id).Session;
            Apply(Key.Exchange(4));
            Assert.That(fresh.Commit(Id, 0, Store.Latest), Is.EqualTo(StoreStatus.Conflict));
            Assert.That(restored.Execute(restored.Current.Key.Exchange(4)).Applied, Is.True);
            Assert.That(fresh.Import(read), Is.EqualTo(StoreStatus.Conflict));
            fresh.Read(Id, out var saved);
            var next = codec.Deserialize(codec.Serialize(saved));
            Assert.That(next.Battle.Revision, Is.EqualTo(1));
            Assert.That(next.PendingResult.Payload, Is.EqualTo(Pending.Payload));
        }
    }
}
