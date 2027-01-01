using System;
using System.Collections.Generic;
using Game.App;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.View
{
    public sealed class BattlefieldPresenter : MonoBehaviour
    {
        [SerializeField] private float cellSize = 1;
        [SerializeField] private Material material;
        [Header("Surfaces")]
        [SerializeField] private Mesh foundation;
        [SerializeField] private Mesh grass, meadow, water, pit, sand;
        [SerializeField] private Mesh bridge, stoneBridge, stairs, fire, spring, chain;
        [Header("Obstacles")]
        [SerializeField] private Mesh oak;
        [SerializeField] private Mesh tree, log, tall, low;

        [SerializeField] private CombatantPresentation combatants = new();
        [SerializeField] private BattleCameraSettings cameraSettings = new();
        [Header("Movement preview")]
        [SerializeField] private Shader ghostShader;
        [SerializeField] private Color destination = new(.1f, .68f, 1, .84f);
        [SerializeField, Range(.5f, .99f)] private float tileWidth = .92f;
        private string active;
        private GameObject layout;
        private Mesh floor;
        private MeshFilter selection;
        public BattlefieldGrid Grid { get; private set; }
        public BattlefieldView Field { get; private set; }
        public BattleCamera CameraRig { get; private set; }
        internal CellPosition? SelectedCell { get; private set; }
        internal MovementOverlay Movement { get; private set; }
        internal bool HasActive => active != null;

        public void Show(BattlefieldView field, Camera camera, IReadOnlyDictionary<string, Mesh> models,
            string activeId = null)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (!camera) throw new ArgumentNullException(nameof(camera));
            if (!material || !material.shader || !material.shader.isSupported || !material.mainTexture)
                throw new InvalidOperationException("Assign a supported battlefield material with its colour palette.");

            Clear();
            Grid = new BattlefieldGrid(transform, field.Columns, field.Rows, cellSize);
            try
            {
                layout = new GameObject(field.LayoutId);
                layout.transform.SetParent(transform, false);
                combatants.Validate();
                var terrain = new GameObject("Terrain");
                terrain.transform.SetParent(layout.transform, false);
                Build(field, terrain);
                combatants.Build(layout.transform, field, Grid, models, SurfaceHeights);
                CameraRig = new BattleCamera(camera, Grid, layout.GetComponentsInChildren<MeshRenderer>(), cameraSettings);
                SetHighlights(activeId);
                Field = field;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        public void SetHighlights(string activeId, string inspectedId = null)
        {
            combatants.SetHighlights(activeId, inspectedId);
            if (activeId != active && Movement != null) CancelMovement();
            if (activeId != null && activeId != active)
                CameraRig.Focus(combatants.BoundsOf(activeId), true);
            active = activeId;
        }

        public void FocusOn(string id) => CameraRig.Focus(combatants.BoundsOf(id), false);

        internal void BeginMovement(int range)
        {
            CancelMovement();
            Movement = new MovementOverlay(layout.transform, this, Field.MovementFor(active, range),
                combatants, active, ghostShader, destination, tileWidth);
        }

        internal void CancelMovement()
        {
            Movement?.Dispose();
            Movement = null;
            if (selection) selection.gameObject.SetActive(false);
            SelectedCell = null;
        }

        private void LateUpdate() => Movement?.PositionEyes();

        internal Vector3 Surface(CellPosition position, bool feet = false)
        {
            var heights = SurfaceHeights(Field.CellAt(position));
            return Grid.LocalCentre(position, (feet ? heights.Feet : heights.Marker) * cellSize);
        }

        internal bool MarkCell(CellPosition position)
        {
            if (Movement != null && !Movement.Select(position)) return false;
            if (!selection)
            {
                var cursor = new GameObject("Selected Cell");
                cursor.transform.SetParent(layout.transform, false);
                cursor.transform.localScale = Vector3.one * cellSize;
                selection = cursor.AddComponent<MeshFilter>();
                var mesh = new Mesh { name = "Cell corners" };
                var vertices = new List<Vector3>();
                var indices = new List<int>();
                var uv = new List<Vector2>();
                for (int i = 0; i < 4; i++)
                {
                    var turn = Quaternion.Euler(0, i * 90, 0);
                    int start = vertices.Count;
                    foreach (var point in new Vector2[] { new(-.48f, .22f), new(-.48f, .48f), new(-.22f, .48f),
                        new(-.22f, .43f), new(-.43f, .43f), new(-.43f, .22f) })
                    {
                        vertices.Add(turn * new Vector3(point.x, 0, point.y));
                        uv.Add(Vector2.right);
                    }
                    foreach (int index in new[] { 0, 1, 4, 0, 4, 5, 1, 2, 3, 1, 3, 4 }) indices.Add(start + index);
                }
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(indices, 0);
                selection.sharedMesh = mesh;
                var renderer = cursor.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = combatants.MarkerMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            selection.gameObject.SetActive(true);
            selection.transform.localPosition = Surface(position);
            SelectedCell = position;
            return true;
        }

        private void Build(BattlefieldView field, GameObject terrain)
        {
            // One static floor, including the sides. Only raised features need separate renderers.
            var parts = new CombineInstance[checked(field.Columns * field.Rows + 1)];
            parts[0] = Surface(foundation, Vector3.zero, new Vector3(field.Columns, 1, field.Rows) * cellSize, "foundation");
            int index = 1;
            for (int y = 0; y < field.Rows; y++)
            for (int x = 0; x < field.Columns; x++)
            {
                var cell = field.CellAt(new CellPosition(x, y));
                var centre = Grid.LocalCentre(cell.Position);
                parts[index++] = Surface(Ground(cell), centre, Vector3.one * cellSize, cell.TerrainId ?? "grass");

                // Natural gaps are visible in the floor itself. Occupancy never changes terrain.
                if (cell.Walkable || (cell.Transparent && cell.TerrainId is "water" or "pit")) continue;
                var feature = (cell.TerrainId, cell.Transparent) switch
                {
                    ("oak", false) => oak,
                    ("tree", false) => tree,
                    ("log", true) => log,
                    _ => cell.Transparent ? low : tall
                };
                if (!feature) throw new InvalidOperationException($"Missing obstacle mesh for '{cell.TerrainId}'.");
                var item = new GameObject($"{cell.TerrainId} ({x}, {y})");
                item.transform.SetParent(terrain.transform, false);
                item.transform.localPosition = centre;
                item.transform.localScale = Vector3.one * cellSize;
                Render(item, feature, combatants.ObstacleMask);
            }

            floor = new Mesh { name = "Battlefield floor" };
            int vertices = 0;
            foreach (var part in parts) vertices += part.mesh.vertexCount;
            if (vertices > ushort.MaxValue) floor.indexFormat = IndexFormat.UInt32;
            floor.CombineMeshes(parts);
            Render(terrain, floor, null);
        }

        private Mesh Ground(CellView cell) => cell.TerrainId switch
        {
            "water" => water,
            "pit" => pit,
            "sand" => sand,
            "bridge" => bridge,
            "stoneBridge" => stoneBridge,
            "stairs" => stairs,
            "fire" => fire,
            "spring" => spring,
            "chain" => chain,
            _ when cell.TerrainId != null && cell.Walkable => sand,
            _ => (cell.Position.X + cell.Position.Y) % 2 == 0 ? grass : meadow
        };

        // Keep boots on the deck or middle tread, but the marker clear of rails and risers.
        private (float Feet, float Marker) SurfaceHeights(CellView cell)
        {
            float top = Ground(cell).bounds.max.y;
            float feet = cell.TerrainId switch
            {
                "bridge" => .028f,
                "chain" => 0,
                "stairs" => .058f,
                _ => top
            };
            return (feet, top + .008f);
        }

        private static CombineInstance Surface(Mesh mesh, Vector3 centre, Vector3 scale, string id)
        {
            if (!mesh || !mesh.isReadable)
                throw new InvalidOperationException($"Assign a readable floor mesh for '{id}'.");
            return new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(centre, Quaternion.identity, scale) };
        }

        private void Render(GameObject target, Mesh mesh, Material mask)
        {
            target.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = target.AddComponent<MeshRenderer>();
            if (mask) renderer.sharedMaterials = new[] { material, mask };
            else
            {
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        public void Clear()
        {
            CancelMovement();
            if (selection) Release(selection.sharedMesh);
            selection = null;
            if (layout)
            {
                layout.SetActive(false);
                Release(layout);
            }
            combatants.Clear();
            if (floor) Release(floor);
            layout = null;
            floor = null;
            Field = null;
            Grid = null;
            CameraRig = null;
            active = null;
        }

        internal static void Release(UnityEngine.Object item)
        {
            if (Application.isPlaying) Destroy(item);
            else DestroyImmediate(item);
        }

        private void OnDestroy() => Clear();
    }
}
