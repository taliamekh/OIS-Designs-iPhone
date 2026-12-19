using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Rooms
{
    // Solves edits against immutable model snapshots. No history, renderer or catalogue
    // state is changed; callers commit the returned instance through WithFurniture.
    public static class FurnitureConstraints
    {
        const int SearchSteps = 36;
        readonly struct Segment
        {
            public readonly PlanPoint A, B;
            public readonly double MinX, MaxX, MinZ, MaxZ;
            public Segment(PlanPoint a, PlanPoint b)
            {
                (A, B) = (a, b);
                MinX = Math.Min(a.X, b.X); MaxX = Math.Max(a.X, b.X);
                MinZ = Math.Min(a.Z, b.Z); MaxZ = Math.Max(a.Z, b.Z);
            }
        }

        // Only insertion may change scale automatically. A placed identity always
        // keeps its dimensions unless its explicit resize request is constrained.
        public static bool TryAutoFitNew(FloorPlan plan, string roomId, FurnitureItem requested,
            out FurnitureItem fitted, out double scale)
        {
            fitted = null;
            scale = 1;
            var room = plan?.Rooms?.FirstOrDefault(value => value.Id == roomId);
            if (room == null || requested?.Asset == null || requested.Validate() != null ||
                plan.Rooms.Any(value => value.Furnishings.Any(item => item.Id == requested.Id))) return false;
            // Capacity fitting removes unrelated occupants, so ordinary crowding
            // never makes a newly inserted object smaller. Real placement then
            // uses the complete original plan at this one room-derived scale.
            var ancestors = new HashSet<string>();
            string supportId = requested.Support?.ItemId;
            while (supportId != null && ancestors.Add(supportId))
                supportId = room.Furnishings.FirstOrDefault(item => item.Id == supportId)?.Support?.ItemId;
            var capacityRoom = new PlanRoom(room.Id, room.Name, room.Shape, room.Center,
                room.Interior.HasBench ? room.Interior.WithoutBench() : room.Interior, room.Profile,
                room.Furnishings.Where(item => ancestors.Contains(item.Id)).ToArray(), room.Surfaces, room.WallGaps);
            var capacity = plan.Edit(capacityRoom);
            if (TryNearest(capacity, capacityRoom, requested, out _))
                return TryNearest(plan, room, requested, out fitted);
            double minimum = Math.Max(FurnitureSize.MinimumDimension / requested.Width,
                Math.Max(FurnitureSize.MinimumDimension / requested.Depth, FurnitureSize.MinimumDimension / requested.Height));
            if (minimum > 1 || !TryNearest(capacity, capacityRoom, Scale(requested, minimum), out _)) return false;
            double low = minimum, high = 1;
            // A uniformly shrinking footprint can retain its geometric centre, so
            // feasibility is monotone. Each trial solves translation afresh, rather
            // than accepting the first pose in a sampled placement grid.
            for (int step = 0; step < SearchSteps; step++)
            {
                double middle = (low + high) * .5;
                if (TryNearest(capacity, capacityRoom, Scale(requested, middle), out _)) low = middle;
                else high = middle;
            }
            scale = low;
            return TryNearest(plan, room, Scale(requested, low), out fitted);
        }

        public static FurnitureItem Constrain(FloorPlan plan, string roomId, FurnitureItem lastValid, FurnitureItem requested)
        {
            var room = plan?.Rooms?.FirstOrDefault(value => value.Id == roomId);
            if (room == null || lastValid?.Asset == null || requested?.Asset == null || lastValid.Locked ||
                requested.Id != lastValid.Id || requested.Revision != lastValid.Revision || requested.Validate() != null)
                return lastValid;
            if (lastValid.Mount != null || requested.Mount != null)
                return ConstrainMounted(plan,room,lastValid,requested);
            if (TryNearest(plan, room, requested, out var candidate, lastValid)) return candidate;
            // A failed support-plane acquisition must not become an interpolated
            // floating/floor pose while the pointer is over an occupied shelf.
            if (lastValid.Support?.ItemId != requested.Support?.ItemId ||
                lastValid.Support?.SurfaceIndex != requested.Support?.SurfaceIndex ||
                Math.Abs(lastValid.Elevation - requested.Elevation) > PlanGeometry.Epsilon &&
                (lastValid.Support != null || requested.Support != null)) return lastValid;
            // If the requested angle/size cannot fit anywhere, stop at the first
            // feasible boundary on this edit, retaining all support descendants.
            double low = 0, high = 1;
            var result = lastValid;
            for (int step = 0; step < SearchSteps; step++)
            {
                double amount = (low + high) * .5;
                var trial = Interpolate(room, lastValid, requested, amount);
                if (trial != null && Valid(plan, room, trial)) { low = amount; result = trial; }
                else high = amount;
            }
            return result;
        }

        static FurnitureItem ConstrainMounted(FloorPlan plan,PlanRoom room,FurnitureItem before,FurnitureItem requested)
        {
            if (before.Mount == null || requested.Mount == null || before.Mount.Edge != requested.Mount.Edge)
                return Valid(plan,room,requested) ? requested : before;
            var fromRoom=plan.WithFurniture(room.Id,before).Rooms.First(value=>value.Id==room.Id);
            var nextRoom=plan.WithFurniture(room.Id,requested).Rooms.First(value=>value.Id==room.Id);
            if (!requested.SameAs(nextRoom.Furnishings.FirstOrDefault(item=>item.Id==requested.Id))) return before;
            double limit=1;
            bool translation=Math.Abs(before.Width-requested.Width)+Math.Abs(before.Depth-requested.Depth)+Math.Abs(before.Height-requested.Height)<1e-10;
            if (translation)
            {
                var previous=fromRoom.Furnishings.ToDictionary(item=>item.Id);
                var moving=nextRoom.Furnishings.Where(item=>!item.SameAs(previous.GetValueOrDefault(item.Id))).ToArray();
                var ids=moving.Select(item=>item.Id).ToHashSet();
                var walls=plan.Walls();
                foreach (var item in moving)
                {
                    if (!previous.TryGetValue(item.Id,out var start)) return before;
                    var pose=FurnitureOccupancyGeometry.Pose(start,room.Center);
                    var shift=item.Center-start.Center;
                    var delta=new GeometryPoint3(shift.X,item.Elevation-start.Elevation,shift.Z);
                    foreach (var other in fromRoom.Furnishings.Where(other=>!ids.Contains(other.Id)))
                        limit=Math.Min(limit,FurnitureSweep.Limit(pose,delta,FurnitureOccupancyGeometry.Pose(other,room.Center)));
                    foreach (var cut in walls.SelectMany(wall=>wall.Cuts))
                    {
                        if (start.Mount != null && cut.Wall.Faces.Any(face=>face.Room.Id==room.Id && face.Edge==start.Mount.Edge))
                        {
                            double depth=start.Depth+PlanGeometry.HalfWall+.05;
                            limit=Math.Min(limit,FurnitureSweep.Limit(pose,delta,
                                cut.Band(cut.Start-WallOpening.FrameExtent,cut.End+WallOpening.FrameExtent,-depth,depth),
                                cut.Bottom,cut.Top+WallOpening.FrameTop));
                        }
                        if (!cut.Pocket)
                            foreach (var sweep in cut.Motion()) limit=Math.Min(limit,FurnitureSweep.Limit(pose,delta,sweep,cut.Bottom,cut.Top));
                    }
                    if (room.Surfaces != null)
                        for (int edge=0;edge<room.Inside().Length;edge++)
                        {
                            var trim=room.Surfaces.Trim(edge);
                            foreach (var run in TrimRun.Along(room,edge,trim,walls))
                                limit=Math.Min(limit,FurnitureSweep.Limit(pose,delta,run.Strip(trim.Projection),0,trim.Height));
                        }
                    foreach (var gap in room.WallGaps.Where(gap=>gap.Edge==before.Mount.Edge))
                    {
                        var reference=room.Reference(); var a=reference[gap.Edge];
                        var edge=reference[(gap.Edge+1)%reference.Length]-a;
                        var normal=edge.Left*(Math.Max(before.Depth,.1)/edge.Length);
                        var low=a+edge*gap.Start; var high=a+edge*gap.End;
                        limit=Math.Min(limit,FurnitureSweep.Limit(pose,delta,new[] {low-normal,high-normal,high+normal,low+normal},0,room.Interior.Height));
                    }
                }
            }
            // Only the requested local path is considered. Placement's global
            // nearest-space search is deliberately unavailable to existing mounts.
            var candidate=Interpolate(room,before,requested,limit);
            if (candidate != null && Valid(plan,room,candidate)) return candidate;
            double lowAmount=0,highAmount=limit;
            var result=before;
            for (int step=0;step<SearchSteps;step++)
            {
                double amount=(lowAmount+highAmount)*.5;
                var trial=Interpolate(room,before,requested,amount);
                if (trial != null && Valid(plan,room,trial)) {lowAmount=amount;result=trial;} else highAmount=amount;
            }
            return result;
        }

        static FurnitureItem Scale(FurnitureItem item, double scale) => item.WithSize(
            new FurnitureSize(item.Width * scale, item.Depth * scale, item.Height * scale));

        static FurnitureItem Interpolate(PlanRoom room, FurnitureItem before, FurnitureItem after, double amount)
        {
            double angle = (after.Yaw - before.Yaw + 540) % 360 - 180;
            var item = before.Pose(before.Center + (after.Center - before.Center) * amount, before.Yaw + angle * amount)
                .WithSize(new FurnitureSize(before.Width + (after.Width - before.Width) * amount,
                    before.Depth + (after.Depth - before.Depth) * amount, before.Height + (after.Height - before.Height) * amount));
            if (before.Mount != null)
                return FurnitureMount.OnFace(item, room, before.Mount.Edge,
                    before.Mount.Offset + ((after.Mount?.Offset ?? before.Mount.Offset) - before.Mount.Offset) * amount,
                    before.Elevation + (after.Elevation - before.Elevation) * amount);
            // A supported item remains on its actual plane, not an interpolated
            // height in mid-air. Changing planes is accepted only as a valid pose.
            return before.Support != null ? item : item.AtHeight(before.BottomHeight + (after.BottomHeight - before.BottomHeight) * amount);
        }

        static bool TryNearest(FloorPlan plan, PlanRoom room, FurnitureItem requested, out FurnitureItem result, FurnitureItem seed = null)
        {
            result = null;
            if (requested.Asset.Entry?.WallMounted == true)
                return TryWall(plan, room, requested, out result);
            if (Valid(plan, room, requested)) { result = requested; return true; }
            if (requested.Top > room.Interior.Height + PlanGeometry.Epsilon) return false;
            var proposed = plan.WithFurniture(room.Id, requested).Rooms.First(value => value.Id == room.Id);
            var before = room.Furnishings.ToDictionary(item => item.Id);
            var moving = proposed.Furnishings.Where(item => !before.TryGetValue(item.Id, out var old) || !old.SameAs(item)).ToArray();
            if (!moving.Any(item => item.Id == requested.Id)) return false;
            var movingIds = moving.Select(item => item.Id).ToHashSet();
            var contacts = new List<Segment>();
            var walls = plan.Walls();
            foreach (var item in moving)
            {
                var footprint = item.Footprint(room.Center);
                AddContacts(room.Inside(), footprint);
                if (item.Support != null && !movingIds.Contains(item.Support.ItemId))
                {
                    var support = room.Furnishings.FirstOrDefault(value => value.Id == item.Support.ItemId);
                    if (support == null || item.Support.SurfaceIndex >= FurnitureSupports.Surfaces(support).Count) return false;
                    AddContacts(FurnitureSupports.SurfaceFootprint(support, room.Center, item.Support.SurfaceIndex), footprint);
                }
                foreach (var other in room.Furnishings.Where(value => !movingIds.Contains(value.Id)))
                foreach (var solid in BroadContactBoxes(item, room.Center))
                foreach (var obstruction in BroadContactBoxes(other, room.Center))
                    if (FloorPlan.Overlap(solid.bottom, solid.top, obstruction.bottom, obstruction.top))
                        AddContacts(obstruction.polygon, solid.polygon);
                foreach (var cut in walls.SelectMany(wall => wall.Cuts).Where(cut => !cut.Pocket &&
                    FloorPlan.Overlap(item.Elevation, item.Top, cut.Bottom, cut.Top)))
                    foreach (var sweep in cut.Motion()) AddContacts(sweep, footprint);
                if (room.Surfaces != null)
                {
                    for (int edge = 0; edge < room.Inside().Length; edge++)
                    {
                        var trim = room.Surfaces.Trim(edge);
                        if (item.Elevation >= trim.Height - PlanGeometry.Epsilon) continue;
                        foreach (var run in TrimRun.Along(room, edge, trim, walls)) AddContacts(run.Strip(trim.Projection), footprint);
                    }
                }
            }
            // Configuration-space boundary segments include edge/vertex contacts
            // in both directions. Their intersections expose narrow and concave
            // feasible regions that a clamped bounding box or a grid misses.
            var points = new List<PlanPoint>();
            foreach (var segment in contacts)
            {
                points.Add(segment.A); points.Add(segment.B);
                points.Add(Closest(default, segment));
            }
            FurnitureItem best = null;
            double bestSquare = double.PositiveInfinity;
            // Last-valid centre is only an upper bound: use the requested yaw,
            // dimensions and support there, and validate the entire transaction.
            // It must never replace a closer valid boundary/intersection result.
            if (seed != null)
            {
                var atSeed = requested.Pose(seed.Center, requested.Yaw);
                if (Valid(plan, room, atSeed))
                { best = atSeed; var shift = seed.Center - requested.Center; bestSquare = PlanPoint.Dot(shift, shift); }
            }
            foreach (var shift in points.Distinct().OrderBy(point => PlanPoint.Dot(point, point)))
            {
                double square = PlanPoint.Dot(shift, shift);
                if (square >= bestSquare) break;
                var candidate = requested.Pose(requested.Center + shift, requested.Yaw);
                if (!Valid(plan, room, candidate)) continue;
                best = candidate; bestSquare = square;
                break;
            }
            // Any intersection that improves the upper bound must lie on two
            // segments whose individual closest points are inside that bound.
            // The intersection of their AABBs supplies a second conservative
            // lower bound. Thus ordinary wall drags avoid the quadratic lane,
            // while narrow/concave regions still receive the complete search.
            var active = contacts.Where(segment => {
                var point = Closest(default, segment); return PlanPoint.Dot(point, point) < bestSquare;
            }).ToArray();
            var intersections = new List<PlanPoint>();
            for (int i = 0; i < active.Length; i++)
            for (int j = i + 1; j < active.Length; j++)
                if (CouldImprove(active[i], active[j], bestSquare) && Intersection(active[i], active[j], out var point) &&
                    PlanPoint.Dot(point, point) < bestSquare) intersections.Add(point);
            foreach (var shift in intersections.Distinct().OrderBy(point => PlanPoint.Dot(point, point)))
            {
                var candidate = requested.Pose(requested.Center + shift, requested.Yaw);
                if (!Valid(plan, room, candidate)) continue;
                result = candidate;
                return true;
            }
            result = best;
            return best != null;

            void AddContacts(IReadOnlyList<PlanPoint> boundary, IReadOnlyList<PlanPoint> footprint)
            {
                for (int i = 0; i < boundary.Count; i++)
                for (int j = 0; j < footprint.Count; j++)
                {
                    contacts.Add(new Segment(boundary[i] - footprint[j], boundary[(i + 1) % boundary.Count] - footprint[j]));
                    contacts.Add(new Segment(boundary[i] - footprint[j], boundary[i] - footprint[(j + 1) % footprint.Count]));
                }
            }
        }

        static bool TryWall(FloorPlan plan, PlanRoom room, FurnitureItem requested, out FurnitureItem result)
        {
            result = null;
            int edge = requested.Mount?.Edge ?? -1;
            if (edge < 0 || edge >= room.Inside().Length) return false;
            var inside = room.Inside();
            var a = inside[edge];
            var vector = inside[(edge + 1) % inside.Length] - a;
            var axis = vector * (1 / vector.Length);
            double low = .025 + requested.MaxX, high = vector.Length - .025 + requested.MinX;
            double elevation = requested.Elevation;
            if (low > high || requested.Height > room.Interior.Height + PlanGeometry.Epsilon) return false;
            var offsets = new List<double> { Math.Clamp(requested.Mount.Offset, low, high), low, high };
            // Wall gaps, opening frames, and neighbouring objects define all
            // horizontal limits. Their endpoints are tried nearest to the request.
            foreach (var gap in room.WallGaps.Where(gap => gap.Edge == edge))
            {
                var reference = room.Reference();
                var start = reference[edge];
                var span = reference[(edge + 1) % reference.Length] - start;
                AddSpan(PlanGeometry.Along(start + span * gap.Start, a, axis), PlanGeometry.Along(start + span * gap.End, a, axis));
            }
            foreach (var cut in plan.Walls().SelectMany(wall => wall.Cuts).Where(cut =>
                cut.Wall.Faces.Any(face => face.Room.Id == room.Id && face.Edge == edge) &&
                FloorPlan.Overlap(elevation, elevation + requested.Height, cut.Bottom, cut.Top + WallOpening.FrameTop)))
            {
                double x = PlanGeometry.Along(cut.Point(cut.Start - WallOpening.FrameExtent), a, axis);
                double y = PlanGeometry.Along(cut.Point(cut.End + WallOpening.FrameExtent), a, axis);
                AddSpan(Math.Min(x, y), Math.Max(x, y));
            }
            foreach (var other in room.Furnishings.Where(item => item.Id != requested.Id &&
                FloorPlan.Overlap(elevation, elevation + requested.Height, item.Elevation, item.Top)))
            {
                var projection = other.Footprint(room.Center).Select(point => PlanGeometry.Along(point, a, axis)).ToArray();
                AddSpan(projection.Min(), projection.Max());
            }
            foreach (double offset in offsets.Where(value => value >= low && value <= high).OrderBy(value => Math.Abs(value - requested.Mount.Offset)))
            {
                var candidate = FurnitureMount.OnFace(requested, room, edge, offset, elevation);
                if (candidate == null || !Valid(plan, room, candidate)) continue;
                result = candidate;
                return true;
            }
            return false;

            void AddSpan(double start, double end)
            { offsets.Add(start + requested.MinX); offsets.Add(end + requested.MaxX); }
        }

        static bool Valid(FloorPlan plan, PlanRoom room, FurnitureItem item)
        {
            if (item == null || item.Validate() != null || item.Top > room.Interior.Height + PlanGeometry.Epsilon ||
                !FurnitureOccupancyGeometry.ContainedBy(FurnitureOccupancyGeometry.Pose(item, room.Center), room.Inside())) return false;
            var next = plan.WithFurniture(room.Id, item);
            var actual = next.Rooms.First(value => value.Id == room.Id).Furnishings.FirstOrDefault(value => value.Id == item.Id);
            return item.SameAs(actual) && next.Validate() == null;
        }

        // These bounds only propose nearby configuration-space contacts. A pose
        // is accepted exclusively by the shared tight physical narrow phase.
        static IEnumerable<(PlanPoint[] polygon, double bottom, double top)> BroadContactBoxes(FurnitureItem item, PlanPoint origin)
        {
            var pose = FurnitureOccupancyGeometry.Pose(item, origin);
            yield return (pose.Footprint(pose.Geometry.Bounds), pose.Bounds.Bottom, pose.Bounds.Top);
        }

        static PlanPoint Closest(PlanPoint point, Segment segment)
        {
            var delta = segment.B - segment.A;
            double square = PlanPoint.Dot(delta, delta);
            return square < 1e-20 ? segment.A : segment.A + delta * Math.Clamp(PlanPoint.Dot(point - segment.A, delta) / square, 0, 1);
        }

        static bool CouldImprove(Segment first, Segment second, double square)
        {
            double lowX = Math.Max(first.MinX, second.MinX), highX = Math.Min(first.MaxX, second.MaxX);
            double lowZ = Math.Max(first.MinZ, second.MinZ), highZ = Math.Min(first.MaxZ, second.MaxZ);
            if (lowX > highX || lowZ > highZ) return false;
            double x = Math.Clamp(0, lowX, highX), z = Math.Clamp(0, lowZ, highZ);
            return x * x + z * z < square;
        }

        static bool Intersection(Segment first, Segment second, out PlanPoint point)
        {
            point = default;
            var a = first.B - first.A; var b = second.B - second.A;
            double denominator = PlanPoint.Cross(a, b);
            if (Math.Abs(denominator) < 1e-12) return false;
            var delta = second.A - first.A;
            double t = PlanPoint.Cross(delta, b) / denominator, u = PlanPoint.Cross(delta, a) / denominator;
            if (t < -1e-10 || t > 1 + 1e-10 || u < -1e-10 || u > 1 + 1e-10) return false;
            point = first.A + a * Math.Clamp(t, 0, 1);
            return true;
        }
    }
}
