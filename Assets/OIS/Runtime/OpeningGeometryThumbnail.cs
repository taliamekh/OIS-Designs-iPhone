using System;
using System.Collections.Generic;
using System.Globalization;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview
{
    // Canvas triangles come from the actual style MeshFilters, rather than an
    // icon, photo stand-in or hand-drawn schematic. One cached projection per
    // preset; no per-frame work, Camera, RenderTexture, material or CPU readback.
    [RequireComponent(typeof(RectTransform), typeof(CanvasRenderer))]
    internal sealed class OpeningGeometryThumbnail : MaskableGraphic
    {
        OpeningThumbnailData data;
        internal void Configure(OpeningPaletteChoice choice)
        {
            raycastTarget = false;
            data = OpeningThumbnailGeometry.For(choice); SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper helper)
        {
            helper.Clear(); if (data == null || data.Triangles.Length == 0) return;
            Rect rect = GetPixelAdjustedRect();
            float scale = Mathf.Min(rect.width / data.Size.x, rect.height / data.Size.y);
            foreach (var triangle in data.Triangles)
            {
                int first = helper.currentVertCount;
                Color tint = triangle.Colour * color;
                Add(triangle.A); Add(triangle.B); Add(triangle.C);
                helper.AddTriangle(first, first + 1, first + 2);
                void Add(Vector2 point)
                {
                    var vertex = UIVertex.simpleVert; vertex.color = tint;
                    vertex.position = (point - data.Centre) * scale + rect.center;
                    helper.AddVert(vertex);
                }
            }
        }
    }

    internal readonly struct OpeningThumbnailTriangle
    {
        internal readonly Vector2 A, B, C;
        internal readonly Color Colour;
        internal readonly float Depth;
        internal OpeningThumbnailTriangle(Vector3 a, Vector3 b, Vector3 c, Color colour)
        { A = a; B = b; C = c; Colour = colour; Depth = (a.z + b.z + c.z) / 3; }
    }
    internal sealed class OpeningThumbnailData
    {
        internal readonly OpeningThumbnailTriangle[] Triangles;
        internal readonly Vector2 Centre, Size;
        internal readonly int SourceMeshCount;
        internal OpeningThumbnailData(OpeningThumbnailTriangle[] triangles, Vector2 min, Vector2 max, int meshCount)
        { Triangles = triangles; Centre = (min + max) / 2; Size = Vector2.Max(max - min, Vector2.one * .001f); SourceMeshCount = meshCount; }
    }

    internal static class OpeningThumbnailGeometry
    {
        internal const int MaximumCachedPreviews = 24;
        static readonly Dictionary<string, OpeningThumbnailData> Cache = new();
        static readonly Queue<string> Order = new();
        internal static int CachedCount => Cache.Count;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ClearCache() { Cache.Clear(); Order.Clear(); }
        internal static OpeningThumbnailData For(OpeningPaletteChoice choice)
        {
            if (choice == null) throw new ArgumentNullException(nameof(choice));
            string key = ((int)choice.Kind) + ":" + choice.StyleId + ":" + choice.DefaultWidth.ToString("R", CultureInfo.InvariantCulture)
                + ":" + choice.DefaultHeight.ToString("R", CultureInfo.InvariantCulture);
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var value = Project(choice);
            while (Cache.Count >= MaximumCachedPreviews) Cache.Remove(Order.Dequeue());
            Cache.Add(key, value); Order.Enqueue(key); return value;
        }
        static OpeningThumbnailData Project(OpeningPaletteChoice choice)
        {
            var stage = new GameObject("Temporary opening thumbnail geometry") { hideFlags = HideFlags.HideAndDontSave };
            stage.SetActive(false);
            try
            {
                var assembly = OpeningStyleVisuals.BuildPreviewAssembly(stage.transform, choice.Kind, choice.StyleId,
                    (float)choice.DefaultWidth, (float)choice.DefaultHeight, null, null);
                var triangles = new List<OpeningThumbnailTriangle>();
                var rotation = Quaternion.Euler(8, -19, 0);
                Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity), max = new(float.NegativeInfinity, float.NegativeInfinity);
                var filters = assembly.GetComponentsInChildren<MeshFilter>(true);
                foreach (var filter in filters)
                {
                    var mesh = filter.sharedMesh; if (!mesh) continue;
                    var vertices = mesh.vertices; var normals = mesh.normals; var indices = mesh.triangles;
                    var matrix = stage.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    var normalMatrix = matrix.inverse.transpose;
                    bool glass = filter.name.IndexOf("glazing", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hardware = filter.name.IndexOf("handle", StringComparison.OrdinalIgnoreCase) >= 0
                        || filter.name.IndexOf("hinge", StringComparison.OrdinalIgnoreCase) >= 0
                        || filter.name.IndexOf("pull", StringComparison.OrdinalIgnoreCase) >= 0;
                    Color baseColour = glass ? new(.42f, .65f, .73f, .53f) : hardware ? new(.22f, .24f, .25f, 1)
                        : choice.Kind == OpeningKind.Window ? new(.69f, .71f, .70f, 1) : new(.78f, .74f, .67f, 1);
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        Vector3 normal = rotation * normalMatrix.MultiplyVector(normals[indices[i]]).normalized;
                        if (normal.z <= .001f) continue;
                        Vector3 a = rotation * matrix.MultiplyPoint3x4(vertices[indices[i]]);
                        Vector3 b = rotation * matrix.MultiplyPoint3x4(vertices[indices[i + 1]]);
                        Vector3 c = rotation * matrix.MultiplyPoint3x4(vertices[indices[i + 2]]);
                        float light = .60f + .40f * Mathf.Max(0, Vector3.Dot(normal, new Vector3(-.35f, .55f, .76f).normalized));
                        var tint = new Color(baseColour.r * light, baseColour.g * light, baseColour.b * light, baseColour.a);
                        triangles.Add(new OpeningThumbnailTriangle(a, b, c, tint));
                        min = Vector2.Min(min, a); min = Vector2.Min(min, b); min = Vector2.Min(min, c);
                        max = Vector2.Max(max, a); max = Vector2.Max(max, b); max = Vector2.Max(max, c);
                    }
                }
                triangles.Sort((a, b) => a.Depth.CompareTo(b.Depth));
                return new OpeningThumbnailData(triangles.ToArray(), min, max, filters.Length);
            }
            finally
            {
                // Nothing native survives in the cache: only value-type vertices.
                if (Application.isPlaying) Object.Destroy(stage); else Object.DestroyImmediate(stage);
            }
        }
    }
}
