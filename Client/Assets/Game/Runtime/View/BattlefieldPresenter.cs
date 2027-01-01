using System;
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

        private GameObject terrain;
        private Mesh floor;
        public BattlefieldGrid Grid { get; private set; }
        public BattlefieldView Field { get; private set; }

        public void Show(BattlefieldView field, Camera camera)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (!camera) throw new ArgumentNullException(nameof(camera));
            if (!material || !material.shader || !material.shader.isSupported || !material.mainTexture)
                throw new InvalidOperationException("Assign a supported battlefield material with its colour palette.");

            Clear();
            Grid = new BattlefieldGrid(transform, field.Columns, field.Rows, cellSize);
            try
            {
                terrain = new GameObject(field.LayoutId);
                terrain.transform.SetParent(transform, false);
                Build(field);
                Frame(camera);
                Field = field;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        private void Build(BattlefieldView field)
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
                Render(item, feature, ShadowCastingMode.On);
            }

            floor = new Mesh { name = "Battlefield floor" };
            int vertices = 0;
            foreach (var part in parts) vertices += part.mesh.vertexCount;
            if (vertices > ushort.MaxValue) floor.indexFormat = IndexFormat.UInt32;
            floor.CombineMeshes(parts);
            Render(terrain, floor, ShadowCastingMode.Off);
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

        private static CombineInstance Surface(Mesh mesh, Vector3 centre, Vector3 scale, string id)
        {
            if (!mesh || !mesh.isReadable)
                throw new InvalidOperationException($"Assign a readable floor mesh for '{id}'.");
            return new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(centre, Quaternion.identity, scale) };
        }

        private void Render(GameObject target, Mesh mesh, ShadowCastingMode shadows)
        {
            target.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = target.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows;
        }

        // Fit the projected bounds once, including raised features at the north edge.
        private void Frame(Camera camera)
        {
            var eye = camera.transform;
            var bounds = new Bounds(eye.InverseTransformPoint(transform.position), Vector3.zero);
            foreach (var renderer in terrain.GetComponentsInChildren<MeshRenderer>())
            {
                var box = renderer.bounds;
                for (int i = 0; i < 8; ++i)
                {
                    var corner = new Vector3((i & 1) == 0 ? box.min.x : box.max.x,
                        (i & 2) == 0 ? box.min.y : box.max.y, (i & 4) == 0 ? box.min.z : box.max.z);
                    bounds.Encapsulate(eye.InverseTransformPoint(corner));
                }
            }
            camera.orthographic = true;
            camera.orthographicSize = 1.1f * Mathf.Max(bounds.extents.y, bounds.extents.x / camera.aspect);
            float distance = bounds.extents.z + camera.nearClipPlane + cellSize;
            eye.position = eye.TransformPoint(bounds.center) - eye.forward * distance;
            camera.farClipPlane = distance + bounds.extents.z + cellSize;
        }

        public void Clear()
        {
            if (terrain)
            {
                terrain.SetActive(false);
                Release(terrain);
            }
            if (floor) Release(floor);
            terrain = null;
            floor = null;
            Field = null;
            Grid = null;
        }

        private static void Release(UnityEngine.Object item)
        {
            if (Application.isPlaying) Destroy(item);
            else DestroyImmediate(item);
        }

        private void OnDestroy() => Clear();
    }
}
