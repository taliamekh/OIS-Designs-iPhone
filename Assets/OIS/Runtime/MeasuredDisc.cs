using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Analytic-sized geometry with a coverage fringe; no stretched circle texture.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class MeasuredDisc : MaskableGraphic
    {
        internal Color Fill = new(.98f, .97f, .95f, .98f);
        internal Color Keyline = new(.16f, .22f, .19f, 1);
        internal static MeasuredDisc Add(RectTransform area, Color fill)
        {
            var disc = area.gameObject.AddComponent<MeasuredDisc>();
            disc.Fill = fill; disc.raycastTarget = false; return disc;
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); var rect = rectTransform.rect;
            float radius = Mathf.Min(rect.width, rect.height) * .5f;
            Ring(radius, radius - 1, Color.white, Color.white);
            Ring(radius - 1, radius - 2.3f, Keyline, Keyline);
            Ring(radius - 2.3f, 0, Fill, Fill);
            Ring(radius + .6f, radius, new Color(1, 1, 1, 0), Color.white);
            void Ring(float outer, float inner, Color outside, Color inside)
            {
                const int segments = 64;
                for (int i = 0; i < segments; i++)
                {
                    float a = i * Mathf.PI * 2 / segments, b = (i + 1) * Mathf.PI * 2 / segments;
                    var u = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); var v = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
                    int start = mesh.currentVertCount;
                    mesh.AddVert(rect.center + u * outer, outside, Vector2.zero);
                    mesh.AddVert(rect.center + v * outer, outside, Vector2.zero);
                    mesh.AddVert(rect.center + v * inner, inside, Vector2.zero);
                    mesh.AddVert(rect.center + u * inner, inside, Vector2.zero);
                    mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
                }
            }
        }
    }
}
