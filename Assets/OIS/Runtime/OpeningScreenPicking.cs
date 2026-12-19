using System;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    internal static class OpeningScreenPicking
    {
        // Holes are picked on the shared finite room-side wall plane. Fully
        // opened door leaves also remain selectable at their visible real pose.
        internal static bool TryPick(MeasuredProject project, RoomPreview preview, Vector2 screen, out WallOpening result)
        {
            result = null;
            if (project?.Floor == null || !preview || !preview.Camera) return false;
            double blocking = double.PositiveInfinity, nearest = double.PositiveInfinity;
            if (WallFacePicking.TryPick(project, preview, screen, out var wallHit, includeOpenings: true))
            {
                blocking = wallHit.Distance;
                double along = PlanGeometry.Along(new PlanPoint(wallHit.Point.x, wallHit.Point.z), wallHit.Wall.A, wallHit.Wall.Axis);
                foreach (var cut in wallHit.Wall.Cuts)
                    if (along >= cut.Start-.04 && along <= cut.End+.04 && wallHit.Elevation >= cut.Bottom-.04 && wallHit.Elevation <= cut.Top+.04)
                    { result = cut; nearest = wallHit.Distance; break; }
            }
            var ray = preview.Camera.ScreenPointToRay(screen);
            ray.origin -= project.LevelOffset;
            foreach (var wall in project.Walls)
            {
                if (wall.Removed || !project.SurfaceWallVisible(wall)) continue;
                foreach (var cut in wall.Cuts)
                foreach (var panel in cut.Panels())
                {
                    if (!PanelDistance(ray, panel, .012, cut.Top-.018, out double distance) ||
                        distance > blocking+.002 || distance >= nearest) continue;
                    result = cut;
                    nearest = distance;
                }
            }
            return result != null;
        }

        static bool PanelDistance(Ray ray, PlanPoint[] panel, double bottom, double top, out double distance)
        {
            var first = panel[1]-panel[0];
            var second = panel[3]-panel[0];
            var center = panel[0]+(first+second)*.5;
            var delta = ray.origin-MeasuredGeometry.World(center, (bottom+top)/2);
            var axisA = MeasuredGeometry.World(first*(1/first.Length));
            var axisB = MeasuredGeometry.World(second*(1/second.Length));
            double low = 0, high = double.PositiveInfinity;
            bool Clip(double origin, double direction, double half)
            {
                if (Math.Abs(direction) < 1e-8) return Math.Abs(origin) <= half;
                double a = (-half-origin)/direction, b = (half-origin)/direction;
                if (a > b) (a,b) = (b,a);
                low = Math.Max(low,a); high = Math.Min(high,b);
                return high >= low;
            }
            bool hit = Clip(Vector3.Dot(delta,axisA),Vector3.Dot(ray.direction,axisA),first.Length/2) &&
                Clip(delta.y,ray.direction.y,(top-bottom)/2) &&
                Clip(Vector3.Dot(delta,axisB),Vector3.Dot(ray.direction,axisB),second.Length/2);
            distance = low;
            return hit && double.IsFinite(distance);
        }
    }
}
