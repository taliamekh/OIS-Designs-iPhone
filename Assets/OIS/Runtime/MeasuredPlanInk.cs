using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Device-space line weights and hit-free labels keep the viewport usable at any zoom.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class MeasuredPlanInk : MaskableGraphic
    {
        internal readonly struct Outline
        {
            public PlanPoint[] Points { get; }
            public Color Ink { get; }
            public Color Wash { get; }
            public string Label { get; }
            public bool Dashed { get; }
            public PlanPoint? LabelAt { get; }

            public Outline(PlanPoint[] points, Color ink, Color wash = default, string label = "", bool dashed = false, PlanPoint? labelAt = null)
            {
                Points = points;
                Ink = ink;
                Wash = wash;
                Label = label;
                Dashed = dashed;
                LabelAt = labelAt;
            }
        }

        readonly List<TextMeshProUGUI> labels = new();
        IReadOnlyList<Outline> outlines = Array.Empty<Outline>();
        IReadOnlyList<PlanPoint> corners = Array.Empty<PlanPoint>();
        Camera camera;
        Vector3 floorOffset;
        TMP_FontAsset font;
        Color grid, cornerInk;
        bool drawChain;

        internal void Configure(TMP_FontAsset typeface)
        {
            font = typeface;
            raycastTarget = false;
        }

        internal void Show(Camera view, IReadOnlyList<Outline> shapes, IReadOnlyList<PlanPoint> draft,
            Color dots, Color gridInk, Color textInk, Vector3 offset = default, bool connectCorners = true)
        {
            camera = view;
            floorOffset = offset;
            outlines = shapes;
            corners = draft;
            drawChain = connectCorners;
            cornerInk = dots;
            grid = gridInk;
            int count = 0;
            foreach (var outline in outlines)
            {
                if (outline.Label.Length == 0) continue;
                var center = outline.LabelAt ?? new PlanBounds(outline.Points).Center;
                float scale = Mathf.Abs(Project(new PlanPoint(1, 0)).x - Project(default).x);
                float clearance = Mathf.Clamp(22 / Mathf.Max(1, scale), .12f, .5f);
                if (outline.LabelAt == null && !PlanGeometry.Contains(outline.Points, center, clearance))
                {
                    var mesh = PlanGeometry.Triangulate(outline.Points);
                    double largest = 0;
                    for (int i = 0; i < mesh.Length; i += 3)
                    {
                        var a = outline.Points[mesh[i]];
                        var b = outline.Points[mesh[i + 1]];
                        var c = outline.Points[mesh[i + 2]];
                        double area = PlanPoint.Cross(b - a, c - a);
                        if (area <= largest) continue;
                        largest = area;
                        center = (a + b + c) * (1.0 / 3);
                    }
                }
                var position = Project(center);
                var rect = rectTransform.rect;
                float margin = outline.LabelAt == null ? 40 : 12;
                if (position.x < rect.xMin + margin || position.x > rect.xMax - margin ||
                    position.y < rect.yMin + 10 || position.y > rect.yMax - 10) continue;
                if (count == labels.Count)
                {
                    var box = RoomOverlay.Child("Plan room name", transform);
                    box.sizeDelta = new Vector2(100, 24);
                    var label = box.gameObject.AddComponent<TextMeshProUGUI>();
                    label.font = font;
                    label.fontSize = 12;
                    label.fontStyle = FontStyles.Bold;
                    label.alignment = TextAlignmentOptions.Center;
                    label.textWrappingMode = TextWrappingModes.NoWrap;
                    label.overflowMode = TextOverflowModes.Truncate;
                    label.raycastTarget = false;
                    labels.Add(label);
                }
                var item = labels[count++];
                item.gameObject.SetActive(true);
                item.rectTransform.anchoredPosition = position;
                item.text = outline.Label;
                item.color = textInk;
            }
            for (; count < labels.Count; count++) labels[count].gameObject.SetActive(false);
            SetVerticesDirty();
        }

        Vector2 Project(PlanPoint point)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,
                camera.WorldToScreenPoint(floorOffset + MeasuredGeometry.World(point)), null, out var local);
            return local;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!camera) return;
            var box = rectTransform.rect;
            if (grid.a > 0)
            {
                var origin = Project(default);
                float spacing = Mathf.Abs(Project(new PlanPoint(.5, 0)).x - origin.x);
                if (spacing > 1)
                {
                    var rooms = outlines.Where(shape => !shape.Dashed && shape.Wash.a == 0 && shape.Label.Length > 0 && shape.LabelAt == null)
                        .Select(shape => Array.ConvertAll(shape.Points, Project)).ToArray();
                    while (spacing < 12) spacing *= 2;
                    PlanGrid.Draw(mesh, box, origin, spacing, grid, rooms);
                }
            }
            foreach (var shape in outlines)
            {
                var p = Array.ConvertAll(shape.Points, Project);
                if (shape.Wash.a > 0)
                {
                    int start = mesh.currentVertCount;
                    foreach (var point in p) mesh.AddVert(point, shape.Wash, Vector2.zero);
                    var fill = PlanGeometry.Triangulate(shape.Points);
                    for (int i = 0; i < fill.Length; i += 3) mesh.AddTriangle(start + fill[i], start + fill[i + 1], start + fill[i + 2]);
                }
                if (shape.Ink.a == 0) continue;
                int edges = p.Length == 2 ? 1 : p.Length;
                for (int i = 0; i < edges; i++)
                {
                    var a = p[i];
                    var b = p[(i + 1) % p.Length];
                    if (!shape.Dashed) Line(a, b, shape.Ink, 2);
                    else
                    {
                        if (!Clip(ref a, ref b, box)) continue;
                        var direction = (b - a).normalized;
                        float length = Vector2.Distance(a, b);
                        for (float along = 0; along < length; along += 12)
                            Line(a + direction * along, a + direction * Mathf.Min(along + 6, length), shape.Ink, 1.5f);
                    }
                }
            }
            for (int i = 0; i < corners.Count; i++)
            {
                var point = Project(corners[i]);
                if (drawChain && i > 0) Line(Project(corners[i - 1]), point, cornerInk, 2);
                Line(point - new Vector2(4, 0), point + new Vector2(4, 0), cornerInk, 8);
            }

            void Line(Vector2 a, Vector2 b, Color tint, float width)
            {
                Vector2 axis = (b - a).normalized;
                Vector2 normal = new Vector2(-axis.y, axis.x) * (width * .5f);
                int start = mesh.currentVertCount;
                mesh.AddVert(a - normal, tint, Vector2.zero);
                mesh.AddVert(b - normal, tint, Vector2.zero);
                mesh.AddVert(b + normal, tint, Vector2.zero);
                mesh.AddVert(a + normal, tint, Vector2.zero);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }
        }

        static bool Clip(ref Vector2 a, ref Vector2 b, Rect box)
        {
            var origin = a;
            var delta = b - a;
            float start = 0, end = 1;
            if (!Limit(origin.x, delta.x, box.xMin, box.xMax) ||
                !Limit(origin.y, delta.y, box.yMin, box.yMax)) return false;
            a = origin + start * delta;
            b = origin + end * delta;
            return true;

            bool Limit(float at, float direction, float min, float max)
            {
                if (Mathf.Abs(direction) < .001f) return at >= min && at <= max;
                float enter = (min - at) / direction, exit = (max - at) / direction;
                if (enter > exit) (enter, exit) = (exit, enter);
                start = Mathf.Max(start, enter);
                end = Mathf.Min(end, exit);
                return start < end;
            }
        }
    }
}
