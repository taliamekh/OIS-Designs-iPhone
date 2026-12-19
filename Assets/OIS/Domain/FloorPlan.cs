using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public enum RoomShape { Square, Rectangle, LShape, Drawn, TShape, UShape, Trapezoid }

    public sealed class PlanRoom
    {
        public const int MaxFurniture = 64;
        static readonly PlanPoint[] Rectangle =
            { new(-.5, -.5), new(.5, -.5), new(.5, .5), new(-.5, .5) };
        static readonly PlanPoint[] LShape =
            { new(-.5, -.5), new(.5, -.5), new(.5, 0), new(.05, 0), new(.05, .5), new(-.5, .5) };

        [JsonProperty(Required = Required.Always)] public string Id { get; }
        [JsonProperty(Required = Required.Always)] public string Name { get; }
        [JsonProperty(Required = Required.Always)] public RoomShape Shape { get; }
        [JsonProperty(Required = Required.Always)] public PlanPoint Center { get; }
        [JsonProperty(Required = Required.Always)] public RoomState Interior { get; }
        [JsonProperty] public IReadOnlyList<PlanPoint> Profile { get; }

        [JsonProperty] public IReadOnlyList<FurnitureItem> Furniture { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public RoomSurfaces Surfaces { get; }
        [JsonProperty] public IReadOnlyList<WallGap> WallGaps { get; }
        [JsonIgnore] public IEnumerable<FurnitureItem> Furnishings
        {
            get
            {
                if (Interior.HasBench)
                    yield return new FurnitureItem(FurnitureItem.LegacyId(Id), Interior.ModelRevision,
                        new PlanPoint(Interior.BenchX, Interior.BenchZ), Interior.BenchYaw % 360);
                foreach (var item in Furniture) yield return item;
            }
        }

        public bool ShouldSerializeFurniture() => Furniture.Count > 0;
        public bool ShouldSerializeWallGaps() => WallGaps.Count > 0;

        [JsonConstructor]
        public PlanRoom(string id, string name, RoomShape shape, PlanPoint center,
            RoomState interior, IReadOnlyList<PlanPoint> profile = null,
            IReadOnlyList<FurnitureItem> furniture = null, RoomSurfaces surfaces = null, IReadOnlyList<WallGap> wallGaps = null)
        {
            Id = id;
            Name = name;
            Shape = shape;
            Center = center;
            Interior = interior;
            Profile = profile == null ? null : Array.AsReadOnly(profile.ToArray());
            Furniture = Array.AsReadOnly(furniture?.ToArray() ?? Array.Empty<FurnitureItem>());
            Surfaces = surfaces;
            WallGaps = Array.AsReadOnly(wallGaps?.ToArray() ?? Array.Empty<WallGap>());
        }

        public static PlanRoom FromMeasured(RoomState state) => new("measured-room", "Room",
            RoomShape.Rectangle, default, state);

        public PlanPoint[] Inside()
        {
            if (Shape is RoomShape.TShape or RoomShape.UShape or RoomShape.Trapezoid)
                return RoomShapeProfiles.Points(Shape, Interior.Width, Interior.Depth).Select(point => Center + point).ToArray();
            var profile = Shape switch { RoomShape.LShape => LShape, RoomShape.Drawn => Profile, _ => Rectangle };
            return profile.Select(point => Center + new PlanPoint(point.X * Interior.Width, point.Z * Interior.Depth)).ToArray();
        }

        public PlanPoint[] Reference() => PlanGeometry.Offset(Inside(), -PlanGeometry.HalfWall);

        public PlanRoom Translate(PlanPoint offset) => new(Id, Name, Shape, Center + offset, Interior, Profile, Furniture, Surfaces, WallGaps);

        public PlanRoom Edit(RoomState interior) => new(Id, Name,
            Shape == RoomShape.Square && interior.Width != interior.Depth ? RoomShape.Rectangle : Shape,
            Center, interior, Profile, Furniture, Surfaces, WallGaps);

        public PlanRoom WithSurfaces(RoomSurfaces surfaces) =>
            new(Id, Name, Shape, Center, Interior, Profile, Furniture, surfaces, WallGaps);

        public PlanRoom WithName(string name) =>
            new(Id, name, Shape, Center, Interior, Profile, Furniture, Surfaces, WallGaps);

        // Keep the directed edges (and their surface/opening identities) while editing
        // a measured outline. Furniture remains at its world position when its room's
        // bounding-box centre changes; an invalid attachment rejects the whole edit.
        public bool TryEditOutline(IReadOnlyList<PlanPoint> reference, RoomState next,
            out PlanRoom room, out string error, bool preserveDoorPosition = true)
        {
            room = null;
            error = "Keep the same ordered corners and leave enough space between walls.";
            if (next == null || reference == null || reference.Count != Inside().Length ||
                !PlanGeometry.ValidLoop(reference) || PlanGeometry.Area(reference) <= 0) return false;
            var inside = PlanGeometry.Offset(reference, PlanGeometry.HalfWall);
            if (!PlanGeometry.ValidLoop(inside, .03) || !PlanGeometry.EdgesFollow(reference, inside)) return false;
            var bounds = new PlanBounds(inside);
            var profile = inside.Select(p => new PlanPoint((p.X - bounds.Center.X) / bounds.Width,
                (p.Z - bounds.Center.Z) / bounds.Depth)).ToArray();
            var previousProfile = Inside().Select(p => new PlanPoint((p.X - Center.X) / Interior.Width,
                (p.Z - Center.Z) / Interior.Depth)).ToArray();
            bool sameProfile = profile.Zip(previousProfile, (a, b) => (a - b).Length).All(d => d < PlanGeometry.Epsilon);
            var shape = Shape == RoomShape.Square && bounds.Width != bounds.Depth ? RoomShape.Rectangle : Shape;
            if (!sameProfile && shape != RoomShape.Drawn)
                shape = RoomShape.Drawn;
            var shift = Center - bounds.Center;
            double? door = next.DoorOffset;
            var previousInside = Inside();
            int south = SouthFace(previousInside);
            if (preserveDoorPosition && door.HasValue && door == Interior.DoorOffset && south >= 0 &&
                Math.Abs(previousInside[south].Z - inside[south].Z) < PlanGeometry.Epsilon)
                door += previousInside[south].X - inside[south].X;
            var state = new RoomState(bounds.Width, bounds.Depth, next.Height, door, next.ModelRevision,
                next.HasBench ? next.BenchX + shift.X : 0, next.HasBench ? next.BenchZ + shift.Z : 0,
                next.BenchYaw, next.Finish);
            var provisional = new PlanRoom(Id, Name, shape, bounds.Center, state,
                shape == RoomShape.Drawn ? profile : null, surfaces: Surfaces, wallGaps: WallGaps);
            var furniture = new List<FurnitureItem>();
            foreach (var item in Furniture)
            {
                var rebased = item.Pose(item.Center + shift, item.Yaw);
                if (item.Mount != null)
                {
                    var a = inside[item.Mount.Edge];
                    var axis = inside[(item.Mount.Edge + 1) % inside.Length] - a;
                    axis *= 1 / axis.Length;
                    double offset = PlanGeometry.Along(Center + item.Center, a, axis);
                    rebased = FurnitureMount.OnFace(item, provisional, item.Mount.Edge, offset, item.Elevation);
                    if (rebased == null || (provisional.Center + rebased.Center - Center - item.Center).Length > PlanGeometry.Epsilon ||
                        Math.Abs((rebased.Yaw - item.Yaw + 540) % 360 - 180) > PlanGeometry.Epsilon)
                    {
                        error = $"Move {item.Asset.Name} off the wall being changed before resizing this outline.";
                        return false;
                    }
                }
                furniture.Add(rebased);
            }
            var candidate = new PlanRoom(Id, Name, shape, bounds.Center, state,
                shape == RoomShape.Drawn ? profile : null, furniture, Surfaces, WallGaps);
            error = candidate.Validate();
            if (error != null) return false;
            room = candidate;
            return true;
        }

        internal PlanRoom WithFurniture(FurnitureItem item) =>
            new(Id, Name, Shape, Center, item.Id == FurnitureItem.LegacyId(Id) ? Interior.WithoutBench() : Interior,
                Profile, Furniture.Any(previous => previous.Id == item.Id)
                    ? Furniture.Select(previous => previous.Id == item.Id ? item : previous).ToArray()
                    : Furniture.Append(item).ToArray(), Surfaces, WallGaps);

        internal PlanRoom WithoutFurniture(string id) =>
            new(Id, Name, Shape, Center, id == FurnitureItem.LegacyId(Id) ? Interior.WithoutBench() : Interior,
                Profile, Furniture.Where(item => item.Id != id).ToArray(), Surfaces, WallGaps);

        public PlanRoom WithWallGaps(IEnumerable<WallGap> gaps) =>
            new(Id, Name, Shape, Center, Interior, Profile, Furniture, Surfaces, gaps.ToArray());

        public bool WallPresent(int edge, PlanPoint point)
        {
            var loop = Reference();
            var a = loop[edge];
            var axis = loop[(edge + 1) % loop.Length] - a;
            double fraction = PlanPoint.Dot(point - a, axis) / PlanPoint.Dot(axis, axis);
            return !WallGaps.Any(gap => gap.Edge == edge && fraction >= gap.Start - 1e-7 && fraction <= gap.End + 1e-7);
        }

        // Phase 5's doorway starts at the west end of a single, straight south face.
        public int SouthFace(PlanPoint[] inside)
        {
            var limits = new PlanBounds(inside);
            for (int i = 0; i < inside.Length; i++)
            {
                var next = inside[(i + 1) % inside.Length];
                if (Math.Abs(inside[i].X - limits.Min.X) <= PlanGeometry.Epsilon &&
                    Math.Abs(next.X - limits.Max.X) <= PlanGeometry.Epsilon &&
                    Math.Abs(inside[i].Z - limits.Min.Z) <= PlanGeometry.Epsilon &&
                    Math.Abs(next.Z - limits.Min.Z) <= PlanGeometry.Epsilon) return i;
            }
            return -1;
        }

        public bool FitsBench(PlanPoint center, double yaw) =>
            PlanGeometry.ContainsLoop(Inside(), BenchFootprint(center, yaw));

        internal static PlanPoint[] BenchFootprint(PlanPoint center, double yaw)
        {
            double angle = yaw * Math.PI / 180;
            var right = new PlanPoint(Math.Cos(angle), -Math.Sin(angle)) * (RoomState.BenchWidth / 2 + .02);
            var forward = new PlanPoint(Math.Sin(angle), Math.Cos(angle)) * (RoomState.BenchDepth / 2 + .02);
            return new[] { center - right - forward, center + right - forward,
                center + right + forward, center - right + forward };
        }

        public string Validate()
        {
            if (string.IsNullOrWhiteSpace(Id) || Id.Length > 40 || string.IsNullOrWhiteSpace(Name) ||
                Name.Length > 32 || !Enum.IsDefined(typeof(RoomShape), Shape) || !Center.IsValid || Interior == null)
                return "The room data is invalid.";
            if (Interior.Validate() is string error) return error;
            if (Shape == RoomShape.Square && Interior.Width != Interior.Depth) return "A square needs equal sides.";
            if (Shape == RoomShape.Drawn)
            {
                if (Profile == null || Profile.Count < 3 || Profile.Count > PlanGeometry.MaxCorners ||
                    Profile.Any(p => !p.IsValid)) return "The drawn room outline is invalid.";
                var bounds = new PlanBounds(Profile);
                if ((bounds.Min - new PlanPoint(-.5, -.5)).Length > PlanGeometry.Epsilon ||
                    (bounds.Max - new PlanPoint(.5, .5)).Length > PlanGeometry.Epsilon)
                    return "The drawn room spans are invalid.";
            }
            else if (Profile != null) return "The room template is invalid.";
            var inside = Inside();
            if (WallGaps.Any(gap => gap == null || !gap.IsValid(inside.Length))) return "The removed wall spans are invalid.";
            if (Surfaces != null && !Surfaces.IsValid(inside.Length)) return "Check the saved surface settings.";
            var reference = PlanGeometry.Offset(inside, -PlanGeometry.HalfWall);
            if (!PlanGeometry.ValidLoop(inside, .03) || PlanGeometry.Area(inside) < 0 ||
                !PlanGeometry.ValidLoop(reference) || !PlanGeometry.EdgesFollow(inside, reference))
                return "Check the corners and leave enough space between walls.";
            if (Interior.DoorOffset.HasValue && SouthFace(inside) < 0)
                return "This doorway needs a straight south wall.";
            if (Interior.HasBench && Shape is not (RoomShape.Square or RoomShape.Rectangle) &&
                !FitsBench(Center + new PlanPoint(Interior.BenchX, Interior.BenchZ), Interior.BenchYaw))
                return "The bench needs to stay within the room walls.";
            if (Furniture.Count + (Interior.HasBench ? 1 : 0) > MaxFurniture)
                return "This room has reached its furniture limit.";
            foreach (var item in Furniture)
            {
                if (item == null) return "The saved furniture is invalid.";
                if (item.Validate() is string failure) return failure;
                if (item.Id.StartsWith("legacy:bench:", StringComparison.Ordinal) &&
                    (item.Id != FurnitureItem.LegacyId(Id) || item.Asset != FurnitureAsset.Bench))
                    return "The legacy furniture identity is invalid.";
                if (item.Mount != null && !item.Mount.MatchesPose(item, this))
                    return $"{item.Asset.Name} needs a valid wall attachment.";
                if (FurnitureSupports.Validate(this, item) is string supportError) return supportError;
                if (item.Top > Interior.Height + PlanGeometry.Epsilon ||
                    !FurnitureOccupancyGeometry.ContainedBy(FurnitureOccupancyGeometry.Pose(item, Center), inside))
                    return $"{item.Asset.Name} needs to fit inside the room walls.";
            }
            var occupied = Furnishings.ToArray();
            for (int i = 0; i < occupied.Length; i++)
            for (int j = i + 1; j < occupied.Length; j++)
                if (FurnitureSupports.Intersects(occupied[i], occupied[j], Center))
                    return "Furniture cannot overlap.";
            return null;
        }

        public static bool TryDraw(string id, string name, IReadOnlyList<PlanPoint> points, double height,
            out PlanRoom room, out string error)
        {
            room = null;
            error = "Close the outline with at least three corners and no crossing walls.";
            if (!PlanGeometry.ValidLoop(points)) return false;
            var reference = PlanGeometry.Area(points) > 0 ? points.ToArray() : points.Reverse().ToArray();
            var inside = PlanGeometry.Offset(reference, PlanGeometry.HalfWall);
            error = "Wall thickness leaves too little space inside this outline.";
            if (!PlanGeometry.ValidLoop(inside, .03) || !PlanGeometry.EdgesFollow(reference, inside)) return false;
            var bounds = new PlanBounds(inside);
            var profile = inside.Select(p => new PlanPoint((p.X - bounds.Center.X) / bounds.Width,
                (p.Z - bounds.Center.Z) / bounds.Depth)).ToArray();
            var candidate = new PlanRoom(id, name, RoomShape.Drawn, bounds.Center,
                new RoomState(bounds.Width, bounds.Depth, height), profile);
            error = candidate.Validate();
            if (error != null) return false;
            room = candidate;
            return true;
        }
    }

    public readonly struct WallFace
    {
        public PlanRoom Room { get; }
        public int Edge { get; }
        public bool Forward { get; }
        internal WallFace(PlanRoom room, int edge, bool forward)
        {
            Room = room;
            Edge = edge;
            Forward = forward;
        }
    }

    public sealed class PlanWall
    {
        readonly List<WallFace> faces = new(2);
        readonly List<WallOpening> cuts = new();
        public IReadOnlyList<WallOpening> Cuts => cuts;
        public PlanPoint A { get; }
        public PlanPoint B { get; }
        public IReadOnlyList<WallFace> Faces => faces;
        public double Height => faces.Max(face => face.Room.Interior.Height);
        public bool Shared => faces.Count == 2;
        public bool Removed => faces.Count > 0 && faces.All(face => !face.Room.WallPresent(face.Edge, (A + B) * .5));
        public double Length => (B - A).Length;
        public PlanPoint Axis => (B - A) * (1 / Length);

        internal PlanWall(PlanPoint a, PlanPoint b) { A = a; B = b; }
        internal void AddFace(WallFace face) => faces.Add(face);

        internal void AddCut(WallOpening opening) => cuts.Add(opening);

        internal void AddLegacyCuts()
        {
            if (Removed) return;
            foreach (var face in faces)
            {
                var room = face.Room;
                if (room.Interior.DoorOffset is not double offset || face.Edge != room.SouthFace(room.Inside())) continue;
                var opening = PlanOpening.OnWall("legacy:" + room.Id, this, face, OpeningKind.Doorway,
                    offset, RoomState.DoorWidth, RoomState.DoorHeight);
                var cut = new WallOpening(opening, this, face, legacy: true);
                if (cut.Start < Length - PlanGeometry.Epsilon && cut.End > PlanGeometry.Epsilon) AddCut(cut);
            }
        }
    }

    public sealed class FloorPlan
    {
        public const int MaxRooms = 64, MaxOpenings = 128;
        [JsonProperty(Required = Required.Always)] public IReadOnlyList<PlanRoom> Rooms { get; }
        [JsonProperty] public IReadOnlyList<PlanOpening> Openings { get; }

        [JsonConstructor]
        public FloorPlan(IReadOnlyList<PlanRoom> rooms, IReadOnlyList<PlanOpening> openings = null)
        {
            Rooms = rooms == null ? null : Array.AsReadOnly(rooms.ToArray());
            Openings = Array.AsReadOnly(openings?.ToArray() ?? Array.Empty<PlanOpening>());
        }

        public bool ShouldSerializeOpenings() => Openings.Count > 0;

        public static FloorPlan FromMeasured(RoomState state) => new(new[] { PlanRoom.FromMeasured(state) });

        public FloorPlan Add(PlanRoom room) => new(Rooms.Append(room).ToArray(), Openings);
        public FloorPlan Edit(PlanRoom room) => new(Rooms.Select(item => item.Id == room.Id ? room : item).ToArray(), Openings);

        public FloorPlan WithoutWalls(IEnumerable<PlanWall> selected)
        {
            var walls = selected.Where(wall => wall != null && !wall.Removed).ToArray();
            var removedOpenings = walls.SelectMany(wall => wall.Cuts).Select(cut => cut.Opening.Id).ToHashSet();
            var rooms = Rooms.Select(room =>
            {
                var gaps = room.WallGaps.ToList();
                foreach (var wall in walls)
                foreach (var face in wall.Faces.Where(face => face.Room.Id == room.Id))
                {
                    var reference = room.Reference();
                    var a = reference[face.Edge];
                    var edge = reference[(face.Edge + 1) % reference.Length] - a;
                    double T(PlanPoint p) => Math.Clamp(PlanPoint.Dot(p - a, edge) / PlanPoint.Dot(edge, edge), 0, 1);
                    double start = T(wall.A), end = T(wall.B);
                    gaps.Add(new WallGap(face.Edge, Math.Min(start, end), Math.Max(start, end)));
                }
                var next = room.WithWallGaps(gaps);
                return removedOpenings.Contains("legacy:" + room.Id) ? next.Edit(next.Interior.WithDoor(null)) : next;
            }).ToArray();
            return new FloorPlan(rooms, Openings.Where(opening => !removedOpenings.Contains(opening.Id)).ToArray());
        }

        public FloorPlan WithFurniture(string roomId, FurnitureItem item)
        {
            var room = Rooms.First(current => current.Id == roomId);
            var current = room.Furnishings.FirstOrDefault(previous => previous.Id == item.Id);
            if (item.SameAs(current) || (current != null && current.Revision != item.Revision) ||
                (current?.Locked == true && !item.ToggleLock().SameAs(current))) return this;
            var next = FurnitureSupports.MoveTree(room, current, item);
            if (room.Furnishings.Any(locked => locked.Id != item.Id && locked.Locked &&
                !locked.SameAs(next.Furnishings.FirstOrDefault(other => other.Id == locked.Id))))
                return this;
            return Edit(next);
        }

        public FloorPlan WithoutFurniture(string roomId, string id)
        {
            var room = Rooms.First(current => current.Id == roomId);
            return room.Furnishings.Any(item => item.Id == id && !item.Locked)
                ? Edit(room.WithoutFurniture(id)) : this;
        }

        public FloorPlan WithOpening(PlanOpening opening)
        {
            var current = Openings.FirstOrDefault(item => item.Id == opening.Id);
            if (opening.SameAs(current)) return this;
            var legacy = Rooms.FirstOrDefault(room => room.Interior.DoorOffset.HasValue && opening.Id == "legacy:" + room.Id);
            if (legacy != null)
            {
                var original = Walls().SelectMany(wall => wall.Cuts).FirstOrDefault(cut => cut.Opening.Id == opening.Id);
                if (original != null && opening.SameAs(original.Opening)) return this;
                return Edit(legacy.Edit(legacy.Interior.WithDoor(null))).WithOpening(opening);
            }
            var next = current == null ? Openings.Append(opening) :
                Openings.Select(item => item.Id == opening.Id ? opening : item);
            return new FloorPlan(Rooms, next.ToArray());
        }

        public IReadOnlyList<PlanWall> Walls()
        {
            var loops = Rooms.Select(room => (room, points: room.Reference())).ToArray();
            var vertices = loops.SelectMany(item => item.points.Concat(item.room.WallGaps.SelectMany(gap =>
            {
                var a = item.points[gap.Edge];
                var edge = item.points[(gap.Edge + 1) % item.points.Length] - a;
                return new[] { a + edge * gap.Start, a + edge * gap.End };
            }))).ToArray();
            var walls = new List<PlanWall>();
            foreach (var (room, points) in loops)
            for (int i = 0; i < points.Length; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Length];
                var axis = (b - a) * (1 / (b - a).Length);
                var splits = vertices.Where(p => PlanGeometry.DistanceToSegment(p, a, b) < PlanGeometry.Epsilon)
                    .Select(p => Math.Clamp(PlanGeometry.Along(p, a, axis), 0, (b - a).Length)).OrderBy(t => t);
                double previous = 0;
                foreach (double split in splits)
                {
                    if (split - previous <= PlanGeometry.Epsilon) continue;
                    var start = a + axis * previous;
                    var end = a + axis * split;
                    var wall = walls.FirstOrDefault(w => (w.B - start).Length <= PlanGeometry.Epsilon &&
                        (w.A - end).Length <= PlanGeometry.Epsilon);
                    bool forward = wall == null;
                    if (forward)
                    {
                        wall = new PlanWall(start, end);
                        walls.Add(wall);
                    }
                    wall.AddFace(new WallFace(room, i, forward));
                    previous = split;
                }
            }
            foreach (var wall in walls) wall.AddLegacyCuts();
            foreach (var opening in Openings)
            {
                foreach (var wall in walls)
                {
                    if (wall.Removed) continue;
                    var face = wall.Faces.FirstOrDefault(f => f.Room.Id == opening.RoomId && f.Edge == opening.Edge);
                    if (face.Room == null || (opening.OtherRoomId != null &&
                        !wall.Faces.Any(f => f.Room.Id == opening.OtherRoomId && f.Edge == opening.OtherEdge))) continue;
                    var cut = new WallOpening(opening, wall, face);
                    double center = (cut.Start + cut.End) / 2;
                    if (center < -PlanGeometry.Epsilon || center > wall.Length + PlanGeometry.Epsilon) continue;
                    wall.AddCut(cut);
                    break;
                }
            }
            return walls;
        }

        public bool TryExteriorDraft(out RoomDraft draft, out string error)
        {
            draft = null;
            error = "Disconnected rooms cannot form one house outline. Connect them or duplicate all rooms.";
            var walls = Walls();
            if (Connected(Rooms[0].Id, walls).Count != Rooms.Count) return false;

            // Walls splits partial joins and pairs opposite room faces. The remaining
            // spans have the floor on their left, even across doors and wall gaps.
            var boundary = walls.Where(wall => !wall.Shared).ToList();
            error = "This floor has no single, simple exterior outline.";
            List<PlanPoint> exterior = null;
            while (boundary.Count > 0)
            {
                var loop = new List<PlanPoint>();
                var edge = boundary[0];
                do
                {
                    loop.Add(edge.A);
                    boundary.Remove(edge);
                    var end = edge.B;
                    if ((end - loop[0]).Length <= PlanGeometry.Epsilon) break;
                    edge = boundary.Find(wall => (wall.A - end).Length <= PlanGeometry.Epsilon);
                    if (edge == null) return false;
                } while (true);
                if (PlanGeometry.Area(loop) < 0) continue; // enclosed courtyard
                if (exterior != null) return false;
                exterior = loop;
            }
            if (exterior == null) return false;

            // Remove straight-through junctions without smoothing any recesses.
            int count = exterior.Count;
            var corners = exterior.Where((point, i) => PlanGeometry.DistanceToSegment(point,
                exterior[(i + count - 1) % count], exterior[(i + 1) % count]) > PlanGeometry.Epsilon).ToArray();
            if (corners.Length > PlanGeometry.MaxCorners)
            {
                error = $"The house outline exceeds {PlanGeometry.MaxCorners} corners.";
                return false;
            }
            var edges = Enumerable.Range(0, corners.Length).Select(i => new DraftEdge(i, (i + 1) % corners.Length)).ToArray();
            var candidate = new RoomDraft(Guid.NewGuid().ToString("N"), "Room", RoomShape.Drawn, corners, null, edges);
            if (!WallDrawing.TryRooms(candidate, Rooms[0].Interior.Height, out _, out error)) return false;
            draft = candidate;
            return true;
        }

        public HashSet<string> Connected(string roomId) => Connected(roomId, Walls());

        HashSet<string> Connected(string roomId, IReadOnlyList<PlanWall> walls)
        {
            var group = new HashSet<string>();
            if (!Rooms.Any(room => room.Id == roomId)) return group;
            group.Add(roomId);
            var sharedWalls = walls.Where(wall => wall.Shared).ToArray();
            int count;
            do
            {
                count = group.Count;
                foreach (var wall in sharedWalls)
                    if (wall.Faces.Any(face => group.Contains(face.Room.Id)))
                        foreach (var face in wall.Faces) group.Add(face.Room.Id);
            } while (count != group.Count);
            return group;
        }

        public FloorPlan Translate(ISet<string> group, PlanPoint offset) =>
            new(Rooms.Select(room => group.Contains(room.Id) ? room.Translate(offset) : room).ToArray(), Openings);

        public string Validate()
        {
            if (Rooms == null || Rooms.Count < 1 || Rooms.Count > MaxRooms)
                return $"A floor plan needs between 1 and {MaxRooms} rooms.";
            var ids = new HashSet<string>();
            foreach (var room in Rooms)
            {
                if (room == null || !ids.Add(room.Id)) return "The floor plan has invalid room identities.";
                if (room.Validate() is string error) return error;
            }
            var furnitureIds = new HashSet<string>();
            foreach (var room in Rooms)
            foreach (var item in room.Furnishings)
                if (!furnitureIds.Add(item.Id)) return "The furniture identities are invalid.";
            var outlines = Rooms.Select(room => room.Reference()).ToArray();
            for (int i = 0; i < outlines.Length; i++)
            for (int j = i + 1; j < outlines.Length; j++)
                if (PlanGeometry.Overlaps(outlines[i], outlines[j]))
                    return $"{Rooms[i].Name} overlaps {Rooms[j].Name}.";
            var openingIds = Rooms.Where(room => room.Interior.DoorOffset.HasValue)
                .Select(room => "legacy:" + room.Id).ToHashSet();
            if (Openings.Count > MaxOpenings) return "This floor plan has reached its opening limit.";
            foreach (var opening in Openings)
            {
                if (opening == null || !openingIds.Add(opening.Id)) return "The opening identities are invalid.";
                if (opening.CheckData() is string error) return error;
            }
            var walls = Walls();
            var cuts = walls.SelectMany(wall => wall.Cuts).ToArray();
            if (cuts.Count(cut => !cut.Legacy) != Openings.Count)
                return "The opening needs one continuous wall segment with its room faces joined.";
            foreach (var wall in walls)
            {
                double end = 0;
                foreach (var cut in wall.Cuts.OrderBy(opening => opening.Start))
                {
                    if (cut.Start < end + WallOpening.EndClearance - PlanGeometry.Epsilon ||
                        cut.End > wall.Length - WallOpening.EndClearance + PlanGeometry.Epsilon)
                        return end == 0 ? "Leave at least 10 cm between the opening and a wall corner or join."
                            : "Leave at least 10 cm between openings and their frames.";
                    if (!cut.Legacy && cut.CheckFit() is string error) return error;
                    end = cut.End;
                }
            }
            foreach (var room in Rooms)
            foreach (var item in room.Furniture.Where(item => item.Mount != null))
            {
                var occupied = FurnitureOccupancyGeometry.Pose(item, room.Center);
                foreach (var cut in cuts)
                {
                    if (!cut.Wall.Faces.Any(face => face.Room.Id == room.Id && face.Edge == item.Mount.Edge)) continue;
                    double depth = item.Depth + PlanGeometry.HalfWall + .05;
                    if (FurnitureOccupancyGeometry.IntersectsPrism(occupied,
                        cut.Band(cut.Start - WallOpening.FrameExtent, cut.End + WallOpening.FrameExtent, -depth, depth),
                        cut.Bottom, cut.Top + WallOpening.FrameTop))
                        return "Keep mounted furniture clear of opening frames.";
                }
            }
            foreach (var room in Rooms.Where(room => room.Surfaces != null))
            {
                if (TrimRun.ValidateProjection(room, walls) is string trimError) return trimError;
                var inside = room.Inside();
                for (int edge = 0; edge < inside.Length; edge++)
                {
                    var trim = room.Surfaces.Trim(edge);
                    foreach (var run in TrimRun.Along(room, edge, trim, walls))
                        if (room.Furnishings.Any(item => FurnitureOccupancyGeometry.IntersectsPrism(
                            FurnitureOccupancyGeometry.Pose(item, room.Center), run.Strip(trim.Projection), 0, trim.Height)))
                            return "Keep floor furniture clear of the trim projection.";
                }
            }
            return ValidateMotion(cuts);
        }

        string ValidateMotion(WallOpening[] cuts)
        {
            var motions = cuts.Where(cut => cut.Slides || cut.Swing)
                .Select(cut => (cut, sweeps: cut.Motion().ToArray())).ToArray();
            var benches = Rooms.Where(room => room.Interior.HasBench).Select(room =>
                FurnitureOccupancyGeometry.Pose(room.Furnishings.First(item => item.Id == FurnitureItem.LegacyId(room.Id)), room.Center)).ToArray();
            var furniture = Rooms.SelectMany(room => room.Furniture.Select(item =>
                (item, pose: FurnitureOccupancyGeometry.Pose(item, room.Center)))).ToArray();
            for (int i = 0; i < motions.Length; i++)
            {
                var (cut, sweeps) = motions[i];
                if (cut.Slides && cut.Wall.Cuts.Any(other => other != cut &&
                    Overlap(cut.TravelStart, cut.TravelEnd, other.Start - WallOpening.FrameExtent, other.End + WallOpening.FrameExtent) &&
                    Overlap(cut.Bottom, cut.Top, other.Bottom, other.Top + WallOpening.FrameTop)))
                    return cut.Pocket ? "The pocket crosses another opening." : "The sliding panel crosses another opening.";
                if (!cut.Pocket && !cut.Wall.Shared && cut.Side < 0 &&
                    sweeps.Any(sweep => Rooms.Where(room => room.Id != cut.Anchor.Room.Id)
                        .Any(room => Intersects(sweep, PlanGeometry.Offset(room.Reference(), -PlanGeometry.HalfWall)))))
                    return "The door's swing or travel crosses a nearby room.";
                if (!cut.Pocket && sweeps.Any(sweep => benches.Any(bench =>
                    FurnitureOccupancyGeometry.IntersectsPrism(bench, sweep, cut.Bottom, cut.Top))))
                    return "Keep the bench clear of the door's swing or travel.";
                if (!cut.Pocket && furniture.Any(entry => sweeps.Any(sweep =>
                    FurnitureOccupancyGeometry.IntersectsPrism(entry.pose, sweep, cut.Bottom, cut.Top))))
                    return "Keep furniture clear of the door's swing or travel.";
                for (int j = i + 1; j < motions.Length; j++)
                    if (Overlap(cut.Bottom, cut.Top, motions[j].cut.Bottom, motions[j].cut.Top) &&
                        sweeps.Any(sweep => motions[j].sweeps.Any(other => Intersects(sweep, other))))
                        return "Door swing or travel areas overlap.";
            }
            return null;
        }

        internal static bool Overlap(double start, double end, double otherStart, double otherEnd) =>
            Math.Max(start, otherStart) < Math.Min(end, otherEnd) - PlanGeometry.Epsilon;

        internal static bool Intersects(PlanPoint[] first, PlanPoint[] second)
        {
            var a = new PlanBounds(first);
            var b = new PlanBounds(second);
            return Overlap(a.Min.X, a.Max.X, b.Min.X, b.Max.X) && Overlap(a.Min.Z, a.Max.Z, b.Min.Z, b.Max.Z) &&
                PlanGeometry.Overlaps(first, second);
        }
    }
}
