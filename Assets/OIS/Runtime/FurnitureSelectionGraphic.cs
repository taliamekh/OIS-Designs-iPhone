using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Visual bounds only. Placement, collision and saved dimensions remain authoritative.
    internal static class FurnitureSelectionBounds
    {
        internal static Vector3 Corner(Bounds box, int index) => box.center + Vector3.Scale(box.extents,
            new Vector3((index & 1) == 0 ? -1 : 1, (index & 2) == 0 ? -1 : 1, (index & 4) == 0 ? -1 : 1));

        internal static Bounds Calculate(Transform root)
        {
            var result = new Bounds();
            bool first = true;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is not MeshRenderer && renderer is not SkinnedMeshRenderer) continue;
                var matrix = root.worldToLocalMatrix * renderer.localToWorldMatrix;
                var bounds = renderer.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    var point = matrix.MultiplyPoint3x4(Corner(bounds, i));
                    if (first) { result = new Bounds(point, Vector3.zero); first = false; }
                    else result.Encapsulate(point);
                }
            }
            return result;
        }
    }

    // A rebuild projects every imported vertex. Keep that loop managed: camera
    // matrices and Overlay's affine screen mapping need only one capture per Show.
    // Camera-space Z is negative in front of Unity's view matrix; API depth is
    // positive there. Use the CPU projection matrix, not a GPU/render-target one.
    internal readonly struct FurnitureSelectionProjection
    {
        readonly Matrix4x4 localToView, localToClip;
        readonly Rect pixels;
        readonly RectTransform target;
        readonly Camera uiCamera;
        readonly Vector2 screenOrigin, localOrigin, localX, localY;
        internal bool UsesAffineMapping { get; }

        internal FurnitureSelectionProjection(Matrix4x4 view, Matrix4x4 clip, Rect cameraPixels,
            RectTransform uiTarget, Canvas canvas)
        {
            localToView = view; localToClip = clip; pixels = cameraPixels;
            target = uiTarget;
            bool overlay = !canvas || canvas.renderMode == RenderMode.ScreenSpaceOverlay;
            uiCamera = overlay ? null : canvas.worldCamera;
            screenOrigin = cameraPixels.center;
            localOrigin = localX = localY = default;
            UsesAffineMapping = false;
            if (!overlay) return;
            float xSpan = Mathf.Max(1, cameraPixels.width), ySpan = Mathf.Max(1, cameraPixels.height);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(target, screenOrigin, null, out var origin) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(target, screenOrigin + Vector2.right * xSpan, null, out var x) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(target, screenOrigin + Vector2.up * ySpan, null, out var y)) return;
            localOrigin = origin; localX = (x - origin) / xSpan; localY = (y - origin) / ySpan;
            UsesAffineMapping = true;
        }

        internal Vector3 Screen(Vector3 point)
        {
            float reciprocal = 1 / (localToClip.m30 * point.x + localToClip.m31 * point.y + localToClip.m32 * point.z + localToClip.m33);
            float x = (localToClip.m00 * point.x + localToClip.m01 * point.y + localToClip.m02 * point.z + localToClip.m03) * reciprocal;
            float y = (localToClip.m10 * point.x + localToClip.m11 * point.y + localToClip.m12 * point.z + localToClip.m13) * reciprocal;
            float depth = -(localToView.m20 * point.x + localToView.m21 * point.y + localToView.m22 * point.z + localToView.m23);
            return new Vector3(pixels.xMin + (x + 1) * pixels.width * .5f,
                pixels.yMin + (y + 1) * pixels.height * .5f, depth);
        }

        internal Vector2 ScreenToLocal(Vector2 point)
        {
            if (UsesAffineMapping)
            {
                var delta = point - screenOrigin;
                return localOrigin + localX * delta.x + localY * delta.y;
            }
            RectTransformUtility.ScreenPointToLocalPointInRectangle(target, point, uiCamera, out var local);
            return local;
        }

        internal Vector2 Local(Vector3 point) => ScreenToLocal(Screen(point));
    }

    // Projects the union contour of cached model triangles. No mesh traversal,
    // mesh readback, material creation or temporary GPU targets in the update path.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class FurnitureSelectionGraphic : MaskableGraphic
    {
        readonly FurnitureSilhouetteCoverage coverage = new();
        Transform cachedRoot;
        int cachedChildren;
        Vector3[] vertices = System.Array.Empty<Vector3>();
        int[] triangles = System.Array.Empty<int>();
        Vector3[] screens = System.Array.Empty<Vector3>();
        Vector2[] projected = System.Array.Empty<Vector2>();
        readonly Vector3[] clipped = new Vector3[4];
        readonly Vector2[] clippedProjection = new Vector2[4];
        readonly Vector3[] corners = new Vector3[8];
        Camera sceneCamera;
        Matrix4x4 objectMatrix, cameraMatrix, cameraViewMatrix;
        Matrix4x4 uiMatrix, uiCameraMatrix;
        Rect cameraPixels, uiPixels, localRect;
        RenderMode canvasMode;
        Bounds localBounds;
        float pointScale;
        float nearClip;
        FurnitureSelectionProjection projection;
        Color stroke;
        internal int VisibleSegments { get; private set; }
        internal int SourceVertexCount { get; private set; }
        internal int CachedVertexCount => vertices.Length;
        internal int CachedTriangleCount => triangles.Length / 3;
        internal bool HasSilhouetteGeometry => vertices.Length != 0;
        internal Vector3 WorldCorner(int index) => corners[index];

        internal void Show(Camera camera, Transform root, Bounds bounds, Color ink, float scale)
        {
            var matrix = root.localToWorldMatrix;
            var cameraView = camera.worldToCameraMatrix;
            var cameraProjection = camera.projectionMatrix;
            var view = cameraProjection * cameraView;
            var mapping = rectTransform.localToWorldMatrix;
            var uiCamera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            var uiView = uiCamera ? uiCamera.projectionMatrix * uiCamera.worldToCameraMatrix : Matrix4x4.identity;
            var mappingPixels = uiCamera ? uiCamera.pixelRect : default;
            var mode = canvas ? canvas.renderMode : RenderMode.ScreenSpaceOverlay;
            bool geometryChanged = cachedRoot != root || cachedChildren != root.childCount;
            if (geometryChanged) Cache(root);
            float near = camera.nearClipPlane + .001f;
            bool changed = geometryChanged || sceneCamera != camera || objectMatrix != matrix || cameraMatrix != view || cameraViewMatrix != cameraView || nearClip != near ||
                localBounds != bounds || pointScale != scale || stroke != ink || cameraPixels != camera.pixelRect ||
                uiMatrix != mapping || uiCameraMatrix != uiView || uiPixels != mappingPixels || localRect != rectTransform.rect || canvasMode != mode;
            sceneCamera = camera; objectMatrix = matrix; cameraMatrix = view;
            cameraViewMatrix = cameraView; nearClip = near;
            cameraPixels = camera.pixelRect; uiMatrix = mapping; uiCameraMatrix = uiView;
            uiPixels = mappingPixels;
            localRect = rectTransform.rect; canvasMode = mode;
            localBounds = bounds; pointScale = scale; stroke = ink;
            if (!changed) return;
            var localToView = cameraView * matrix;
            projection = new FurnitureSelectionProjection(localToView, cameraProjection * localToView, cameraPixels, rectTransform, canvas);
            for (int i = 0; i < 8; i++) corners[i] = matrix.MultiplyPoint3x4(FurnitureSelectionBounds.Corner(bounds, i));
            SetVerticesDirty();
        }

        internal bool TryHandle(Rect stage, out Vector2 point)
        {
            point = default;
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity), max = -min;
            bool any = false;
            for (int i = 0; i < 8; i++)
            {
                var screen = sceneCamera.WorldToScreenPoint(corners[i]);
                if (screen.z < sceneCamera.nearClipPlane) continue;
                min = Vector2.Min(min, screen); max = Vector2.Max(max, screen); any = true;
            }
            if (!any || !stage.Overlaps(Rect.MinMaxRect(min.x, min.y, max.x, max.y))) return false;
            float inset = 24 * pointScale;
            if (stage.width < 2 * inset || stage.height < 2 * inset) return false;
            point = new Vector2(max.x + 22 * pointScale, min.y - 12 * pointScale);
            point.x = Mathf.Clamp(point.x, stage.xMin + inset, stage.xMax - inset);
            point.y = Mathf.Clamp(point.y, stage.yMin + inset, stage.yMax - inset);
            return true;
        }

        void Cache(Transform root)
        {
            cachedRoot = root; cachedChildren = root.childCount;
            var points = new List<Vector3>(); var indices = new List<int>();
            var positions = new Dictionary<Vector3, int>();
            SourceVertexCount = 0;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer = filter.GetComponent<MeshRenderer>();
                var mesh = filter.sharedMesh;
                if (!mesh || !mesh.isReadable || !renderer || !renderer.enabled) continue;
                var matrix = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                var source = mesh.vertices;
                var remap = new int[source.Length];
                SourceVertexCount += source.Length;
                for (int i = 0; i < source.Length; i++)
                {
                    var point = matrix.MultiplyPoint3x4(source[i]);
                    // Dictionary uses Vector3.Equals (exact components), not
                    // Vector3's approximate == operator. UV/normal seams and
                    // flat GLB triangle corners need only one position projection.
                    if (!positions.TryGetValue(point, out int index))
                    {
                        index = points.Count;
                        positions.Add(point, index); points.Add(point);
                    }
                    remap[i] = index;
                }
                // Keep every triangle, its winding and its original order.
                foreach (int index in mesh.triangles) indices.Add(remap[index]);
            }
            vertices = points.ToArray(); triangles = indices.ToArray();
            screens = new Vector3[vertices.Length]; projected = new Vector2[vertices.Length];
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); VisibleSegments = 0;
            if (!sceneCamera || vertices.Length == 0) return;
            float near = nearClip;
            Vector2 low = new(float.PositiveInfinity, float.PositiveInfinity), high = -low;
            bool crossesNear = false, any = false;
            for (int i = 0; i < vertices.Length; i++)
            {
                screens[i] = projection.Screen(vertices[i]);
                if (screens[i].z < near) { crossesNear = true; continue; }
                projected[i] = projection.ScreenToLocal(screens[i]);
                low = Vector2.Min(low, projected[i]); high = Vector2.Max(high, projected[i]); any = true;
            }
            if (!any) return;
            Rect clip = rectTransform.rect;
            Rect area = crossesNear ? clip : Rect.MinMaxRect(Mathf.Max(clip.xMin, low.x - 2), Mathf.Max(clip.yMin, low.y - 2),
                Mathf.Min(clip.xMax, high.x + 2), Mathf.Min(clip.yMax, high.y + 2));
            if (area.width <= 0 || area.height <= 0) return;
            // VertexHelper uses 16-bit indices. Dense foliage is sampled more coarsely
            // when necessary, rather than dropping arbitrary contour fragments.
            for (int resolution = 256; resolution >= 16; resolution /= 2)
            {
                coverage.Reset(area, resolution);
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    if (screens[a].z >= near && screens[b].z >= near && screens[c].z >= near)
                    { coverage.AddTriangle(projected[a], projected[b], projected[c]); continue; }
                    if (screens[a].z < near && screens[b].z < near && screens[c].z < near) continue;
                    int count = 0;
                    ClipEdge(a, b); ClipEdge(b, c); ClipEdge(c, a);
                    for (int j = 0; j < count; j++) clippedProjection[j] = projection.Local(clipped[j]);
                    for (int j = 1; j + 1 < count; j++) coverage.AddTriangle(clippedProjection[0], clippedProjection[j], clippedProjection[j + 1]);
                    void ClipEdge(int first, int second)
                    {
                        bool p = screens[first].z >= near, q = screens[second].z >= near;
                        var start = vertices[first];
                        if (p) clipped[count++] = start;
                        if (p != q) clipped[count++] = Vector3.LerpUnclamped(start, vertices[second],
                            (near - screens[first].z) / (screens[second].z - screens[first].z));
                    }
                }
                coverage.Trace();
                if (coverage.Edges.Count <= 2600) break;
            }
            foreach (var edge in coverage.Edges)
            {
                VisibleSegments++;
                MeasuredIcon.Stroke(mesh, edge.a, edge.b, new Color(1, 1, 1, .88f), 3.8f);
                MeasuredIcon.Stroke(mesh, edge.a, edge.b, stroke, 1.8f);
            }
        }

        static bool Clip(ref Vector2 a, ref Vector2 b, Rect box)
        {
            var delta = b - a; float lo = 0, hi = 1;
            if (!Side(-delta.x, a.x - box.xMin) || !Side(delta.x, box.xMax - a.x) ||
                !Side(-delta.y, a.y - box.yMin) || !Side(delta.y, box.yMax - a.y)) return false;
            b = a + delta * hi; a += delta * lo; return true;
            bool Side(float p, float q)
            {
                if (Mathf.Abs(p) < .00001f) return q >= 0;
                float t = q / p;
                if (p < 0) { if (t > hi) return false; lo = Mathf.Max(lo, t); }
                else { if (t < lo) return false; hi = Mathf.Min(hi, t); }
                return true;
            }
        }
    }
}
