using UnityEngine;
using UnityEngine.UI;

namespace Game.View
{
    // Vector artwork scales with the touch target and needs no texture or symbol font.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class CameraButton : Graphic
    {
        public static readonly Color Gold = new Color32(255, 220, 137, 255);
        public int Direction;

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = rectTransform.rect;
            float radius = rect.width * .5f;

            int Vertex(Vector2 point, Color tint)
            {
                mesh.AddVert(rect.center + point * radius, tint * color, Vector2.zero);
                return mesh.currentVertCount - 1;
            }

            void Arc(float inner, float outer, float start, float sweep, Color tint)
            {
                const int segments = 48;
                for (int i = 0; i <= segments; i++)
                {
                    float angle = (start + sweep * i / segments) * Mathf.Deg2Rad;
                    var unit = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    int index = Vertex(unit * inner, tint);
                    Vertex(unit * outer, tint);
                    if (i == 0) continue;
                    mesh.AddTriangle(index - 2, index, index + 1);
                    mesh.AddTriangle(index - 2, index + 1, index - 1);
                }
            }

            Arc(0, .99f, 0, 360, new Color32(7, 24, 32, 245));
            Arc(.87f, .91f, 0, 360, Gold);
            Arc(0, .81f, 0, 360, new Color32(29, 66, 74, 255));
            if (Direction == 0) return;
            Arc(.38f, .51f, Direction > 0 ? 20 : -90, 250, Gold);
            int tip = Vertex(new Vector2(.46f * Direction, -.16f), Gold);
            Vertex(new Vector2(.14f * Direction, .26f), Gold);
            Vertex(new Vector2(.68f * Direction, .26f), Gold);
            mesh.AddTriangle(tip, tip + 1, tip + 2);
        }
    }
}
