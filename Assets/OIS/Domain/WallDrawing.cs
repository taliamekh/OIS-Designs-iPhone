using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    // Draft coordinates are wall centre-lines, in metres. Closing is a command,
    // never an extra duplicate corner stored in the polygon.
    public static partial class WallDrawing
    {
        public const double MinimumLength = .15, SnapDistance = .20;

        public static PlanPoint Snap(PlanPoint point, IReadOnlyList<PlanPoint> corners,
            IEnumerable<PlanWall> walls = null, int ignoreCorner = -1, double radius = SnapDistance)
        {
            if (!point.IsValid) return point;
            var best = new PlanPoint(Math.Round(point.X * 10) / 10, Math.Round(point.Z * 10) / 10);
            double closest = radius;
            // Endpoints take precedence over a projection or grid rounding.
            var endpoints = (walls ?? Array.Empty<PlanWall>()).SelectMany(wall => new[] { wall.A, wall.B });
            endpoints = endpoints.Concat(corners.Where((_, i) => i != ignoreCorner));
            bool endpoint = false;
            foreach (var candidate in endpoints)
            {
                double distance = (candidate - point).Length;
                if (distance > closest) continue;
                closest = distance;
                best = candidate;
                endpoint = true;
            }
            if (endpoint) return best;
            foreach (var wall in walls ?? Array.Empty<PlanWall>())
            {
                double along = Math.Clamp(PlanGeometry.Along(point, wall.A, wall.Axis), 0, wall.Length);
                var candidate = wall.A + wall.Axis * along;
                double distance = (candidate - point).Length;
                if (distance >= closest) continue;
                closest = distance;
                best = candidate;
            }
            if (closest < radius) return best;
            if (corners.Count > 0)
            {
                var previous = corners[ignoreCorner >= 0 ? Math.Max(0, ignoreCorner - 1) : corners.Count - 1];
                if (Math.Abs(point.X - previous.X) < radius / 2) best = new(previous.X, best.Z);
                if (Math.Abs(point.Z - previous.Z) < radius / 2) best = new(best.X, previous.Z);
            }
            return best;
        }

        public static bool TryAppend(RoomDraft before, PlanPoint point, out RoomDraft next, out string error)
        {
            next = null;
            error = "Choose a valid drawing draft and endpoint.";
            if (!Drawable(before) || !point.IsValid) return false;
            return before.Corners.Count == 0
                ? TryPoint(before, point, null, out next, out _, out error)
                : TryConnect(before, before.Corners.Count - 1, point, null, out next, out error);
        }

        public static bool TryMoveCorner(RoomDraft before, int corner, PlanPoint point,
            out RoomDraft next, out string error, IEnumerable<PlanWall> saved = null)
        {
            next = null;
            error = "Select a valid draft endpoint.";
            if (!Drawable(before) || corner < 0 || corner >= before.Corners.Count || !point.IsValid) return false;
            foreach (var anchor in before.Anchors)
                if (anchor.Node == corner)
                {
                    var (a, b) = anchor.Span(before);
                    double length = (b - a).Length;
                    double distance = Math.Clamp(PlanGeometry.Along(point, a, (b - a) * (1 / length)),
                        MinimumLength, Math.Max(MinimumLength, length - MinimumLength));
                    return MoveNode(before, corner, a + (b - a) * (distance / length), out next, out error);
                }
            return MoveNode(before, corner, point, out next, out error, join: true, saved: saved);
        }

        public static bool TrySetLength(RoomDraft before, int edge, double length,
            out RoomDraft next, out string error)
        {
            next = null;
            error = "Enter a wall length of at least 15 cm.";
            if (!Drawable(before) || edge < 0 || edge >= before.Edges.Count ||
                !(length >= MinimumLength && length <= RoomState.MaximumSpan * 2)) return false;
            var (a, b) = before.Span(edge);
            var wall = before.Edges[edge];
            var delta = b - a;
            if (delta.Length < PlanGeometry.Epsilon) return false;
            bool fixedA = before.Anchors.Any(anchor => anchor.Node == wall.A);
            bool fixedB = before.Anchors.Any(anchor => anchor.Node == wall.B);
            if (fixedA && fixedB) { error = "Move an anchor to change this length."; return false; }
            var axis = delta * (1 / delta.Length);
            var spans = Spans(before).ToArray();
            var group = ConnectedNodes(spans, wall.A);
            // Prefer the outside end of a return (for example a T arm).
            // Translate its perpendicular run so opposite sides stay aligned.
            bool fromA = fixedB || (!fixedA &&
                group.All(i => PlanGeometry.Along(before.Corners[i], a, axis) >= -PlanGeometry.Epsilon) &&
                group.Any(i => PlanGeometry.Along(before.Corners[i], b, axis) > PlanGeometry.Epsilon));
            int moving = fromA ? wall.A : wall.B;
            var run = ConnectedNodes(spans.Where(span => Math.Abs(PlanPoint.Dot(
                before.Corners[span.B] - before.Corners[span.A], axis)) < PlanGeometry.Epsilon).ToArray(), moving);
            var target = fromA ? b - axis * length : a + axis * length;
            return MoveNode(before, moving, target, out next, out error, run: run);
        }

        static HashSet<int> ConnectedNodes(DraftEdge[] edges, int start)
        {
            var nodes = new HashSet<int> { start };
            int size;
            do
            {
                size = nodes.Count;
                foreach (var edge in edges)
                    if (nodes.Contains(edge.A)) nodes.Add(edge.B);
                    else if (nodes.Contains(edge.B)) nodes.Add(edge.A);
            } while (nodes.Count != size);
            return nodes;
        }

        public static bool TryClose(RoomDraft before, double height, out RoomDraft next, out string error)
        {
            next = null;
            if (!TryRooms(before, height, out var rooms, out error)) return false;
            if (rooms.Count != 1) { error = "Finish the connected rooms together."; return false; }
            next = before.WithRoom(rooms[0]);
            return true;
        }

        static bool Drawable(RoomDraft draft) => draft != null && draft.Shape == RoomShape.Drawn &&
            draft.Corners != null;

        static bool Intersects(PlanPoint a, PlanPoint b, PlanPoint c, PlanPoint d)
        {
            if (PlanGeometry.DistanceToSegment(a, c, d) < PlanGeometry.Epsilon ||
                PlanGeometry.DistanceToSegment(b, c, d) < PlanGeometry.Epsilon ||
                PlanGeometry.DistanceToSegment(c, a, b) < PlanGeometry.Epsilon ||
                PlanGeometry.DistanceToSegment(d, a, b) < PlanGeometry.Epsilon) return true;
            double abC = PlanPoint.Cross(b - a, c - a), abD = PlanPoint.Cross(b - a, d - a);
            double cdA = PlanPoint.Cross(d - c, a - c), cdB = PlanPoint.Cross(d - c, b - c);
            return abC * abD < -PlanGeometry.Epsilon * PlanGeometry.Epsilon &&
                cdA * cdB < -PlanGeometry.Epsilon * PlanGeometry.Epsilon;
        }
    }
}
