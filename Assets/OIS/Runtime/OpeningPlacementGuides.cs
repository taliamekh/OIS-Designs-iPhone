using System;
using System.Collections.Generic;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class OpeningPlacementGuides : MaskableGraphic
    {
        static readonly MeasurementGuideKind[] kinds = { MeasurementGuideKind.BeforeClearance, MeasurementGuideKind.AfterClearance,
            MeasurementGuideKind.FloorClearance, MeasurementGuideKind.CeilingClearance };
        readonly Vector2[] from = new Vector2[4], to = new Vector2[4];
        readonly bool[] shown = new bool[4];
        readonly TMP_Text[] labels = new TMP_Text[4];
        internal IEnumerable<MeasurementGuideKind> VisibleGuideKinds
        {
            get { for (int i = 0; i < shown.Length; ++i) if (shown[i] && labels[i].gameObject.activeInHierarchy) yield return kinds[i]; }
        }
        internal void Configure(TMP_FontAsset font)
        {
            raycastTarget = false;
            AdaptiveGuideForeground.Bind(this);
            for (int i = 0; i < labels.Length; ++i)
            {
                var rect = new GameObject("Opening distance " + i, typeof(RectTransform)).GetComponent<RectTransform>();
                rect.SetParent(transform, false); rect.sizeDelta = new(95, 24);
                var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
                label.font = font; label.fontSize = 12; label.fontStyle = FontStyles.Bold;
                label.alignment = TextAlignmentOptions.Center; label.raycastTarget = false;
                MeasurementGuideLabel.Configure(label, kinds[i]);
                labels[i] = label;
            }
        }

        internal void Show(Camera camera, WallOpening cut, Vector3 levelOffset, MeasurementUnit unit, Color ink, bool plan)
        {
            var span = WallOpening.Span(cut.Wall, cut.Anchor);
            double left = cut.Start, right = cut.End, middle = (left + right) * .5;
            double bottom = cut.Bottom, top = cut.Top;
            double ceiling = cut.Anchor.Room.Interior.Height;
            double normal = (cut.Anchor.Forward ? 1 : -1) * (PlanGeometry.HalfWall + .025);
            Vector3 At(double along, double elevation)
            {
                var p = cut.Point(along, normal);
                return levelOffset + new Vector3((float)p.X, (float)elevation, (float)p.Z);
            }
            Segment(0, At(span.low, bottom), At(left, bottom), left - span.low);
            Segment(1, At(right, bottom), At(span.high, bottom), span.high - right);
            // Own size remains in Advanced dimensions. Normal placement communicates position only.
            Segment(2, At(middle, 0), At(middle, bottom), bottom, !plan && bottom > .005);
            Segment(3, At(middle, top), At(middle, ceiling), ceiling - top, !plan);
            if (color != ink) SetVerticesDirty();
            color = ink;
            void Segment(int index, Vector3 a, Vector3 b, double value, bool enabled = true)
            {
                bool visible = enabled && double.IsFinite(value) && value >= -PlanGeometry.Epsilon &&
                    camera.WorldToScreenPoint(a).z >= camera.nearClipPlane && camera.WorldToScreenPoint(b).z >= camera.nearClipPlane;
                Vector2 p = default, q = default;
                if (visible) { p = Project(a); q = Project(b); }
                bool changed = shown[index] != visible || from[index] != p || to[index] != q;
                shown[index] = visible; from[index] = p; to[index] = q;
                var label = labels[index]; var center = (p + q) * .5f;
                label.gameObject.SetActive(visible && rectTransform.rect.Contains(center));
                if (visible)
                {
                    string text = Measurement.Label(Math.Max(0, value), unit);
                    if (label.text != text) label.text = text;
                    label.color = ink;
                    label.rectTransform.anchoredPosition = center + new Vector2(index >= 2 ? 24 : 0, index >= 2 ? 0 : 12);
                }
                if (changed) SetVerticesDirty();
            }
            Vector2 Project(Vector3 point)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, camera.WorldToScreenPoint(point),
                    canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null, out var local);
                return local;
            }
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            for (int i = 0; i < shown.Length; ++i)
            {
                if (!shown[i]) continue;
                var a = from[i]; var b = to[i]; var n = Vector2.Perpendicular(b - a).normalized * 4;
                MeasurementGuideLabel.Stroke(mesh, a, b, color);
                MeasurementGuideLabel.Stroke(mesh, a - n, a + n, color);
                MeasurementGuideLabel.Stroke(mesh, b - n, b + n, color);
            }
        }
    }
}
