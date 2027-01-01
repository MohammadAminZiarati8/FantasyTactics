using System;
using System.Collections.Generic;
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
    public sealed class CampaignTests
    {
        private static string Canonical => Path.GetFullPath(Path.Combine(Application.dataPath,
            "..", "..", "Content", "Campaign-Fields.json"));

        private static JObject Data() => JObject.Parse(File.ReadAllText(Canonical));
        private static CampaignContent Parse(JObject data) =>
            CampaignContent.Parse(Encoding.UTF8.GetBytes(data.ToString()));

        private static (string Id, InitialStats Stats)[] Players(int count) =>
            Enumerable.Range(1, count).Select(i =>
                ($"fixture_{i}", new InitialStats(Facing.North, 10, 9, i, 5))).ToArray();

        private static InitialStats Enemy(EnemySpawn spawn) =>
            new(Facing.South, 7, spawn.Role == "bow" ? 4 : 6, 0, 3);

        [Test]
        public async Task EditorLoadsCanonicalTutorialThroughBootstrap()
        {
            var campaign = await CampaignFiles.LoadAsync();
            var field = campaign.Field("m1");
            Assert.That(field.Region, Is.EqualTo("forest"));
            Assert.That(field.Objective, Is.EqualTo(MissionObjective.EliminateEnemies));
            Assert.That(field.Difficulty, Is.EqualTo(MissionDifficulty.Easy));
            Assert.That(field.Starts, Is.EqualTo(new[]
                { new CellPosition(3, 6), new CellPosition(2, 6), new CellPosition(4, 6) }));
            Assert.That(field.Initial.Select(e => e.Role), Is.EqualTo(new[] { "blade", "blade", "bow" }));
            Assert.That(field.Initial.Select(e => e.Unit), Is.EqualTo(new[] { "blade", "blade", "bow" }));

            BattlefieldReader reader = await CampaignBootstrap.LoadAsync(Players(3), Enemy);
            var view = reader.Read("m1");
            Assert.That(view.Id, Is.EqualTo("m1"));
            Assert.That(view.LayoutId, Is.EqualTo("narvan_m1"));
            Assert.That(view.ContentVersion, Is.EqualTo(1));
            Assert.That((view.Columns, view.Rows), Is.EqualTo((8, 8)));
            Assert.That(view.Combatants.Select(c => c.Id), Is.EqualTo(new[]
                { "fixture_1", "fixture_2", "fixture_3", "m1_enemy_1", "m1_enemy_2", "m1_enemy_3" }));
            Assert.That(view.Combatants.Select(c => c.Position), Is.EqualTo(field.Starts.Concat(new[]
                { new CellPosition(3, 3), new CellPosition(1, 1), new CellPosition(6, 1) })));
            Assert.That(view.Combatants[1].Shield, Is.EqualTo(2));
            Assert.That(view.Combatants[5].Hp, Is.EqualTo(4));
            foreach (var unit in view.Combatants)
            {
                Assert.That(view.CellAt(unit.Position).Occupant, Is.SameAs(unit));
                Assert.That(unit.Facing, Is.EqualTo(unit.Team == Team.Player ? Facing.North : Facing.South));
            }
            Assert.Throws<NotSupportedException>(() => ((IList<CombatantStart>)view.Combatants).Clear());
            Assert.That(view.CellAt(new CellPosition(3, 5)).Occupant, Is.Null);
            var cells = from y in Enumerable.Range(0, view.Rows)
                        from x in Enumerable.Range(0, view.Columns)
                        select view.CellAt(new CellPosition(x, y));
            Assert.That(cells.Count(cell => cell.Walkable), Is.EqualTo(60));
            Assert.That(cells.Count(cell => cell.Occupant != null), Is.EqualTo(6));
            Obstacle(1, 3, "oak", false);
            Obstacle(6, 4, "tree", false);
            Obstacle(1, 5, "log", true);
            Obstacle(5, 2, "log", true);

            void Obstacle(int x, int y, string id, bool transparent)
            {
                var cell = view.CellAt(new CellPosition(x, y));
                Assert.That(cell.TerrainId, Is.EqualTo(id));
                Assert.That(cell.Walkable, Is.False);
                Assert.That(cell.Transparent, Is.EqualTo(transparent));
            }
        }

        [Test]
        public void AllCanonicalFieldsMatchTheirSourceIncludingRectanglesAndSpecialTerrain()
        {
            var data = Data();
            var campaign = Parse(data);
            Assert.That(data["fields"].Count(), Is.EqualTo(15));
            foreach (var map in data["fields"])
            {
                var id = (string)map["id"];
                var field = campaign.Field(id);
                var reader = new BattlefieldReader(new CampaignSource(campaign, Players(field.Starts.Count), Enemy));
                var view = reader.Read(id);
                Assert.That(view.LayoutId, Is.EqualTo((string)map["layout"]), id);
                Assert.That(view.ContentVersion, Is.EqualTo((int)data["version"]), id);
                Assert.That(view.Columns, Is.EqualTo((int)map["columns"]), id);
                Assert.That(view.Rows, Is.EqualTo((int)map["rows"]), id);
                Assert.That(field.Region, Is.EqualTo((string)map["region"]), id);
                Assert.That(field.TargetId, Is.EqualTo((string)map["target"]), id);
                Assert.That(field.SurvivalUntil, Is.EqualTo((int?)map["survival"]?["until"]), id);
                Assert.That(field.Objective, Is.EqualTo(map["survival"] != null ? MissionObjective.Survive :
                    map["target"] != null ? MissionObjective.EliminateTarget : MissionObjective.EliminateEnemies), id);
                Assert.That(view.Combatants.Select(c => Label(c.Position)), Is.EqualTo(
                    map["starts"].Values<string>().Concat(map["initial"].Select(e => (string)e["cell"]))), id);
                Assert.That(field.Initial.Select(e => (e.Id, e.Role, e.Unit)), Is.EqualTo(
                    map["initial"].Select(e => ((string)e["id"], (string)e["role"], (string)e["unit"]))), id);
                Assert.That(view.Combatants.Where(c => c.Team == Team.Enemy).Select(c => c.Id),
                    Is.EqualTo(field.Initial.Select(e => e.Id)), id);
                var tiles = ((JObject)map["tiles"]).Properties().SelectMany(group =>
                    group.Value.Values<string>().Select(label => (label, group.Name))).ToDictionary(t => t.label, t => t.Name);
                for (int y = 0; y < view.Rows; ++y)
                for (int x = 0; x < view.Columns; ++x)
                {
                    var cell = view.CellAt(new CellPosition(x, y));
                    tiles.TryGetValue(Label(cell.Position), out var tile);
                    var spec = tile == null ? null : data["tiles"][tile];
                    Assert.That(cell.TerrainId, Is.EqualTo(tile), id);
                    Assert.That(cell.Walkable, Is.EqualTo((bool?)spec?["walkable"] ?? true), id);
                    Assert.That(cell.Transparent, Is.EqualTo((bool?)spec?["transparent"] ?? true), id);
                }
            }

            static string Label(CellPosition p) => $"{(char)('A' + p.X)}{p.Y + 1}";
        }

        [Test]
        public void ChangedLayoutAndRosterDriveTheViewIndependentlyOfPreview()
        {
            var data = Data();
            data["preview"]["teamSize"] = 99;
            var map = data["fields"][0];
            map["columns"] = 10;
            map["starts"] = new JArray("J8");
            map["initial"][0]["cell"] = "C6";
            map["tiles"]["oak"][0] = "I8";
            var campaign = Parse(data);
            var source = new CampaignSource(campaign, Players(1), Enemy);
            var view = new BattlefieldReader(source).Read("m1");
            Assert.That(view.Combatants.Count, Is.EqualTo(4));
            Assert.That(view.CellAt(new CellPosition(9, 7)).Occupant.Team, Is.EqualTo(Team.Player));
            Assert.That(view.CellAt(new CellPosition(2, 5)).Occupant.Id, Is.EqualTo("m1_enemy_1"));
            Assert.That(view.CellAt(new CellPosition(3, 3)).Occupant, Is.Null);
            Assert.That(view.CellAt(new CellPosition(8, 7)).TerrainId, Is.EqualTo("oak"));
            Assert.That(view.CellAt(new CellPosition(1, 3)).Walkable, Is.True);
            Assert.Throws<ArgumentException>(() => new CampaignSource(campaign, Players(2), Enemy).Read("m1"));
            Assert.That(Assert.Throws<KeyNotFoundException>(() => source.Read("M1")).Message, Does.Contain("M1"));
        }

        [TestCase("", "empty")]
        [TestCase("   ", "empty")]
        [TestCase("{", "JSON")]
        [TestCase("{\"version\":1,\"version\":1}", "JSON")]
        [TestCase("{\"version\":2}", "version 2")]
        [TestCase("{\"version\":\"1\"}", "Integer")]
        [TestCase("{}", "version")]
        public void RejectsUnreadableDocuments(string json, string reason)
        {
            var error = Assert.Throws<InvalidDataException>(() => CampaignContent.Parse(Encoding.UTF8.GetBytes(json)));
            Assert.That(error.Message, Does.Contain(reason));
        }

        [TestCase("id", null, "fields[0]")]
        [TestCase("columns", "0", "columns")]
        [TestCase("columns", "27", "columns")]
        [TestCase("rows", "2147483648", "rows")]
        [TestCase("rows", "-1", "rows")]
        [TestCase("layout", "false", "layout")]
        [TestCase("starts", "[]", "starts")]
        [TestCase("starts[1]", "'D7'", "D7")]
        [TestCase("starts[1]", "'B4'", "B4")]
        [TestCase("starts[0]", "'D0'", "D0")]
        [TestCase("starts[0]", "'D07'", "D07")]
        [TestCase("starts[0]", "'d7'", "d7")]
        [TestCase("starts[0]", "'D7 '", "D7 ")]
        [TestCase("starts[0]", "7", "String")]
        [TestCase("tiles", null, "tiles")]
        [TestCase("tiles.log[0]", "'B4'", "B4")]
        [TestCase("tiles.log[0]", "'F3'", "F3")]
        [TestCase("tiles.log[0]", "'I1'", "I1")]
        [TestCase("tiles.oak", "false", "tiles.oak")]
        [TestCase("initial", "[]", "initial")]
        [TestCase("initial[0]", "null", "Object")]
        [TestCase("initial[0].id", "''", "id")]
        [TestCase("initial[0].id", "'m1_enemy_2'", "m1_enemy_2")]
        [TestCase("initial[0].cell", "'A9'", "A9")]
        [TestCase("initial[0].cell", "'D7'", "D7")]
        [TestCase("initial[0].role", "'unknown'", "role")]
        [TestCase("initial[0].unit", "'unknown'", "unit")]
        [TestCase("region", "'unknown'", "region")]
        [TestCase("goal", "'unknown'", "goal")]
        [TestCase("diff", "'unknown'", "diff")]
        public void InvalidFieldIdentifiesTheProblem(string path, string replacement, string reason)
        {
            var data = Data();
            var value = data["fields"][0].SelectToken(path);
            if (replacement == null) value.Parent.Remove();
            else value.Replace(JToken.Parse(replacement));
            var error = Assert.Throws<InvalidDataException>(() => Parse(data));
            Assert.That(error.Message, Does.Contain(reason));
            if (path != "id") Assert.That(error.Message, Does.Contain("m1"));
        }

        [Test]
        public void RequiresDefinedTilesAndBooleanFlags()
        {
            var data = Data();
            data["tiles"]["oak"]["walkable"] = "false";
            Assert.That(Assert.Throws<InvalidDataException>(() => Parse(data)).Message, Does.Contain("walkable"));
            data["tiles"]["oak"].Parent.Remove();
            var error = Assert.Throws<InvalidDataException>(() => Parse(data));
            Assert.That(error.Message, Does.Contain("m1").And.Contain("oak"));
        }

        [TestCase("m3", "target", "'missing'", "target")]
        [TestCase("s1", "survival.until", "0", "until")]
        [TestCase("m2", "id", "'m1'", "Duplicate battlefield")]
        [TestCase("m2", "layout", "'narvan_m1'", "Duplicate layout")]
        public void InvalidLaterFieldsPreventPartialLoading(string id, string path, string value, string reason)
        {
            var data = Data();
            var map = data["fields"].Single(m => (string)m["id"] == id);
            map.SelectToken(path).Replace(JToken.Parse(value));
            Assert.That(Assert.Throws<InvalidDataException>(() => Parse(data)).Message, Does.Contain(reason));
        }
    }
}
