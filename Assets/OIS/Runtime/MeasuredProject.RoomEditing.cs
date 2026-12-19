using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        internal bool PreviewPreset(RoomDraft draft, PlanRoom edited)
        {
            if (draft != Draft || draft == null || draft.Corners.Count != 0) return false;
            if (IsOpen && !DesigningLevel) edited = PlaceBeside(edited);
            // An asymmetric preset persists as a custom profile. Empty drawing
            // corners retain the preset route when resuming the draft.
            return CorrectDraft(draft, new RoomDraft(draft.Id, draft.Name, edited.Shape, draft.Corners, edited));
        }

        /// <summary>Apply the room's visible name and clear interior spans as one undoable edit.</summary>
        public bool EditRoom(string name, double width, double depth, double height) =>
            Editable && Draft == null && ApplyRoomEdit(name, State.Resize(width, depth, height));

        public IReadOnlyList<string> AffectedConnectedRoomNames(double width, double depth)
        {
            if (!IsOpen) return Array.Empty<string>();
            var group = Floor.Connected(activeRoom);
            var rooms = Floor.Rooms.Where(room => group.Contains(room.Id)).ToArray();
            if (!TryConnectedBoundaryMap(rooms, width, depth, out var map, out _, out _))
                return new[] { ActiveRoom.Name };
            return rooms.Where(room => room.Id == activeRoom || room.Reference().Any(p => (map(p) - p).Length > PlanGeometry.Epsilon))
                .Select(room => room.Name).ToArray();
        }

        /// <summary>Correct a room's spans by moving its east/north shared boundaries.
        /// Adjacent outlines reshape up to the nearest fixed coordinate; other floors
        /// and furniture world poses are unchanged.</summary>
        public bool ResizeConnectedLayout(double width, double depth, double height, string name = null)
        {
            if (!Editable || Draft != null) return false;
            name = (name ?? ActiveRoom.Name).Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 32 || name.Any(char.IsControl))
                return Report("Enter a room name between 1 and 32 characters.");
            var next = State.Resize(width, depth, height);
            if (new RoomState(width, depth, height).Validate() is string measurementError) return Report(measurementError);
            if (width == State.Width && depth == State.Depth) return ApplyRoomEdit(name, next);
            var group = Floor.Connected(activeRoom);
            var connectedRooms = Floor.Rooms.Where(room => group.Contains(room.Id)).ToArray();
            if (!TryConnectedBoundaryMap(connectedRooms, width, depth, out var map, out var crosses, out var mapError))
                return Report(mapError);
            var changed = new Dictionary<string, PlanRoom>();
            foreach (var original in connectedRooms)
            {
                var state = original.Id == activeRoom ? next : original.Interior;
                var reference = original.Reference();
                if (crosses(reference))
                    return Report($"{original.Name} has an angled wall crossing the moved boundary. Keep that span or change ceiling height only.");
                var outline = reference.Select(map).ToArray();
                if (original.Id != activeRoom && outline.Zip(reference, (a, b) => (a - b).Length)
                    .All(distance => distance < PlanGeometry.Epsilon)) continue;
                // Legacy doorways also retain their real opening width while their
                // centre follows the same plan transform as all explicit openings.
                if (original.Interior.DoorOffset.HasValue)
                {
                    var oldInside = original.Inside();
                    var newInside = PlanGeometry.Offset(outline, PlanGeometry.HalfWall);
                    int south = original.SouthFace(oldInside);
                    if (south >= 0)
                    {
                        var middle = oldInside[south] + new PlanPoint(original.Interior.DoorOffset.Value + RoomState.DoorWidth / 2, 0);
                        double offset = map(middle).X - newInside[south].X - RoomState.DoorWidth / 2;
                        state = state.WithDoor(offset);
                    }
                }
                if (!original.TryEditOutline(outline, state, out var updated, out var error, preserveDoorPosition: false))
                    return Report($"{original.Name}: {error}");
                if (original.Id == activeRoom) updated = updated.WithName(name);
                changed.Add(original.Id, updated);
            }
            var cuts = Walls.SelectMany(wall => wall.Cuts).Where(cut => !cut.Legacy)
                .ToDictionary(cut => cut.Opening.Id);
            var openings = Floor.Openings.Select(opening =>
            {
                if (!changed.TryGetValue(opening.RoomId, out var room)) return opening;
                var inside = room.Inside();
                var axis = inside[(opening.Edge + 1) % inside.Length] - inside[opening.Edge];
                axis *= 1 / axis.Length;
                var cut = cuts[opening.Id];
                var middle = map(cut.Point((cut.Start + cut.End) / 2));
                return opening.WithOffset(PlanGeometry.Along(middle, inside[opening.Edge], axis) - opening.Width / 2);
            }).ToArray();
            var candidate = new FloorPlan(Floor.Rooms.Select(room => changed.GetValueOrDefault(room.Id) ?? room).ToArray(), openings);
            var walls = candidate.Walls();
            if (Walls.Where(wall => wall.Shared && wall.Faces.Any(face => group.Contains(face.Room.Id)))
                .Any(wall => !KeepsSharedSegment(wall, walls, map)))
                return Report("The correction would separate joined walls. Use a smaller correction or change ceiling height only.");
            if (!history.Apply(candidate, out var failure)) return Report(failure);
            Publish(true);
            return true;
        }

        bool TryConnectedBoundaryMap(PlanRoom[] rooms, double width, double depth,
            out Func<PlanPoint, PlanPoint> map, out Func<PlanPoint[], bool> crosses, out string error)
        {
            map = null;
            crosses = null;
            error = "These angled walls cannot reach those exact inside spans. Use a smaller correction or change ceiling height only.";
            var selected = ActiveRoom.Reference();
            bool orthogonal = TryOrthogonalBasis(rooms, out var right);
            bool framed = orthogonal && Math.Abs(right.Z) > 1e-8;
            if (!framed) right = new PlanPoint(1, 0);
            var forward = right.Left;
            var origin = framed ? ActiveRoom.Center : default;
            PlanPoint Local(PlanPoint point) => new(PlanPoint.Dot(point - origin, right), PlanPoint.Dot(point - origin, forward));
            PlanPoint World(PlanPoint point) => origin + right * point.X + forward * point.Z;
            var bounds = new PlanBounds(selected.Select(Local));
            // Grow only the last band of a stepped outline. Intermediate returns
            // (such as both sides of a T's stem) keep their spacing.
            double LastReturn(Func<PlanPoint, double> axis, double max, double min) =>
                !orthogonal ? min : selected.Select(Local).Select(axis)
                    .Where(value => value < max - PlanGeometry.Epsilon).DefaultIfEmpty(min).Max();
            double xStart = LastReturn(p => p.X, bounds.Max.X, bounds.Min.X);
            double zStart = LastReturn(p => p.Z, bounds.Max.Z, bounds.Min.Z);
            var points = rooms.SelectMany(room => room.Reference()).Select(Local).ToArray();
            double xAnchor = points.Where(p => p.X > bounds.Max.X + PlanGeometry.Epsilon)
                .Select(p => p.X).DefaultIfEmpty(double.PositiveInfinity).Min();
            double zAnchor = points.Where(p => p.Z > bounds.Max.Z + PlanGeometry.Epsilon)
                .Select(p => p.Z).DefaultIfEmpty(double.PositiveInfinity).Min();
            bool changeWidth = width != State.Width, changeDepth = depth != State.Depth;
            double sx = framed || !changeWidth ? 1 : (bounds.Width + width - State.Width) / bounds.Width;
            double sz = framed || !changeDepth ? 1 : (bounds.Depth + depth - State.Depth) / bounds.Depth;
            PlanPoint MapAt(PlanPoint point, double xScale, double zScale)
            {
                var p = Local(point);
                return World(new PlanPoint(LocalBoundaryCoordinate(p.X, xStart, bounds.Max.X, xAnchor,
                        1 + (xScale - 1) * bounds.Width / (bounds.Max.X - xStart)),
                    LocalBoundaryCoordinate(p.Z, zStart, bounds.Max.Z, zAnchor,
                        1 + (zScale - 1) * bounds.Depth / (bounds.Max.Z - zStart))));
            }
            PlanBounds InsideBounds(double xScale, double zScale) =>
                new(PlanGeometry.Offset(selected.Select(p => MapAt(p, xScale, zScale)).ToArray(), PlanGeometry.HalfWall));
            bool solved = false;
            for (int attempt = 0; attempt < 16; attempt++)
            {
                var actual = InsideBounds(sx, sz);
                double dx = width - actual.Width, dz = depth - actual.Depth;
                if ((framed || changeWidth ? Math.Abs(dx) < 1e-7 : true) &&
                    (framed || changeDepth ? Math.Abs(dz) < 1e-7 : true))
                {
                    if (!framed && ((!changeWidth && Math.Abs(dx) > .0001) || (!changeDepth && Math.Abs(dz) > .0001)))
                    {
                        error = "This correction would change the unedited span by more than 0.1 mm. Use a smaller correction or enter both spans.";
                        return false;
                    }
                    solved = true;
                    break;
                }
                if (framed)
                {
                    // Solve world clear AABB spans, while the deformation itself stays
                    // in the unchanged common wall frame. This is a coordinate change,
                    // never a deskew or a change to the source's wall directions.
                    const double step = 1e-5;
                    var x = InsideBounds(sx + step, sz);
                    var z = InsideBounds(sx, sz + step);
                    double a = (x.Width - actual.Width) / step, b = (z.Width - actual.Width) / step;
                    double c = (x.Depth - actual.Depth) / step, d = (z.Depth - actual.Depth) / step;
                    double determinant = a * d - b * c;
                    if (Math.Abs(determinant) < 1e-10) return false;
                    sx += (dx * d - b * dz) / determinant;
                    sz += (a * dz - c * dx) / determinant;
                }
                else
                {
                    // Mixed oblique outlines keep an unrequested world axis fixed;
                    // their sub-display inset coupling remains bounded to 0.1 mm.
                    if (changeWidth) sx += dx / bounds.Width;
                    if (changeDepth) sz += dz / bounds.Depth;
                }
                if (!(sx > 0 && sz > 0)) return false;
            }
            if (!solved) return false;
            if (bounds.Min.X + bounds.Width * sx <= xStart + PlanGeometry.Epsilon ||
                bounds.Min.Z + bounds.Depth * sz <= zStart + PlanGeometry.Epsilon ||
                bounds.Min.X + bounds.Width * sx >= xAnchor - PlanGeometry.Epsilon ||
                bounds.Min.Z + bounds.Depth * sz >= zAnchor - PlanGeometry.Epsilon)
            {
                error = "That correction would collapse an adjoining room. Use a smaller width or depth, or edit the adjacent room first.";
                return false;
            }
            map = point => MapAt(point, sx, sz);
            crosses = outline => CrossesBoundaryBreak(outline.Select(Local).ToArray(), bounds, xAnchor, zAnchor, sx, sz);
            error = null;
            return true;
        }

        static bool TryOrthogonalBasis(IEnumerable<PlanRoom> rooms, out PlanPoint right)
        {
            var loops = rooms.Select(room => room.Reference()).ToArray();
            var edges = loops.SelectMany(loop => loop.Select((p, i) => loop[(i + 1) % loop.Length] - p)).ToArray();
            var longest = edges.OrderByDescending(edge => edge.Length).First();
            double angle = Math.Atan2(longest.Z, longest.X);
            angle -= Math.Round(angle / (Math.PI / 2)) * (Math.PI / 2);
            var axis = new PlanPoint(Math.Cos(angle), Math.Sin(angle));
            right = axis;
            return edges.All(edge => Math.Min(Math.Abs(PlanPoint.Cross(edge, axis)), Math.Abs(PlanPoint.Dot(edge, axis))) / edge.Length <= 1e-6);
        }

        static double LocalBoundaryCoordinate(double value, double min, double max, double anchor, double scale)
        {
            if (Math.Abs(scale - 1) < 1e-12 || value <= min) return value;
            double moved = min + (max - min) * scale;
            if (value <= max) return min + (value - min) * scale;
            if (double.IsPositiveInfinity(anchor)) return value + moved - max;
            if (value >= anchor) return value;
            return moved + (value - max) * (anchor - moved) / (anchor - max);
        }

        static bool CrossesBoundaryBreak(PlanPoint[] points, PlanBounds bounds, double xAnchor, double zAnchor,
            double sx, double sz)
        {
            for (int i = 0; i < points.Length; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Length];
                if (Math.Abs(a.X - b.X) < PlanGeometry.Epsilon || Math.Abs(a.Z - b.Z) < PlanGeometry.Epsilon) continue;
                bool Straddles(double first, double second, double value) =>
                    value > Math.Min(first, second) + PlanGeometry.Epsilon && value < Math.Max(first, second) - PlanGeometry.Epsilon;
                if (Math.Abs(sx - 1) > 1e-12 && new[] { bounds.Min.X, bounds.Max.X, xAnchor }.Any(v => Straddles(a.X, b.X, v))) return true;
                if (Math.Abs(sz - 1) > 1e-12 && new[] { bounds.Min.Z, bounds.Max.Z, zAnchor }.Any(v => Straddles(a.Z, b.Z, v))) return true;
            }
            return false;
        }

        public bool RenameRoom(string name)
        {
            if (!Editable || Draft != null) return false;
            return ApplyRoomEdit(name, State);
        }

        bool ApplyRoomEdit(string name, RoomState next)
        {
            if (!Editable || Draft != null || next == null) return false;
            name = name?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 32 || name.Any(char.IsControl))
                return Report("Enter a room name between 1 and 32 characters.");
            if (name == ActiveRoom.Name && State.SameAs(next))
            {
                Status = "No changes";
                Notify();
                return true;
            }
            // Check the measurement bounds independently of furniture. Its final fit is
            // checked after rebasing it into the resized room's coordinate system.
            if (new RoomState(next.Width, next.Depth, next.Height).Validate() is string boundsError)
                return Report(boundsError);
            bool resized = State.Width != next.Width || State.Depth != next.Depth;
            var updated = ActiveRoom.Edit(next);
            var joins = Walls.Where(wall => wall.Shared && wall.Faces.Any(face => face.Room.Id == activeRoom)).ToArray();
            if (resized && joins.Length > 0)
            {
                var group = Floor.Connected(activeRoom);
                if (TryOrthogonalBasis(Floor.Rooms.Where(room => group.Contains(room.Id)), out var right) && Math.Abs(right.Z) > 1e-8)
                    return Report("Use Resize connected layout to preserve the wall directions in this rotated shared layout.");
            }
            bool stepped = SteppedOutline(ActiveRoom);
            if (resized && (joins.Length > 0 || stepped) &&
                !TryResizeRoom(ActiveRoom, next, joins, stepped, out updated, out var resizeError))
                return Report(resizeError);
            updated = updated.WithName(name);
            var openings = resized ? RebaseOpenings(updated) : Floor.Openings;
            var candidate = new FloorPlan(Floor.Rooms.Select(room => room.Id == activeRoom ? updated : room).ToArray(), openings);
            if (resized && joins.Any(wall => !KeepsSharedSegment(wall, candidate.Walls())))
                return Report("These measurements would shorten or move a shared wall. Enable Resize connected layout to adjust adjoining rooms, or keep that span.");
            if (!history.Apply(candidate, out var error)) return Report(error);
            Publish(resized);
            return true;
        }

        static bool SteppedOutline(PlanRoom room) => room.Inside().Length > 4 &&
            TryOrthogonalBasis(new[] { room }, out var axis) && Math.Abs(axis.Z) <= 1e-8;

        static bool TryResizeRoom(PlanRoom original, RoomState next, PlanWall[] joins, bool stepped,
            out PlanRoom room, out string error)
        {
            room = null;
            error = null;
            var before = original.Reference();
            var bounds = new PlanBounds(before);
            var xPins = new List<double>();
            var zPins = new List<double>();
            var shared = joins.SelectMany(wall => new[] { wall.A, wall.B }).ToArray();
            foreach (var wall in joins)
            {
                bool vertical = Math.Abs(wall.A.X - wall.B.X) < PlanGeometry.Epsilon;
                bool horizontal = Math.Abs(wall.A.Z - wall.B.Z) < PlanGeometry.Epsilon;
                if (vertical) xPins.Add(wall.A.X);
                else if (horizontal) zPins.Add(wall.A.Z);
                else
                {
                    // An angled join stays fixed throughout its extent.
                    xPins.AddRange(new[] { wall.A.X, wall.B.X });
                    zPins.AddRange(new[] { wall.A.Z, wall.B.Z });
                }
            }
            double outerWidth = bounds.Width + next.Width - original.Interior.Width;
            double outerDepth = bounds.Depth + next.Depth - original.Interior.Depth;
            // The inset of angled outlines changes with their edge angles. Solve for
            // the requested *inside* bounds, rather than presenting wall-centre spans.
            for (int attempt = 0; attempt < 16; attempt++)
            {
                if (!TryAxisMap(before.Select(p => p.X).ToArray(), shared.Select(p => p.X).ToArray(), xPins,
                        outerWidth, "Width", out var x, out error) ||
                    !TryAxisMap(before.Select(p => p.Z).ToArray(), shared.Select(p => p.Z).ToArray(), zPins,
                        outerDepth, "Depth", out var z, out error)) return false;
                // Move only the outer runs. A symmetric change to overall width
                // extends both arms without moving the inside corners of a T.
                double Coordinate(double old, double mapped, double min, double max) =>
                    stepped && old > min + PlanGeometry.Epsilon && old < max - PlanGeometry.Epsilon ? old : mapped;
                var outline = before.Select((p, i) => new PlanPoint(
                    Coordinate(p.X, x[i], bounds.Min.X, bounds.Max.X),
                    Coordinate(p.Z, z[i], bounds.Min.Z, bounds.Max.Z))).ToArray();
                if (!PlanGeometry.ValidLoop(outline) || PlanGeometry.Area(outline) <= 0 ||
                    !PlanGeometry.EdgesFollow(before, outline))
                {
                    error = "These measurements collapse or cross the outline. Use a larger span or edit ceiling height only.";
                    return false;
                }
                var inside = PlanGeometry.Offset(outline, PlanGeometry.HalfWall);
                var actual = new PlanBounds(inside);
                double dx = next.Width - actual.Width, dz = next.Depth - actual.Depth;
                if (Math.Abs(dx) < 1e-7 && Math.Abs(dz) < 1e-7)
                    return original.TryEditOutline(outline, next, out room, out error);
                outerWidth += dx;
                outerDepth += dz;
            }
            error = "The angled shared walls prevent these exact spans. Keep the current spans or change ceiling height only.";
            return false;
        }

        static bool TryAxisMap(double[] values, double[] shared, List<double> pins, double span, string label,
            out double[] mapped, out string error)
        {
            mapped = null;
            error = $"{label} is constrained by shared walls. Enable Resize connected layout to adjust adjoining rooms, or keep this span.";
            double min = values.Min(), max = values.Max();
            if (Math.Abs(span - (max - min)) < 1e-9)
            {
                mapped = values;
                return true;
            }
            double sharedMin = shared.Length == 0 ? (min + max) / 2 : shared.Min();
            double sharedMax = shared.Length == 0 ? sharedMin : shared.Max();
            if (span < sharedMax - sharedMin - PlanGeometry.Epsilon || span <= 0) return false;
            span = Math.Max(span, sharedMax - sharedMin);
            if (pins.Count == 0)
            {
                double start = Math.Clamp((min + max - span) / 2, sharedMax - span, sharedMin);
                mapped = values.Select(value => start + (value - min) * span / (max - min)).ToArray();
                return true;
            }
            double low = pins.Min(), high = pins.Max();
            double left = low - min, right = max - high;
            double free = span - (high - low);
            double leftNeeded = Math.Max(0, low - sharedMin), rightNeeded = Math.Max(0, sharedMax - high);
            if (left + right < PlanGeometry.Epsilon || free < leftNeeded + rightNeeded - PlanGeometry.Epsilon || free <= 0)
                return false;
            double newLeft = Math.Clamp(free * left / (left + right), leftNeeded, Math.Max(leftNeeded, free - rightNeeded));
            // A side with no original vertices cannot acquire an extra exterior band.
            if (left < PlanGeometry.Epsilon) newLeft = 0;
            if (right < PlanGeometry.Epsilon) newLeft = free;
            if (newLeft < leftNeeded - PlanGeometry.Epsilon || free - newLeft < rightNeeded - PlanGeometry.Epsilon) return false;
            mapped = values.Select(value => value < low ? low - (low - value) * newLeft / left :
                value > high ? high + (value - high) * (free - newLeft) / right : value).ToArray();
            return true;
        }

        IReadOnlyList<PlanOpening> RebaseOpenings(PlanRoom updated)
        {
            var before = ActiveRoom.Inside();
            var after = updated.Inside();
            return Floor.Openings.Select(opening =>
            {
                if (opening.RoomId != activeRoom) return opening;
                int edge = opening.Edge;
                var oldAxis = before[(edge + 1) % before.Length] - before[edge];
                oldAxis *= 1 / oldAxis.Length;
                var newAxis = after[(edge + 1) % after.Length] - after[edge];
                newAxis *= 1 / newAxis.Length;
                // Keep the opening's world location on a wall that stays in place.
                // On a wall being moved the same authored corner offset follows it.
                if ((oldAxis - newAxis).Length > PlanGeometry.Epsilon ||
                    Math.Abs(PlanPoint.Cross(before[edge] - after[edge], newAxis)) > PlanGeometry.Epsilon) return opening;
                double offset = opening.Offset + PlanGeometry.Along(before[edge], after[edge], newAxis);
                return Math.Abs(offset - opening.Offset) < PlanGeometry.Epsilon ? opening : opening.WithOffset(offset);
            }).ToArray();
        }

        static bool KeepsSharedSegment(PlanWall original, IReadOnlyList<PlanWall> walls, Func<PlanPoint, PlanPoint> map = null)
        {
            var a = map == null ? original.A : map(original.A);
            var b = map == null ? original.B : map(original.B);
            double length = (b - a).Length;
            var axis = (b - a) * (1 / length);
            var ids = original.Faces.Select(face => (face.Room.Id, face.Edge)).ToArray();
            var intervals = walls.Where(wall => wall.Shared && ids.All(id =>
                    wall.Faces.Any(face => face.Room.Id == id.Id && face.Edge == id.Edge)) &&
                Math.Abs(PlanPoint.Cross(wall.A - a, axis)) < PlanGeometry.Epsilon &&
                Math.Abs(PlanPoint.Cross(wall.B - a, axis)) < PlanGeometry.Epsilon)
                .Select(wall => (a: PlanGeometry.Along(wall.A, a, axis), b: PlanGeometry.Along(wall.B, a, axis)))
                .Select(span => (low: Math.Min(span.a, span.b), high: Math.Max(span.a, span.b)))
                .OrderBy(span => span.low);
            double end = 0;
            foreach (var span in intervals)
            {
                if (span.high < end) continue;
                if (span.low > end + PlanGeometry.Epsilon) return false;
                end = Math.Max(end, span.high);
                if (end >= length - PlanGeometry.Epsilon) return true;
            }
            return false;
        }
    }
}
