using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    public static partial class WallDrawing
    {
        public static PlanPoint Project(PlanPoint point, PlanPoint a, PlanPoint b)
        {
            var axis = b - a;
            return a + axis * Math.Clamp(PlanPoint.Dot(point - a, axis) / PlanPoint.Dot(axis, axis), 0, 1);
        }

        public static PlanPoint SnapDraft(RoomDraft draft, PlanPoint at, IEnumerable<PlanWall> saved,
            double radius, int start = -1, int moving = -1)
        {
            var best = new PlanPoint(Math.Round(at.X * 10) / 10, Math.Round(at.Z * 10) / 10);
            if (start >= 0)
            {
                var origin = draft.Corners[start];
                if (Math.Abs(at.X - origin.X) < radius / 2) best = new(origin.X, best.Z);
                if (Math.Abs(at.Z - origin.Z) < radius / 2) best = new(best.X, origin.Z);
            }
            double closest = radius;
            bool found = false;
            void Consider(PlanPoint point)
            {
                double distance = (at - point).Length;
                if (distance > closest) return;
                found = true;
                closest = distance;
                best = point;
            }
            foreach (var wall in saved ?? Array.Empty<PlanWall>())
                if (!wall.Removed) { Consider(wall.A); Consider(wall.B); }
            for (int i = 0; i < draft.Corners.Count; ++i)
                if (i != moving) Consider(draft.Corners[i]);
            if (found) return best;
            foreach (var wall in saved ?? Array.Empty<PlanWall>())
                if (!wall.Removed) Consider(Project(at, wall.A, wall.B));
            foreach (var edge in draft.Edges)
                if (edge.A != moving && edge.B != moving)
                    Consider(Project(at, draft.Corners[edge.A], draft.Corners[edge.B]));
            return best;
        }

        static RoomDraft Drawing(RoomDraft draft, IReadOnlyList<PlanPoint> points,
            IReadOnlyList<DraftEdge> edges, IReadOnlyList<DraftAnchor> anchors) =>
            new(draft.Id, draft.Name, draft.Shape, points, null, edges, anchors);

        static bool Accept(RoomDraft candidate, out RoomDraft next, out string error)
        {
            next = null;
            if (!ValidConnections(candidate, out error)) return false;
            next = candidate;
            return true;
        }

        // Resolve an already snapped coordinate. Reusing the same node keeps all
        // incident walls together through moves, length changes and save/reopen.
        public static bool TryPoint(RoomDraft draft, PlanPoint point, IEnumerable<PlanWall> saved,
            out RoomDraft next, out int node, out string error)
        {
            next = null;
            node = -1;
            error = "Choose a valid point.";
            if (!Drawable(draft) || !point.IsValid) return false;
            for (int i = 0; i < draft.Corners.Count; i++)
                if ((draft.Corners[i] - point).Length < PlanGeometry.Epsilon)
                {
                    node = i;
                    next = draft;
                    error = null;
                    return true;
                }
            node = draft.Corners.Count;
            var anchors = draft.Anchors.ToList();
            var anchor = Host(draft, node, point, saved);
            if (anchor.HasValue) anchors.Add(anchor.Value);
            return Accept(Drawing(draft, draft.Corners.Append(point).ToArray(), draft.Edges, anchors), out next, out error);
        }

        static DraftAnchor? Host(RoomDraft draft, int node, PlanPoint point, IEnumerable<PlanWall> saved)
        {
            for (int i = 0; i < draft.Edges.Count; i++)
            {
                if (draft.Edges[i].A == node || draft.Edges[i].B == node) continue;
                var (a, b) = draft.Span(i);
                if (PlanGeometry.DistanceToSegment(point, a, b) < PlanGeometry.Epsilon)
                    return new DraftAnchor(node, i);
            }
            foreach (var wall in saved ?? Array.Empty<PlanWall>())
            {
                if (wall.Removed || PlanGeometry.DistanceToSegment(point, wall.A, wall.B) >= PlanGeometry.Epsilon ||
                    (point - wall.A).Length < PlanGeometry.Epsilon || (point - wall.B).Length < PlanGeometry.Epsilon) continue;
                return new DraftAnchor(node, -1, wall.A, wall.B);
            }
            return null;
        }

        public static bool TryConnect(RoomDraft draft, int start, PlanPoint end, IEnumerable<PlanWall> saved,
            out RoomDraft next, out string error)
        {
            next = null;
            error = "Choose a wall start.";
            if (!Drawable(draft) || start < 0 || start >= draft.Corners.Count ||
                !TryPoint(draft, end, saved, out var placed, out int finish, out error)) return false;
            var edges = placed.Edges.Append(new DraftEdge(start, finish)).ToArray();
            return Accept(Drawing(placed, placed.Corners, edges, placed.Anchors), out next, out error);
        }

        public static bool TryDistance(RoomDraft draft, int anchor, bool fromEnd, double distance,
            out RoomDraft next, out string error)
        {
            next = null;
            error = "Leave at least 15 cm on each side.";
            if (!Drawable(draft) || anchor < 0 || anchor >= draft.Anchors.Count) return false;
            var pin = draft.Anchors[anchor];
            var (a, b) = pin.Span(draft);
            double length = (b - a).Length;
            if (!(distance >= MinimumLength && distance <= length - MinimumLength + PlanGeometry.Epsilon)) return false;
            var target = fromEnd ? b + (a - b) * (distance / length) : a + (b - a) * (distance / length);
            return MoveNode(draft, pin.Node, target, out next, out error);
        }

        static bool MoveNode(RoomDraft draft, int node, PlanPoint target, out RoomDraft next, out string error,
            HashSet<int> run = null, bool join = false, IEnumerable<PlanWall> saved = null)
        {
            var points = draft.Corners.ToArray();
            if (run != null)
                foreach (int index in run) points[index] += target - draft.Corners[node];
            points[node] = target;
            // Hosts precede their anchors. Preserve relative position on each
            // resized span, including anchors on a wall starting at an anchor.
            foreach (var anchor in draft.Anchors)
            {
                if (anchor.Node == node || anchor.Wall < 0) continue;
                var host = draft.Edges[anchor.Wall];
                var (a, b) = anchor.Span(draft);
                var t = (draft.Corners[anchor.Node] - a).Length / (b - a).Length;
                points[anchor.Node] = points[host.A] + (points[host.B] - points[host.A]) * t;
            }
            if (join)
            {
                int match = Array.FindIndex(points, p => (p - target).Length < PlanGeometry.Epsilon);
                if (match == node) match = Array.FindIndex(points, node + 1, p => (p - target).Length < PlanGeometry.Epsilon);
                if (match >= 0)
                {
                    // Merge identities, including all incident walls and any
                    // downstream references to the endpoint being removed.
                    int Map(int index)
                    {
                        if (index == node) index = match;
                        return index > node ? index - 1 : index;
                    }
                    var edges = draft.Edges.Select(edge => new DraftEdge(Map(edge.A), Map(edge.B))).ToArray();
                    var pins = draft.Anchors.Select(pin => new DraftAnchor(Map(pin.Node), pin.Wall, pin.Start, pin.End));
                    return Reattach(draft, points.Where((_, i) => i != node).ToArray(), edges, pins, out next, out error);
                }
                var pin = Host(draft, node, target, saved);
                if (pin.HasValue)
                    return Reattach(draft, points, draft.Edges, draft.Anchors.Append(pin.Value), out next, out error);
            }
            return Accept(Drawing(draft, points, draft.Edges, draft.Anchors), out next, out error);
        }

        // Moving an older endpoint onto a newer wall can change the order in
        // which host positions are needed. Reject cyclic attachments.
        static bool Reattach(RoomDraft draft, PlanPoint[] points, IReadOnlyList<DraftEdge> edges,
            IEnumerable<DraftAnchor> anchors, out RoomDraft next, out string error)
        {
            var remaining = anchors.ToList();
            var ordered = new List<DraftAnchor>();
            while (remaining.Count > 0)
            {
                int index = remaining.FindIndex(pin => pin.Wall < 0 || !remaining.Any(other =>
                    other.Node == edges[pin.Wall].A || other.Node == edges[pin.Wall].B));
                if (index < 0)
                {
                    next = null;
                    error = "An anchor cannot control its own wall.";
                    return false;
                }
                ordered.Add(remaining[index]);
                remaining.RemoveAt(index);
            }
            return Accept(Drawing(draft, points, edges, ordered), out next, out error);
        }

        // Logical hosts remain whole for distance editing. Planar operations
        // see the individual spans between consecutive junctions.
        static IEnumerable<DraftEdge> Spans(RoomDraft draft)
        {
            for (int i = 0; i < draft.Edges.Count; i++)
            {
                var edge = draft.Edges[i];
                int previous = edge.A;
                foreach (var anchor in draft.Anchors.Where(pin => pin.Wall == i)
                    .OrderBy(pin => (draft.Corners[pin.Node] - draft.Corners[edge.A]).Length))
                {
                    yield return new(previous, anchor.Node);
                    previous = anchor.Node;
                }
                yield return new(previous, edge.B);
            }
        }

        internal static bool ValidConnections(RoomDraft draft, out string error)
        {
            var points = draft.Corners;
            error = "Finish the outline or undo a point.";
            if (points.Count > PlanGeometry.MaxCorners || draft.Edges.Count > 3 * PlanGeometry.MaxCorners ||
                draft.Anchors.Count > points.Count) return false;
            error = "Choose distinct wall endpoints.";
            bool Valid(int node) => node >= 0 && node < points.Count;
            for (int i = 0; i < points.Count; i++)
            {
                if (!points[i].IsValid) return false;
                for (int j = 0; j < i; j++)
                    if ((points[i] - points[j]).Length < PlanGeometry.Epsilon) return false;
            }
            foreach (var edge in draft.Edges)
                if (!Valid(edge.A) || !Valid(edge.B) || edge.A == edge.B) return false;

            error = "Leave at least 15 cm on each side of the anchor.";
            var pending = draft.Anchors.Select(pin => pin.Node).ToHashSet();
            foreach (var pin in draft.Anchors)
            {
                if (!Valid(pin.Node) || pin.Wall < -1 || pin.Wall >= draft.Edges.Count) return false;
                if (pin.Wall >= 0 && (pending.Contains(draft.Edges[pin.Wall].A) ||
                    pending.Contains(draft.Edges[pin.Wall].B))) return false;
                if (!pending.Remove(pin.Node)) return false;
                var (a, b) = pin.Span(draft);
                var point = points[pin.Node];
                if (!a.IsValid || !b.IsValid || (a - b).Length < MinimumLength ||
                    PlanGeometry.DistanceToSegment(point, a, b) > PlanGeometry.Epsilon ||
                    Math.Min((a - point).Length, (b - point).Length) < MinimumLength - PlanGeometry.Epsilon) return false;
                if (pin.Wall < 0 && draft.Anchors.Any(other => other.Node < pin.Node && other.Wall < 0 &&
                    other.Start.Equals(a) && other.End.Equals(b) &&
                    (points[other.Node] - point).Length < MinimumLength - PlanGeometry.Epsilon)) return false;
            }
            var spans = Spans(draft).ToArray();
            for (int i = 0; i < spans.Length; ++i)
            {
                var edge = spans[i];
                var a = points[edge.A];
                var b = points[edge.B];
                error = "Leave at least 15 cm between endpoints.";
                if ((a - b).Length < MinimumLength - PlanGeometry.Epsilon) return false;
                error = "Walls cannot overlap or cross. Join at an endpoint or anchor.";
                for (int j = 0; j < points.Count; j++)
                    if (j != edge.A && j != edge.B &&
                        PlanGeometry.DistanceToSegment(points[j], a, b) < PlanGeometry.Epsilon) return false;
                for (int j = 0; j < i; ++j)
                {
                    var other = spans[j];
                    bool sharedA = edge.A == other.A || edge.A == other.B;
                    bool sharedB = edge.B == other.A || edge.B == other.B;
                    if (sharedA && sharedB) return false;
                    if (!sharedA && !sharedB && Intersects(a, b, points[other.A], points[other.B])) return false;
                }
            }
            error = null;
            return true;
        }
    }
}
