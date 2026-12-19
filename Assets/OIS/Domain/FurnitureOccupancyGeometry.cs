using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    // Physical geometry only. A profile is authored Y-up metres and never contains selection graphics.
    public readonly struct OccupancyRegion
    {
        public double MinX { get; }
        public double MaxX { get; }
        public double MinZ { get; }
        public double MaxZ { get; }
        public double Bottom { get; }
        public double Top { get; }
        public OccupancyRegion(double minX, double maxX, double minZ, double maxZ, double bottom, double top) =>
            (MinX, MaxX, MinZ, MaxZ, Bottom, Top) = (minX, maxX, minZ, maxZ, bottom, top);
        public bool IsValid => double.IsFinite(MinX + MaxX + MinZ + MaxZ + Bottom + Top) &&
            MaxX > MinX && MaxZ > MinZ && Top > Bottom;
        public IReadOnlyList<PlanPoint> Footprint => Array.AsReadOnly(new[] {
            new PlanPoint(MinX, MinZ), new PlanPoint(MaxX, MinZ),
            new PlanPoint(MaxX, MaxZ), new PlanPoint(MinX, MaxZ) });
        internal static OccupancyRegion Union(OccupancyRegion a, OccupancyRegion b) =>
            new(Math.Min(a.MinX, b.MinX), Math.Max(a.MaxX, b.MaxX), Math.Min(a.MinZ, b.MinZ),
                Math.Max(a.MaxZ, b.MaxZ), Math.Min(a.Bottom, b.Bottom), Math.Max(a.Top, b.Top));
    }

    public sealed class OccupancyGeometry
    {
        public string Revision { get; }
        public string PayloadSha256 { get; }
        // Maximum horizontal expansion of each side of a mesh-derived column, in local metres.
        public double HorizontalTolerance { get; }
        public double VerticalTolerance { get; }
        public IReadOnlyList<OccupancyRegion> Regions { get; }
        public OccupancyRegion Bounds { get; }
        readonly Lazy<OccupancyNode> tree;
        internal OccupancyNode Tree => tree.Value;
        // Call during model/placement preparation if a caller wants all first-query work off a gesture.
        public void Prepare() { _ = Tree; }
        public OccupancyGeometry(string revision, string payloadSha256, IEnumerable<OccupancyRegion> regions,
            double horizontalTolerance = 0, double verticalTolerance = 0)
        {
            if (string.IsNullOrWhiteSpace(revision)) throw new ArgumentException("An exact revision is required.", nameof(revision));
            if (!double.IsFinite(horizontalTolerance + verticalTolerance) || horizontalTolerance < 0 || verticalTolerance < 0)
                throw new ArgumentOutOfRangeException(nameof(horizontalTolerance));
            var copy = regions?.ToArray() ?? throw new ArgumentNullException(nameof(regions));
            if (copy.Length == 0 || copy.Any(region => !region.IsValid)) throw new ArgumentException("Occupied regions must have finite positive volume.", nameof(regions));
            int hash = revision.LastIndexOf('#');
            if (hash >= 0 && !string.Equals(revision.Substring(hash + 1), payloadSha256, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The geometry payload hash does not match its exact revision.", nameof(payloadSha256));
            (Revision, PayloadSha256, HorizontalTolerance) = (revision, payloadSha256 ?? "", horizontalTolerance);
            VerticalTolerance = verticalTolerance;
            Regions = Array.AsReadOnly(copy);
            Bounds = copy.Aggregate(OccupancyRegion.Union);
            tree = new Lazy<OccupancyNode>(() => new OccupancyNode(copy), true);
        }
    }

    // A compact immutable BVH, built once per exact payload rather than during a gesture.
    sealed class OccupancyNode
    {
        internal readonly OccupancyRegion Bounds;
        internal readonly OccupancyNode Left, Right;
        internal readonly OccupancyRegion[] Leaves;
        internal OccupancyNode(OccupancyRegion[] regions)
        {
            Bounds = regions.Aggregate(OccupancyRegion.Union);
            if (regions.Length <= 8) { Leaves = regions; return; }
            double x = Bounds.MaxX - Bounds.MinX, z = Bounds.MaxZ - Bounds.MinZ, y = Bounds.Top - Bounds.Bottom;
            Func<OccupancyRegion, double> key = x >= z && x >= y ? region => region.MinX + region.MaxX :
                z >= y ? region => region.MinZ + region.MaxZ : region => region.Bottom + region.Top;
            var sorted = regions.OrderBy(key).ToArray();
            int half = sorted.Length / 2;
            Left = new OccupancyNode(sorted.Take(half).ToArray());
            Right = new OccupancyNode(sorted.Skip(half).ToArray());
        }
    }

    public sealed class OccupiedPose
    {
        public OccupancyGeometry Geometry { get; }
        public PlanPoint Center { get; }
        public double Elevation { get; }
        public double ScaleX { get; }
        public double ScaleY { get; }
        public double ScaleZ { get; }
        public double Yaw { get; }
        public OccupancyRegion Bounds { get; }
        internal PlanPoint Right { get; }
        internal PlanPoint Forward { get; }
        public OccupiedPose(OccupancyGeometry geometry, PlanPoint center, double elevation, double yaw,
            double scaleX = 1, double scaleY = 1, double scaleZ = 1)
        {
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));
            if (!center.IsValid || !double.IsFinite(elevation + yaw + scaleX + scaleY + scaleZ) ||
                Math.Min(scaleX, Math.Min(scaleY, scaleZ)) <= 0) throw new ArgumentException("Invalid occupied pose.");
            (Geometry, Center, Elevation, Yaw, ScaleX, ScaleY, ScaleZ) = (geometry, center, elevation, yaw, scaleX, scaleY, scaleZ);
            double angle = yaw * Math.PI / 180;
            Right = new PlanPoint(Math.Cos(angle), -Math.Sin(angle));
            Forward = new PlanPoint(Math.Sin(angle), Math.Cos(angle));
            Bounds = WorldBounds(geometry.Bounds);
        }
        public PlanPoint WorldPoint(double x, double z) => Center + Right * (x * ScaleX) + Forward * (z * ScaleZ);
        public PlanPoint LocalPoint(PlanPoint world)
        {
            var delta = world - Center;
            return new PlanPoint(PlanPoint.Dot(delta, Right) / ScaleX, PlanPoint.Dot(delta, Forward) / ScaleZ);
        }
        public PlanPoint[] Footprint(OccupancyRegion region) => new[] { WorldPoint(region.MinX, region.MinZ),
            WorldPoint(region.MaxX, region.MinZ), WorldPoint(region.MaxX, region.MaxZ), WorldPoint(region.MinX, region.MaxZ) };
        internal OccupancyRegion WorldBounds(OccupancyRegion region)
        {
            var center = WorldPoint((region.MinX + region.MaxX) / 2, (region.MinZ + region.MaxZ) / 2);
            double x = (region.MaxX - region.MinX) * ScaleX / 2, z = (region.MaxZ - region.MinZ) * ScaleZ / 2;
            double dx = Math.Abs(Right.X) * x + Math.Abs(Forward.X) * z;
            double dz = Math.Abs(Right.Z) * x + Math.Abs(Forward.Z) * z;
            return new OccupancyRegion(center.X - dx, center.X + dx, center.Z - dz, center.Z + dz,
                Elevation + region.Bottom * ScaleY, Elevation + region.Top * ScaleY);
        }
    }

    public static class FurnitureOccupancyGeometry
    {
        static readonly object Gate = new();
        static readonly Dictionary<string, OccupancyGeometry> Profiles = new(StringComparer.Ordinal);
        static readonly Dictionary<string, OccupancyGeometry> Fallbacks = new(StringComparer.Ordinal);
        public static void Register(OccupancyGeometry geometry)
        {
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));
            // First registration wins: a model attaching later must not change saved collision semantics.
            lock (Gate) if (!Profiles.ContainsKey(geometry.Revision)) Profiles.Add(geometry.Revision, geometry);
        }
        public static bool TryGet(string revision, out OccupancyGeometry geometry)
        {
            lock (Gate) return Profiles.TryGetValue(revision ?? "", out geometry);
        }
        public static bool TryGet(string revision, string payloadSha256, out OccupancyGeometry geometry) =>
            TryGet(revision, out geometry) && string.Equals(geometry.PayloadSha256, payloadSha256 ?? "", StringComparison.OrdinalIgnoreCase);
        public static void Clear() { lock (Gate) { Profiles.Clear(); Fallbacks.Clear(); } }
        // Unknown/unloaded revisions stay conservative. Core can require an exact profile before insertion.
        public static OccupancyGeometry Resolve(FurnitureItem item)
        {
            if (item.Asset?.Entry == null) LegacyFurnitureOccupancyProfiles.Install();
            if (TryGet(item.Revision, out var profile)) return profile;
            lock (Gate) if (Fallbacks.TryGetValue(item.Revision,out profile)) return profile;
            var asset = item.Asset ?? throw new ArgumentException("The model revision is unavailable.", nameof(item));
            var solids = asset.Entry?.Solids;
            var regions = solids != null && solids.Length > 0 ? solids.Select(solid => new OccupancyRegion(
                solid.MinX, solid.MaxX, solid.MinZ, solid.MaxZ, solid.Bottom, solid.Top)) : new[] {
                new OccupancyRegion(asset.MinX, asset.MaxX, asset.MinZ, asset.MaxZ, 0, asset.Height) };
            profile = new OccupancyGeometry(asset.Revision, asset.Entry?.Sha256, regions);
            lock (Gate)
            {
                if (Fallbacks.TryGetValue(item.Revision,out var existing)) return existing;
                Fallbacks.Add(item.Revision,profile);
            }
            return profile;
        }
        public static OccupiedPose Pose(FurnitureItem item, PlanPoint origin) => new(Resolve(item), origin + item.Center,
            item.Elevation, item.Yaw, item.ScaleX, item.ScaleY, item.ScaleZ);
        // Returns metric distance along the normalized input direction. Ray tests use physical
        // regions after cheap bounds/collider selection and never turn a sofa's recess into a hit.
        public static bool Raycast(OccupiedPose pose, GeometryPoint3 rayOrigin, GeometryPoint3 rayDirection, out double distance)
        {
            distance = 0;
            double length = Math.Sqrt(GeometryPoint3.Dot(rayDirection,rayDirection));
            if (!rayOrigin.IsFinite || !rayDirection.IsFinite || length < 1e-12) return false;
            var direction = rayDirection * (1 / length);
            var point = pose.LocalPoint(rayOrigin.Plan);
            var origin = new GeometryPoint3(point.X,(rayOrigin.Y - pose.Elevation) / pose.ScaleY,point.Z);
            var localDirection = new GeometryPoint3(PlanPoint.Dot(direction.Plan,pose.Right) / pose.ScaleX,
                direction.Y / pose.ScaleY,PlanPoint.Dot(direction.Plan,pose.Forward) / pose.ScaleZ);
            double nearest = double.PositiveInfinity;
            Visit(pose.Geometry.Tree);
            if (double.IsPositiveInfinity(nearest)) return false;
            distance = nearest;
            return true;
            void Visit(OccupancyNode node)
            {
                if (!Slab(node.Bounds,out double near) || near > nearest) return;
                if (node.Leaves == null) { Visit(node.Left); Visit(node.Right); return; }
                foreach (var region in node.Leaves) if (Slab(region,out near) && near < nearest) nearest = near;
            }
            bool Slab(OccupancyRegion box, out double near)
            {
                double low = 0, high = nearest;
                bool hit = Axis(origin.X,localDirection.X,box.MinX,box.MaxX) &&
                    Axis(origin.Y,localDirection.Y,box.Bottom,box.Top) && Axis(origin.Z,localDirection.Z,box.MinZ,box.MaxZ);
                near = low;
                return hit;
                bool Axis(double start, double delta, double min, double max)
                {
                    if (Math.Abs(delta) < 1e-12) return start >= min && start <= max;
                    double a = (min - start) / delta, b = (max - start) / delta;
                    if (a > b) (a,b) = (b,a);
                    low = Math.Max(low,a); high = Math.Min(high,b);
                    return high >= low;
                }
            }
        }
        public static bool ContainedBy(OccupiedPose pose, IReadOnlyList<PlanPoint> boundary)
        {
            return Visit(pose.Geometry.Tree);
            bool Visit(OccupancyNode node)
            {
                if (PlanGeometry.ContainsLoop(boundary, pose.Footprint(node.Bounds))) return true;
                if (node.Leaves == null) return Visit(node.Left) && Visit(node.Right);
                foreach (var region in node.Leaves)
                    if (!PlanGeometry.ContainsLoop(boundary, pose.Footprint(region))) return false;
                return true;
            }
        }
        public static bool Intersects(OccupiedPose first, OccupiedPose second)
        {
            if (!Overlap(first.Bounds, second.Bounds)) return false;
            return Visit(first.Geometry.Tree, second.Geometry.Tree);

            bool Visit(OccupancyNode a, OccupancyNode b)
            {
                if (!Overlap(first.WorldBounds(a.Bounds), second.WorldBounds(b.Bounds)) ||
                    !Rectangles(first, a.Bounds, second, b.Bounds)) return false;
                if (a.Leaves == null && (b.Leaves != null || Volume(a.Bounds) >= Volume(b.Bounds)))
                    return Visit(a.Left, b) || Visit(a.Right, b);
                if (b.Leaves == null) return Visit(a, b.Left) || Visit(a, b.Right);
                foreach (var region in a.Leaves)
                foreach (var other in b.Leaves)
                    if (Vertical(first, region, second, other) && Rectangles(first, region, second, other)) return true;
                return false;
            }
        }
        static double Volume(OccupancyRegion region) => (region.MaxX - region.MinX) * (region.MaxZ - region.MinZ) * (region.Top - region.Bottom);
        public static bool IntersectsPrism(OccupiedPose pose, IReadOnlyList<PlanPoint> polygon, double bottom, double top)
        {
            if (polygon == null || polygon.Count < 3 || top <= bottom) return false;
            var bounds = new PlanBounds(polygon);
            var prism = new OccupancyRegion(bounds.Min.X, bounds.Max.X, bounds.Min.Z, bounds.Max.Z, bottom, top);
            if (!Overlap(pose.Bounds, prism)) return false;
            var triangles = PlanGeometry.Triangulate(polygon);
            return Visit(pose.Geometry.Tree);
            bool Visit(OccupancyNode node)
            {
                if (!Overlap(pose.WorldBounds(node.Bounds), prism)) return false;
                if (node.Leaves == null) return Visit(node.Left) || Visit(node.Right);
                foreach (var region in node.Leaves)
                {
                    if (!Overlap(pose.Elevation + region.Bottom * pose.ScaleY, pose.Elevation + region.Top * pose.ScaleY, bottom, top)) continue;
                    for (int i = 0; i < triangles.Length; i += 3)
                        if (RectangleTriangle(pose, region, polygon[triangles[i]], polygon[triangles[i + 1]], polygon[triangles[i + 2]])) return true;
                }
                return false;
            }
        }
        static bool Vertical(OccupiedPose a, OccupancyRegion ar, OccupiedPose b, OccupancyRegion br) =>
            Overlap(a.Elevation + ar.Bottom * a.ScaleY, a.Elevation + ar.Top * a.ScaleY,
                b.Elevation + br.Bottom * b.ScaleY, b.Elevation + br.Top * b.ScaleY);
        static bool Overlap(double a, double b, double c, double d) => b > c + PlanGeometry.Epsilon && d > a + PlanGeometry.Epsilon;
        static bool Overlap(OccupancyRegion a, OccupancyRegion b) => Overlap(a.MinX, a.MaxX, b.MinX, b.MaxX) &&
            Overlap(a.MinZ, a.MaxZ, b.MinZ, b.MaxZ) && Overlap(a.Bottom, a.Top, b.Bottom, b.Top);
        static bool Rectangles(OccupiedPose a, OccupancyRegion ar, OccupiedPose b, OccupancyRegion br)
        {
            var ac = a.WorldPoint((ar.MinX + ar.MaxX) / 2, (ar.MinZ + ar.MaxZ) / 2);
            var bc = b.WorldPoint((br.MinX + br.MaxX) / 2, (br.MinZ + br.MaxZ) / 2);
            double ax = (ar.MaxX - ar.MinX) * a.ScaleX / 2, az = (ar.MaxZ - ar.MinZ) * a.ScaleZ / 2;
            double bx = (br.MaxX - br.MinX) * b.ScaleX / 2, bz = (br.MaxZ - br.MinZ) * b.ScaleZ / 2;
            return Axis(a.Right) && Axis(a.Forward) && Axis(b.Right) && Axis(b.Forward);
            bool Axis(PlanPoint axis)
            {
                double reach = ax * Math.Abs(PlanPoint.Dot(a.Right, axis)) + az * Math.Abs(PlanPoint.Dot(a.Forward, axis)) +
                    bx * Math.Abs(PlanPoint.Dot(b.Right, axis)) + bz * Math.Abs(PlanPoint.Dot(b.Forward, axis));
                return Math.Abs(PlanPoint.Dot(bc - ac, axis)) < reach - PlanGeometry.Epsilon;
            }
        }
        static bool RectangleTriangle(OccupiedPose pose, OccupancyRegion region, PlanPoint a, PlanPoint b, PlanPoint c)
        {
            var center = pose.WorldPoint((region.MinX + region.MaxX) / 2, (region.MinZ + region.MaxZ) / 2);
            double x = (region.MaxX - region.MinX) * pose.ScaleX / 2, z = (region.MaxZ - region.MinZ) * pose.ScaleZ / 2;
            return Axis(pose.Right) && Axis(pose.Forward) && Edge(a,b) && Edge(b,c) && Edge(c,a);
            bool Edge(PlanPoint from, PlanPoint to)
            {
                var edge = to - from;
                return edge.Length < 1e-12 || Axis(edge.Left * (1 / edge.Length));
            }
            bool Axis(PlanPoint axis)
            {
                double reach = x * Math.Abs(PlanPoint.Dot(pose.Right,axis)) + z * Math.Abs(PlanPoint.Dot(pose.Forward,axis));
                double p = PlanPoint.Dot(a - center,axis), q = PlanPoint.Dot(b - center,axis), r = PlanPoint.Dot(c - center,axis);
                return Math.Max(p,Math.Max(q,r)) > -reach + PlanGeometry.Epsilon && Math.Min(p,Math.Min(q,r)) < reach - PlanGeometry.Epsilon;
            }
        }
    }
}
