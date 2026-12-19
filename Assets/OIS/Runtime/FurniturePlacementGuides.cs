using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class FurniturePlacementGuides : MaskableGraphic
    {
        static readonly PlanPoint[] Directions = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };
        static readonly MeasurementGuideKind[] floorKinds = { MeasurementGuideKind.PositiveXClearance, MeasurementGuideKind.NegativeXClearance,
            MeasurementGuideKind.PositiveZClearance, MeasurementGuideKind.NegativeZClearance };
        readonly Vector2[] from = new Vector2[4], to = new Vector2[4];
        readonly bool[] visible = new bool[4];
        readonly double[] distances = { double.NaN, double.NaN, double.NaN, double.NaN };
        readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[4];
        readonly int[] avoidanceSides = new int[4];
        MeasurementUnit lastUnit;
        bool lastMounted;
        internal IEnumerable<MeasurementGuideKind> VisibleGuideKinds
        {
            get { for (int i = 0; i < labels.Length; ++i) if (visible[i] && labels[i].gameObject.activeInHierarchy)
                yield return labels[i].GetComponent<MeasurementGuideLabel>().Kind; }
        }

        internal readonly struct WallGuideSegment
        {
            internal readonly string Caption;
            internal readonly GeometryPoint3 From,To;
            internal readonly double Distance;
            internal readonly MeasurementGuideKind Kind;
            internal WallGuideSegment(string caption,GeometryPoint3 from,GeometryPoint3 to,double distance) =>
                (Caption,From,To,Distance,Kind) = (caption,from,to,distance,MeasurementGuideKind.AlongWallClearance);
            internal WallGuideSegment(MeasurementGuideKind kind,string caption,GeometryPoint3 from,GeometryPoint3 to,double distance) =>
                (Caption,From,To,Distance,Kind) = (caption,from,to,distance,kind);
        }

        internal static WallGuideSegment[] WallSegments(PlanRoom room,FurnitureItem item,IReadOnlyList<PlanWall> walls = null)
        {
            if (item.Mount == null) return Array.Empty<WallGuideSegment>();
            var inside = room.Inside(); int edge = item.Mount.Edge;
            if (edge < 0 || edge >= inside.Length) return Array.Empty<WallGuideSegment>();
            var a = inside[edge]; var vector = inside[(edge + 1) % inside.Length] - a;
            var axis = vector * (1 / vector.Length);
            double left = item.Mount.Offset - item.MaxX,right = item.Mount.Offset - item.MinX;
            double before = 0,after = vector.Length;
            foreach (var other in room.Furnishings.Where(other => other.Id != item.Id && other.Mount?.Edge == edge &&
                VerticalOverlap(item.Elevation,item.Top,other.Elevation,other.Top)))
                Obstacle(other.Mount.Offset - other.MaxX,other.Mount.Offset - other.MinX);
            var reference = room.Reference(); var span = reference[(edge + 1) % reference.Length] - reference[edge];
            foreach (var gap in room.WallGaps.Where(gap => gap.Edge == edge))
                Obstacle(PlanGeometry.Along(reference[edge] + span * gap.Start,a,axis),
                    PlanGeometry.Along(reference[edge] + span * gap.End,a,axis));
            if (walls != null)
            foreach (var cut in walls.SelectMany(wall => wall.Cuts).Where(cut =>
                cut.Wall.Faces.Any(face => face.Room.Id == room.Id && face.Edge == edge) &&
                VerticalOverlap(item.Elevation,item.Top,cut.Bottom,cut.Top + WallOpening.FrameTop)))
            {
                double start = PlanGeometry.Along(cut.Point(cut.Start - WallOpening.FrameExtent),a,axis);
                double end = PlanGeometry.Along(cut.Point(cut.End + WallOpening.FrameExtent),a,axis);
                Obstacle(Math.Min(start,end),Math.Max(start,end));
            }
            double middle = (item.Elevation + item.Top) / 2;
            return new[] {
                new WallGuideSegment(MeasurementGuideKind.FloorClearance,"Floor",At(item.Mount.Offset,0),At(item.Mount.Offset,item.Elevation),item.Elevation),
                new WallGuideSegment(MeasurementGuideKind.CeilingClearance,"Ceiling",At(item.Mount.Offset,item.Top),At(item.Mount.Offset,room.Interior.Height),room.Interior.Height - item.Top),
                new WallGuideSegment(MeasurementGuideKind.AlongWallClearance,"Along wall",At(before,middle),At(left,middle),left - before),
                new WallGuideSegment(MeasurementGuideKind.AlongWallClearance,"Along wall",At(right,middle),At(after,middle),after - right) };
            GeometryPoint3 At(double along,double height)
            {
                var point = a + axis * along + axis.Left * (item.MaxZ + .001);
                return new GeometryPoint3(point.X,height,point.Z);
            }
            void Obstacle(double start,double end)
            {
                if (end <= left + PlanGeometry.Epsilon) before = Math.Max(before,end);
                if (start >= right - PlanGeometry.Epsilon) after = Math.Min(after,start);
            }
        }
        static bool VerticalOverlap(double bottom,double top,double otherBottom,double otherTop) =>
            Math.Min(top,otherTop) > Math.Max(bottom,otherBottom) + PlanGeometry.Epsilon;

        internal void Configure(TMP_FontAsset font)
        {
            raycastTarget = false;
            AdaptiveGuideForeground.Bind(this);
            for (int i = 0; i < labels.Length; i++)
            {
                var area = new GameObject("Placement distance " + i, typeof(RectTransform)).GetComponent<RectTransform>();
                area.SetParent(transform, false); area.sizeDelta = new(95, 24);
                var label = area.gameObject.AddComponent<TextMeshProUGUI>();
                label.font = font; label.fontSize = 12; label.fontStyle = FontStyles.Bold;
                label.alignment = TextAlignmentOptions.Center; label.raycastTarget = false;
                MeasurementGuideLabel.Configure(label, floorKinds[i]);
                labels[i] = label;
            }
        }

        internal void Show(Camera camera, PlanRoom room, FurnitureItem item, Vector3 levelOffset, MeasurementUnit unit, Color ink,
            IReadOnlyList<PlanWall> walls = null, Vector2? avoidPoint = null)
        {
            var footprint = item.Footprint(room.Center); var boundary = room.Inside();
            var center = (footprint[0] + footprint[2]) * .5;
            bool mounted = item.Mount != null;
            var wallGuides = mounted ? WallSegments(room,item,walls) : null;
            bool changed = color != ink;
            color = ink;
            for (int i = 0; i < 4; i++)
            {
                double gap; Vector3 a,b;
                if (mounted && wallGuides.Length == 4)
                {
                    var guide = wallGuides[i]; gap = guide.Distance;
                    a = levelOffset + new Vector3((float)guide.From.X,(float)guide.From.Y,(float)guide.From.Z);
                    b = levelOffset + new Vector3((float)guide.To.X,(float)guide.To.Y,(float)guide.To.Z);
                }
                else
                {
                    var axis = Directions[i];
                    double objectDistance = RayLoop(center,axis,footprint),wallDistance = RayLoop(center,axis,boundary);
                    gap = wallDistance - objectDistance;
                    a = World(center + axis * objectDistance); b = World(center + axis * wallDistance);
                }
                bool on = (!mounted || wallGuides.Length == 4) && double.IsFinite(gap) &&
                    (mounted && i < 2 ? gap >= -PlanGeometry.Epsilon : gap > .005) && (mounted || PlanGeometry.Contains(boundary, center)) &&
                    camera.WorldToScreenPoint(a).z >= camera.nearClipPlane && camera.WorldToScreenPoint(b).z >= camera.nearClipPlane;
                Vector2 p = default, q = default;
                if (on) { p = Project(a); q = Project(b); }
                changed |= on != visible[i] || from[i] != p || to[i] != q;
                visible[i] = on; from[i] = p; to[i] = q;
                var label = labels[i];
                MeasurementGuideLabel.Configure(label, mounted && wallGuides.Length == 4 ? wallGuides[i].Kind :
                    floorKinds[i]);
                label.rectTransform.sizeDelta = new Vector2(mounted ? 145 : 95,24);
                label.gameObject.SetActive(on && rectTransform.rect.Contains((p + q) * .5f));
                if (!on) continue;
                if (distances[i] != gap || lastUnit != unit || lastMounted != mounted)
                    label.text = Measurement.Label(gap, unit);
                distances[i] = gap;
                label.color = ink;
                label.rectTransform.anchoredPosition = PlaceLabel(rectTransform.rect, (p + q) * .5f + new Vector2(0, 12),
                    label.rectTransform.sizeDelta, avoidPoint, ref avoidanceSides[i]);
            }
            lastUnit = unit;
            lastMounted = mounted;
            if (changed) SetVerticesDirty();
            Vector3 World(PlanPoint p) => levelOffset + new Vector3((float)p.X, (float)(item.Elevation + .008), (float)p.Z);
            Vector2 Project(Vector3 world)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, camera.WorldToScreenPoint(world),
                    canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null, out var local);
                return local;
            }
        }

        // All inputs are in this guide RectTransform's logical coordinates. Keep the complete label
        // inside its stage mask and at least six points clear of the 24-point rotation target radius.
        internal static Vector2 PlaceLabel(Rect clip, Vector2 desired, Vector2 size, Vector2? avoidPoint, ref int side)
        {
            const float margin = 6, targetRadius = 24;
            var half = size * .5f;
            var low = clip.min + half + Vector2.one * margin;
            var high = clip.max - half - Vector2.one * margin;
            if (low.x > high.x) low.x = high.x = clip.center.x;
            if (low.y > high.y) low.y = high.y = clip.center.y;
            Vector2 Clamp(Vector2 value) => new(Mathf.Clamp(value.x, low.x, high.x), Mathf.Clamp(value.y, low.y, high.y));
            var point = Clamp(desired);
            if (!avoidPoint.HasValue) { side = 0; return point; }
            var avoid = avoidPoint.Value;
            var extent = half + Vector2.one * (targetRadius + margin);
            var delta = point - avoid;
            bool Overlap(Vector2 value, float extra = 0) => Mathf.Abs(value.x - avoid.x) < extent.x + extra &&
                Mathf.Abs(value.y - avoid.y) < extent.y + extra;
            // Retain an acquired side until the original position clears a small hysteresis band.
            if (!Overlap(point, side == 0 ? 0 : margin)) { side = 0; return point; }
            Vector2 Candidate(int direction) => Clamp(direction switch {
                1 => new Vector2(Mathf.Max(point.x, avoid.x + extent.x + .25f), point.y),
                2 => new Vector2(Mathf.Min(point.x, avoid.x - extent.x - .25f), point.y),
                3 => new Vector2(point.x, Mathf.Max(point.y, avoid.y + extent.y + .25f)),
                _ => new Vector2(point.x, Mathf.Min(point.y, avoid.y - extent.y - .25f)) });
            if (side != 0)
            {
                var previous = Candidate(side);
                if (!Overlap(previous)) return previous;
            }
            int horizontal = delta.x >= 0 ? 1 : 2, vertical = delta.y >= 0 ? 3 : 4;
            bool mostlyHorizontal = Mathf.Abs(delta.x) / extent.x >= Mathf.Abs(delta.y) / extent.y;
            // Move outwards from the control instead of jumping to its opposite side while dragging.
            for (int attempt = 0; attempt < 4; ++attempt)
            {
                int direction = attempt switch { 0 => mostlyHorizontal ? horizontal : vertical,
                    1 => mostlyHorizontal ? vertical : horizontal, 2 => horizontal == 1 ? 2 : 1, _ => vertical == 3 ? 4 : 3 };
                var candidate = Candidate(direction);
                if (Overlap(candidate)) continue;
                side = direction; return candidate;
            }
            // A stage smaller than the label plus control can have no feasible separation. Preserve
            // mask bounds; the actual-render gate reports that exceptional occlusion instead of hiding it.
            side = 0; return point;
        }

        internal static double RayLoop(PlanPoint center, PlanPoint direction, PlanPoint[] loop)
        {
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < loop.Length; i++)
            {
                var start = loop[i]; var edge = loop[(i + 1) % loop.Length] - start;
                double cross = PlanPoint.Cross(direction, edge);
                if (Math.Abs(cross) < 1e-10) continue;
                double t = PlanPoint.Cross(start - center, edge) / cross;
                double u = PlanPoint.Cross(start - center, direction) / cross;
                if (t >= 0 && u >= 0 && u <= 1) nearest = Math.Min(nearest, t);
            }
            return nearest;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            for (int i = 0; i < visible.Length; i++)
            {
                if (!visible[i]) continue;
                Vector2 p = from[i], q = to[i], normal = Vector2.Perpendicular(q - p).normalized * 4;
                MeasurementGuideLabel.Stroke(mesh, p, q, color);
                MeasurementGuideLabel.Stroke(mesh, p - normal, p + normal, color);
                MeasurementGuideLabel.Stroke(mesh, q - normal, q + normal, color);
            }
        }
    }
}
