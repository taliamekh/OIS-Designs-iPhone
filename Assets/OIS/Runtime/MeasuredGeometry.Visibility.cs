using System;
using System.Collections.Generic;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredGeometry
    {
        PlanRoom visibilityRoom;
        Vector3[] visibilityFocus = Array.Empty<Vector3>();

        void UpdateVisibilityFocus(PlanRoom room)
        {
            if (ReferenceEquals(visibilityRoom, room)) return;
            visibilityRoom = room;
            var inside = room.Inside();
            var triangles = PlanGeometry.Triangulate(inside);
            var samples = new List<Vector3>(9);
            var seed = room.Center;
            if (!PlanGeometry.Contains(inside, seed))
                seed = (inside[triangles[0]] + inside[triangles[1]] + inside[triangles[2]]) * (1d / 3);
            samples.Add(World(seed, .12));
            // Cache a bounded set of actual interior floor samples, including the
            // far side of the room. Bounds centres can lie outside concave rooms.
            for (int i = 0; i < inside.Length && samples.Count < 9; i++)
            {
                var direction = seed - inside[i];
                var point = inside[i] + direction * Math.Min(.25 / Math.Max(.001, direction.Length), .3);
                if (PlanGeometry.Contains(inside, point, .04)) samples.Add(World(point, .12));
            }
            for (int i = 0; i + 2 < triangles.Length && samples.Count < 9; i += 3)
                samples.Add(World((inside[triangles[i]] + inside[triangles[i + 1]] + inside[triangles[i + 2]]) * (1d / 3), .12));
            visibilityFocus = samples.ToArray();
        }
    }

    // Pure presentation geometry. The same finite test handles exterior and
    // shared walls; it never queries physics or changes a measured wall/opening.
    internal static class WallVisibilityPolicy
    {
        internal static bool Visible(PlanWall wall, Vector3 eye, Vector3[] focus, bool wasVisible)
        {
            var origin = new PlanPoint(eye.x, eye.z);
            var normal = wall.Axis.Left;
            double from = PlanPoint.Dot(origin - wall.A, normal);
            if (Math.Abs(from) <= .04) return wasVisible;
            double padding = wasVisible ? -.035 : .08;
            for (int i = 0; i < focus.Length; i++)
            {
                var sample = focus[i];
                var end = new PlanPoint(sample.x, sample.z);
                double to = PlanPoint.Dot(end - wall.A, normal);
                if (from * to >= 0) continue; // Boundary behind both eye and focus.
                double t = from / (from - to);
                if (t <= .001 || t >= .999) continue;
                var hit = origin + (end - origin) * t;
                double along = PlanPoint.Dot(hit - wall.A, wall.Axis);
                double height = eye.y + (sample.y - eye.y) * t;
                if (along >= -padding && along <= wall.Length + padding &&
                    height >= -padding && height <= wall.Height + padding) return false;
            }
            return true;
        }
    }
}
