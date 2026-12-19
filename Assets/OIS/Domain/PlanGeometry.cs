using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public readonly struct PlanPoint
    {
        [JsonProperty(Required = Required.Always)] public double X { get; }
        [JsonProperty(Required = Required.Always)] public double Z { get; }
        [JsonIgnore] public double Length => Math.Sqrt(Dot(this, this));
        [JsonIgnore] public PlanPoint Left => new(-Z, X);
        [JsonIgnore] public bool IsValid => Math.Abs(X) <= 10000 && Math.Abs(Z) <= 10000;

        [JsonConstructor]
        public PlanPoint(double x, double z) { X = x; Z = z; }

        public static PlanPoint operator +(PlanPoint a, PlanPoint b) => new(a.X + b.X, a.Z + b.Z);
        public static PlanPoint operator -(PlanPoint a, PlanPoint b) => new(a.X - b.X, a.Z - b.Z);
        public static PlanPoint operator *(PlanPoint a, double scale) => new(a.X * scale, a.Z * scale);
        public static double Dot(PlanPoint a, PlanPoint b) => a.X * b.X + a.Z * b.Z;
        public static double Cross(PlanPoint a, PlanPoint b) => a.X * b.Z - a.Z * b.X;
    }

    public readonly struct PlanBounds
    {
        public PlanPoint Min { get; }
        public PlanPoint Max { get; }
        public PlanPoint Center => (Min + Max) * .5;
        public double Width => Max.X - Min.X;
        public double Depth => Max.Z - Min.Z;

        public PlanBounds(IEnumerable<PlanPoint> points)
        {
            var list = points.ToArray();
            Min = new(list.Min(p => p.X), list.Min(p => p.Z));
            Max = new(list.Max(p => p.X), list.Max(p => p.Z));
        }
    }

    public static class PlanGeometry
    {
        public const double Epsilon = 1e-6;
        public const int MaxCorners = 32;
        public const double HalfWall = RoomState.WallThickness / 2;

        public static double Area(IReadOnlyList<PlanPoint> loop)
        {
            var origin = loop[0];
            double total = 0;
            for (int i = 1; i + 1 < loop.Count; i++)
                total += PlanPoint.Cross(loop[i] - origin, loop[i + 1] - origin);
            return total / 2;
        }

        static double Turn(PlanPoint a, PlanPoint b, PlanPoint c) => PlanPoint.Cross(b - a, c - a);

        public static double Along(PlanPoint point, PlanPoint edgeStart, PlanPoint axis) =>
            PlanPoint.Dot(point - edgeStart, axis);

        public static double DistanceToSegment(PlanPoint point, PlanPoint a, PlanPoint b)
        {
            var edge = b - a;
            double t = Math.Clamp(PlanPoint.Dot(point - a, edge) / PlanPoint.Dot(edge, edge), 0, 1);
            return (point - (a + edge * t)).Length;
        }

        static bool Crosses(PlanPoint a, PlanPoint b, PlanPoint c, PlanPoint d) =>
            Opposite(Turn(a, b, c), Turn(a, b, d)) && Opposite(Turn(c, d, a), Turn(c, d, b));

        static bool Opposite(double a, double b) => (a > Epsilon && b < -Epsilon) || (a < -Epsilon && b > Epsilon);

        public static bool ValidLoop(IReadOnlyList<PlanPoint> loop, double minEdge = .15, double minArea = .25)
        {
            if (loop.Count < 3 || loop.Count > MaxCorners || loop.Any(p => !p.IsValid) ||
                Math.Abs(Area(loop)) < minArea) return false;
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % loop.Count];
                var c = loop[(i + 2) % loop.Count];
                if ((b - a).Length < minEdge) return false;
                if (Math.Abs(Turn(a, b, c)) < Epsilon && PlanPoint.Dot(b - a, c - b) < 0) return false;
                for (int j = i + 2; j < loop.Count; j++)
                {
                    if (i == 0 && j == loop.Count - 1) continue;
                    var p = loop[j];
                    var q = loop[(j + 1) % loop.Count];
                    if (Crosses(a, b, p, q) || DistanceToSegment(p, a, b) < Epsilon ||
                        DistanceToSegment(q, a, b) < Epsilon || DistanceToSegment(a, p, q) < Epsilon ||
                        DistanceToSegment(b, p, q) < Epsilon) return false;
                }
            }
            return true;
        }

        // Positive distance is an inset. Every loop used by the model winds counterclockwise.
        public static PlanPoint[] Offset(IReadOnlyList<PlanPoint> loop, double distance)
        {
            var result = new PlanPoint[loop.Count];
            for (int i = 0; i < loop.Count; i++)
            {
                var p = loop[i];
                var incoming = p - loop[(i + loop.Count - 1) % loop.Count];
                var outgoing = loop[(i + 1) % loop.Count] - p;
                var a = (incoming * (1 / incoming.Length)).Left;
                var b = (outgoing * (1 / outgoing.Length)).Left;
                result[i] = p + (a + b) * (distance / (1 + PlanPoint.Dot(a, b)));
            }
            return result;
        }

        public static bool EdgesFollow(IReadOnlyList<PlanPoint> source, IReadOnlyList<PlanPoint> offset)
        {
            for (int i = 0; i < source.Count; i++)
            {
                int j = (i + 1) % source.Count;
                if (PlanPoint.Dot(source[j] - source[i], offset[j] - offset[i]) <= Epsilon) return false;
            }
            return true;
        }

        public static bool Contains(IReadOnlyList<PlanPoint> loop, PlanPoint point, double clearance = 0)
        {
            bool inside = false;
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % loop.Count];
                double distance = DistanceToSegment(point, a, b);
                if (distance < clearance - Epsilon) return false;
                if (distance < Epsilon) return clearance <= Epsilon;
                if ((a.Z > point.Z) != (b.Z > point.Z) &&
                    point.X < a.X + (b.X - a.X) * (point.Z - a.Z) / (b.Z - a.Z))
                    inside = !inside;
            }
            return inside;
        }

        public static bool ContainsLoop(IReadOnlyList<PlanPoint> outer, IReadOnlyList<PlanPoint> inner)
        {
            if (inner.Any(p => !Contains(outer, p))) return false;
            // Intersections through an outer corner require checking each interval, too.
            for (int i = 0; i < inner.Count; i++)
            {
                var a = inner[i];
                var b = inner[(i + 1) % inner.Count];
                var axis = (b - a) * (1 / (b - a).Length);
                var distances = outer.Where(p => DistanceToSegment(p, a, b) < Epsilon)
                    .Select(p => Along(p, a, axis)).Append(0).Append((b - a).Length).OrderBy(t => t).ToArray();
                for (int j = 0; j < outer.Count; j++)
                    if (Crosses(a, b, outer[j], outer[(j + 1) % outer.Count])) return false;
                for (int j = 0; j + 1 < distances.Length; j++)
                    if (!Contains(outer, a + axis * ((distances[j] + distances[j + 1]) / 2))) return false;
            }
            return true;
        }

        // Ear clipping works for both the render meshes and the positive-area overlap test.
        public static int[] Triangulate(IReadOnlyList<PlanPoint> loop)
        {
            var order = Enumerable.Range(0, loop.Count).ToList();
            if (Area(loop) < 0) order.Reverse();
            var triangles = new List<int>();
            while (order.Count > 3)
            {
                bool clipped = false;
                for (int i = 0; i < order.Count; i++)
                {
                    int a = order[(i + order.Count - 1) % order.Count], b = order[i], c = order[(i + 1) % order.Count];
                    double turn = Turn(loop[a], loop[b], loop[c]);
                    if (turn < -Epsilon) continue;
                    if (turn > Epsilon)
                    {
                        if (order.Any(p => p != a && p != b && p != c && Turn(loop[a], loop[b], loop[p]) >= -Epsilon &&
                            Turn(loop[b], loop[c], loop[p]) >= -Epsilon && Turn(loop[c], loop[a], loop[p]) >= -Epsilon)) continue;
                        triangles.AddRange(new[] { a, b, c });
                    }
                    order.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) return Array.Empty<int>();
            }
            if (Turn(loop[order[0]], loop[order[1]], loop[order[2]]) > Epsilon) triangles.AddRange(order);
            return triangles.ToArray();
        }

        public static bool Overlaps(PlanPoint[] first, PlanPoint[] second)
        {
            var a = Triangulate(first);
            var b = Triangulate(second);
            for (int i = 0; i < a.Length; i += 3)
            for (int j = 0; j < b.Length; j += 3)
            {
                PlanPoint[] ta = { first[a[i]], first[a[i + 1]], first[a[i + 2]] };
                PlanPoint[] tb = { second[b[j]], second[b[j + 1]], second[b[j + 2]] };
                if (!Separated(ta, tb) && !Separated(tb, ta)) return true;
            }
            return false;
        }

        static bool Separated(PlanPoint[] a, PlanPoint[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                var edge = a[(i + 1) % a.Length] - a[i];
                var axis = edge.Left * (1 / edge.Length);
                double highA = a.Max(p => Along(p, a[i], axis));
                double lowB = b.Min(p => Along(p, a[i], axis));
                double highB = b.Max(p => Along(p, a[i], axis));
                double lowA = a.Min(p => Along(p, a[i], axis));
                if (highA <= lowB + Epsilon || highB <= lowA + Epsilon) return true;
            }
            return false;
        }
    }
}
