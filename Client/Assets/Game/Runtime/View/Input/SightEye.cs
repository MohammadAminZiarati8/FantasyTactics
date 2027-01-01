using UnityEngine;
using UnityEngine.UI;

namespace Game.View
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class SightEye : Graphic
    {
        private bool visible;

        public void SetSight(bool open)
        {
            visible = open;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float radius = rectTransform.rect.width * .5f;
            var ink = new Color32(9, 29, 42, 255);
            var accent = visible ? new Color32(123, 245, 220, 255) : new Color32(255, 108, 88, 255);

            void Vertex(float x, float y, Color32 tint) =>
                mesh.AddVert(new Vector2(x, y) * radius, tint, Vector2.zero);

            void Oval(float width, float height, Color32 tint, bool almond = false)
            {
                int start = mesh.currentVertCount;
                Vertex(0, 0, tint);
                for (int i = 0; i <= 40; i++)
                {
                    float angle = 2 * Mathf.PI * i / 40;
                    float y = Mathf.Sin(angle);
                    Vertex(width * Mathf.Cos(angle), height * (almond ? y * Mathf.Abs(y) : y), tint);
                    if (i != 0) mesh.AddTriangle(start, start + i, start + i + 1);
                }
            }

            void Slash(float halfWidth, Color32 tint)
            {
                int start = mesh.currentVertCount;
                float a = .62f + halfWidth, b = .62f - halfWidth;
                Vertex(-a, b, tint); Vertex(-b, a, tint);
                Vertex(a, -b, tint); Vertex(b, -a, tint);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }

            Oval(1, 1, ink);
            Oval(.94f, .94f, accent);
            Oval(.87f, .87f, ink);
            Oval(.76f, .48f, Color.white, true);
            Oval(.34f, .34f, ink);
            Oval(.16f, .16f, accent);
            if (visible) return;
            Slash(.16f, ink);
            Slash(.09f, accent);
        }
    }
}
