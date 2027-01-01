using System.Linq;
using System.Threading.Tasks;
using Game.App;
using Game.Bootstrap;
using Game.View;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools.Utils;

namespace Game.BattleInput.Tests
{
    [Category("BattleInput")]
    public sealed class BattleCameraTests
    {
        private Scene scene;
        private BattlefieldPresenter board;
        private Camera camera;
        private BattleCamera Rig => board.CameraRig;
        private Vector3 Eye => camera.transform.position;

        [SetUp]
        public void Open()
        {
            scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Battle.unity");
            board = Find<BattlefieldPresenter>();
            camera = Find<Camera>();
            camera.aspect = 16f / 9;
        }

        private T Find<T>() where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>()).Single();

        [TearDown]
        public void Close()
        {
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
        }

        [TestCase("UI/Click", "<Mouse>/leftButton", "<Touchscreen>/touch*/press")]
        [TestCase("UI/Point", "<Mouse>/position", "<Touchscreen>/touch*/position")]
        public void ProjectActionsDeliverBothMouseAndTouch(string name, string mouse, string touch)
        {
            var action = InputSystem.actions.FindAction(name, true);
            Assert.That(action.type, Is.EqualTo(InputActionType.PassThrough));
            Assert.That(action.bindings.Select(binding => binding.effectivePath), Does.Contain(mouse).And.Contain(touch));
        }

        [TestCase("m1", 16f / 9)]
        [TestCase("s1", 4f / 3)]
        [TestCase("s3", 20f / 9)]
        public async Task EveryCellPicksCorrectlyInFourViews(string id, float aspect)
        {
            Assert.That(Find<Game.View.BattleInput>().enabled, Is.True);
            board.transform.SetPositionAndRotation(new(-5, 3, 10), Quaternion.Euler(0, 27, 0));
            camera.aspect = aspect;
            await Find<BattleScene>().InitializeAsync(id);
            var initial = camera.transform.rotation;
            var grid = board.Grid;
            Assert.That(camera.transform.eulerAngles.x, Is.EqualTo(45).Within(.01f));
            var area = new Rect(.04f, .03f, .93f, .96f);
            Rig.SetView(area);
            for (int i = 0; i < 4; i++)
            {
                for (int y = 0; y < grid.Rows; y++)
                for (int x = 0; x < grid.Columns; x++)
                {
                    var cell = new CellPosition(x, y);
                    var world = grid.CellToWorld(cell);
                    Assert.That(area.Contains(camera.WorldToViewportPoint(world)), Is.True);
                    Assert.That(Rig.TryPick(camera.WorldToScreenPoint(world), out var result), Is.True);
                    Assert.That(result, Is.EqualTo(cell));
                }
                var rotation = camera.transform.rotation;
                Rig.Rotate(1);
                Rig.Tick(.1f);
                Assert.That(Quaternion.Angle(rotation, camera.transform.rotation), Is.InRange(1, 89));
                Assert.That(camera.transform.eulerAngles.x, Is.EqualTo(45).Within(.01f));
                Rig.Tick(1);
                Assert.That(Quaternion.Angle(rotation, camera.transform.rotation), Is.EqualTo(90).Within(.01f));
            }
            Assert.That(Quaternion.Angle(initial, camera.transform.rotation), Is.LessThan(.1f));
            var outside = camera.WorldToScreenPoint(board.transform.TransformPoint(Vector3.right * grid.Columns));
            Assert.That(Rig.TryPick(outside, out _), Is.False);
        }

        [Test]
        public async Task PanAndZoomTrackTheAnchorAfterRotationAndClampZoom()
        {
            await Find<BattleScene>().InitializeAsync("m1");
            Rig.Rotate(-1);
            Rig.Tick(1);
            var cell = new CellPosition(3, 4);
            var world = board.Grid.CellToWorld(cell);
            Vector2 start = camera.WorldToScreenPoint(world);
            var end = start + new Vector2(32, -40);
            Rig.Pan(start, end);
            Rig.Zoom(end, 2);
            Assert.That(Vector2.Distance(camera.WorldToScreenPoint(world), end), Is.LessThan(.1f));
            Assert.That(Rig.TryPick(end, out var picked), Is.True);
            Assert.That(picked, Is.EqualTo(cell));
            Rig.Zoom(end, 1000);
            float min = camera.orthographicSize;
            Assert.That(min, Is.Positive);
            Rig.Zoom(end, 2);
            Assert.That(camera.orthographicSize, Is.EqualTo(min));
            Rig.Rotate(1);
            Rig.Tick(1);
            Assert.That(camera.transform.eulerAngles.y, Is.EqualTo(0).Within(.01f));
        }

        [Test]
        public async Task FocusUsesMinimumShiftAndManualControlWinsUntilNextTurn()
        {
            await Find<BattleScene>().InitializeAsync("m1");
            Rig.Zoom(camera.pixelRect.center, 3);
            float zoom = camera.orthographicSize;
            var start = Eye;
            board.SetHighlights("m1_enemy_2");
            Rig.Tick(.1f);
            Assert.That(Eye, Is.Not.EqualTo(start));
            Rig.Pan(Vector2.zero, Vector2.one * 10);
            var interrupted = Eye;
            Rig.Tick(1);
            Assert.That(Eye, Is.EqualTo(interrupted));
            Rig.AutoFocus = false;
            board.SetHighlights("aldric");
            Rig.Tick(1);
            Assert.That(Eye, Is.EqualTo(interrupted));
            board.FocusOn("lyra");
            Rig.Tick(1);
            AssertVisible("lyra");
            Rig.AutoFocus = true;
            board.SetHighlights("m1_enemy_3");
            Rig.Tick(1);
            AssertVisible("m1_enemy_3");
            Assert.That(camera.orthographicSize, Is.EqualTo(zoom));
            var after = Eye;
            board.FocusOn("m1_enemy_3");
            Rig.Tick(1);
            Assert.That(Eye, Is.EqualTo(after).Using(Vector3ComparerWithEqualsOperator.Instance));
            board.SetHighlights("aldric");
            Rig.Tick(1);
            AssertVisible("aldric");
        }

        private void AssertVisible(string id)
        {
            var cell = board.Field.Combatants.Single(c => c.Id == id).Position;
            Vector2 point = camera.WorldToViewportPoint(board.Grid.CellToWorld(cell));
            Assert.That(new Rect(.01f, .01f, .98f, .98f).Contains(point), Is.True, id);
        }

        [Test]
        public async Task NearEdgeFocusMovesOnlyToMarginAndOnlyOnActiveChange()
        {
            await Find<BattleScene>().InitializeAsync("m1");
            var archer = board.transform.GetChild(0).Find("Combatants/m1_enemy_3").GetComponent<MeshRenderer>();
            float RightEdge() => camera.WorldToViewportPoint(archer.bounds.max).x;
            float shift = (.96f - RightEdge()) * camera.pixelWidth;
            Rig.Pan(camera.pixelRect.center, camera.pixelRect.center + shift * Vector2.right);
            Assert.That(RightEdge(), Is.EqualTo(.96f).Within(.001f));
            var visible = Eye;
            board.FocusOn("m1_enemy_3");
            Rig.Tick(1);
            Assert.That(Eye, Is.EqualTo(visible));
            board.SetHighlights("m1_enemy_3");
            Rig.Tick(1);
            Assert.That(RightEdge(), Is.EqualTo(.9f).Within(.001f));
            Rig.Pan(Vector2.zero, Vector2.right * 20);
            var moved = Eye;
            board.SetHighlights("m1_enemy_3", "aldric");
            Rig.Tick(1);
            Assert.That(Eye, Is.EqualTo(moved));
        }

        [Test]
        public async Task SelectionUsesLogicalCellAndIsClearedWhenBoardIsRebuilt()
        {
            var entry = Find<BattleScene>();
            await entry.InitializeAsync("m1");
            var cell = new CellPosition(3, 4);
            board.MarkCell(cell);
            Rig.Rotate(1);
            Rig.Tick(1);
            Rig.Zoom(camera.pixelRect.center, 2);
            Rig.Pan(Vector2.zero, Vector2.one * 10);
            Rig.SetView(new Rect(.08f, .05f, .9f, .9f));
            Assert.That(board.SelectedCell, Is.EqualTo(cell));
            var cursor = board.transform.GetChild(0).Find("Selected Cell");
            Assert.That(board.Grid.TryWorldToCell(cursor.position, out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(cell));
            var marker = cursor.GetComponent<MeshFilter>().sharedMesh;
            await entry.InitializeAsync("s3");
            Assert.That(board.SelectedCell, Is.Null);
            Assert.That(!marker, Is.True);
        }

        [Test]
        public async Task TutorialPreviewTracksTheSameCellsThroughCameraAndDestinationChanges()
        {
            await Find<BattleScene>().InitializeAsync("m1");
            var layout = board.transform.GetChild(0);
            var hero = layout.Find("Combatants/aldric");
            var d7 = new CellPosition(3, 6);
            var d5 = new CellPosition(3, 4);
            var b7 = new CellPosition(1, 6);
            Assert.That(layout.Find("Movement"), Is.Null);
            board.MarkCell(d7);
            board.BeginMovement(2);
            Assert.That(board.SelectedCell, Is.Null);
            var overlay = layout.Find("Movement");
            Assert.That(board.Movement.Destinations, Is.EquivalentTo(new CellPosition[] {
                new(3, 5), new(3, 7), d5, new(2, 5), new(4, 5), b7, new(5, 6), new(2, 7), new(4, 7) }));
            Assert.That(board.MarkCell(new CellPosition(3, 3)), Is.False);
            Assert.That(board.Movement.Preview, Is.Null);
            Assert.That(board.MarkCell(d5), Is.True);
            var first = board.Movement.Preview;
            Assert.That(first.Path, Is.EqualTo(new[] { d7, new CellPosition(3, 5), d5 }));
            Assert.That(first.Sight.Select(s => s.Visible), Is.EqualTo(new[] { true, true, true }));
            var ghost = overlay.Find("Ghost").GetComponent<MeshFilter>();
            Assert.That(ghost.sharedMesh, Is.SameAs(hero.GetComponent<MeshFilter>().sharedMesh));
            Assert.That(overlay.Find("Sight").childCount, Is.EqualTo(3));
            Assert.That(board.MarkCell(new CellPosition(2, 6)), Is.False);
            for (int turn = 0; turn < 4; turn++)
            {
                Rig.Rotate(1);
                Rig.Tick(1);
                Rig.Pan(Vector2.zero, Vector2.one * 10);
                Rig.Zoom(camera.pixelRect.center, 1.1f);
                Rig.SetView(new Rect(.08f, .05f, .9f, .9f));
                Assert.That(board.SelectedCell, Is.EqualTo(d5));
                Assert.That(board.Movement.Preview, Is.SameAs(first));
                Assert.That(ghost.transform.position, Is.EqualTo(board.Grid.CellToWorld(d5)));
            }
            Assert.That(board.MarkCell(b7), Is.True);
            Assert.That(board.Movement.Preview.Path, Is.EqualTo(new[] { d7, new CellPosition(2, 6), b7 }));
            Assert.That(board.Movement.Preview.Sight.Select(s => s.Visible), Is.EqualTo(new[] { true, false, true }));
            Assert.That(ghost.transform.position, Is.EqualTo(board.Grid.CellToWorld(b7)));
            board.MarkCell(b7);
            Assert.That(hero.position, Is.EqualTo(board.Grid.CellToWorld(d7)));
            Assert.That(board.Field.CellAt(b7).Occupant, Is.Null);
            var path = overlay.Find("Path").GetComponent<MeshFilter>().sharedMesh;
            board.CancelMovement();
            Assert.That(!path && !overlay, Is.True);
            Assert.That(board.SelectedCell, Is.Null);
            Assert.That(layout.Find("Selected Cell").gameObject.activeSelf, Is.False);
            Assert.That(hero.GetComponent<MeshFilter>().sharedMesh != null, Is.True);
        }

        [Test]
        public async Task ReopeningAndReloadingDoNotRetainAPreview()
        {
            var entry = Find<BattleScene>();
            await entry.InitializeAsync("m1");
            board.BeginMovement(2);
            board.CancelMovement();
            board.BeginMovement(2);
            board.MarkCell(new CellPosition(3, 4));
            var old = board.transform.GetChild(0).Find("Movement");
            await entry.InitializeAsync("s3");
            Assert.That(!old, Is.True);
            Assert.That(board.Movement, Is.Null);
            Assert.That(board.SelectedCell, Is.Null);
        }

        [Test]
        public async Task TurnDuringManualInputNeverQueuesDelayedFocus()
        {
            await Find<BattleScene>().InitializeAsync("m1");
            Rig.Zoom(camera.pixelRect.center, 3);
            Rig.Tick(1);
            var start = Eye;
            Rig.ManualControl = true;
            board.SetHighlights("m1_enemy_2");
            Rig.ManualControl = false;
            Rig.Tick(1);
            Assert.That(Eye, Is.EqualTo(start));
            Rig.Rotate(1);
            board.SetHighlights("m1_enemy_3");
            Rig.Rotate(-1);
            Rig.Tick(2);
            Assert.That(Eye, Is.EqualTo(start).Using(Vector3ComparerWithEqualsOperator.Instance));
        }

        [TestCase(1280, 960, 0, 0)]
        [TestCase(2400, 1080, 92, 0)]
        [TestCase(2400, 1080, 0, 92)]
        [TestCase(1920, 720, 16, 16)]
        public void ControlsAndFieldFitSafeArea(int width, int height, int left, int right)
        {
            var safe = Rect.MinMaxRect(left, 32, width - right, height - 12);
            var layout = new BattleLayout(width, height, safe, 320);
            Assert.That(layout.Left.xMin, Is.GreaterThanOrEqualTo(safe.xMin));
            Assert.That(layout.Right.xMax, Is.LessThanOrEqualTo(safe.xMax));
            Assert.That(layout.Left.width, Is.GreaterThanOrEqualTo(96));
            Assert.That(layout.Right.xMin, Is.GreaterThan(layout.Left.xMax));
            Assert.That(layout.Move.yMin, Is.GreaterThanOrEqualTo(safe.yMin));
            Assert.That(layout.Move.yMax, Is.LessThan(layout.Right.yMin));
            Assert.That(layout.Move.xMax, Is.LessThanOrEqualTo(safe.xMax));
            Assert.That(layout.View.xMin * width, Is.GreaterThanOrEqualTo(layout.Left.xMax - .01f));
            Assert.That(layout.View.xMax * width, Is.LessThanOrEqualTo(layout.Right.xMin + .01f));
            Assert.That(layout.View.yMin * height, Is.GreaterThanOrEqualTo(safe.yMin - .01f));
            Assert.That(layout.View.yMax * height, Is.LessThanOrEqualTo(safe.yMax + .01f));
        }
    }
}
