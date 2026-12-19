using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Ois.Rooms.Scanning
{
    public sealed class ScanImportResult
    {
        public MeasuredLevel Level { get; }
        public ScanProcessedRoom Geometry { get; }
        public IReadOnlyDictionary<string, ScanWallMap> Walls => Geometry.Walls;
        public IReadOnlyDictionary<string, ScanCornerMap> Corners => Geometry.Corners;
        public IReadOnlyDictionary<string, string> Furniture { get; }
        public IReadOnlyDictionary<string, string> Openings { get; }
        public string ProvenanceJson { get; }
        public string CaptureId { get; }
        public string SessionId { get; }
        public int Generation { get; }
        public long Sequence { get; }
        public double Timestamp { get; }

        internal ScanImportResult(MeasuredLevel level, ScanProcessedRoom geometry,
            Dictionary<string, string> furniture, Dictionary<string, string> openings)
        {
            Level = level;
            Geometry = geometry;
            Furniture = new ReadOnlyDictionary<string, string>(furniture);
            Openings = new ReadOnlyDictionary<string, string>(openings);
            var source = geometry.Capture;
            CaptureId = source.CaptureId;
            SessionId = source.SessionId;
            Generation = source.Generation;
            Sequence = source.Sequence;
            Timestamp = source.Timestamp;
            // Freeze the source and maps alongside the result, independent of later caller mutations.
            ProvenanceJson = ScanCaptureJson.WriteProvenance(new
            {
                normalizationVersion = 2,
                referenceWallId = geometry.ReferenceWallId,
                gridRotationRadians = geometry.GridRotationRadians,
                capture = source,
                levelId = level.Id,
                roomId = geometry.RoomId,
                points = geometry.Points,
                lengths = geometry.Lengths,
                height = geometry.Height,
                area = geometry.Area,
                interiorAnglesDegrees = geometry.InteriorAnglesDegrees,
                walls = Walls,
                corners = Corners,
                furniture = Furniture,
                openings = Openings
            });
        }
    }

    public static class ScanImporter
    {
        public static bool TryImportJson(string json, out ScanImportResult result, out string error)
        {
            result = null;
            return ScanCaptureJson.TryRead(json, out var capture, out error) && TryImport(capture, out result, out error);
        }

        public static bool TryImport(ScanCapture capture, out ScanImportResult result, out string error)
        {
            result = null;
            if (!ScanGeometry.TryProcess(capture, out var geometry, out error)) return false;
            if (!geometry.Accepted)
                return ScanGeometry.Fail("Review and accept the scan before importing an editable room.", out error);
            var source = geometry.Capture;
            var inside = geometry.Points;
            var bounds = new PlanBounds(inside);
            var profile = inside.Select(p => new PlanPoint((p.X - bounds.Center.X) / bounds.Width,
                (p.Z - bounds.Center.Z) / bounds.Depth)).ToArray();
            // The source is an interior face boundary. TryDraw would inset it a second time.
            var state = new RoomState(bounds.Width, bounds.Depth, geometry.Height,
                finish: source.FloorFinish ?? FloorFinish.WhiteOak);
            var room = new PlanRoom(geometry.RoomId, source.RoomName ?? "Scanned room", RoomShape.Drawn,
                bounds.Center, state, profile);
            if (room.Validate() is string outlineError) return ScanGeometry.Fail(outlineError, out error);
            if (!Surfaces(source, geometry, out var surfaces, out error) ||
                !Gaps(source, geometry, room, out var gaps, out error)) return false;
            room = new PlanRoom(room.Id, room.Name, room.Shape, room.Center, room.Interior, room.Profile,
                surfaces: surfaces, wallGaps: gaps);
            if (!Furnishings(source, geometry, room, out var furnishings, out var furnitureIds, out error)) return false;
            room = new PlanRoom(room.Id, room.Name, room.Shape, room.Center, room.Interior, room.Profile,
                furnishings, surfaces, gaps);
            if (!Openings(source, geometry, out var openings, out var openingIds, out error)) return false;
            var plan = new FloorPlan(new[] { room }, openings);
            var level = new MeasuredLevel(ScanGeometry.StableId(source.SessionId, "level", source.RoomId ?? "room"),
                "Scanned level", 0, default, plan,
                "scan:v1:" + ScanGeometry.StableId(source.SessionId, "capture", source.CaptureId));
            if (level.Validate() is string validation) return ScanGeometry.Fail(validation, out error);
            result = new ScanImportResult(level, geometry, furnitureIds, openingIds);
            error = null;
            return true;
        }

        static bool Surfaces(ScanCapture source, ScanProcessedRoom geometry, out RoomSurfaces surfaces, out string error)
        {
            surfaces = null;
            error = null;
            var finishes = source.WallFinishes ?? Array.Empty<ScanWallFinish>();
            if (finishes.Length > geometry.Points.Count) return ScanGeometry.Fail("Too many scan wall finishes.", out error);
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var finish in finishes)
            {
                if (finish == null || !ScanGeometry.Id(finish.WallId) || !used.Add(finish.WallId) ||
                    !geometry.Walls.TryGetValue(finish.WallId, out var map) || finish.Coating == null)
                    return ScanGeometry.Fail("Each wall finish needs one existing source wall.", out error);
                surfaces = (surfaces ?? RoomSurfaces.Default).WithWall(map.Edge, finish.Coating);
                if (finish.Trim != null) surfaces = surfaces.WithTrim(map.Edge, finish.Trim);
            }
            return true;
        }

        static bool Gaps(ScanCapture source, ScanProcessedRoom geometry, PlanRoom room,
            out WallGap[] gaps, out string error)
        {
            gaps = null;
            error = null;
            var spans = source.RemovedSpans ?? Array.Empty<ScanRemovedSpan>();
            if (spans.Length > PlanGeometry.MaxCorners * 8)
                return ScanGeometry.Fail("Too many removed scan wall spans.", out error);
            var reference = room.Reference();
            var result = new List<WallGap>();
            foreach (var span in spans)
            {
                if (span == null || !ScanGeometry.Id(span.WallId) || !geometry.Walls.TryGetValue(span.WallId, out var map) ||
                    !double.IsFinite(span.Start) || !double.IsFinite(span.End) ||
                    span.Start < 0 || span.End > 1 || span.End - span.Start <= 1e-7)
                    return ScanGeometry.Fail("A removed wall span needs an existing wall and increasing fractions from 0 to 1.", out error);
                double start = map.Reversed ? 1 - span.End : span.Start;
                double end = map.Reversed ? 1 - span.Start : span.End;
                var a = geometry.Points[map.Edge];
                var edge = geometry.Points[(map.Edge + 1) % geometry.Points.Count] - a;
                var refA = reference[map.Edge];
                var refEdge = reference[(map.Edge + 1) % reference.Length] - refA;
                double Project(double t) => Math.Clamp(PlanPoint.Dot(a + edge * t - refA, refEdge) /
                    PlanPoint.Dot(refEdge, refEdge), 0, 1);
                result.Add(new WallGap(map.Edge, start == 0 ? 0 : Project(start), end == 1 ? 1 : Project(end)));
            }
            gaps = result.ToArray();
            return true;
        }

        static bool Openings(ScanCapture source, ScanProcessedRoom geometry,
            out PlanOpening[] openings, out Dictionary<string, string> ids, out string error)
        {
            openings = null;
            ids = new Dictionary<string, string>(StringComparer.Ordinal);
            error = null;
            var rows = source.Openings ?? Array.Empty<ScanOpening>();
            if (rows.Length > FloorPlan.MaxOpenings) return ScanGeometry.Fail("Too many scan openings.", out error);
            var result = new List<PlanOpening>();
            foreach (var opening in rows)
            {
                if (opening == null || !ScanGeometry.Id(opening.Id) || ids.ContainsKey(opening.Id) ||
                    !ScanGeometry.Id(opening.WallId) || !geometry.Walls.TryGetValue(opening.WallId, out var map) ||
                    !double.IsFinite(opening.Offset) || !double.IsFinite(opening.Width) ||
                    opening.Offset < 0 || opening.Offset + opening.Width > map.Length + PlanGeometry.Epsilon)
                    return ScanGeometry.Fail("Each opening needs a unique source ID and a supported span on an existing source wall.", out error);
                string id = ScanGeometry.StableId(source.SessionId, "opening", opening.Id);
                ids.Add(opening.Id, id);
                var item = new PlanOpening(id, geometry.RoomId, map.Edge, null, 0, opening.Kind,
                    map.Reversed ? map.Length - opening.Offset - opening.Width : opening.Offset,
                    opening.Width, opening.Height, opening.Sill,
                    map.Reversed ? !opening.AtStart : opening.AtStart, opening.IntoRoom);
                if (item.CheckData() is string validation) return ScanGeometry.Fail(validation, out error);
                result.Add(item);
            }
            openings = result.ToArray();
            return true;
        }

        static bool Furnishings(ScanCapture source, ScanProcessedRoom geometry, PlanRoom room,
            out FurnitureItem[] items, out Dictionary<string, string> ids, out string error)
        {
            items = null;
            ids = new Dictionary<string, string>(StringComparer.Ordinal);
            error = null;
            var rows = source.Furniture ?? Array.Empty<ScanFurniture>();
            if (rows.Length > PlanRoom.MaxFurniture) return ScanGeometry.Fail("Too many scan furniture suggestions.", out error);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (row == null || !ScanGeometry.Id(row.Id) || !seen.Add(row.Id) ||
                    !ScanGeometry.Position(row.Center) || Math.Abs(row.Center.Y - source.Origin.Y) > ScanGeometry.FloorTolerance ||
                    !double.IsFinite(row.HeadingRadians) || !double.IsFinite(row.BottomHeight) || row.BottomHeight < 0 ||
                    !new FurnitureSize(row.Width, row.Depth, row.Height).IsValid())
                    return ScanGeometry.Fail("Furniture suggestions need distinct IDs, finite floor-frame poses and supported dimensions.", out error);
                if (row.Accepted) ids.Add(row.Id, ScanGeometry.StableId(source.SessionId, "furniture", row.Id));
            }
            var result = new List<FurnitureItem>();
            foreach (var row in rows.Where(row => row.Accepted))
            {
                if (FurnitureAsset.Find(row.CatalogueRevision) == null)
                    return ScanGeometry.Fail("Choose an installed catalogue revision for each accepted furniture suggestion.", out error);
                FurnitureMount mount = null;
                if (row.Mount != null)
                {
                    var attachment = row.Mount;
                    if (!ScanGeometry.Id(attachment.WallId) || !geometry.Walls.TryGetValue(attachment.WallId, out var map) ||
                        !double.IsFinite(attachment.Offset) || attachment.Offset < 0 || attachment.Offset > map.Length ||
                        !double.IsFinite(attachment.Elevation) || attachment.Elevation < 0)
                        return ScanGeometry.Fail("The furniture wall attachment is invalid.", out error);
                    mount = new FurnitureMount(map.Edge, map.Reversed ? map.Length - attachment.Offset : attachment.Offset,
                        attachment.Elevation);
                }
                FurnitureSupport support = null;
                if (row.Support != null)
                {
                    if (!ScanGeometry.Id(row.Support.ItemId) || !ids.TryGetValue(row.Support.ItemId, out string parent))
                        return ScanGeometry.Fail("Accept the source support furniture before its supported item.", out error);
                    support = new FurnitureSupport(parent, row.Support.SurfaceIndex, row.Support.Elevation);
                }
                var center = ScanGeometry.Rotate(ScanGeometry.ToUnity(row.Center, source.Origin), geometry.GridRotationRadians);
                // Unity yaw increases clockwise in the plan's X/Z plane.
                double yaw = (ScanGeometry.ToUnityYaw(row.HeadingRadians) - geometry.GridRotationRadians * 180 / Math.PI + 360) % 360;
                var item = new FurnitureItem(ids[row.Id], row.CatalogueRevision,
                    center - room.Center, yaw, row.Locked, row.SlotColours, mount,
                    new FurnitureSize(row.Width, row.Depth, row.Height), support, row.BottomHeight);
                if (item.Validate() is string validation) return ScanGeometry.Fail(validation, out error);
                result.Add(item);
            }
            items = result.ToArray();
            return true;
        }
    }
}
