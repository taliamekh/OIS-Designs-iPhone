using System.Collections.Generic;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Hit testing uses the same projected positions as the ink. The labels
    // themselves never intercept a pan or the second finger of a pinch.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class PlanWallDimensions : MaskableGraphic
    {
        sealed class Face
        {
            internal WallEdgeKey Key;
            internal PlanPoint A, B;
            internal Vector2 Start, End, Center, Axis, Normal;
            internal TextMeshProUGUI Label;
            internal float HalfWidth;
            internal bool Selected;
        }

        readonly List<Face> faces = new();
        readonly List<Rect> occupied = new();
        FloorPlan floor;
        MeasurementUnit units;
        TMP_FontAsset font;
        Vector2 origin, metre;
        Rect lastClip;
        WallEdgeKey? lastSelection;
        Color lastInk;

        internal void Configure(TMP_FontAsset typeface)
        {
            font = typeface;
            raycastTarget = false;
            AdaptiveGuideForeground.Bind(this);
        }

        void Bind(FloorPlan plan, MeasurementUnit unit)
        {
            floor = plan;
            units = unit;
            int index = 0;
            bool hasGaps = false;
            foreach (var room in plan.Rooms) hasGaps |= room.WallGaps.Count != 0;
            var present = new HashSet<WallEdgeKey>();
            if (hasGaps)
                foreach (var wall in plan.Walls())
                    if (!wall.Removed)
                        foreach (var side in wall.Faces) present.Add(new(side.Room.Id, side.Edge));
            foreach (var room in plan.Rooms)
            {
                var points = room.Inside();
                for (int edge = 0; edge < points.Length; edge++)
                {
                    var key = new WallEdgeKey(room.Id, edge);
                    if (hasGaps && !present.Contains(key)) continue;
                    var a = points[edge];
                    var b = points[(edge + 1) % points.Length];
                    var face = index < faces.Count ? faces[index] : new Face();
                    if (index++ == faces.Count) faces.Add(face);
                    if (!face.Label || !face.Key.Equals(key))
                    {
                        if (face.Label) Destroy(face.Label.gameObject);
                        face.Label = MakeLabel(room.Id, edge);
                    }
                    var label = face.Label;
                    label.text = Measurement.Label((b - a).Length, unit);
                    float width = Mathf.Max(44, label.preferredWidth + 6);
                    label.rectTransform.sizeDelta = new(width, 19);
                    MeasurementGuideLabel.Configure(label, System.Math.Abs(b.X - a.X) >= System.Math.Abs(b.Z - a.Z)
                        ? MeasurementGuideKind.RoomWidth : MeasurementGuideKind.RoomDepth);
                    face.Key = key;
                    face.A = a;
                    face.B = b;
                    face.HalfWidth = width / 2;
                }
            }
            while (faces.Count > index)
            {
                Destroy(faces[^1].Label.gameObject);
                faces.RemoveAt(faces.Count - 1);
            }
        }

        TextMeshProUGUI MakeLabel(string id, int edge)
        {
            var rect = RoomOverlay.Child("Wall dimension " + id + " " + edge, transform);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = 12;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            return label;
        }

        internal void Show(Camera camera, FloorPlan plan, MeasurementUnit unit, Vector3 level, Color ink,
            WallEdgeKey? selected)
        {
            bool changed = floor != plan || units != unit;
            if (changed) Bind(plan, unit);
            var clip = rectTransform.rect;
            var projectedOrigin = Project(default);
            var projectedMetre = Project(new PlanPoint(1, 1));
            if (!changed && lastClip == clip && projectedOrigin == origin && projectedMetre == metre &&
                lastInk == ink && System.Nullable.Equals(lastSelection, selected)) return;
            origin = projectedOrigin;
            metre = projectedMetre;
            lastClip = clip;
            lastInk = ink;
            lastSelection = selected;
            occupied.Clear();
            foreach (var face in faces)
            {
                var a = Project(face.A);
                var b = Project(face.B);
                var axis = (b - a).normalized;
                var outward = new Vector2(axis.y, -axis.x);
                var middle = (a + b) * .5f;
                bool visible = clip.Contains(middle);
                var label = face.Label;
                label.gameObject.SetActive(visible);
                if (!visible) continue;

                // Prefer the exterior for a single room. In joined rooms, put
                // each face on its own side of the shared wall.
                var extent = new Vector2(Mathf.Abs(axis.x), Mathf.Abs(axis.y)) * face.HalfWidth
                    + new Vector2(Mathf.Abs(axis.y), Mathf.Abs(axis.x)) * 10;
                var normal = plan.Rooms.Count == 1 ? outward : -outward;
                Rect box = default;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    var side = attempt % 2 == 0 ? normal : -normal;
                    var center = middle + side * (25 + 21 * (attempt / 2));
                    var candidate = new Rect(center - extent, extent * 2);
                    if (attempt > 0 && (!clip.Contains(candidate.min) || !clip.Contains(candidate.max))) continue;
                    face.Normal = side;
                    face.Center = center;
                    box = candidate;
                    if (clip.Contains(box.min) && clip.Contains(box.max) && !Overlaps(box)) break;
                }
                occupied.Add(box);
                face.Start = a + face.Normal * 13;
                face.End = b + face.Normal * 13;
                face.Axis = axis;
                face.Selected = selected.HasValue && selected.Value.Equals(face.Key);
                float angle = Mathf.Atan2(axis.y, axis.x) * Mathf.Rad2Deg;
                if (angle > 90) angle -= 180;
                if (angle <= -90) angle += 180;
                label.rectTransform.anchoredPosition = face.Center;
                label.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
                label.color = ink;
                label.fontStyle = face.Selected ? FontStyles.Bold : FontStyles.Normal;
            }
            SetVerticesDirty();

            Vector2 Project(PlanPoint point)
            {
                var screen = camera.WorldToScreenPoint(level + MeasuredGeometry.World(point));
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, null, out var local);
                return local;
            }
        }

        bool Overlaps(Rect box)
        {
            foreach (var other in occupied) if (box.Overlaps(other)) return true;
            return false;
        }

        internal bool TryAdjacent(WallEdgeKey current, int step, out WallEdgeKey next)
        {
            int index = faces.FindIndex(face => face.Key.Equals(current));
            next = index < 0 ? default : faces[(index + step + faces.Count) % faces.Count].Key;
            return index >= 0;
        }

        internal bool TryHit(Vector2 screen, out WallEdgeKey key)
        {
            key = default;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, null, out var point)
                || !rectTransform.rect.Contains(point)) return false;
            float best = float.PositiveInfinity;
            foreach (var face in faces)
            {
                if (!face.Label.gameObject.activeSelf) continue;
                var d = point - face.Center;
                float along = Mathf.Abs(Vector2.Dot(d, face.Axis));
                float across = Mathf.Abs(Vector2.Dot(d, face.Normal));
                if (along > face.HalfWidth || across > 18 || d.sqrMagnitude >= best) continue;
                best = d.sqrMagnitude;
                key = face.Key;
            }
            return best < float.PositiveInfinity;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            foreach (var face in faces)
            {
                if (!face.Label.gameObject.activeSelf) continue;
                float width = face.Selected ? 2.5f : 1;
                var tick = face.Normal * 4;
                MeasurementGuideLabel.Stroke(mesh, face.Start, face.End, Color.white, width);
                // A large floor can have 64 rooms with 32 edges each. Omit only
                // end ticks on dense plans to stay within the UI vertex limit.
                if (faces.Count > 1800) continue;
                MeasurementGuideLabel.Stroke(mesh, face.Start - tick, face.Start + tick, Color.white, width);
                MeasurementGuideLabel.Stroke(mesh, face.End - tick, face.End + tick, Color.white, width);
            }
        }
    }
}
