using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    // A gesture snapshots model poses and support patches once. No mesh extraction or global
    // support search is performed on pointer samples; selection graphics are never occluders.
    internal sealed class FurnitureDragSurfaces
    {
        internal sealed class Surface
        {
            internal readonly SupportPlaneCandidate Plane;
            internal readonly bool Floor;
            internal Surface(SupportPlaneCandidate plane, bool floor = false) => (Plane, Floor) = (plane, floor);
            internal bool Matches(FurnitureSupport support) => Floor ? support == null : support != null &&
                Plane.ItemId == support.ItemId && Plane.SurfaceIndex == support.SurfaceIndex;
            internal FurnitureItem Contact(FurnitureItem item) => Floor ? item.AtHeight(0) :
                item.AtHeight(Plane.Height, new FurnitureSupport(Plane.ItemId, Plane.SurfaceIndex, Plane.Height));
        }
        readonly Surface[] surfaces;
        readonly SupportPlaneCandidate[] planes;
        readonly OccupiedPose[] occluders;
        internal bool LockedDescendant { get; }
        internal FurnitureDragSurfaces(PlanRoom room, FurnitureItem moving)
        {
            var items = room.Furnishings.ToArray();
            var excluded = new HashSet<string> { moving.Id };
            int count;
            do
            {
                count = excluded.Count;
                foreach (var child in items)
                    if (child.Support != null && excluded.Contains(child.Support.ItemId)) excluded.Add(child.Id);
            } while (count != excluded.Count);
            LockedDescendant = items.Any(item => item.Id != moving.Id && excluded.Contains(item.Id) && item.Locked);
            var candidates = new List<Surface>();
            foreach (var item in items.Where(item => !excluded.Contains(item.Id)))
            {
                var patches = FurnitureSupports.Surfaces(item);
                for (int index = 0; index < patches.Count; index++) candidates.Add(new Surface(new SupportPlaneCandidate(
                    item.Id, index, FurnitureSupports.Height(item,index), FurnitureSupports.SurfaceFootprint(item,room.Center,index))));
            }
            candidates.Add(new Surface(new SupportPlaneCandidate("@room-floor",0,0,room.Inside()),true));
            surfaces = candidates.OrderByDescending(surface => surface.Plane.Height).ToArray();
            planes = surfaces.Select(surface => surface.Plane).ToArray();
            occluders = items.Where(item => !excluded.Contains(item.Id)).Select(item =>
                FurnitureOccupancyGeometry.Pose(item,room.Center)).ToArray();
            foreach (var pose in occluders) pose.Geometry.Prepare();
        }
        internal Surface Current(FurnitureSupport support) => surfaces.FirstOrDefault(surface => surface.Matches(support));
        internal Surface Resolve(PointerRay3 ray, Surface preferred, double visibleWallDistance,
            PlanPoint previousCenter, PlanPoint grab, out PlanPoint point)
        {
            point = default;
            double nearestObject = double.PositiveInfinity;
            foreach (var pose in occluders)
                if (FurnitureOccupancyGeometry.Raycast(pose,ray.Origin,ray.Direction,out double distance))
                    nearestObject = Math.Min(nearestObject,distance);
            double nearestSolid = Math.Min(visibleWallDistance, nearestObject);
            SupportPlaneHit held = null;
            if (preferred != null)
            {
                // Preserve a selected patch while the real pointer still sees it. A closer solid
                // masks it first, so lower shelves never win through an upper board or back panel.
                held = SupportPointerSolver.Resolve(ray,planes,preferred.Plane.ItemId,preferred.Plane.SurfaceIndex);
                if (held != null && held.Distance <= nearestSolid + .001 && PlanGeometry.Contains(preferred.Plane.Footprint,held.Point))
                { point = held.Point; return preferred; }
            }
            var hit = SupportPointerSolver.Resolve(ray,planes);
            if (hit == null || hit.Distance > nearestSolid + .001)
            {
                // A high grab on a tall floor item projects well behind its base. The
                // pointer can cross the wall long before the base touches it. Continue
                // only this captured floor plane, never a hidden shelf or a new contact.
                if (preferred?.Floor != true || held == null ||
                    nearestObject < Math.Min(held.Distance, visibleWallDistance) - .001) return null;
                var boundary = preferred.Plane.Footprint;
                if (held.Distance <= visibleWallDistance && PlanGeometry.Contains(boundary, held.Point)) return null;
                point = StopAtBoundary(boundary, previousCenter, held.Point - grab) + grab;
                return preferred;
            }
            point = hit.Point;
            foreach (var surface in surfaces)
                if (surface.Plane.ItemId == hit.ItemId && surface.Plane.SurfaceIndex == hit.SurfaceIndex) return surface;
            return null;
        }

        // Limit an off-floor projection to the first exit, so a ray near the
        // horizon can't request a distant bay across a concavity. The normal
        // placement solver then fits the full occupied shape, trim and children.
        static PlanPoint StopAtBoundary(IReadOnlyList<PlanPoint> boundary, PlanPoint from, PlanPoint to)
        {
            var delta = to - from;
            double limit = 1;
            for (int i = 0; i < boundary.Count; i++)
            {
                var a = boundary[i];
                var edge = boundary[(i + 1) % boundary.Count] - a;
                double cross = PlanPoint.Cross(delta, edge);
                if (cross <= 1e-12) continue;
                double t = PlanPoint.Cross(a - from, edge) / cross;
                double u = PlanPoint.Cross(a - from, delta) / cross;
                if (t >= 0 && t < limit && u >= 0 && u <= 1) limit = t;
            }
            return from + delta * limit;
        }
        internal static bool Intersect(PointerRay3 ray, double height, out PlanPoint point, out double distance)
        {
            point = default; distance = 0;
            if (Math.Abs(ray.Direction.Y) < 1e-9) return false;
            distance = (height - ray.Origin.Y) / ray.Direction.Y;
            if (distance < 0 || !double.IsFinite(distance)) return false;
            point = ray.At(distance).Plan;
            return true;
        }
    }
}
