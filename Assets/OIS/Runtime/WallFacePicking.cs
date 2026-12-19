using System;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    internal readonly struct WallFaceHit
    {
        internal readonly string RoomId;
        internal readonly int Edge;
        internal readonly double Offset, Elevation, Distance;
        internal readonly Vector3 Point;
        internal readonly PlanWall Wall;
        internal readonly WallFace Face;
        internal string StableId => RoomId + ":wall:" + Edge;
        internal WallFaceHit(PlanWall wall, WallFace face, double offset, Vector3 point, double distance) =>
            (Wall, Face, RoomId, Edge, Offset, Elevation, Point, Distance) =
            (wall, face, face.Room.Id, face.Edge, offset, point.y, point, distance);
    }

    // Rays intersect the finite room-side wall surface in 3D. Screen-to-floor
    // projection is deliberately absent; caller decides whether holes are targets.
    internal static class WallFacePicking
    {
        internal static bool TryPick(MeasuredProject project, RoomPreview preview, Vector2 screen,
            out WallFaceHit hit, bool includeOpenings = false)
        {
            hit = default;
            if (project?.Floor == null || !preview || !preview.Camera) return false;
            var ray = preview.Camera.ScreenPointToRay(screen);
            ray.origin -= project.LevelOffset;
            double nearest = double.PositiveInfinity;
            foreach (var wall in project.Walls ?? project.Floor.Walls())
            {
                if (wall.Removed || !project.SurfaceWallVisible(wall)) continue;
                foreach (var face in wall.Faces)
                {
                    if (!Project(ray, wall, face, true, out var candidate) || candidate.Distance >= nearest) continue;
                    double along = PlanGeometry.Along(new PlanPoint(candidate.Point.x, candidate.Point.z), wall.A, wall.Axis);
                    if (along < -PlanGeometry.Epsilon || along > wall.Length + PlanGeometry.Epsilon ||
                        !face.Room.WallPresent(face.Edge, new PlanPoint(candidate.Point.x, candidate.Point.z))) continue;
                    if (!includeOpenings && wall.Cuts.Any(cut => along > cut.Start + PlanGeometry.Epsilon &&
                        along < cut.End - PlanGeometry.Epsilon && candidate.Elevation > cut.Bottom && candidate.Elevation < cut.Top)) continue;
                    hit = candidate;
                    nearest = candidate.Distance;
                }
            }
            return !double.IsPositiveInfinity(nearest);
        }

        internal static bool TryProjectToFace(MeasuredProject project, RoomPreview preview, Vector2 screen,
            string roomId, int edge, out WallFaceHit hit)
        {
            hit = default;
            if (project?.Floor == null || !preview || !preview.Camera) return false;
            var wall = (project.Walls ?? project.Floor.Walls()).FirstOrDefault(candidate => !candidate.Removed &&
                candidate.Faces.Any(face => face.Room.Id == roomId && face.Edge == edge));
            if (wall == null) return false;
            var ray = preview.Camera.ScreenPointToRay(screen);
            ray.origin -= project.LevelOffset;
            return Project(ray, wall, wall.Faces.First(face => face.Room.Id == roomId && face.Edge == edge), false, out hit);
        }

        static bool Project(Ray ray, PlanWall wall, WallFace face, bool finite, out WallFaceHit hit)
        {
            hit = default;
            var inside = face.Room.Inside();
            var a = inside[face.Edge];
            var delta = inside[(face.Edge + 1) % inside.Length] - a;
            var axis = delta * (1 / delta.Length);
            var normal = axis.Left;
            double denominator = ray.direction.x * normal.X + ray.direction.z * normal.Z;
            double signed = (ray.origin.x - a.X) * normal.X + (ray.origin.z - a.Z) * normal.Z;
            if (Math.Abs(denominator) < 1e-8 || finite && signed < -PlanGeometry.Epsilon) return false;
            double distance = -signed / denominator;
            if (distance < 0 || !double.IsFinite(distance)) return false;
            var point = ray.GetPoint((float)distance);
            double offset = PlanGeometry.Along(new PlanPoint(point.x, point.z), a, axis);
            if (finite && (offset < -PlanGeometry.Epsilon || offset > delta.Length + PlanGeometry.Epsilon ||
                point.y < 0 || point.y > face.Room.Interior.Height)) return false;
            hit = new WallFaceHit(wall, face, offset, point, distance);
            return true;
        }
    }
}
