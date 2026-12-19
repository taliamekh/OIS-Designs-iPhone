using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    public static partial class WallDrawing
    {
        // Only Finish may supply the missing side of a simple open path.
        // Walk the faces of a divided outline so a partition survives creation.
        public static bool TryRooms(RoomDraft draft, double height, out IReadOnlyList<PlanRoom> rooms, out string error)
        {
            rooms = null;
            error = "Draw at least two walls before finishing.";
            if (!Drawable(draft) || draft.Edges.Count < 2 || !ValidConnections(draft, out error)) return false;
            var points = draft.Corners;
            var adjacent = points.Select(_ => new List<int>()).ToArray();
            void Link(int a, int b)
            {
                adjacent[a].Add(b);
                adjacent[b].Add(a);
            }
            foreach (var edge in Spans(draft)) Link(edge.A, edge.B);
            var ends = Enumerable.Range(0, points.Count).Where(i => adjacent[i].Count == 1).ToArray();
            if (ends.Length == 2 && adjacent.All(list => list.Count <= 2))
            {
                if (!TryConnect(draft, ends[0], points[ends[1]], null, out _, out error)) return false;
                Link(ends[0], ends[1]);
            }
            error = "Connect all points and close each room before finishing.";
            if (adjacent.Any(list => list.Count < 2)) return false;
            for (int i = 0; i < points.Count; i++)
            {
                double Angle(int j) => Math.Atan2(points[j].Z - points[i].Z, points[j].X - points[i].X);
                adjacent[i].Sort((a, b) => Angle(a).CompareTo(Angle(b)));
            }

            var seen = new HashSet<(int, int)>();
            var covered = new HashSet<(int, int)>();
            var result = new List<PlanRoom>();
            for (int i = 0; i < points.Count; i++)
            foreach (int neighbor in adjacent[i])
            {
                if (seen.Contains((i, neighbor))) continue;
                int a = i, b = neighbor;
                var walk = new List<int>();
                // At each junction take the clockwise predecessor of the
                // incoming ray, keeping this face on the left.
                while (seen.Add((a, b)))
                {
                    walk.Add(a);
                    var rays = adjacent[b];
                    int reverse = rays.IndexOf(a);
                    (a, b) = (b, rays[(reverse + rays.Count - 1) % rays.Count]);
                }
                var loop = walk.Select(index => points[index]).ToArray();
                if (PlanGeometry.Area(loop) <= 0) continue; // exterior
                string id = result.Count == 0 ? draft.Id : Guid.NewGuid().ToString("N");
                string name = result.Count == 0 ? draft.Name : "Room " + (result.Count + 1);
                if (!PlanRoom.TryDraw(id, name, loop, height, out var room, out error)) return false;
                result.Add(room);
                for (int j = 0; j < walk.Count; j++)
                {
                    int u = walk[j], v = walk[(j + 1) % walk.Count];
                    covered.Add((u, v));
                    covered.Add((v, u));
                }
            }
            if (result.Count == 0 || !covered.SetEquals(seen))
            { error = "Each wall must belong to a closed room."; return false; }
            if (result.Count > 1 && (error = new FloorPlan(result).Validate()) != null) return false;
            rooms = result;
            error = null;
            return true;
        }

        // A resumed draft has no in-memory history. Remove an unused final
        // point or the last logical wall without inventing links by index.
        public static RoomDraft RemoveLast(RoomDraft draft)
        {
            int last = draft.Corners.Count - 1;
            if (last < 0) return draft;
            if (!draft.ExplicitEdges) return draft.WithCorners(draft.Corners.Take(last));
            if (!draft.Edges.Any(edge => edge.A == last || edge.B == last))
                return Drawing(draft, draft.Corners.Take(last).ToArray(), draft.Edges,
                    draft.Anchors.Where(pin => pin.Node != last).ToArray());
            int wall = draft.Edges.Count - 1;
            var edges = draft.Edges.Take(wall).ToArray();
            var anchors = draft.Anchors.Where(pin => pin.Wall != wall).ToArray();
            return Drawing(draft, draft.Corners, edges, anchors);
        }
    }
}
