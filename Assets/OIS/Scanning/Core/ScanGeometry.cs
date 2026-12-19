using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Ois.Rooms.Scanning
{
    public sealed class ScanWallMap
    {
        public string SourceId { get; }
        public string RoomId { get; }
        public int Edge { get; }
        public bool Reversed { get; }
        public double Length { get; }
        public string SourceStartCornerId { get; }
        public string SourceEndCornerId { get; }

        internal ScanWallMap(ScanWall wall, string roomId, int edge, bool reversed, double length)
        {
            SourceId = wall.Id;
            RoomId = roomId;
            Edge = edge;
            Reversed = reversed;
            Length = length;
            SourceStartCornerId = wall.StartCornerId;
            SourceEndCornerId = wall.EndCornerId;
        }
    }

    public sealed class ScanCornerMap
    {
        public string SourceId { get; }
        public string RoomId { get; }
        public int Corner { get; }
        internal ScanCornerMap(string sourceId, string roomId, int corner) =>
            (SourceId, RoomId, Corner) = (sourceId, roomId, corner);
    }

    public sealed class ScanProcessedRoom
    {
        internal ScanCapture Capture { get; }
        public string RoomId { get; }
        public IReadOnlyList<PlanPoint> Points { get; }
        public IReadOnlyList<double> Lengths { get; }
        public IReadOnlyList<double> InteriorAnglesDegrees { get; }
        public IReadOnlyDictionary<string, ScanWallMap> Walls { get; }
        public IReadOnlyDictionary<string, ScanCornerMap> Corners { get; }
        public double Height { get; }
        public double Area { get; }
        public string ReferenceWallId { get; }
        public double GridRotationRadians { get; }
        public bool Reviewed => Capture.Reviewed != null;
        public bool Accepted => Capture.Reviewed?.Accepted == true;

        internal ScanProcessedRoom(ScanCapture capture, string roomId, PlanPoint[] points,
            double[] angles, Dictionary<string, ScanWallMap> walls, Dictionary<string, ScanCornerMap> corners,
            string referenceWallId, double gridRotationRadians)
        {
            Capture = capture;
            ReferenceWallId = referenceWallId;
            GridRotationRadians = gridRotationRadians;
            RoomId = roomId;
            Points = Array.AsReadOnly(points);
            Height = (capture.Reviewed ?? capture.Raw).Height;
            Area = PlanGeometry.Area(points);
            Lengths = Array.AsReadOnly(Enumerable.Range(0, points.Length)
                .Select(i => (points[(i + 1) % points.Length] - points[i]).Length).ToArray());
            InteriorAnglesDegrees = Array.AsReadOnly(angles);
            Walls = new ReadOnlyDictionary<string, ScanWallMap>(walls);
            Corners = new ReadOnlyDictionary<string, ScanCornerMap>(corners);
        }
    }

    public static class ScanGeometry
    {
        // Numerical closure tolerance only. This does not express AR measurement accuracy.
        public const double LengthTolerance = .00001;
        public const double FloorTolerance = .05;

        public static bool TryProcess(ScanCapture capture, out ScanProcessedRoom room, out string error)
        {
            room = null;
            if (!ScanCaptureJson.TrySnapshot(capture, out var source, out error)) return false;
            if (!Header(source, out error) || !Outline(source.Raw, source.Origin, out error)) return false;
            var selected = (ScanOutline)source.Reviewed ?? source.Raw;
            if (source.Reviewed != null)
            {
                if (source.Reviewed.Method is not ("manual" or "capture-review"))
                    return Fail("Choose a supported scan review method.", out error);
                if (!Outline(selected, source.Origin, out error) || !SameTopology(source.Raw, selected, out error)) return false;
            }
            var points = selected.Corners.Select(corner => ToUnity(corner, source.Origin)).ToArray();
            var outgoing = selected.Walls.ToDictionary(wall => wall.StartCornerId, StringComparer.Ordinal);
            string anchorId = selected.Corners.Select(c => c.Id).OrderBy(id => id, StringComparer.Ordinal).First();
            int anchor = Array.FindIndex(selected.Corners, c => c.Id == anchorId);
            var walked = new PlanPoint[points.Length];
            walked[anchor] = points[anchor];
            var cursor = points[anchor];
            bool constrained = selected.Walls.Any(wall => wall.MeasuredLength.HasValue);
            if (constrained)
            {
                // Preserve the supplied edge directions. Never bucket headings or spread a closure error.
                for (int step = 0; step < points.Length; step++)
                {
                    int i = (anchor + step) % points.Length;
                    int next = (i + 1) % points.Length;
                    var vector = points[next] - points[i];
                    double length = outgoing[selected.Corners[i].Id].MeasuredLength ?? vector.Length;
                    cursor += vector * (length / vector.Length);
                    if (next != anchor) walked[next] = cursor;
                }
                if ((cursor - walked[anchor]).Length > LengthTolerance)
                    return Fail("The entered wall lengths do not close with these wall directions. Correct the measurements or reviewed corners.", out error);
                points = walked;
                for (int i = 0; i < points.Length; i++)
                    if (outgoing[selected.Corners[i].Id].MeasuredLength is double entered &&
                        Math.Abs((points[(i + 1) % points.Length] - points[i]).Length - entered) > LengthTolerance)
                        return Fail("The entered length disagrees with the wall endpoints.", out error);
            }
            if (!SupportedLoop(points, out error)) return false;

            var order = Enumerable.Range(0, points.Length).ToList();
            if (PlanGeometry.Area(points) < 0) order.Reverse();
            int first = order.FindIndex(i => selected.Corners[i].Id == anchorId);
            order = order.Skip(first).Concat(order.Take(first)).ToList();
            var normalized = order.Select(i => points[i]).ToArray();
            var walls = new Dictionary<string, ScanWallMap>(StringComparer.Ordinal);
            var corners = new Dictionary<string, ScanCornerMap>(StringComparer.Ordinal);
            string roomId = StableId(source.SessionId, "room", source.RoomId ?? "room");
            for (int edge = 0; edge < order.Count; edge++)
            {
                string start = selected.Corners[order[edge]].Id;
                string end = selected.Corners[order[(edge + 1) % order.Count]].Id;
                bool forward = outgoing[start].EndCornerId == end;
                var wall = forward ? outgoing[start] : outgoing[end];
                walls.Add(wall.Id, new ScanWallMap(wall, roomId, edge, !forward,
                    (normalized[(edge + 1) % normalized.Length] - normalized[edge]).Length));
                corners.Add(start, new ScanCornerMap(start, roomId, edge));
            }
            // Select after solving lengths. Treat numerical ties consistently across winding and array order.
            double longest = walls.Values.Max(w => w.Length);
            var reference = walls.Values.Where(w => longest - w.Length <= LengthTolerance)
                .OrderBy(w => w.SourceId, StringComparer.Ordinal).First();
            var direction = normalized[(reference.Edge + 1) % normalized.Length] - normalized[reference.Edge];
            // Rotate about the rebased origin to the nearest axis, preferring X at 45 degrees.
            // A vertical reference uses its perpendicular as the horizontal basis.
            if (Math.Abs(direction.Z) > Math.Abs(direction.X) + 1e-12) direction = direction.Left;
            if (direction.X < 0) direction *= -1;
            double rotation = Math.Atan2(-direction.Z, direction.X);
            for (int i = 0; i < normalized.Length; i++)
                normalized[i] = Rotate(normalized[i], rotation);
            if (!SupportedLoop(normalized, out error)) return false;
            var angles = Angles(normalized);
            if (Math.Abs(angles.Sum() - (normalized.Length - 2) * 180) > .0001)
                return Fail("The scan corner angles are invalid.", out error);
            room = new ScanProcessedRoom(source, roomId, normalized, angles, walls, corners, reference.SourceId, rotation);
            error = null;
            return true;
        }

        public static PlanPoint ToUnity(ScanPosition point, ScanPosition origin) =>
            new(point.X - origin.X, -(point.Z - origin.Z));

        internal static PlanPoint Rotate(PlanPoint point, double radians) =>
            point * Math.Cos(radians) + point.Left * Math.Sin(radians);

        public static double ToUnityYaw(double sourceHeadingRadians)
        {
            var reflectedWidth = new PlanPoint(Math.Cos(sourceHeadingRadians), -Math.Sin(sourceHeadingRadians));
            return (Math.Atan2(-reflectedWidth.Z, reflectedWidth.X) * 180 / Math.PI + 360) % 360;
        }

        internal static bool Id(string value) => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 128 && !value.Any(char.IsControl);

        internal static string StableId(string session, string kind, string source)
        {
            // Length prefixes prevent ambiguous identities when source strings contain separators.
            string input = $"{session.Length}:{session}{kind.Length}:{kind}{source.Length}:{source}";
            using var hash = SHA256.Create();
            return "scan-" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(input)), 0, 16)
                .Replace("-", "").ToLowerInvariant();
        }

        internal static bool Fail(string message, out string error) { error = message; return false; }

        static bool Header(ScanCapture capture, out string error)
        {
            error = null;
            if (capture.SchemaVersion != ScanCapture.CurrentVersion || !Id(capture.CaptureId) || !Id(capture.SessionId) ||
                !Id(capture.SourceRevision) || capture.Generation < 0 || capture.Sequence < 0 ||
                !double.IsFinite(capture.Timestamp) || capture.Timestamp < 0)
                return Fail("The scan identity, version or timestamp is invalid.", out error);
            if (capture.Units != "m" || capture.CoordinateSystem != "arkit-gravity-right-handed" ||
                capture.BoundaryKind != "clear-interior" || capture.ScaleStatus is not ("unverified" or "reference-measured"))
                return Fail("The scan needs metre units, ARKit coordinates, clear interior corners and an explicit scale status.", out error);
            if (!Position(capture.Origin) || capture.RoomId != null && !Id(capture.RoomId) ||
                capture.RoomName != null && (string.IsNullOrWhiteSpace(capture.RoomName) ||
                    capture.RoomName.Length > 32 || capture.RoomName.Any(char.IsControl)))
                return Fail("The scan origin or room name is invalid.", out error);
            return true;
        }

        internal static bool Position(ScanPosition point) => point != null &&
            Math.Abs(point.X) <= 10000 && Math.Abs(point.Y) <= 10000 && Math.Abs(point.Z) <= 10000;

        static bool Outline(ScanOutline outline, ScanPosition origin, out string error)
        {
            error = null;
            if (outline?.Corners == null || outline.Walls == null || outline.Corners.Length is < 3 or > PlanGeometry.MaxCorners ||
                outline.Walls.Length != outline.Corners.Length ||
                !(outline.Height >= RoomState.MinimumHeight && outline.Height <= RoomState.MaximumHeight))
                return Fail("The scan needs 3 to 32 corners, matching walls and a height from 2.2 to 5 m.", out error);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var corner in outline.Corners)
                if (corner == null || !Id(corner.Id) || !ids.Add(corner.Id) || !Position(corner) ||
                    Math.Abs(corner.Y - origin.Y) > FloorTolerance)
                    return Fail("Scan corners need distinct stable IDs, finite coordinates and a consistent floor height.", out error);
            ids.Clear();
            var outgoing = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wall in outline.Walls)
            {
                if (wall == null || !Id(wall.Id) || !ids.Add(wall.Id) || !Id(wall.StartCornerId) || !Id(wall.EndCornerId) ||
                    !outgoing.Add(wall.StartCornerId) || wall.MeasuredLength.HasValue &&
                    !(wall.MeasuredLength.Value >= .15 && wall.MeasuredLength.Value <= RoomState.MaximumSpan * Math.Sqrt(2)))
                    return Fail("Scan walls need unique stable IDs, matching endpoints and finite supported lengths.", out error);
                int start = Array.FindIndex(outline.Corners, corner => corner.Id == wall.StartCornerId);
                if (start < 0 || outline.Corners[(start + 1) % outline.Corners.Length].Id != wall.EndCornerId)
                    return Fail("Each scan wall must connect an ordered corner to the next corner.", out error);
            }
            return SupportedLoop(outline.Corners.Select(corner => ToUnity(corner, origin)).ToArray(), out error);
        }

        static bool SameTopology(ScanOutline raw, ScanOutline reviewed, out string error)
        {
            error = null;
            if (!new HashSet<string>(raw.Corners.Select(c => c.Id), StringComparer.Ordinal)
                .SetEquals(reviewed.Corners.Select(c => c.Id)))
                return Fail("Review must preserve source corner identities.", out error);
            var original = raw.Walls.ToDictionary(w => w.Id, StringComparer.Ordinal);
            foreach (var wall in reviewed.Walls)
                if (!original.TryGetValue(wall.Id, out var previous) ||
                    !(wall.StartCornerId == previous.StartCornerId && wall.EndCornerId == previous.EndCornerId ||
                      wall.StartCornerId == previous.EndCornerId && wall.EndCornerId == previous.StartCornerId))
                    return Fail("Review must preserve source wall identities and endpoint associations.", out error);
            return true;
        }

        static bool SupportedLoop(PlanPoint[] points, out string error)
        {
            error = null;
            if (!PlanGeometry.ValidLoop(points))
                return Fail("The scan outline has duplicate, crossing, touching, short or invalid walls.", out error);
            var bounds = new PlanBounds(points);
            if (!(bounds.Width >= RoomState.MinimumSpan && bounds.Width <= RoomState.MaximumSpan &&
                  bounds.Depth >= RoomState.MinimumSpan && bounds.Depth <= RoomState.MaximumSpan))
                return Fail("Clear room spans must be between 0.5 and 30 m.", out error);
            return true;
        }

        static double[] Angles(IReadOnlyList<PlanPoint> points) => Enumerable.Range(0, points.Count).Select(i =>
        {
            var incoming = points[i] - points[(i + points.Count - 1) % points.Count];
            var outgoing = points[(i + 1) % points.Count] - points[i];
            double turn = Math.Atan2(PlanPoint.Cross(incoming, outgoing), PlanPoint.Dot(incoming, outgoing));
            return 180 - turn * 180 / Math.PI;
        }).ToArray();
    }
}
