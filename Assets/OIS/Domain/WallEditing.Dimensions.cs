using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    public static partial class WallEditing
    {
        public static double Length(IReadOnlyList<PlanPoint> points, int edge) =>
            (points[(edge + 1) % points.Count] - points[edge]).Length;

        // The plan displays clear lengths. Keeping the corner angles fixed makes the
        // change in length identical at the inside face and at the wall centre.
        public static bool TrySetInsideLength(FloorPlan before, WallEdgeKey key, double length,
            out FloorPlan next, out string error)
        {
            next = null;
            error = "Choose a wall and a positive length.";
            if (!(length > 0) || !key.IsValid(before)) return false;
            var room = before.Rooms.Single(r => r.Id == key.RoomId);
            double delta = length - Length(room.Inside(), key.Edge);
            return TrySetLength(before, key, Length(room.Reference(), key.Edge) + delta, out next, out error);
        }

        static bool TryResizeEdge(FloorPlan before, WallEdgeKey key, PlanPoint[] points, double length,
            out FloorPlan next, out string error)
        {
            const double tolerance = PlanGeometry.Epsilon;
            next = null;
            error = "That length would collapse or turn a connected wall.";
            int i = key.Edge, count = points.Length;
            var a = points[i];
            var b = points[(i + 1) % count];
            var tangent = (b - a) * (1 / (b - a).Length);
            var incoming = a - points[(i + count - 1) % count];
            var outgoing = points[(i + 2) % count] - b;
            double delta = length - (b - a).Length;
            if (Math.Abs(delta) < tolerance) { next = before; error = null; return true; }

            // Keep a re-entrant corner fixed when extending a wing. When both
            // corners are convex (e.g. the cap of a T), split the change equally.
            bool startConvex = PlanPoint.Cross(incoming, tangent) > tolerance;
            bool endConvex = PlanPoint.Cross(tangent, outgoing) > tolerance;
            double start = startConvex == endConvex ? .5 : startConvex ? 1 : 0;
            var first = tangent * (-delta * start);
            var last = tangent * (delta * (1 - start));

            // Move each adjacent support line parallel to itself, including the
            // matching shoulders and shared faces. Intersect the two lines at
            // each corner, so even angled sides keep their original directions.
            double Shift(PlanPoint p, PlanPoint normal)
            {
                bool OnLine(PlanPoint origin, PlanPoint edge) =>
                    Math.Abs(PlanPoint.Dot(normal, edge)) < tolerance &&
                    Math.Abs(PlanPoint.Dot(normal, p - origin)) < tolerance;
                if (OnLine(a, incoming)) return PlanPoint.Dot(normal, first);
                if (OnLine(b, outgoing)) return PlanPoint.Dot(normal, last);
                return 0;
            }

            var moved = new Dictionary<PlanPoint, PlanPoint>();
            var group = before.Connected(key.RoomId);
            foreach (var room in before.Rooms.Where(r => group.Contains(r.Id)))
            {
                var loop = room.Reference();
                var outline = new PlanPoint[loop.Length];
                for (int j = 0; j < loop.Length; j++)
                {
                    var p = loop[j];
                    var u = p - loop[(j + loop.Length - 1) % loop.Length];
                    var v = loop[(j + 1) % loop.Length] - p;
                    u *= 1 / u.Length;
                    v *= 1 / v.Length;
                    double du = Shift(p, u.Left), dv = Shift(p, v.Left);
                    double turn = PlanPoint.Cross(u, v);
                    var shift = Math.Abs(turn) < tolerance ? u.Left * du : (v * du - u * dv) * (1 / turn);
                    // A straight-through vertex can split a long edge into two
                    // explicitly measured segments.
                    if ((p - a).Length < tolerance) shift = first;
                    if ((p - b).Length < tolerance) shift = last;
                    outline[j] = p + shift;
                    // Include stationary junctions so TryMap doesn't interpolate a
                    // neighbour midway along a lengthened, split shared wall.
                    moved[p] = outline[j];
                }
                if (!PlanGeometry.EdgesFollow(loop, outline)) return false;
            }

            PlanPoint Move(PlanPoint p) => moved.TryGetValue(p, out var target) ? target :
                moved.First(pair => (pair.Key - p).Length < tolerance).Value;
            if (!TryMap(before, moved.Keys.ToArray(), Move, out var candidate, out error)) return false;
            foreach (var room in candidate.Rooms)
            {
                var old = before.Rooms.Single(r => r.Id == room.Id).Reference();
                var updated = room.Reference();
                for (int j = 0; j < old.Length; j++)
                {
                    int k = (j + 1) % old.Length;
                    if (PlanPoint.Dot(old[k] - old[j], updated[k] - updated[j]) > 0 &&
                        Math.Abs(PlanPoint.Cross(old[k] - old[j], updated[k] - updated[j])) <= tolerance) continue;
                    error = "This change would tilt a connected wall.";
                    return false;
                }
            }
            next = candidate;
            return true;
        }
    }
}
