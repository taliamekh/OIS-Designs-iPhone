using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class GlassPlate : MaskableGraphic
    {
        float radius, tint;
        readonly Vector3[] corners = new Vector3[4];
        internal float Density => tint;
        internal int BackdropLayer { get; set; }
        internal Vector4 SamplingArea { get; private set; }

        internal void Configure(Material glassMaterial, float cornerRadius, float backgroundTint)
        {
            material = glassMaterial;
            radius = cornerRadius;
            tint = backgroundTint;
            color = Color.white;
            raycastTarget = false;
            SetVerticesDirty();
        }

        internal void RefreshSamplingArea()
        {
            if (!canvas) return;
            rectTransform.GetWorldCorners(corners);
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
            Vector4 next = new((min.x + max.x) * .5f / Mathf.Max(1, Screen.width),
                (min.y + max.y) * .5f / Mathf.Max(1, Screen.height),
                Mathf.Abs(max.x - min.x) / Mathf.Max(1, Screen.width),
                Mathf.Abs(max.y - min.y) / Mathf.Max(1, Screen.height));
            if (SamplingArea == next) return;
            SamplingArea = next;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect bounds = rectTransform.rect;
            var shape = new Vector4(bounds.width, bounds.height, radius, tint);
            const float shadow = 7;
            AddVertex(bounds.min - Vector2.one * shadow);
            AddVertex(new Vector2(bounds.xMin - shadow, bounds.yMax + shadow));
            AddVertex(bounds.max + Vector2.one * shadow);
            AddVertex(new Vector2(bounds.xMax + shadow, bounds.yMin - shadow));
            mesh.AddTriangle(0, 1, 2);
            mesh.AddTriangle(0, 2, 3);

            void AddVertex(Vector2 position)
            {
                UIVertex vertex = UIVertex.simpleVert;
                vertex.position = position;
                vertex.color = color;
                vertex.uv0 = new Vector2((position.x - bounds.xMin) / Mathf.Max(.01f, bounds.width),
                    (position.y - bounds.yMin) / Mathf.Max(.01f, bounds.height));
                vertex.uv1 = shape;
                vertex.uv2 = SamplingArea;
                vertex.uv3 = new Vector4(BackdropLayer, 0, 0, 0);
                mesh.AddVert(vertex);
            }
        }
    }
}
