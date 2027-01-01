using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Game.Adapters;
using Game.App;
using Game.Bootstrap;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Game.ContentLoad.Tests
{
    [Category("ContentLoad")]
    public sealed class BattleContentTests
    {
        private static byte[][] Files() => CampaignFiles.BattlePaths
            .Select(path => File.ReadAllBytes(CampaignFiles.RepositoryPath(Application.dataPath, path))).ToArray();

        private static BattleContent Parse(byte[][] files) => BattleContent.Parse(files[0], files[1], files[2]);

        [Test]
        public async Task BootstrapRunsTheReferenceTurnWithoutSceneOrPreviewRoster()
        {
            var store = new InMemoryBattleStore();
            var opened = await CampaignBootstrap.StartAsync(store, content =>
            {
                IGameBackend backend = new LocalGameBackend(content, seed: () => 42);
                var request = content.PrepareDeployment("m1").Request(LocalGameBackend.TestAccountId, "editor");
                return backend.ConfirmStart(request).Confirmation;
            });
            Assert.That(opened.Status, Is.EqualTo(StoreStatus.Success));
            var session = opened.Session;
            var initial = session.Current;
            Assert.That(initial.Field.Combatants.Select(c => c.Hp), Is.EqualTo(new[] { 120, 90, 100, 64, 64, 52 }));
            Assert.That(initial.Field.Combatants.Select(c => c.DefinitionId),
                Is.EqualTo(new[] { "aldric", "lyra", "thorgar", "blade", "blade", "bow" }));
            Assert.That(initial.Opening.CandidateId, Is.EqualTo("knight_cut"));
            Assert.That(initial.LeaderId, Is.EqualTo("lyra"));
            Assert.That(initial.Heroes["aldric"].Hand.Select(c => c.CopyId), Is.EqualTo(new[] { "a05", "a03", "a04", "a11" }));
            var step = session.Select(initial.Key.Move(5, new CellPosition(3, 4)));
            Assert.That(session.Confirm(step).Applied, Is.True);
            session = BattleSession.Resume(store, initial.BattleId).Session;
            Assert.That(session.Current.Phase, Is.EqualTo(BattlePhase.AwaitingFacing));
            Assert.That(session.Execute(session.Current.Key.ConfirmFacing(Facing.North)).Applied, Is.True);
            var hit = session.Select(session.Current.Key.PlayCard(3, "m1_enemy_1"));
            Assert.That(hit.NextTurn.ReadyAt.ToString(), Is.EqualTo("9"));
            Assert.That(session.Confirm(hit).Applied, Is.True);
            Assert.That(session.Current.Revision, Is.EqualTo(3));
            Assert.That(session.Current.Field.CellAt(new CellPosition(3, 3)).Occupant.Hp, Is.EqualTo(40));
            Assert.That(session.Current.ActiveId, Is.EqualTo("m1_enemy_1"));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void StrictUtf8ObjectsOnly(int index)
        {
            var files = Files();
            var text = Encoding.UTF8.GetString(files[index]);
            byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
            foreach (var bytes in new[] { null, Array.Empty<byte>(), new byte[] { 0xff }, Bytes("{"), Bytes(text + "{}"),
                Bytes(text.Insert(1, "\"version\":1,")), Bytes(text.Insert(1, "\"extra\":1,")),
                Bytes(text.Insert(1, "/*comment*/")), Bytes(text.Insert(text.LastIndexOf('}'), ",")) })
            {
                files[index] = bytes;
                Assert.Throws<InvalidDataException>(() => Parse(files));
            }
        }

        [TestCase(0, "preview.move", "true")]
        [TestCase(0, "fields[0].title", "0")]
        [TestCase(0, "fields[2].survival.waves[0].enemies[0].id", "'s1_enemy_1'")]
        [TestCase(0, "fields[6].boss.phases", "null")]
        [TestCase(0, "fields[8].effects.D6.amount", "false")]
        [TestCase(0, "fields[0].layout", "'other'")]
        [TestCase(0, "fields[0].initial[0].unit", "'guard'")]
        [TestCase(0, "fields[0].initial[0].id", "'unrelated'")]
        [TestCase(1, "version", "2")]
        [TestCase(1, "cards[1].id", "'brace'")]
        [TestCase(1, "cards[0].effect", "'Unknown'")]
        [TestCase(1, "cards[0].levels[0].amount", "-1")]
        [TestCase(1, "heroes[1].id", "'aldric'")]
        [TestCase(1, "heroes[0].hp", "0")]
        [TestCase(1, "enemies[1].basicMoveId", "'missing'")]
        [TestCase(1, "heroes[0].starterDeck[0]", "'missing'")]
        [TestCase(1, "heroes[0].starterDeck[1]", "'a01'")]
        [TestCase(1, "inventory.a01.level", "2")]
        [TestCase(1, "inventory.a01.baseId", "'missing'")]
        [TestCase(2, "missionId", "'m2'")]
        [TestCase(2, "version", "2")]
        [TestCase(2, "candidates[1].id", "'knight_cut'")]
        [TestCase(2, "candidates[0].destination", "'D00'")]
        [TestCase(2, "candidates[1].heroId", "'blade'")]
        [TestCase(2, "candidates[0].targetId", "'m2_enemy_1'")]
        [TestCase(2, "candidates[0].moveCardId", "'blade_step'")]
        public void MalformedDefinitionsDoNotProducePartialContent(int index, string path, string value)
        {
            var files = Files();
            var data = JObject.Parse(Encoding.UTF8.GetString(files[index]));
            data.SelectToken(path).Replace(JToken.Parse(value));
            files[index] = Encoding.UTF8.GetBytes(data.ToString());
            Assert.Throws<InvalidDataException>(() => Parse(files));
        }

        [Test]
        public void UnavailableRecommendationOrUnconfiguredMissionKeepsOrdinaryDeal()
        {
            var files = Files();
            files[2] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(files[2]).Replace("\"D5\"", "\"Z42\""));
            var content = Parse(files);
            var backend = new LocalGameBackend(content, seed: () => 42);
            var store = new InMemoryBattleStore();
            BattleSession Open(string mission) => BattleSession.Start(store, backend,
                content.PrepareDeployment(mission).Request(LocalGameBackend.TestAccountId, mission)).Session;
            var session = Open("m1");
            Assert.That(session.Current.Opening.Fallback, Is.EqualTo(OpeningFallback.NoValidCandidate));
            var ordinary = Open("m2");
            Assert.That(ordinary.Current.Opening.UsedOrdinaryDeal, Is.True);
            Assert.That(ordinary.Current.TutorialVersion, Is.Null);
            Assert.That(ordinary.Current.Heroes["aldric"].Hand.Select(c => c.CopyId),
                Is.EqualTo(new[] { "a04", "a05", "a11", "a08" }));
        }
    }
}
