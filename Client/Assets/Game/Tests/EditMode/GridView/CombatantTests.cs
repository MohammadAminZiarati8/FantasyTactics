using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Game.App;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.GridView.Tests
{
    public sealed partial class BattleSceneTests
    {
        private Color Tint(string id, bool ring = true)
        {
            var model = Units.Find(id);
            var renderer = (ring ? model.Find("Ring") : model).GetComponent<MeshRenderer>();
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties, ring ? 0 : 1);
            return properties.GetColor("_Tint");
        }

        [Test]
        public async Task EachInstanceKeepsItsOwnRingAndHiddenColour()
        {
            await entry.InitializeAsync("m1");
            const string first = "m1_enemy_1", second = "m1_enemy_2", bow = "m1_enemy_3";
            var yellow = Tint("aldric");
            var green = Tint("lyra");
            var red = Tint(first);
            Assert.That(yellow.r > yellow.b && yellow.g > yellow.b, Is.True);
            Assert.That(green.g, Is.GreaterThan(green.r));
            Assert.That(red.r, Is.GreaterThan(red.g));
            Assert.That(Tint("thorgar"), Is.EqualTo(green));
            var a = Units.Find(first).GetComponent<MeshRenderer>();
            var b = Units.Find(second).GetComponent<MeshRenderer>();
            Assert.That(a, Is.Not.SameAs(b));
            Assert.That(a.sharedMaterials, Is.EqualTo(b.sharedMaterials));
            Assert.That(Terrain.GetComponent<MeshRenderer>().sharedMaterials.Length, Is.EqualTo(1));
            foreach (Transform obstacle in Terrain)
                Assert.That(obstacle.GetComponent<MeshRenderer>().sharedMaterials[1].FindPass("ObstacleMask"), Is.Zero);

            foreach (var active in new[] { first, second, bow })
            {
                var inspected = active == first ? second : first;
                board.SetHighlights(active, inspected);
                Assert.That(Tint("aldric"), Is.EqualTo(green));
                foreach (var id in new[] { first, second, bow, "aldric" })
                {
                    Color expected = id == active ? yellow : id == "aldric" ? green : red;
                    var hidden = Tint(id, false);
                    Assert.That(hidden.a, Is.InRange(.1f, 1));
                    hidden.a = expected.a;
                    Assert.That(hidden, Is.EqualTo(expected), id);
                    if (id == inspected)
                    {
                        Assert.That(Tint(id).a, Is.GreaterThan(red.a));
                        expected.a = Tint(id).a;
                    }
                    Assert.That(Tint(id), Is.EqualTo(expected), id);
                }
                board.SetHighlights(active, active);
                Assert.That(Tint(active).a, Is.GreaterThan(yellow.a));
                Assert.That(Tint(inspected), Is.EqualTo(red));
                board.SetHighlights(active);
                Assert.That(Tint(active), Is.EqualTo(yellow));
            }
            Assert.Throws<ArgumentException>(() => board.SetHighlights(first, "absent"));
            Assert.Throws<ArgumentException>(() => board.SetHighlights("absent"));
            Assert.That(Tint(bow), Is.EqualTo(yellow));
            board.SetHighlights(null);
            Assert.That(Tint(bow), Is.EqualTo(red));
        }

        [Test]
        public async Task CampaignRolePicksTheBowEvenForANamedUnitInTheSecondSlot()
        {
            await entry.InitializeAsync("m7");
            var clerk = Units.Find("m7_enemy_2");
            var guard = Units.Find("m7_enemy_1");
            Assert.That(clerk.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(Model("Archer")));
            Assert.That(guard.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(Model("Bandit")));
        }

        [Test]
        public async Task RaisedStairStartClearsTheMiddleTreadAndTheRingClearsTheTop()
        {
            await entry.InitializeAsync("m9");
            var start = board.Field.CellAt(new(7, 2));
            Assert.That(start.TerrainId, Is.EqualTo("stairs"));
            var model = Units.Find(start.Occupant.Id);
            Assert.That(model.localPosition.y, Is.EqualTo(.058f).Within(.0001f));
            Assert.That(model.Find("Ring").position.y, Is.GreaterThan(.08f));
        }

        [TestCase(Facing.North, 0, 1)]
        [TestCase(Facing.East, 1, 0)]
        [TestCase(Facing.South, 0, -1)]
        [TestCase(Facing.West, -1, 0)]
        public void BodyAndTriangleFollowTheGridAndRaisedSurface(Facing facing, int x, int z)
        {
            var root = board.transform;
            root.SetPositionAndRotation(new(-5, 6, 8), Quaternion.Euler(13, 69, 5));
            root.localScale = new Vector3(1, 2, .75f);
            var serialized = new SerializedObject(board);
            serialized.FindProperty("cellSize").floatValue = 1.7f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var source = new Fixture { Direction = facing, Tile = new TerrainTile(new(0, 0), "stoneBridge", true, true) };
            board.Show(new BattlefieldReader(source).Read("fixture"), camera, FixtureModels());
            var body = Units.Find("p");
            var ring = body.Find("Ring");
            Assert.That(Vector3.Distance(body.position, board.Grid.CellToWorld(new(0, 0), .025f * 1.7f)), Is.LessThan(1e-5f));
            Assert.That(body.localScale, Is.EqualTo(Vector3.one * 1.7f));
            var expected = root.TransformDirection(x, 0, z);
            camera.transform.RotateAround(root.position, root.up, 90);
            Assert.That(Vector3.Angle(body.forward, expected), Is.LessThan(.05f));
            Assert.That(Vector3.Angle(ring.forward, expected), Is.LessThan(.05f));
            var tip = ring.GetComponent<MeshFilter>().sharedMesh.vertices.OrderByDescending(v => v.z).First();
            Assert.That(tip.x, Is.EqualTo(0).Within(.0001f));
            Assert.That(tip.z, Is.GreaterThan(.4f));
        }

        [Test]
        public async Task ModelSwapAndRepeatedLoadReleaseOnlyOwnedMeshes()
        {
            await entry.InitializeAsync("m1");
            var old = Units.Find("lyra");
            var oldRing = old.Find("Ring").GetComponent<MeshFilter>().sharedMesh;
            var asset = old.GetComponent<MeshFilter>().sharedMesh;
            var original = board.Field;
            var models = original.Combatants.ToDictionary(c => c.Id, c => Units.Find(c.Id).GetComponent<MeshFilter>().sharedMesh);
            models["m1_enemy_2"] = Model("Archer");
            board.Show(original, camera, models, "m1_enemy_2");
            Assert.That(!old && !oldRing && asset, Is.True);
            Assert.That(board.Field, Is.SameAs(original));
            Assert.That(Units.Find("m1_enemy_2").GetComponent<MeshFilter>().sharedMesh, Is.SameAs(Model("Archer")));
            Assert.That(Units.Find("m1_enemy_1").GetComponent<MeshFilter>().sharedMesh, Is.SameAs(Model("Bandit")));
            Assert.That(Tint("m1_enemy_1"), Is.Not.EqualTo(Tint("m1_enemy_2")));
            await entry.InitializeAsync("s3");
            Assert.That(Units.childCount, Is.EqualTo(8));
            Assert.That(Units.Find("m1_enemy_2"), Is.Null);
            await entry.InitializeAsync("m1");
            Assert.That(Units.childCount, Is.EqualTo(6));
            Assert.That(Tint("m1_enemy_1"), Is.EqualTo(Tint("m1_enemy_2")));
            board.Clear();
            Assert.That(board.transform.childCount, Is.Zero);
            Assert.That(asset, Is.Not.Null);
        }

        [Test]
        public void MissingExtraOrNullModelsDoNotLeavePartialUnits()
        {
            var source = new Fixture { Tile = new TerrainTile(new(1, 1), "low", false, true) };
            var field = new BattlefieldReader(source).Read("test");
            void Reject(Dictionary<string, Mesh> models, string id)
            {
                var error = Assert.Throws<ArgumentException>(() => board.Show(field, camera, models));
                Assert.That(error.Message, Does.Contain($"'{id}'"));
                Assert.That(board.transform.childCount, Is.Zero);
                Assert.That(board.Field, Is.Null);
            }
            var invalid = FixtureModels();
            invalid.Remove("e");
            Reject(invalid, "e");
            invalid.Add("e", null);
            Reject(invalid, "e");
            invalid = FixtureModels();
            invalid.Add("unused", Model("Archer"));
            Reject(invalid, "unused");
        }

        [TestCase("ring")]
        [TestCase("silhouette")]
        [TestCase("obstacleMask")]
        [TestCase("body")]
        public void MissingCombatantMaterialFailsWithItsName(string field)
        {
            var serialized = new SerializedObject(board);
            serialized.FindProperty("combatants." + field).objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var source = new Fixture { Tile = new TerrainTile(new(1, 1), "low", false, true) };
            var error = Assert.Throws<InvalidOperationException>(() =>
                board.Show(new BattlefieldReader(source).Read("test"), camera, FixtureModels()));
            Assert.That(error.Message, Does.Contain(field));
            Assert.That(board.transform.childCount, Is.Zero);
        }
    }
}
