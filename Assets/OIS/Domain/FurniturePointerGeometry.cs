using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    public readonly struct GeometryPoint3
    {
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public PlanPoint Plan => new(X, Z);
        public GeometryPoint3(double x, double y, double z) => (X, Y, Z) = (x, y, z);
        public bool IsFinite => double.IsFinite(X + Y + Z);
        public static GeometryPoint3 operator +(GeometryPoint3 a, GeometryPoint3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static GeometryPoint3 operator -(GeometryPoint3 a, GeometryPoint3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static GeometryPoint3 operator *(GeometryPoint3 a, double scale) => new(a.X * scale, a.Y * scale, a.Z * scale);
        public static double Dot(GeometryPoint3 a, GeometryPoint3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }
    public readonly struct PointerRay3
    {
        public GeometryPoint3 Origin { get; }
        public GeometryPoint3 Direction { get; }
        public PointerRay3(GeometryPoint3 origin, GeometryPoint3 direction)
        {
            double length = Math.Sqrt(GeometryPoint3.Dot(direction, direction));
            if (!origin.IsFinite || !direction.IsFinite || length < 1e-12) throw new ArgumentException("Invalid pointer ray.");
            (Origin, Direction) = (origin, direction * (1 / length));
        }
        public GeometryPoint3 At(double distance) => Origin + Direction * distance;
    }
    public sealed class SupportPlaneCandidate
    {
        public string ItemId { get; }
        public int SurfaceIndex { get; }
        public double Height { get; }
        public IReadOnlyList<PlanPoint> Footprint { get; }
        public SupportPlaneCandidate(string itemId, int surfaceIndex, double height, IEnumerable<PlanPoint> footprint)
        {
            var copy = footprint?.ToArray() ?? throw new ArgumentNullException(nameof(footprint));
            if (string.IsNullOrWhiteSpace(itemId) || surfaceIndex < 0 || !double.IsFinite(height) || copy.Length < 3 || copy.Any(p => !p.IsValid))
                throw new ArgumentException("Invalid support plane.");
            (ItemId, SurfaceIndex, Height, Footprint) = (itemId, surfaceIndex, height, Array.AsReadOnly(copy));
        }
    }
    public sealed class SupportPlaneHit
    {
        public string ItemId { get; }
        public int SurfaceIndex { get; }
        public double Height { get; }
        public PlanPoint Point { get; }
        public double Distance { get; }
        internal SupportPlaneHit(SupportPlaneCandidate plane, PlanPoint point, double distance) =>
            (ItemId, SurfaceIndex, Height, Point, Distance) = (plane.ItemId, plane.SurfaceIndex, plane.Height, point, distance);
    }
    public static class SupportPointerSolver
    {
        // A selected plane is authoritative: preserve its identity, even while the pointer leaves
        // its boundary. The caller validates the resulting contact footprint/overhang atomically.
        public static SupportPlaneHit Resolve(PointerRay3 ray, IEnumerable<SupportPlaneCandidate> candidates,
            string preferredItemId = null, int preferredSurfaceIndex = -1)
        {
            if (Math.Abs(ray.Direction.Y) < 1e-9) return null;
            SupportPlaneHit nearest = null;
            bool locked = preferredItemId != null && preferredSurfaceIndex >= 0;
            foreach (var plane in candidates)
            {
                if (locked && (plane.ItemId != preferredItemId || plane.SurfaceIndex != preferredSurfaceIndex)) continue;
                double distance = (plane.Height - ray.Origin.Y) / ray.Direction.Y;
                if (distance < 0) continue;
                var point = ray.At(distance).Plan;
                if (!locked && !PlanGeometry.Contains(plane.Footprint, point)) continue;
                if (nearest == null || distance < nearest.Distance) nearest = new SupportPlaneHit(plane, point, distance);
            }
            return nearest;
        }
    }

    public sealed class WallDragPlane
    {
        public string RoomId { get; }
        public int Edge { get; }
        public PlanPoint Origin { get; }
        public PlanPoint Axis { get; }
        public WallDragPlane(string roomId, int edge, PlanPoint origin, PlanPoint axis)
        {
            if (string.IsNullOrWhiteSpace(roomId) || edge < 0 || !origin.IsValid || !axis.IsValid || axis.Length < 1e-9)
                throw new ArgumentException("Invalid wall drag plane.");
            (RoomId, Edge, Origin, Axis) = (roomId, edge, origin, axis * (1 / axis.Length));
        }
    }
    public sealed class WallDragCapture
    {
        public WallDragPlane Plane { get; }
        public double AlongGrabOffset { get; }
        public double HeightGrabOffset { get; }
        internal WallDragCapture(WallDragPlane plane, double along, double height) =>
            (Plane, AlongGrabOffset, HeightGrabOffset) = (plane, along, height);
    }
    public sealed class WallPlaneHit
    {
        public string RoomId { get; }
        public int Edge { get; }
        public double Offset { get; }
        public double Elevation { get; }
        public double Distance { get; }
        public GeometryPoint3 Point { get; }
        internal WallPlaneHit(WallDragPlane plane, double offset, double elevation, double distance, GeometryPoint3 point) =>
            (RoomId, Edge, Offset, Elevation, Distance, Point) = (plane.RoomId, plane.Edge, offset, elevation, distance, point);
    }
    public static class WallPointerSolver
    {
        public static WallPlaneHit Intersect(PointerRay3 ray, WallDragPlane plane)
        {
            var normal = plane.Axis.Left;
            double denominator = PlanPoint.Dot(ray.Direction.Plan, normal);
            if (Math.Abs(denominator) < 1e-9) return null;
            double distance = PlanPoint.Dot(plane.Origin - ray.Origin.Plan, normal) / denominator;
            if (distance < 0) return null;
            var point = ray.At(distance);
            return new WallPlaneHit(plane, PlanPoint.Dot(point.Plan - plane.Origin, plane.Axis), point.Y, distance, point);
        }
        public static WallDragCapture Capture(PointerRay3 ray, WallDragPlane plane, double offset, double elevation)
        {
            var hit = Intersect(ray, plane);
            return hit == null || !double.IsFinite(offset + elevation) ? null :
                new WallDragCapture(plane, hit.Offset - offset, hit.Elevation - elevation);
        }
        public static WallPlaneHit Resolve(PointerRay3 ray, WallDragCapture capture)
        {
            if (capture == null) return null;
            var hit = Intersect(ray, capture.Plane);
            return hit == null ? null : new WallPlaneHit(capture.Plane, hit.Offset - capture.AlongGrabOffset,
                hit.Elevation - capture.HeightGrabOffset, hit.Distance, hit.Point);
        }
    }

    public readonly struct CardinalRotationState
    {
        public bool Snapped { get; }
        public double Cardinal { get; }
        public double Intent { get; }
        public double Angle { get; }
        internal CardinalRotationState(bool snapped, double cardinal, double intent, double angle) =>
            (Snapped, Cardinal, Intent, Angle) = (snapped, cardinal, intent, angle);
    }
    public static class CardinalRotationSnap
    {
        public static double Normalize(double angle) => (angle % 360 + 360) % 360;
        public static double Delta(double a, double b) => Normalize(a - b + 180) - 180;
        public static CardinalRotationState Step(double unsnappedDegrees, CardinalRotationState previousState = default,
            double acquire = 4, double release = 9)
        {
            if (!double.IsFinite(unsnappedDegrees + acquire + release) || acquire < 0 || release < acquire || release >= 45)
                throw new ArgumentException("Invalid rotation snap intent or thresholds.");
            double intent = Normalize(unsnappedDegrees);
            if (previousState.Snapped && Math.Abs(Delta(intent, previousState.Cardinal)) <= release)
                return new CardinalRotationState(true, previousState.Cardinal, unsnappedDegrees, previousState.Cardinal);
            double cardinal = Normalize(Math.Floor((intent + 45) / 90) * 90);
            bool snapped = Math.Abs(Delta(intent, cardinal)) <= acquire;
            return new CardinalRotationState(snapped, cardinal, unsnappedDegrees, snapped ? cardinal : intent);
        }
    }
}
