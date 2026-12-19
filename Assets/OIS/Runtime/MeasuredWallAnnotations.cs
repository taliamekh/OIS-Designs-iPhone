using System;
using System.Collections.Generic;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class MeasuredWallAnnotations : MaskableGraphic
    {
        internal readonly struct Segment
        {
            internal readonly PlanPoint A, B;
            internal readonly string Length;
            internal readonly bool Selected;
            internal Segment(PlanPoint a, PlanPoint b, string length, bool selected = false) =>
                (A, B, Length, Selected) = (a, b, length, selected);
        }

        readonly List<TextMeshProUGUI> labels = new();
        IReadOnlyList<Segment> segments = Array.Empty<Segment>();
        IReadOnlyList<PlanPoint> endpoints = Array.Empty<PlanPoint>();
        Camera view;
        TMP_FontAsset font;
        Vector3 level;
        Color accent, ink;

        internal void Configure(TMP_FontAsset typeface)
        { font = typeface; raycastTarget = false; }

        internal void Show(Camera camera, IReadOnlyList<Segment> walls, IReadOnlyList<PlanPoint> handles,
            MeasurementUnit unit, Color selectedInk, Color textInk, Vector3 offset)
        {
            view = camera; segments = walls; endpoints = handles; level = offset; accent = selectedInk; ink = textInk;
            int count = 0;
            foreach (var wall in segments)
            {
                var a = Project(wall.A); var b = Project(wall.B);
                if ((a - b).sqrMagnitude < 1600) continue;
                var normal = Normal(a, b);
                var at = (a + b) / 2 + normal * 23;
                if (!rectTransform.rect.Contains(at)) continue;
                if (count == labels.Count)
                {
                    var rect = RoomOverlay.Child("Wall length label", transform);
                    rect.sizeDelta = new(100, 25);
                    var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
                    text.font = font; text.fontSize = 12; text.fontStyle = FontStyles.Bold;
                    text.alignment = TextAlignmentOptions.Center;
                    text.textWrappingMode = TextWrappingModes.NoWrap;
                    text.overflowMode = TextOverflowModes.Truncate;
                    text.raycastTarget = false;
                    labels.Add(text);
                }
                var label = labels[count++];
                label.gameObject.SetActive(true);
                label.rectTransform.anchoredPosition = at;
                label.text = wall.Length;
                label.color = wall.Selected ? accent : ink;
            }
            for (; count < labels.Count; count++) labels[count].gameObject.SetActive(false);
            SetVerticesDirty();
        }

        Vector2 Project(PlanPoint point)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,
                view.WorldToScreenPoint(level + MeasuredGeometry.World(point)), null, out var local);
            return local;
        }

        static Vector2 Normal(Vector2 a, Vector2 b)
        { var axis = (b - a).normalized; return new(-axis.y, axis.x); }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!view) return;
            foreach (var wall in segments)
            {
                var a = Project(wall.A); var b = Project(wall.B);
                if ((a - b).sqrMagnitude < 1600) continue;
                var normal = Normal(a, b); var axis = (b - a).normalized;
                var p = a + normal * 23; var q = b + normal * 23;
                var color = wall.Selected ? accent : ink; color.a *= .65f;
                // Split under the text so the value remains readable over the plan.
                var middle = (p + q) / 2;
                float gap = Mathf.Min(46, (p - q).magnitude * .32f);
                Line(mesh, p, middle - axis * gap, color, 1);
                Line(mesh, middle + axis * gap, q, color, 1);
                Line(mesh, a + normal * 10, a + normal * 31, color, 1);
                Line(mesh, b + normal * 10, b + normal * 31, color, 1);
                Line(mesh, p - axis * 3 - normal * 3, p + axis * 3 + normal * 3, color, 1);
                Line(mesh, q - axis * 3 - normal * 3, q + axis * 3 + normal * 3, color, 1);
                if (wall.Selected) Line(mesh, a, b, accent, 3);
            }
            foreach (var endpoint in endpoints)
            {
                var center = Project(endpoint);
                Disc(mesh, center, 7, accent);
                Disc(mesh, center, 3.5f, Color.white);
            }
        }

        static void Line(VertexHelper mesh, Vector2 a, Vector2 b, Color color, float width)
        {
            if ((b - a).sqrMagnitude < .001f) return;
            var normal = Normal(a, b) * (width / 2);
            int start = mesh.currentVertCount;
            mesh.AddVert(a - normal, color, Vector2.zero); mesh.AddVert(a + normal, color, Vector2.zero);
            mesh.AddVert(b + normal, color, Vector2.zero); mesh.AddVert(b - normal, color, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
        }

        static void Disc(VertexHelper mesh, Vector2 at, float radius, Color color)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(at, color, Vector2.zero);
            for (int i = 0; i <= 16; i++)
            {
                float angle = i * Mathf.PI / 8;
                mesh.AddVert(at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, color, Vector2.zero);
                if (i > 0) mesh.AddTriangle(start, start + i, start + i + 1);
            }
        }
    }
}
