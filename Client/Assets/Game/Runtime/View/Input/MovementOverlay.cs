using System;
using System.Collections.Generic;
using Game.App;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.View
{
    // One temporary overlay under the current layout. The actor and its materials stay untouched.
    internal sealed class MovementOverlay : IDisposable
    {
        private readonly BattlefieldPresenter board;
        private readonly CombatantPresentation units;
        private readonly MovementQuery query;
        private readonly Transform root, ghost;
        private readonly Material blue, translucent, arrows;
        private readonly MeshRenderer ghostBody;
        private readonly Mesh tiles, path;
        private readonly List<(Transform Head, float Height, SightEye Eye)> eyes = new();

        public IReadOnlyList<CellPosition> Destinations => query.Destinations;
        public MovementPreview Preview { get; private set; }

        public MovementOverlay(Transform layout, BattlefieldPresenter board, MovementQuery query,
            CombatantPresentation units, string actorId, Shader ghostShader, Color colour, float width)
        {
            if (!ghostShader || !ghostShader.isSupported)
                throw new InvalidOperationException("Assign a supported movement ghost shader.");

            this.board = board;
            this.units = units;
            this.query = query;
            root = new GameObject("Movement").transform;
            root.SetParent(layout, false);

            // Draw the fill before the cursor and route, regardless of camera angle.
            blue = new Material(units.MarkerMaterial) { renderQueue = units.MarkerMaterial.renderQueue - 1 };
            blue.SetColor("_Tint", colour);
            tiles = new Mesh { name = "Legal destinations" };
            var geometry = new MarkerGeometry();
            foreach (var cell in Destinations)
                geometry.Tile(board.Surface(cell), width * board.Grid.CellSize);
            geometry.Apply(tiles);
            Render("Destinations", tiles, blue);

            path = new Mesh { name = "Movement path" };
            arrows = new Material(units.MarkerMaterial) { renderQueue = (int)RenderQueue.Transparent + 1 };
            Render("Path", path, arrows);
            var actor = units.BodyOf(actorId);
            translucent = new Material(ghostShader) { mainTexture = actor.sharedMaterial.mainTexture };
            ghost = Render("Ghost", actor.GetComponent<MeshFilter>().sharedMesh, translucent);
            ghostBody = ghost.GetComponent<MeshRenderer>();
            ghost.localRotation = actor.transform.localRotation;
            ghost.localScale = actor.transform.localScale;
            ghost.gameObject.SetActive(false);
        }

        private Transform Render(string name, Mesh mesh, Material material)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(root, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return obj.transform;
        }

        public bool Select(CellPosition cell)
        {
            if (Preview != null && Preview.Path[Preview.Path.Count - 1].Equals(cell)) return true;
            if (!query.TryPreview(cell, out var next)) return false;
            Preview = next;
            var geometry = new MarkerGeometry();
            for (int i = 1; i < next.Path.Count; i++)
            {
                // Leave the standing unit's facing marker and the destination silhouette clear.
                float fraction = next.Path.Count == 2 ? .67f : i == 1 ? .79f : .32f;
                geometry.Arrow(board.Surface(next.Path[i - 1]), board.Surface(next.Path[i]), fraction);
            }
            geometry.Apply(path);
            ghost.localPosition = board.Surface(cell, feet: true);
            ghost.gameObject.SetActive(true);

            if (eyes.Count == 0) CreateEyes(next.Sight);
            for (int i = 0; i < eyes.Count; i++) eyes[i].Eye.SetSight(next.Sight[i].Visible);
            PositionEyes();
            return true;
        }

        private void CreateEyes(IReadOnlyList<EnemySight> sight)
        {
            // A display-only canvas without a raycaster. The immutable roster fixes the order.
            var canvas = new GameObject("Sight", typeof(Canvas)).GetComponent<Canvas>();
            canvas.transform.SetParent(root, false);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -1;
            foreach (var enemy in sight)
            {
                var body = units.BodyOf(enemy.Id);
                var eye = new GameObject(enemy.Id, typeof(SightEye)).GetComponent<SightEye>();
                eye.rectTransform.SetParent(canvas.transform, false);
                eye.raycastTarget = false;
                eyes.Add((body.transform, body.localBounds.max.y, eye));
            }
        }

        public void PositionEyes()
        {
            if (eyes.Count == 0) return;
            float diameter = Screen.safeArea.height * .058f;
            var centre = board.CameraRig.Project(ghostBody.bounds.center);
            float clearance = board.CameraRig.PixelsPerCell * .42f + diameter * .5f;
            foreach (var (head, height, eye) in eyes)
            {
                var top = board.CameraRig.Project(head.TransformPoint(Vector3.up * height));
                var point = top + Vector2.up * (diameter * .8f);
                // A neighbouring enemy can stand directly in front of the ghost in reverse view.
                if (Vector2.Distance(centre, point) < clearance)
                    point.x = centre.x + (point.x < centre.x ? -clearance : clearance);
                eye.rectTransform.sizeDelta = Vector2.one * diameter;
                eye.rectTransform.position = point;
            }
        }

        public void Dispose()
        {
            if (root)
            {
                root.gameObject.SetActive(false);
                BattlefieldPresenter.Release(root.gameObject);
            }
            BattlefieldPresenter.Release(tiles);
            BattlefieldPresenter.Release(path);
            BattlefieldPresenter.Release(blue);
            BattlefieldPresenter.Release(arrows);
            BattlefieldPresenter.Release(translucent);
        }

        // Reuse the ring shader's ink and foreground tip channels for a single mesh per layer.
        private sealed class MarkerGeometry
        {
            private readonly List<Vector3> vertices = new();
            private readonly List<Vector2> uv = new();
            private readonly List<int> indices = new();

            public void Tile(Vector3 centre, float side)
            {
                var x = Vector3.right * side * .5f;
                var z = Vector3.forward * side * .5f;
                Quad(centre - x - z, centre - x + z, centre + x + z, centre + x - z, Vector2.right);
                x *= .93f;
                z *= .93f;
                Quad(centre - x - z, centre - x + z, centre + x + z, centre + x - z, Vector2.right * .54f);
            }

            public void Arrow(Vector3 from, Vector3 to, float fraction)
            {
                var mid = Vector3.Lerp(from, to, fraction);
                var forward = (to - from) * .8f;
                var right = Vector3.Cross(Vector3.up, forward);
                Vector3 Point(float x, float y) => mid + x * right + y * forward;
                Draw(.03f, Vector2.up);
                Draw(0, Vector2.one);

                void Draw(float edge, Vector2 tint)
                {
                    float shaft = .043f + edge, wing = .16f + edge;
                    Quad(Point(-shaft, -.28f - edge), Point(-shaft, .04f),
                        Point(shaft, .04f), Point(shaft, -.28f - edge), tint);
                    Quad(Point(-wing, -.06f - edge), Point(0, .23f + edge),
                        Point(wing, -.06f - edge), Point(0, edge == 0 ? .015f : -.02f), tint);
                }
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 tint)
            {
                int start = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                for (int i = 0; i < 4; i++) uv.Add(tint);
                indices.Add(start); indices.Add(start + 1); indices.Add(start + 3);
                indices.Add(start + 3); indices.Add(start + 1); indices.Add(start + 2);
            }

            public void Apply(Mesh mesh)
            {
                mesh.Clear();
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(indices, 0);
            }
        }
    }
}
