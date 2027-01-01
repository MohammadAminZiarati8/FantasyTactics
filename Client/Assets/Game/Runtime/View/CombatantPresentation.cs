using System;
using System.Collections.Generic;
using Game.App;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.View
{
    [Serializable]
    internal sealed class CombatantPresentation
    {
        [SerializeField] private Material body, obstacleMask, silhouette, ring;
        [SerializeField] private Color ally = new(.18f, 1, .52f);
        [SerializeField] private Color enemy = new(1, .19f, .15f);
        [SerializeField] private Color active = new(1, .86f, .08f);
        [SerializeField, Range(.25f, .43f)] private float radius = .385f;
        [SerializeField, Range(.015f, .08f)] private float thickness = .037f;
        [SerializeField, Range(0, 1)] private float opacity = .68f;
        [SerializeField, Range(0, 1)] private float silhouetteOpacity = .87f;

        private readonly Dictionary<string, (Team Team, MeshRenderer Body, MeshRenderer Ring)> units =
            new(StringComparer.Ordinal);
        private Mesh marker;
        private MaterialPropertyBlock tint;

        public Material ObstacleMask => obstacleMask;
        public Material MarkerMaterial => ring;

        public void Validate()
        {
            Require(body, nameof(body), "ForwardLit");
            Require(obstacleMask, nameof(obstacleMask), "ObstacleMask");
            Require(silhouette, nameof(silhouette), "Silhouette");
            Require(ring, nameof(ring), "Ring");
            if (!body.mainTexture) throw new InvalidOperationException("Assign the body colour palette.");
            if (!(thickness > 0 && thickness < radius && radius < .5f))
                throw new InvalidOperationException("Ring thickness must be positive and smaller than its radius (< 0.5).");
        }

        private static void Require(Material material, string slot, string pass)
        {
            if (!material || !material.shader || !material.shader.isSupported || material.FindPass(pass) < 0)
                throw new InvalidOperationException($"Assign a supported {slot} material with the '{pass}' pass.");
        }

        public void Build(Transform parent, BattlefieldView field, BattlefieldGrid grid,
            IReadOnlyDictionary<string, Mesh> models, Func<CellView, (float Feet, float Marker)> heights)
        {
            if (models == null) throw new ArgumentNullException(nameof(models));
            var group = new GameObject("Combatants").transform;
            group.SetParent(parent, false);
            marker = CreateRing();
            tint = new MaterialPropertyBlock();
            var materials = new[] { body, silhouette };
            foreach (var unit in field.Combatants)
            {
                if (!models.TryGetValue(unit.Id, out var model) || !model || model.subMeshCount != 1 || model.vertexCount == 0)
                    throw new ArgumentException($"Assign a single-submesh model for '{unit.Id}'.", nameof(models));

                var root = new GameObject(unit.Id).transform;
                root.SetParent(group, false);
                root.localScale = Vector3.one * grid.CellSize;
                var height = heights(field.CellAt(unit.Position));
                root.localPosition = grid.LocalCentre(unit.Position, height.Feet * grid.CellSize);
                root.localRotation = Quaternion.Euler(0, unit.Facing switch
                {
                    Facing.North => 0, Facing.East => 90, Facing.South => 180, Facing.West => 270,
                    _ => throw new ArgumentOutOfRangeException(nameof(unit.Facing))
                }, 0);

                // A second material repeats the same submesh after opaque depth is complete.
                root.gameObject.AddComponent<MeshFilter>().sharedMesh = model;
                var actor = root.gameObject.AddComponent<MeshRenderer>();
                actor.sharedMaterials = materials;
                var foot = new GameObject("Ring");
                foot.transform.SetParent(root, false);
                foot.transform.localPosition = Vector3.up * (height.Marker - height.Feet);
                foot.AddComponent<MeshFilter>().sharedMesh = marker;
                var indicator = foot.AddComponent<MeshRenderer>();
                indicator.shadowCastingMode = ShadowCastingMode.Off;
                indicator.sharedMaterial = ring;
                units.Add(unit.Id, (unit.Team, actor, indicator));
            }
            foreach (string id in models.Keys)
                if (!units.ContainsKey(id)) throw new ArgumentException($"Unexpected model ID '{id}'.", nameof(models));
        }

        public void SetHighlights(string activeId, string inspectedId)
        {
            CheckId(activeId);
            CheckId(inspectedId);
            foreach (var pair in units)
            {
                var unit = pair.Value;
                var colour = pair.Key == activeId ? active : unit.Team == Team.Player ? ally : enemy;
                colour.a = silhouetteOpacity;
                tint.SetColor("_Tint", colour);
                unit.Body.SetPropertyBlock(tint, 1);
                colour.a = pair.Key == inspectedId ? 1 : opacity;
                tint.SetColor("_Tint", colour);
                unit.Ring.SetPropertyBlock(tint, 0);
            }
        }

        public MeshRenderer BodyOf(string id) => units[id].Body;
        public Bounds BoundsOf(string id) => BodyOf(id).bounds;

        private void CheckId(string id)
        {
            if (id != null && !units.ContainsKey(id)) throw new ArgumentException($"Unknown combatant '{id}'.");
        }

        public void Clear()
        {
            units.Clear();
            if (marker) BattlefieldPresenter.Release(marker);
            marker = null;
            tint = null;
        }

        // UV.x selects ink or team colour. UV.y separates contact shading, bands and tip.
        private Mesh CreateRing()
        {
            const int segments = 48;
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var indices = new List<int>();
            float inner = radius - thickness;
            const float edge = .013f;
            Band(0, inner - edge, 0, true);
            Band(inner - edge, inner, 0);
            Band(inner, radius, 1);
            Band(radius, radius + edge, 0);
            Triangle(.122f, inner - .032f, radius + .115f, 0);
            Triangle(.086f, inner - .012f, radius + .083f, 1);
            var mesh = new Mesh { name = "Facing ring" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            return mesh;

            void Band(float start, float end, float ink, bool contact = false)
            {
                int offset = vertices.Count;
                for (int i = 0; i < segments; ++i)
                {
                    float angle = i * (2 * Mathf.PI / segments);
                    var direction = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
                    vertices.Add(direction * start);
                    vertices.Add(direction * end);
                    uv.Add(new Vector2(ink, contact ? -1 : 0));
                    uv.Add(new Vector2(ink, contact ? -2 : 0));
                    int a = offset + i * 2, b = offset + (i + 1) % segments * 2;
                    if (!contact)
                    {
                        indices.Add(a); indices.Add(a + 1); indices.Add(b);
                    }
                    indices.Add(b); indices.Add(a + 1); indices.Add(b + 1);
                }
            }

            void Triangle(float width, float back, float front, float ink)
            {
                int i = vertices.Count;
                vertices.Add(new Vector3(-width, 0, back));
                vertices.Add(new Vector3(0, 0, front));
                vertices.Add(new Vector3(width, 0, back));
                for (int j = 0; j < 3; j++)
                {
                    uv.Add(new Vector2(ink, 1));
                    indices.Add(i + j);
                }
            }
        }
    }
}
