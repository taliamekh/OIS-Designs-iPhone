using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ois.Rooms
{
    // Coverage of a generated support plane, using only accepted immutable cache
    // profiles. Explicit authored support patches keep their own semantics.
    public static class FurnitureSupportCoverage
    {
        const double NumericTolerance = 1e-10;
        static readonly ConditionalWeakTable<OccupancyGeometry, GeometryPlanes> Planes = new();
        static readonly ConditionalWeakTable<OccupancyGeometry, ContactRegions> Contacts = new();

        public static bool Contains(FurnitureItem support, double authoredHeight, FurnitureItem item, PlanPoint origin)
        {
            if (support?.Asset == null || item?.Asset == null || support.Id == item.Id || !origin.IsValid ||
                !support.Center.IsValid || !item.Center.IsValid ||
                !double.IsFinite(support.Elevation + item.Elevation + support.Yaw + item.Yaw) ||
                !double.IsFinite(support.ScaleX + support.ScaleY + support.ScaleZ + item.ScaleX + item.ScaleY + item.ScaleZ) ||
                Math.Min(support.ScaleX, Math.Min(support.ScaleY, support.ScaleZ)) <= 0 ||
                Math.Min(item.ScaleX, Math.Min(item.ScaleY, item.ScaleZ)) <= 0 ||
                !FurnitureOccupancyGeometry.TryGet(support.Revision, support.Asset.Entry?.Sha256, out var parent) ||
                !FurnitureOccupancyGeometry.TryGet(item.Revision, item.Asset.Entry?.Sha256, out var child)) return false;
            return Contains(new OccupiedPose(parent, origin + support.Center, support.Elevation, support.Yaw,
                support.ScaleX, support.ScaleY, support.ScaleZ), authoredHeight,
                new OccupiedPose(child, origin + item.Center, item.Elevation, item.Yaw, item.ScaleX, item.ScaleY, item.ScaleZ));
        }

        // Like FurnitureSupports.Contains, this proves horizontal contact coverage.
        // The caller still owns support identity/index and world-height validation.
        public static bool Contains(OccupiedPose support, double authoredHeight, OccupiedPose item)
        {
            if (support == null || item == null) return false;
            var plane = GetPlane(support.Geometry, authoredHeight);
            if (plane == null) return false;
            var contact = Contacts.GetValue(item.Geometry, geometry => new ContactRegions(geometry)).Regions;
            if (contact.Length == 0) return false;
            var polygon = new PlanPoint[4];
            foreach (var region in contact)
            {
                polygon[0] = support.LocalPoint(item.WorldPoint(region.MinX, region.MinZ));
                polygon[1] = support.LocalPoint(item.WorldPoint(region.MaxX, region.MinZ));
                polygon[2] = support.LocalPoint(item.WorldPoint(region.MaxX, region.MaxZ));
                polygon[3] = support.LocalPoint(item.WorldPoint(region.MinX, region.MaxZ));
                if (!plane.Covers(polygon, PlanGeometry.Epsilon / support.ScaleX, PlanGeometry.Epsilon / support.ScaleZ)) return false;
            }
            return true;
        }

        // Broad phase only: these bounds must never replace Contains. Preserve
        // the supplied authored height so saved surface indices/heights do not move.
        public static bool TryBounds(FurnitureItem support, double authoredHeight, out AuthoredSupportPatch bounds)
        {
            bounds = null;
            return support?.Asset != null && FurnitureOccupancyGeometry.TryGet(support.Revision, support.Asset.Entry?.Sha256, out var geometry)
                && TryBounds(geometry, authoredHeight, out bounds);
        }
        public static bool TryBounds(OccupancyGeometry geometry, double authoredHeight, out AuthoredSupportPatch bounds)
        {
            var plane = GetPlane(geometry, authoredHeight);
            bounds = plane == null ? null : new AuthoredSupportPatch(plane.MinX, plane.MaxX, plane.MinZ, plane.MaxZ, authoredHeight);
            return plane != null;
        }
        static Plane GetPlane(OccupancyGeometry geometry, double height) => geometry == null || !double.IsFinite(height) || height <= 0
            ? null : Planes.GetValue(geometry, source => new GeometryPlanes(source)).At(height);

        sealed class ContactRegions
        {
            internal readonly OccupancyRegion[] Regions;
            internal ContactRegions(OccupancyGeometry geometry)
            {
                // Match the existing cached bottom-contact convention, including
                // its bounded vertical bake tolerance, rather than the whole cage.
                double limit = geometry.Bounds.Bottom + Math.Max(PlanGeometry.Epsilon, geometry.VerticalTolerance);
                Regions = geometry.Regions.Where(region => region.Bottom <= limit).ToArray();
            }
        }
        sealed class GeometryPlanes
        {
            readonly OccupancyGeometry source;
            readonly double[] heights;
            readonly Dictionary<double, Plane> built = new();
            internal GeometryPlanes(OccupancyGeometry source)
            { this.source = source; heights = source.Regions.Select(region => region.Top).Distinct().OrderBy(value => value).ToArray(); }
            internal Plane At(double height)
            {
                int index = Array.BinarySearch(heights, height);
                if (index < 0)
                {
                    index = ~index;
                    if (index == heights.Length || index > 0 && height - heights[index - 1] < heights[index] - height) index--;
                }
                if (index < 0 || Math.Abs(heights[index] - height) > PlanGeometry.Epsilon) return null;
                double exact = heights[index];
                lock (built)
                {
                    if (!built.TryGetValue(exact, out var plane)) built.Add(exact, plane = Build(source, exact));
                    return plane;
                }
            }
        }
        readonly struct Interval
        {
            internal readonly double Low, High;
            internal Interval(double low, double high) { Low = low; High = high; }
        }
        sealed class Band
        {
            internal readonly double Low, High;
            internal readonly Interval[] Spans;
            internal Band(double low, double high, Interval[] spans) { Low = low; High = high; Spans = spans; }
        }
        sealed class Plane
        {
            internal readonly Band[] Bands;
            internal readonly double MinX, MaxX, MinZ, MaxZ;
            internal Plane(Band[] bands)
            {
                Bands = bands; MinZ = bands[0].Low; MaxZ = bands[bands.Length - 1].High;
                MinX = bands.Min(band => band.Spans[0].Low); MaxX = bands.Max(band => band.Spans[band.Spans.Length - 1].High);
            }
            internal bool Covers(PlanPoint[] polygon, double toleranceX, double toleranceZ)
            {
                double low = polygon[0].Z, high = low;
                for (int i = 1; i < polygon.Length; i++) { low = Math.Min(low, polygon[i].Z); high = Math.Max(high, polygon[i].Z); }
                if (low < MinZ - toleranceZ || high > MaxZ + toleranceZ) return false;
                double covered = low;
                foreach (var band in Bands)
                {
                    double from = Math.Max(low, band.Low), to = Math.Min(high, band.High);
                    if (to - from <= NumericTolerance) continue;
                    if (from > covered + toleranceZ) return false;
                    Range(polygon, from, to, out double left, out double right);
                    if (!double.IsFinite(left + right) || right < left) return false;
                    bool fits = false;
                    foreach (var interval in band.Spans)
                        if (left >= interval.Low - toleranceX && right <= interval.High + toleranceX) { fits = true; break; }
                    if (!fits) return false;
                    covered = to;
                    if (covered >= high - NumericTolerance) break;
                }
                return covered >= high - toleranceZ;
            }
        }

        static Plane Build(OccupancyGeometry source, double height)
        {
            var faces = source.Regions.Where(region => Math.Abs(region.Top - height) <= PlanGeometry.Epsilon).ToArray();
            // A coincident cap covered by solid above is not an exposed support
            // face. Rasterized shipped profiles already union such intervals.
            var above = source.Regions.Where(region => region.Bottom <= height + NumericTolerance && region.Top > height + PlanGeometry.Epsilon).ToArray();
            var cuts = faces.Concat(above).SelectMany(region => new[] { region.MinZ, region.MaxZ }).Distinct().OrderBy(value => value).ToArray();
            var bands = new List<Band>();
            for (int i = 0; i + 1 < cuts.Length; i++)
            {
                double low = cuts[i], high = cuts[i + 1]; if (high - low <= NumericTolerance) continue;
                double middle = (low + high) / 2;
                var covered = Union(faces.Where(region => middle > region.MinZ && middle < region.MaxZ)
                    .Select(region => new Interval(region.MinX, region.MaxX)));
                if (covered.Length == 0) continue;
                var occluded = Union(above.Where(region => middle > region.MinZ && middle < region.MaxZ)
                    .Select(region => new Interval(region.MinX, region.MaxX)));
                var spans = Subtract(covered, occluded);
                if (spans.Length == 0) continue;
                if (bands.Count > 0 && Math.Abs(bands[bands.Count - 1].High - low) <= NumericTolerance && Equal(bands[bands.Count - 1].Spans, spans))
                { var prior = bands[bands.Count - 1]; bands[bands.Count - 1] = new Band(prior.Low, high, spans); }
                else bands.Add(new Band(low, high, spans));
            }
            return bands.Count == 0 ? null : new Plane(bands.ToArray());
        }
        static Interval[] Union(IEnumerable<Interval> intervals)
        {
            var result = new List<Interval>();
            foreach (var span in intervals.OrderBy(value => value.Low).ThenBy(value => value.High))
            {
                if (result.Count == 0 || span.Low > result[result.Count - 1].High + NumericTolerance) result.Add(span);
                else { var prior = result[result.Count - 1]; result[result.Count - 1] = new Interval(prior.Low, Math.Max(prior.High, span.High)); }
            }
            return result.ToArray();
        }
        static Interval[] Subtract(Interval[] covered, Interval[] occluded)
        {
            var result = new List<Interval>();
            foreach (var span in covered)
            {
                double low = span.Low;
                foreach (var cut in occluded)
                {
                    if (cut.High <= low || cut.Low >= span.High) continue;
                    if (cut.Low > low) result.Add(new Interval(low, cut.Low));
                    low = Math.Max(low, cut.High); if (low >= span.High) break;
                }
                if (span.High - low > NumericTolerance) result.Add(new Interval(low, span.High));
            }
            return result.ToArray();
        }
        static bool Equal(Interval[] a, Interval[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i].Low != b[i].Low || a[i].High != b[i].High) return false;
            return true;
        }
        // A transformed contact rectangle is convex. Within one horizontal band
        // its clipped x-extrema occur at vertices or edge/band intersections.
        // Requiring that whole range in one union interval proves coverage of
        // its interior as well as its corners; a hidden central hole cannot pass.
        static void Range(PlanPoint[] polygon, double low, double high, out double min, out double max)
        {
            double left = double.PositiveInfinity, right = double.NegativeInfinity;
            for (int i = 0; i < polygon.Length; i++)
            {
                var a = polygon[i]; var b = polygon[(i + 1) % polygon.Length];
                if (a.Z >= low && a.Z <= high) Add(a.X);
                Cross(low); Cross(high);
                void Cross(double z)
                {
                    if (z > Math.Min(a.Z, b.Z) && z < Math.Max(a.Z, b.Z))
                        Add(a.X + (b.X - a.X) * ((z - a.Z) / (b.Z - a.Z)));
                }
            }
            min = left; max = right;
            void Add(double x) { left = Math.Min(left, x); right = Math.Max(right, x); }
        }
    }
}
