using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    public sealed class OccupancyMesh
    {
        public IReadOnlyList<GeometryPoint3> Vertices { get; }
        public IReadOnlyList<int> Triangles { get; }
        public OccupancyMesh(IEnumerable<GeometryPoint3> vertices, IEnumerable<int> triangles)
        {
            var points = vertices.ToArray(); var indices = triangles.ToArray();
            if (points.Length == 0 || points.Any(point => !point.IsFinite) || indices.Length % 3 != 0 ||
                indices.Any(index => index < 0 || index >= points.Length)) throw new ArgumentException("Invalid occupancy mesh.");
            Vertices = Array.AsReadOnly(points); Triangles = Array.AsReadOnly(indices);
        }
    }

    public static class OccupancyMeshBuilder
    {
        readonly struct Span
        {
            internal readonly double Bottom, Top;
            internal Span(double bottom, double top) => (Bottom, Top) = (bottom, top);
        }
        readonly struct Hit
        {
            internal readonly double Height;
            internal readonly int Sign;
            internal Hit(double height, int sign) => (Height, Sign) = (height, sign);
        }
        sealed class Run
        {
            internal int X, End, Z, Last;
            internal double Bottom, Top;
        }
        // A horizontal conservative raster with exact vertical spans, not a filled model-bound prism.
        // Surface clipping preserves thin/sloped geometry; oriented ray crossings fill enclosed mesh
        // interiors. Different render meshes are unioned, so overlapping components cannot XOR to air.
        public static OccupancyGeometry Build(string revision, string payloadSha256, IEnumerable<OccupancyMesh> meshes,
            double cellSize = .01)
        {
            if (!double.IsFinite(cellSize) || cellSize <= 0) throw new ArgumentOutOfRangeException(nameof(cellSize));
            var source = meshes.ToArray();
            var vertices = source.SelectMany(mesh => mesh.Vertices).ToArray();
            if (vertices.Length == 0) throw new ArgumentException("The model has no occupied mesh.", nameof(meshes));
            double minX = vertices.Min(p => p.X), maxX = vertices.Max(p => p.X);
            double minZ = vertices.Min(p => p.Z), maxZ = vertices.Max(p => p.Z);
            double minY = vertices.Min(p => p.Y), maxY = vertices.Max(p => p.Y);
            if (maxX - minX < 1e-9 || maxZ - minZ < 1e-9 || maxY - minY < 1e-9)
                throw new ArgumentException("The model has no three-dimensional extent.", nameof(meshes));
            double step = Math.Max(cellSize, Math.Max(maxX - minX, maxZ - minZ) / 512);
            // Keep real horizontal contacts exact, while curved/sloped intervals expand at most
            // 5 mm vertically. This bounds region counts without filling shelf air or sofa recesses.
            const double verticalStep = .005;
            var contacts = new HashSet<double>();
            foreach (var mesh in source)
            for (int i = 0; i < mesh.Triangles.Count; i += 3)
            {
                double a = mesh.Vertices[mesh.Triangles[i]].Y, b = mesh.Vertices[mesh.Triangles[i + 1]].Y,
                    c = mesh.Vertices[mesh.Triangles[i + 2]].Y;
                if (Math.Max(a, Math.Max(b, c)) - Math.Min(a, Math.Min(b, c)) < 1e-7) contacts.Add(Math.Round((a + b + c) / 3, 6));
            }
            int width = (int)Math.Ceiling((maxX - minX) / step), depth = (int)Math.Ceiling((maxZ - minZ) / step);
            var columns = new List<Span>[width * depth];
            foreach (var mesh in source)
            {
                var hits = new List<Hit>[columns.Length];
                for (int triangle = 0; triangle < mesh.Triangles.Count; triangle += 3)
                {
                    var a = mesh.Vertices[mesh.Triangles[triangle]];
                    var b = mesh.Vertices[mesh.Triangles[triangle + 1]];
                    var c = mesh.Vertices[mesh.Triangles[triangle + 2]];
                    double area = PlanPoint.Cross(b.Plan - a.Plan, c.Plan - a.Plan);
                    int x0 = Index(Math.Min(a.X, Math.Min(b.X, c.X)), minX, width);
                    int x1 = Index(Math.Max(a.X, Math.Max(b.X, c.X)), minX, width);
                    int z0 = Index(Math.Min(a.Z, Math.Min(b.Z, c.Z)), minZ, depth);
                    int z1 = Index(Math.Max(a.Z, Math.Max(b.Z, c.Z)), minZ, depth);
                    for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double left = minX + x * step, back = minZ + z * step;
                        double right = Math.Min(maxX, left + step), front = Math.Min(maxZ, back + step);
                        var polygon = new List<GeometryPoint3> { a, b, c };
                        polygon = Clip(polygon, p => p.X - left);
                        polygon = Clip(polygon, p => right - p.X);
                        polygon = Clip(polygon, p => p.Z - back);
                        polygon = Clip(polygon, p => front - p.Z);
                        if (polygon.Count == 0) continue;
                        double bottom = polygon.Min(p => p.Y), top = polygon.Max(p => p.Y);
                        // Flat open surfaces get only 0.1 mm of inward skin. Contact tops stay exact.
                        if (top - bottom < 1e-10)
                        {
                            if (area < 0) bottom -= .0001;
                            else top += .0001;
                        }
                        Add(x + z * width, Math.Max(minY, bottom), Math.Min(maxY, top));
                        if (Math.Abs(area) < 1e-12) continue;
                        var center = new PlanPoint((left + right) / 2, (back + front) / 2);
                        double u = PlanPoint.Cross(b.Plan - center, c.Plan - center) / area;
                        double v = PlanPoint.Cross(c.Plan - center, a.Plan - center) / area;
                        double w = 1 - u - v;
                        if (!HalfOpenInside(a.Plan,b.Plan,c.Plan,center,area)) continue;
                        int index = x + z * width;
                        (hits[index] ??= new List<Hit>()).Add(new Hit(a.Y * u + b.Y * v + c.Y * w, Math.Sign(-area)));
                    }
                }
                for (int index = 0; index < hits.Length; index++)
                {
                    if (hits[index] == null) continue;
                    var sorted = hits[index].OrderBy(hit => hit.Height).ToArray();
                    var events = new List<Hit>();
                    for (int h = 0; h < sorted.Length;)
                    {
                        double height = sorted[h].Height;
                        int sign = 0;
                        do { sign += sorted[h++].Sign; } while (h < sorted.Length && Math.Abs(sorted[h].Height - height) < 1e-7);
                        if (sign != 0) events.Add(new Hit(height, sign));
                    }
                    // An unclosed surface is never allowed to fill to infinity or bridge the next mesh.
                    if (events.Sum(hit => hit.Sign) != 0) continue;
                    int winding = 0;
                    for (int h = 0; h + 1 < events.Count; h++)
                    {
                        winding += events[h].Sign;
                        if (winding != 0) Add(index, events[h].Height, events[h + 1].Height);
                    }
                }
            }
            var regions = new List<OccupancyRegion>();
            var active = new Dictionary<(int, int, double, double), Run>();
            for (int z = 0; z < depth; z++)
            {
                var row = new Dictionary<(double, double), List<int>>();
                for (int x = 0; x < width; x++)
                {
                    var spans = columns[x + z * width];
                    if (spans == null) continue;
                    spans.Sort((a, b) => a.Bottom.CompareTo(b.Bottom));
                    double bottom = spans[0].Bottom, top = spans[0].Top;
                    for (int s = 1; s <= spans.Count; s++)
                    {
                        if (s < spans.Count && spans[s].Bottom <= top + 1e-7) { top = Math.Max(top, spans[s].Top); continue; }
                        var key = (Quantize(bottom, false), Quantize(top, true));
                        if (key.Item2 > key.Item1)
                        {
                            if (!row.TryGetValue(key, out var cells)) row.Add(key, cells = new List<int>());
                            if (cells.Count == 0 || cells[cells.Count - 1] != x) cells.Add(x);
                        }
                        if (s < spans.Count) (bottom, top) = (spans[s].Bottom, spans[s].Top);
                    }
                }
                var next = new Dictionary<(int, int, double, double), Run>();
                foreach (var pair in row)
                {
                    var cells = pair.Value;
                    for (int i = 0; i < cells.Count;)
                    {
                        int x = cells[i++], end = x + 1;
                        while (i < cells.Count && cells[i] == end) { i++; end++; }
                        var key = (x, end, pair.Key.Item1, pair.Key.Item2);
                        if (!active.TryGetValue(key, out var run)) run = new Run { X = x, End = end, Z = z,
                            Bottom = key.Item3, Top = key.Item4 };
                        else active.Remove(key);
                        run.Last = z;
                        next.Add(key, run);
                    }
                }
                foreach (var run in active.Values) Finish(run);
                active = next;
            }
            foreach (var run in active.Values) Finish(run);
            return new OccupancyGeometry(revision, payloadSha256, regions, step, verticalStep);

            int Index(double value, double min, int count) => Math.Clamp((int)Math.Floor((value - min) / step), 0, count - 1);
            void Add(int index, double bottom, double top)
            {
                if (top - bottom > 1e-9) (columns[index] ??= new List<Span>()).Add(new Span(bottom, top));
            }
            void Finish(Run run) => regions.Add(new OccupancyRegion(minX + run.X * step, Math.Min(maxX, minX + run.End * step),
                minZ + run.Z * step, Math.Min(maxZ, minZ + (run.Last + 1) * step), run.Bottom, run.Top));
            double Quantize(double value, bool upper)
            {
                double rounded = Math.Round(value, 6);
                if (contacts.Contains(rounded)) return rounded;
                return Math.Round(upper ? Math.Min(maxY, Math.Ceiling(value / verticalStep) * verticalStep) :
                    Math.Max(minY, Math.Floor(value / verticalStep) * verticalStep), 6);
            }
        }

        static List<GeometryPoint3> Clip(List<GeometryPoint3> polygon, Func<GeometryPoint3, double> distance)
        {
            var output = new List<GeometryPoint3>();
            if (polygon.Count == 0) return output;
            var previous = polygon[polygon.Count - 1]; double before = distance(previous);
            foreach (var point in polygon)
            {
                double after = distance(point);
                if ((before >= 0) != (after >= 0)) output.Add(previous + (point - previous) * (before / (before - after)));
                if (after >= 0) output.Add(point);
                (previous, before) = (point, after);
            }
            return output;
        }
        // Count a shared triangulation edge once, while preserving the multiplicity of distinct
        // overlapping solid faces at the same height. Capping grouped signs would hollow a pair
        // of joined boxes that share a top plane but have different bottoms.
        static bool HalfOpenInside(PlanPoint a,PlanPoint b,PlanPoint c,PlanPoint point,double area)
        {
            if (area < 0) (b,c) = (c,b);
            return Edge(a,b) && Edge(b,c) && Edge(c,a);
            bool Edge(PlanPoint from,PlanPoint to)
            {
                var edge = to - from;
                double side = PlanPoint.Cross(edge,point - from);
                return side > 0 || side == 0 && (edge.Z > 0 || edge.Z == 0 && edge.X < 0);
            }
        }
    }
}
