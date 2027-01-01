using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Game.App;
using Game.Bootstrap;
using Game.View;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.GridView.Tests
{
    [Category("GridView")]
    public sealed class BattleSceneTests
    {
        private const string ScenePath = "Assets/Scenes/Battle.unity";
        private Scene scene;
        private BattleScene entry;
        private BattlefieldPresenter board;
        private Camera camera;

        [SetUp]
        public void Open()
        {
            scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            entry = Component<BattleScene>();
            board = Component<BattlefieldPresenter>();
            camera = Component<Camera>();
        }

        private T Component<T>() where T : UnityEngine.Component =>
            scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<T>()).Single();

        [TearDown]
        public void Close()
        {
            if (board) board.Clear();
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
        }

        [Test]
        public void DevelopmentProfilesShareTheBattleEntryPoint()
        {
            foreach (string name in new[] { "WindowsDev", "AndroidDev" })
            {
                var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>($"Assets/Settings/Build Profiles/{name}.asset");
                Assert.That(profile.overrideGlobalScenes, Is.False, name);
                Assert.That(profile.GetScenesForBuild().First(s => s.enabled).path, Is.EqualTo(ScenePath), name);
            }
        }

        [Test]
        public async Task SharedStartSceneBuildsTheCanonicalTutorial()
        {
            Assert.That(EditorBuildSettings.scenes.First(s => s.enabled).path, Is.EqualTo(ScenePath));
            Assert.That(entry.BattlefieldId, Is.EqualTo("m1"));
            await entry.InitializeAsync(entry.BattlefieldId);
            var field = board.Field;
            Assert.That((field.Id, field.LayoutId, field.ContentVersion), Is.EqualTo(("m1", "narvan_m1", 1)));
            Assert.That((field.Columns, field.Rows), Is.EqualTo((8, 8)));
            Assert.That(field.Combatants.Select(c => c.Id), Is.EqualTo(new[]
                { "aldric", "lyra", "thorgar", "m1_enemy_1", "m1_enemy_2", "m1_enemy_3" }));
            Assert.That(field.Combatants.Select(c => (c.Position.X, c.Position.Y)), Is.EqualTo(new[]
                { (3, 6), (2, 6), (4, 6), (3, 3), (1, 1), (6, 1) }));
            foreach (var unit in field.Combatants)
            {
                var cell = field.CellAt(unit.Position);
                Assert.That(cell.Walkable, Is.True);
                Assert.That(cell.Occupant, Is.SameAs(unit));
            }
            var cells = from y in Enumerable.Range(0, field.Rows)
                        from x in Enumerable.Range(0, field.Columns) select field.CellAt(new(x, y));
            Assert.That(cells.Count(c => c.Walkable), Is.EqualTo(60));
            Assert.That(board.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(5));
            var oak = Feature(1, 3, "oak", false);
            var tree = Feature(6, 4, "tree", false);
            var first = Feature(1, 5, "log", true);
            var second = Feature(5, 2, "log", true);
            Assert.That(first.sharedMesh, Is.SameAs(second.sharedMesh));
            Assert.That(oak.sharedMesh, Is.Not.SameAs(tree.sharedMesh));
            foreach (var tall in new[] { oak, tree })
                Assert.That(tall.sharedMesh.bounds.size.y, Is.GreaterThan(first.sharedMesh.bounds.size.y));
            for (int y = 6; y > 4; --y)
            {
                Assert.That(field.CellAt(new(3, y - 1)).Walkable, Is.True);
                var step = board.Grid.CellToWorld(new(3, y - 1)) - board.Grid.CellToWorld(new(3, y));
                Assert.That(step, Is.EqualTo(Vector3.forward * board.Grid.CellSize));
            }
        }

        private MeshFilter Feature(int x, int y, string id, bool transparent)
        {
            var position = new CellPosition(x, y);
            var cell = board.Field.CellAt(position);
            Assert.That((cell.TerrainId, cell.Walkable, cell.Transparent), Is.EqualTo((id, false, transparent)));
            var centre = board.Grid.CellToWorld(position);
            Assert.That(board.Grid.TryWorldToCell(centre, out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(position));
            return board.GetComponentsInChildren<MeshFilter>().Single(f => f.transform.position == centre);
        }

        [TestCase("m1", 8, 8, 16f / 9)]
        [TestCase("s1", 10, 10, 4f / 3)]
        [TestCase("s3", 11, 9, 16f / 9)]
        [TestCase("m5", 11, 10, 2f)]
        public async Task EntireBoardFitsAndEveryCentreRoundTrips(string id, int columns, int rows, float aspect)
        {
            camera.aspect = aspect;
            board.transform.position = new Vector3(-15, 2, -11);
            await entry.InitializeAsync(id);
            Assert.That((board.Grid.Columns, board.Grid.Rows), Is.EqualTo((columns, rows)));
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
            {
                var cell = new CellPosition(x, y);
                Assert.That(board.Grid.TryWorldToCell(board.Grid.CellToWorld(cell), out var result), Is.True);
                Assert.That(result, Is.EqualTo(cell));
            }
            var floor = board.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh;
            Assert.That(floor.bounds.size.x, Is.EqualTo(columns * board.Grid.CellSize).Within(.0001f));
            Assert.That(floor.bounds.size.z, Is.EqualTo(rows * board.Grid.CellSize).Within(.0001f));
            foreach (var renderer in board.GetComponentsInChildren<MeshRenderer>())
            {
                Assert.That(renderer.sharedMaterial.shader.isSupported, Is.True);
                Assert.That(renderer.sharedMaterial.mainTexture, Is.Not.Null);
                var bounds = renderer.bounds;
                foreach (var point in new[] { bounds.min, bounds.max })
                {
                    var viewport = camera.WorldToViewportPoint(point);
                    Assert.That(viewport.x, Is.InRange(.01f, .99f));
                    Assert.That(viewport.y, Is.InRange(.01f, .99f));
                    Assert.That(viewport.z, Is.InRange(camera.nearClipPlane, camera.farClipPlane));
                }
            }
            Assert.That(board.GetComponentsInChildren<Collider>(), Is.Empty);
        }

        [Test]
        public async Task OnlyTheLatestInitializationKeepsGeometry()
        {
            var first = entry.InitializeAsync("s3");
            var second = entry.InitializeAsync("m1");
            await Task.WhenAll(first, second);
            Assert.That(board.Field.Id, Is.EqualTo("m1"));
            Assert.That(board.transform.childCount, Is.EqualTo(1));
            Assert.That(board.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(5));
        }

        [Test]
        public async Task ClosingTheSceneDuringLoadDiscardsTheResult()
        {
            var loading = entry.InitializeAsync("m1");
            EditorSceneManager.ClosePreviewScene(scene);
            await loading;
            Assert.That(!entry && !board, Is.True);
        }

        [Test]
        public async Task WaterAndBridgeRemainDistinctWithoutObstacleMeshes()
        {
            await entry.InitializeAsync("s1");
            var water = board.Field.CellAt(new(0, 4));
            var bridge = board.Field.CellAt(new(2, 4));
            Assert.That((water.TerrainId, water.Walkable, water.Transparent), Is.EqualTo(("water", false, true)));
            Assert.That((bridge.TerrainId, bridge.Walkable), Is.EqualTo(("bridge", true)));
            Assert.That(board.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(11));
        }

        private sealed class Fixture : IBattlefieldSource
        {
            public TerrainTile Tile;
            public BattlefieldDefinition Read(string id) => new(id, "isolated", 1, 10, 8, new[] { Tile },
                new[] { new CombatantStart("p", Team.Player, new(0, 0), Facing.North, 1, 1, 0, 0),
                        new CombatantStart("e", Team.Enemy, new(9, 7), Facing.South, 1, 1, 0, 0) });
        }

        [Test]
        public void SurfaceChangesAreVisibleAtTheSameLogicalCell()
        {
            var source = new Fixture();
            var reader = new BattlefieldReader(source);
            var position = new CellPosition(4, 3);
            Vector2[] Surface(string id, bool walkable)
            {
                source.Tile = new TerrainTile(position, id, walkable, true);
                board.Show(reader.Read("fixture"), camera);
                Assert.That(board.Field.CellAt(position).TerrainId, Is.EqualTo(id));
                Assert.That(board.Field.CellAt(position).Walkable, Is.EqualTo(walkable));
                return board.GetComponentsInChildren<MeshFilter>().Single().sharedMesh.uv;
            }

            var water = Surface("water", false);
            Assert.That(Surface("pit", false), Is.Not.EqualTo(water));
            var bridge = Surface("bridge", true);
            Assert.That(bridge, Is.Not.EqualTo(water));
            Assert.That(Surface("sand", true), Is.Not.EqualTo(bridge));
        }

        [Test]
        public void ChangedDataReplacesGeometryAndClearReleasesOnlyOwnedResources()
        {
            var source = new Fixture { Tile = new TerrainTile(new(2, 5), "unknown", false, true) };
            var reader = new BattlefieldReader(source);
            board.Show(reader.Read("fixture"), camera);
            var low = Feature(2, 5, "unknown", true).sharedMesh;
            source.Tile = new TerrainTile(new(9, 3), "unknown", false, false);
            board.Show(reader.Read("fixture"), camera);
            var high = Feature(9, 3, "unknown", false).sharedMesh;
            Assert.That(high.bounds.size.y, Is.GreaterThan(low.bounds.size.y));
            Assert.That(board.transform.childCount, Is.EqualTo(1));
            Assert.That(board.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(2));
            source.Tile = new TerrainTile(new(9, 3), "unknown", true, true);
            board.Show(reader.Read("fixture"), camera);
            var floor = board.GetComponentsInChildren<MeshFilter>().Single().sharedMesh;
            board.Clear();
            board.Clear();
            Assert.That(board.transform.childCount, Is.Zero);
            Assert.That(board.Field, Is.Null);
            Assert.That(board.Grid, Is.Null);
            Assert.That(!floor && low && high, Is.True);
        }

        [Test]
        public async Task MissingObstacleAfterPartialConstructionReleasesTheFloorAndFeatures()
        {
            var serialized = new SerializedObject(board);
            serialized.FindProperty("tree").objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            try
            {
                await entry.InitializeAsync("m1");
                Assert.Fail("Missing tree mesh was accepted.");
            }
            catch (InvalidOperationException error) { Assert.That(error.Message, Does.Contain("tree")); }
            Assert.That(board.Field, Is.Null);
            Assert.That(board.Grid, Is.Null);
            Assert.That(board.transform.childCount, Is.Zero);
        }

        [Test]
        public async Task UnknownMissionAndMissingResourcesLeaveNoPartialBoard()
        {
            try
            {
                await entry.InitializeAsync("absent");
                Assert.Fail("Unexpected fallback battlefield.");
            }
            catch (KeyNotFoundException error) { Assert.That(error.Message, Does.Contain("absent")); }
            var serialized = new SerializedObject(board);
            serialized.FindProperty("material").objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            try
            {
                await entry.InitializeAsync("m1");
                Assert.Fail("Missing material was accepted.");
            }
            catch (InvalidOperationException error) { Assert.That(error.Message, Does.Contain("material")); }
            Assert.That(board.transform.childCount, Is.Zero);
        }

        [Test]
        public void ViewUsesOnlyAppAndPlayerExcludesEditorAssemblies()
        {
            var references = typeof(BattlefieldPresenter).Assembly.GetReferencedAssemblies().Select(a => a.Name);
            Assert.That(references.Where(n => n.StartsWith("Game.")), Is.EquivalentTo(new[] { "Game.App" }));
            Assert.That(references.Any(n => n.StartsWith("UnityEditor")), Is.False);
            var player = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .Select(a => a.name).ToArray();
            Assert.That(player, Does.Contain("Game.View").And.Contain("Game.Bootstrap"));
            Assert.That(player, Does.Not.Contain("Game.Editor").And.Not.Contain("Game.GridView.Tests"));
        }
    }
}
