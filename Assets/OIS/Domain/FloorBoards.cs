using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    // Render-only boards. The measured inside loop remains the sole structural/collision boundary.
    public static class FloorBoards
    {
        public static bool IsWood(FloorFinish finish) => finish is FloorFinish.WhiteOak or FloorFinish.Walnut or
            FloorFinish.Maple or FloorFinish.Herringbone or FloorFinish.Bamboo or FloorFinish.Ash;

        public static (double width, double length) Dimensions(FloorFinish finish, double repeat)
        {
            double scale = repeat / 2;
            return finish switch
            {
                FloorFinish.Herringbone => (.12 * scale, .60 * scale),
                FloorFinish.Bamboo => (.096 * scale, .96 * scale),
                FloorFinish.Maple => (.14 * scale, 1.40 * scale),
                FloorFinish.Walnut => (.18 * scale, 1.44 * scale),
                _ => (.18 * scale, 1.62 * scale)
            };
        }

        public sealed class Piece
        {
            public PlanPoint[] Polygon { get; }
            public PlanPoint Origin { get; }
            public bool Vertical { get; }
            public uint Seed { get; }
            internal Piece(PlanPoint[] polygon, PlanPoint origin, bool vertical, uint seed) =>
                (Polygon, Origin, Vertical, Seed) = (polygon, origin, vertical, seed);
            public PlanPoint AlongGrain(PlanPoint patternPoint)
            {
                var p = patternPoint - Origin;
                return Vertical ? new PlanPoint(p.Z, -p.X) : p;
            }
        }

        public static PlanPoint ToPattern(PlanPoint local, double angle)
        {
            double a = angle * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            return new(c * local.X + s * local.Z, -s * local.X + c * local.Z);
        }

        public static PlanPoint FromPattern(PlanPoint p, double angle) => ToPattern(p, -angle);

        // Intersect each board with the room's disjoint triangulation. Unlike clipping a whole
        // concave loop, this cannot bridge a re-entrant corner or produce disconnected polygons.
        public static IEnumerable<Piece> Clip(IReadOnlyList<PlanPoint> inside, FloorFinish finish,
            double repeat, double angle, double seam = 0)
        {
            if (!IsWood(finish)) yield break;
            var loop = inside.Select(p => ToPattern(p, angle)).ToArray();
            var triangles = PlanGeometry.Triangulate(loop);
            var faces = new Triangle[triangles.Length / 3];
            for (int i = 0; i < faces.Length; i++)
                faces[i] = new Triangle(loop[triangles[i * 3]], loop[triangles[i * 3 + 1]], loop[triangles[i * 3 + 2]]);
            // A triangle intersected with a rectangle has at most seven distinct vertices.
            // Buffers belong to this enumeration, so independent renders never share state.
            var workA = new PlanPoint[12];
            var workB = new PlanPoint[12];
            var bounds = new PlanBounds(loop);
            var (width, length) = Dimensions(finish, repeat);
            int minRow = (int)Math.Floor(bounds.Min.Z / width) - (finish == FloorFinish.Herringbone ? 5 : 0);
            int maxRow = (int)Math.Floor(bounds.Max.Z / width);
            for (int row = minRow; row <= maxRow; row++)
            {
                double z = row * width;
                if (finish == FloorFinish.Herringbone)
                {
                    int low = (int)Math.Floor((bounds.Min.X / width + row - 6) / 10);
                    int high = (int)Math.Ceiling((bounds.Max.X / width + row) / 10);
                    for (int col = low; col <= high; col++)
                    {
                        double x = (10 * col - row) * width;
                        foreach (var p in Cut(x, z, length, width, false, Hash(row, col, 0))) yield return p;
                        foreach (var p in Cut(x + length, z, width, length, true, Hash(row, col, 1))) yield return p;
                    }
                }
                else
                {
                    // Three deliberately irregular seam offsets, never a room-width-sized strip.
                    int phaseIndex = ((row % 3) + 3) % 3;
                    double phase = (phaseIndex switch { 1 => .37, 2 => .73, _ => 0 }) * length;
                    int low = (int)Math.Floor((bounds.Min.X - phase) / length);
                    int high = (int)Math.Floor((bounds.Max.X - phase) / length);
                    for (int col = low; col <= high; col++)
                        foreach (var p in Cut(col * length + phase, z, length, width, false, Hash(row, col, 0))) yield return p;
                }
            }

            IEnumerable<Piece> Cut(double x, double z, double dx, double dz, bool vertical, uint seed)
            {
                if (x >= bounds.Max.X || x + dx <= bounds.Min.X || z >= bounds.Max.Z || z + dz <= bounds.Min.Z) yield break;
                double gap = Math.Min(seam / 2, Math.Min(dx, dz) * .02);
                foreach (var face in faces)
                {
                    // Most room triangles cannot touch this board. Reject them before
                    // copying vertices or clipping, particularly for 32-corner outlines.
                    if (face.MaxX - x - gap <= 0 || x + dx - gap - face.MinX <= 0 ||
                        face.MaxZ - z - gap <= 0 || z + dz - gap - face.MinZ <= 0) continue;
                    workA[0] = face.A; workA[1] = face.B; workA[2] = face.C;
                    int count = Edge(workA, 3, workB, true, true, x, gap);
                    count = Edge(workB, count, workA, true, false, x + dx, gap);
                    count = Edge(workA, count, workB, false, true, z, gap);
                    count = Edge(workB, count, workA, false, false, z + dz, gap);
                    if (count < 3 || Math.Abs(Area(workA, count)) <= 1e-12) continue;
                    var polygon = new PlanPoint[count];
                    Array.Copy(workA, polygon, count);
                    yield return new Piece(polygon, new PlanPoint(x, z), vertical, seed);
                }
            }
        }

        static uint Hash(int row, int col, int side)
        {
            unchecked
            {
                uint x = (uint)row * 747796405u ^ (uint)col * 2891336453u ^ (uint)side * 277803737u;
                x ^= x >> 16; x *= 2246822519u; return x ^ (x >> 13);
            }
        }

        readonly struct Triangle
        {
            public readonly PlanPoint A, B, C;
            public readonly double MinX, MaxX, MinZ, MaxZ;
            public Triangle(PlanPoint a, PlanPoint b, PlanPoint c)
            {
                (A, B, C) = (a, b, c);
                MinX = Math.Min(a.X, Math.Min(b.X, c.X)); MaxX = Math.Max(a.X, Math.Max(b.X, c.X));
                MinZ = Math.Min(a.Z, Math.Min(b.Z, c.Z)); MaxZ = Math.Max(a.Z, Math.Max(b.Z, c.Z));
            }
        }

        static int Edge(PlanPoint[] polygon, int count, PlanPoint[] output, bool x, bool greater, double limit, double gap)
        {
            if (count == 0) return 0;
            int written = 0;
            var a = polygon[count - 1];
            double da = Distance(a);
            for (int i = 0; i < count; i++)
            {
                var b = polygon[i];
                double db = Distance(b);
                if ((da >= 0) != (db >= 0))
                    Append(da == 0 ? a : db == 0 ? b : a + (b - a) * (da / (da - db)));
                if (db >= 0) Append(b);
                a = b; da = db;
            }
            if (written > 1 && Same(output[0], output[written - 1])) written--;
            return written;

            double Distance(PlanPoint p) => greater ? (x ? p.X : p.Z) - limit - gap : limit - gap - (x ? p.X : p.Z);
            void Append(PlanPoint p)
            {
                if (written == 0 || !Same(output[written - 1], p)) output[written++] = p;
            }
            static bool Same(PlanPoint p, PlanPoint q) => p.X == q.X && p.Z == q.Z;
        }

        static double Area(PlanPoint[] polygon, int count)
        {
            double total = 0;
            for (int i = 1; i + 1 < count; i++)
                total += PlanPoint.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]);
            return total / 2;
        }
    }
}
