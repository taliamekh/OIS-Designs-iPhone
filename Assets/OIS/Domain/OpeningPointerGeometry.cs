using System;
using System.Collections.Generic;

namespace Ois.Rooms
{
    public sealed class OpeningPlaneCandidate
    {
        public WallDragPlane Plane { get; }
        public double Start { get; }
        public double End { get; }
        public double Ceiling { get; }
        public OpeningPlaneCandidate(WallDragPlane plane, double start, double end, double ceiling)
        {
            if (plane == null || !double.IsFinite(start + end + ceiling) || end <= start || ceiling <= 0)
                throw new ArgumentException("Invalid opening wall surface.");
            (Plane, Start, End, Ceiling) = (plane, start, end, ceiling);
        }
    }
    public static class OpeningPointerSolver
    {
        // Each candidate is a present room-side wall segment. Split candidates at real wall gaps;
        // a selected face may be supplied to keep reanchoring a separate deliberate command.
        public static WallPlaneHit Pick(PointerRay3 ray, IEnumerable<OpeningPlaneCandidate> candidates,
            string preferredRoomId = null, int preferredEdge = -1)
        {
            WallPlaneHit nearest = null;
            foreach (var candidate in candidates)
            {
                if (preferredRoomId != null && (candidate.Plane.RoomId != preferredRoomId || candidate.Plane.Edge != preferredEdge)) continue;
                var hit = WallPointerSolver.Intersect(ray, candidate.Plane);
                if (hit == null || hit.Offset < candidate.Start || hit.Offset > candidate.End ||
                    hit.Elevation < 0 || hit.Elevation > candidate.Ceiling) continue;
                if (nearest == null || hit.Distance < nearest.Distance) nearest = hit;
            }
            return nearest;
        }
    }
}
