using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    // Room + directed edge is the existing saved identity for coatings, openings
    // and mounts. Never replace it with the transient index of FloorPlan.Walls().
    public readonly struct WallEdgeKey : IEquatable<WallEdgeKey>
    {
        [JsonProperty(Required = Required.Always)] public string RoomId { get; }
        [JsonProperty(Required = Required.Always)] public int Edge { get; }
        [JsonConstructor] public WallEdgeKey(string roomId, int edge) => (RoomId, Edge) = (roomId, edge);
        public bool Equals(WallEdgeKey other) => RoomId == other.RoomId && Edge == other.Edge;
        public override bool Equals(object obj) => obj is WallEdgeKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(RoomId, Edge);
        public bool Matches(WallFace face) => RoomId == face.Room.Id && Edge == face.Edge;
        public bool IsValid(FloorPlan floor)
        {
            string id = RoomId;
            return id != null && Edge >= 0 && floor?.Rooms.FirstOrDefault(current => current.Id == id)
                is PlanRoom room && Edge < room.Reference().Length;
        }
    }

    public static partial class WallEditing
    {
        public static WallEdgeKey Key(PlanWall wall) => new(wall.Faces[0].Room.Id, wall.Faces[0].Edge);

        // A split shared face cannot bend in its middle without creating new edge
        // identities. Include its connected collinear segments, and show that full
        // selection before the user moves it.
        public static IReadOnlyList<PlanWall> Selection(FloorPlan floor, IEnumerable<WallEdgeKey> selected)
        {
            var keys = new HashSet<WallEdgeKey>(selected);
            var walls = floor.Walls();
            bool added;
            do
            {
                added = false;
                foreach (var wall in walls.Where(wall => wall.Faces.Any(face => keys.Any(key => key.Matches(face)))))
                foreach (var face in wall.Faces)
                    added |= keys.Add(new(face.Room.Id, face.Edge));
            } while (added);
            return walls.Where(wall => wall.Faces.Any(face => keys.Any(key => key.Matches(face)))).ToArray();
        }

        public static bool TryTranslate(FloorPlan before, IEnumerable<WallEdgeKey> selected, PlanPoint offset,
            out FloorPlan next, out string error)
        {
            next = null;
            error = "Select one or more walls and a valid offset.";
            if (before == null || selected == null || !offset.IsValid) return false;
            var keys = selected.ToArray();
            if (keys.Length == 0 || keys.Any(key => !key.IsValid(before))) return false;
            if (offset.Length < PlanGeometry.Epsilon) { next = before; error = null; return true; }
            var endpoints = Selection(before, keys).SelectMany(wall => new[] { wall.A, wall.B }).ToArray();
            return TryMap(before, endpoints, point => point + offset, out next, out error);
        }

        public static bool TryMoveEndpoint(FloorPlan before, PlanPoint endpoint, PlanPoint target,
            out FloorPlan next, out string error)
        {
            next = null;
            error = "Choose a wall endpoint and a valid position.";
            if (before == null || !target.IsValid || !before.Rooms.SelectMany(room => room.Reference())
                .Any(point => (point - endpoint).Length < PlanGeometry.Epsilon)) return false;
            if ((target - endpoint).Length < PlanGeometry.Epsilon) { next = before; error = null; return true; }
            return TryMap(before, new[] { endpoint }, _ => target, out next, out error);
        }

        public static bool TrySetLength(FloorPlan before, WallEdgeKey selected, double length,
            out FloorPlan next, out string error)
        {
            next = null;
            error = "Enter a wall length of at least 15 cm.";
            if (!selected.IsValid(before) || !(length >= WallDrawing.MinimumLength && length <= RoomState.MaximumSpan * 2))
                return false;
            var points = before.Rooms.Single(room => room.Id == selected.RoomId).Reference();
            return TryResizeEdge(before, selected, points, length, out next, out error);
        }

        static bool TryMap(FloorPlan before, IReadOnlyList<PlanPoint> selected, Func<PlanPoint, PlanPoint> change,
            out FloorPlan next, out string error)
        {
            next = null;
            error = null;
            var loops = before.Rooms.Select(room => room.Reference()).ToArray();
            bool Chosen(PlanPoint point) => selected.Any(p => (p - point).Length < PlanGeometry.Epsilon);
            // Interpolate junction vertices lying in the middle of an existing edge.
            // Its ordered edge remains straight and both incident room loops agree.
            PlanPoint Map(PlanPoint point)
            {
                if (Chosen(point)) return change(point);
                foreach (var loop in loops)
                for (int edge = 0; edge < loop.Length; edge++)
                {
                    var a = loop[edge];
                    var b = loop[(edge + 1) % loop.Length];
                    if ((!Chosen(a) && !Chosen(b)) || (point - a).Length < PlanGeometry.Epsilon ||
                        (point - b).Length < PlanGeometry.Epsilon ||
                        PlanGeometry.DistanceToSegment(point, a, b) >= PlanGeometry.Epsilon) continue;
                    double t = PlanPoint.Dot(point - a, b - a) / PlanPoint.Dot(b - a, b - a);
                    return (Chosen(a) ? change(a) : a) * (1 - t) + (Chosen(b) ? change(b) : b) * t;
                }
                return point;
            }
            var rooms = new List<PlanRoom>();
            for (int i = 0; i < before.Rooms.Count; i++)
            {
                var original = before.Rooms[i];
                var outline = loops[i].Select(Map).ToArray();
                if (outline.Zip(loops[i], (a, b) => (a - b).Length).All(d => d < PlanGeometry.Epsilon))
                { rooms.Add(original); continue; }
                if (!original.TryEditOutline(outline, original.Interior, out var room, out error))
                { error = original.Name + ": " + error; return false; }
                rooms.Add(room);
            }
            var candidate = new FloorPlan(rooms, before.Openings);
            if (candidate.Validate() is string failure) { error = failure; return false; }
            var walls = candidate.Walls();
            foreach (var wall in before.Walls().Where(wall => wall.Shared))
            {
                var a = Map(wall.A);
                var b = Map(wall.B);
                if (!walls.Any(other => other.Shared && SameFaces(wall, other) &&
                    (((other.A - a).Length < PlanGeometry.Epsilon && (other.B - b).Length < PlanGeometry.Epsilon) ||
                     ((other.A - b).Length < PlanGeometry.Epsilon && (other.B - a).Length < PlanGeometry.Epsilon))))
                { error = "Keep joined walls connected. Move the whole shared boundary or use a smaller correction."; return false; }
            }
            next = candidate;
            return true;
        }

        static bool SameFaces(PlanWall a, PlanWall b) => a.Faces.All(face =>
            b.Faces.Any(other => face.Room.Id == other.Room.Id && face.Edge == other.Edge));
    }

}
