using System.Collections.Generic;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview.Scanning
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ScanOutlineGraphic : MaskableGraphic
    {
        IReadOnlyList<PlanPoint> points;
        public void Show(IReadOnlyList<PlanPoint> outline, Color ink)
        { points = outline; color = ink; raycastTarget = false; SetVerticesDirty(); }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (points == null || points.Count < 3) return;
            var bounds = new PlanBounds(points);
            var box = rectTransform.rect;
            float scale = Mathf.Min((box.width - 32) / (float)bounds.Width, (box.height - 32) / (float)bounds.Depth);
            Vector2 Project(PlanPoint p) => box.center + new Vector2((float)(p.X - bounds.Center.X), (float)(p.Z - bounds.Center.Z)) * scale;
            for (int i = 0; i < points.Count; i++)
            {
                var a = Project(points[i]); var b = Project(points[(i + 1) % points.Count]);
                var normal = new Vector2(-(b - a).y, (b - a).x).normalized * 1.5f;
                int start = mesh.currentVertCount;
                mesh.AddVert(a - normal, color, Vector2.zero);
                mesh.AddVert(a + normal, color, Vector2.zero);
                mesh.AddVert(b + normal, color, Vector2.zero);
                mesh.AddVert(b - normal, color, Vector2.zero);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }
}
