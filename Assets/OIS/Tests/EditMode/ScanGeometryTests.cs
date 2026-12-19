using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Rooms.Scanning;

namespace Ois.Rooms.Tests
{
    internal static class ScanFixtures
    {
        public static string Json(string name) => File.ReadAllText(Path.Combine("Tools", "ScanFixtures", "captures", name + ".json"));
        public static ScanCapture Capture(string name = "rectangle")
        {
            Assert.That(ScanCaptureJson.TryRead(Json(name), out var capture, out var error), Is.True, error);
            return capture;
        }
        public static ScanImportResult Import(ScanCapture capture)
        {
            Assert.That(ScanImporter.TryImport(capture, out var result, out var error), Is.True, error);
            Assert.That(result.Level.Validate(), Is.Null);
            return result;
        }
        public static ScanImportResult Import(string name) => Import(Capture(name));
        public static void Reject(ScanCapture capture)
        {
            Assert.That(ScanImporter.TryImport(capture, out var result, out var error), Is.False);
            Assert.That(result, Is.Null);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
        }
        public static void TurnCapture(ScanCapture capture, double radians)
        {
            void Turn(ScanPosition point)
            {
                double x = point.X - capture.Origin.X, z = point.Z - capture.Origin.Z;
                point.X = capture.Origin.X + x * Math.Cos(radians) - z * Math.Sin(radians);
                point.Z = capture.Origin.Z + x * Math.Sin(radians) + z * Math.Cos(radians);
            }
            foreach (var corner in capture.Raw.Corners.Concat(capture.Reviewed.Corners)) Turn(corner);
            foreach (var item in capture.Furniture ?? Array.Empty<ScanFurniture>())
            {
                Turn(item.Center);
                item.HeadingRadians += radians;
            }
        }

        public static void SamePoints(PlanPoint[] a, PlanPoint[] b)
        {
            Assert.That(a.Length, Is.EqualTo(b.Length));
            for (int i = 0; i < a.Length; i++) Assert.That((a[i] - b[i]).Length, Is.LessThan(1e-9));
        }
    }

    public sealed class ScanGeometryTests
    {
        [Test]
        public void RectanglePreservesClearDimensionsAndEndpointLengths()
        {
            var result = ScanFixtures.Import("rectangle");
            var room = result.Level.Plan.Rooms.Single();
            Assert.That(room.Interior.Width, Is.EqualTo(4).Within(1e-10));
            Assert.That(room.Interior.Depth, Is.EqualTo(3).Within(1e-10));
            Assert.That(room.Interior.Height, Is.EqualTo(2.6));
            Assert.That(room.Shape, Is.EqualTo(RoomShape.Drawn));
            Assert.That(result.Geometry.Area, Is.EqualTo(12).Within(1e-10));
            ScanFixtures.SamePoints(room.Inside(), result.Geometry.Points.ToArray());
            foreach (var map in result.Walls.Values)
                Assert.That((room.Inside()[(map.Edge + 1) % 4] - room.Inside()[map.Edge]).Length,
                    Is.EqualTo(map.Length).Within(1e-10));
            Assert.That(new PlanBounds(room.Reference()).Width, Is.EqualTo(4.12).Within(1e-10));
        }

        [Test]
        public void RotatedRectangleAlignsLongestWallWithGridUsingStableTieBreak()
        {
            var capture = ScanFixtures.Capture("rotated-rectangle");
            var result = ScanFixtures.Import(capture);
            var room = result.Level.Plan.Rooms.Single();
            Assert.That(result.Geometry.Area, Is.EqualTo(12).Within(1e-9));
            Assert.That(room.Interior.Width, Is.EqualTo(4).Within(1e-9));
            Assert.That(room.Interior.Depth, Is.EqualTo(3).Within(1e-9));
            Assert.That(FloorArea(room.Inside()), Is.EqualTo(12).Within(1e-9));
            Assert.That(result.Geometry.ReferenceWallId, Is.EqualTo("w0"));
            Assert.That(result.Geometry.GridRotationRadians, Is.EqualTo(Math.PI / 4).Within(1e-9));
            ScanFixtures.SamePoints(ScanFixtures.Import("rectangle").Geometry.Points.ToArray(), room.Inside());
            capture.Reviewed.Walls = capture.Reviewed.Walls.Reverse().ToArray();
            capture.Reviewed.Corners = capture.Reviewed.Corners.Skip(1).Concat(capture.Reviewed.Corners.Take(1)).ToArray();
            var shifted = ScanFixtures.Import(capture);
            Assert.That(shifted.Geometry.ReferenceWallId, Is.EqualTo("w0"));
            ScanFixtures.SamePoints(room.Inside(), shifted.Level.Plan.Rooms.Single().Inside());
        }

        [Test]
        public void EqualNonparallelWallsUseOrdinalSourceIdRegardlessOfStartAndWinding()
        {
            // A 5 m rhombus has two distinct possible grid orientations.
            var capture = ScanFixtures.Capture("asymmetric");
            capture.Furniture = null;
            capture.Openings = null;
            capture.RemovedSpans = null;
            capture.WallFinishes = null;
            foreach (var outline in new ScanOutline[] { capture.Raw, capture.Reviewed })
            {
                outline.Corners[2].X = 18;
                outline.Corners[2].Z = 1;
                outline.Corners[3].X = 13;
                outline.Corners[3].Z = 1;
            }
            ScanFixtures.TurnCapture(capture, .31);
            var original = ScanFixtures.Import(capture);
            Assert.That(original.Geometry.ReferenceWallId, Is.EqualTo("w0"));
            Assert.That(original.Geometry.GridRotationRadians, Is.EqualTo(.31).Within(1e-9));
            var review = capture.Reviewed;
            Array.Reverse(review.Corners);
            Array.Reverse(review.Walls);
            foreach (var wall in review.Walls)
                (wall.StartCornerId, wall.EndCornerId) = (wall.EndCornerId, wall.StartCornerId);
            var reversed = ScanFixtures.Import(capture);
            Assert.That(reversed.Geometry.ReferenceWallId, Is.EqualTo("w0"));
            ScanFixtures.SamePoints(original.Geometry.Points.ToArray(), reversed.Geometry.Points.ToArray());
        }

        [Test]
        public void GridAlignmentPreservesConcavityAndObliqueAngles()
        {
            foreach (string name in new[] { "concave-l", "angled-wall" })
            {
                var capture = ScanFixtures.Capture(name);
                var original = ScanFixtures.Import(capture);
                ScanFixtures.TurnCapture(capture, -.37);
                var aligned = ScanFixtures.Import(capture);
                ScanFixtures.SamePoints(original.Geometry.Points.ToArray(), aligned.Level.Plan.Rooms.Single().Inside());
                Assert.That(aligned.Geometry.Area, Is.EqualTo(original.Geometry.Area).Within(1e-9));
                foreach (var wall in original.Walls.Values)
                {
                    Assert.That(aligned.Walls[wall.SourceId].Length, Is.EqualTo(wall.Length).Within(1e-9));
                    Assert.That(aligned.Geometry.InteriorAnglesDegrees[wall.Edge],
                        Is.EqualTo(original.Geometry.InteriorAnglesDegrees[wall.Edge]).Within(1e-9));
                }
            }
        }

        [Test]
        public void RotatedMidWallStartKeepsBothSpansAndStraightCorner()
        {
            var capture = ScanFixtures.Capture();
            foreach (var outline in new ScanOutline[] { capture.Raw, capture.Reviewed })
            {
                var mid = new ScanCorner { Id = "a", X = 11, Y = 1.2, Z = -3 };
                outline.Corners = new[] { mid }.Concat(outline.Corners.Skip(1)).Append(outline.Corners[0]).ToArray();
                outline.Walls[0].StartCornerId = mid.Id;
                outline.Walls[0].MeasuredLength = 3;
                outline.Walls = outline.Walls.Append(new ScanWall { Id = "closing", StartCornerId = "c0",
                    EndCornerId = mid.Id, MeasuredLength = 1 }).ToArray();
            }
            ScanFixtures.TurnCapture(capture, Math.PI / 2 + .2);
            var result = ScanFixtures.Import(capture);
            var points = result.Level.Plan.Rooms.Single().Inside();
            Assert.That(points.Length, Is.EqualTo(5));
            Assert.That(result.Geometry.ReferenceWallId, Is.EqualTo("w2"));
            Assert.That(result.Geometry.GridRotationRadians, Is.EqualTo(.2).Within(1e-9));
            Assert.That(result.Geometry.InteriorAnglesDegrees[result.Corners["a"].Corner], Is.EqualTo(180).Within(1e-9));
            Assert.That(result.Walls["w0"].Length, Is.EqualTo(3).Within(1e-9));
            Assert.That(result.Walls["closing"].Length, Is.EqualTo(1).Within(1e-9));
            Assert.That(FloorArea(points), Is.EqualTo(12).Within(1e-9));
        }

        [Test]
        public void RotatedRoomKeepsFurnitureOpeningsGapsFinishesAndOriginalEvidence()
        {
            var original = ScanFixtures.Import("asymmetric");
            var expected = original.Level.Plan.Rooms.Single();
            foreach (string name in new[] { "asymmetric", "reversed-winding" })
            {
                var capture = ScanFixtures.Capture(name);
                ScanFixtures.TurnCapture(capture, -.61);
                var evidence = JObject.Parse(ScanCaptureJson.Write(capture));
                var result = ScanFixtures.Import(capture);
                var room = result.Level.Plan.Rooms.Single();
                var provenance = JObject.Parse(result.ProvenanceJson);
                Assert.That(JToken.DeepEquals(provenance["capture"], evidence), Is.True);
                Assert.That((string)provenance["referenceWallId"], Is.EqualTo("w0"));
                Assert.That((double)provenance["gridRotationRadians"], Is.EqualTo(-.61).Within(1e-9));
                ScanFixtures.SamePoints(expected.Inside(), room.Inside());
                Assert.That((room.Furniture.Single().Center - expected.Furniture.Single().Center).Length, Is.LessThan(1e-9));
                Assert.That(room.Furniture.Single().Yaw, Is.EqualTo(30).Within(1e-9));
                Assert.That(room.Surfaces.Wall(result.Walls["w2"].Edge).Colour, Is.EqualTo("AABBCC"));
                Assert.That(room.WallGaps.Single().Edge, Is.EqualTo(expected.WallGaps.Single().Edge));
                Assert.That(room.WallGaps.Single().Start, Is.EqualTo(expected.WallGaps.Single().Start).Within(1e-9));
                Assert.That(room.WallGaps.Single().End, Is.EqualTo(expected.WallGaps.Single().End).Within(1e-9));
                foreach (var opening in original.Level.Plan.Openings)
                {
                    var actual = result.Level.Plan.Openings.Single(o => o.Id == opening.Id);
                    Assert.That(actual.Edge, Is.EqualTo(opening.Edge));
                    Assert.That(actual.Offset, Is.EqualTo(opening.Offset).Within(1e-9));
                    Assert.That(actual.AtStart, Is.EqualTo(opening.AtStart));
                }
            }
        }

        [Test]
        public void ArbitraryAngleSurvivesMeasurementOverrides()
        {
            var capture = ScanFixtures.Capture("angled-wall");
            var result = ScanFixtures.Import(capture);
            Assert.That(result.Geometry.Area, Is.EqualTo(10.5).Within(1e-9));
            Assert.That(result.Walls["w1"].Length, Is.EqualTo(Math.Sqrt(10)).Within(1e-9));
            AssertHeading(capture, result, "w1");
            Assert.That(result.Geometry.InteriorAnglesDegrees.Any(a => Math.Abs(a - 90) > 10), Is.True);
        }

        [Test]
        public void ConcaveAnglesAndFloorRetainTheNotch()
        {
            var result = ScanFixtures.Import("concave-l");
            var points = result.Geometry.Points.ToArray();
            Assert.That(result.Geometry.Area, Is.EqualTo(6).Within(1e-9));
            Assert.That(FloorArea(points), Is.EqualTo(6).Within(1e-9));
            Assert.That(result.Geometry.InteriorAnglesDegrees.Sum(), Is.EqualTo(720).Within(1e-9));
            Assert.That(result.Geometry.InteriorAnglesDegrees.Count(a => Math.Abs(a - 270) < 1e-8), Is.EqualTo(1));
            Assert.That(PlanGeometry.Contains(points, new PlanPoint(2, -2)), Is.False);
            Assert.That(PlanGeometry.Contains(points, new PlanPoint(.5, -2)), Is.True);
        }

        [Test]
        public void IncompatibleLengthsRejectWithoutMutatingSource()
        {
            var capture = ScanFixtures.Capture("incompatible-lengths");
            string before = ScanCaptureJson.Write(capture);
            Assert.That(ScanGeometry.TryProcess(capture, out var room, out var error), Is.False);
            Assert.That(room, Is.Null);
            Assert.That(error, Does.Contain("do not close"));
            ScanFixtures.Reject(capture);
            Assert.That(ScanCaptureJson.Write(capture), Is.EqualTo(before));
        }

        [Test]
        public void CompatibleEnteredDimensionsRebuildOneConsistentPolygon()
        {
            var capture = ScanFixtures.Capture();
            double[] entered = { 5, 2, 5, 2 };
            for (int i = 0; i < 4; i++) capture.Reviewed.Walls[i].MeasuredLength = entered[i];
            var result = ScanFixtures.Import(capture);
            var room = result.Level.Plan.Rooms.Single();
            Assert.That(room.Interior.Width, Is.EqualTo(5).Within(1e-9));
            Assert.That(room.Interior.Depth, Is.EqualTo(2).Within(1e-9));
            for (int i = 0; i < 4; i++) Assert.That(result.Walls["w" + i].Length, Is.EqualTo(entered[i]).Within(1e-9));
            var provenance = JObject.Parse(result.ProvenanceJson);
            Assert.That((double)provenance["capture"]["raw"]["corners"][1]["x"], Is.EqualTo(14));
            Assert.That((double)provenance["capture"]["reviewed"]["walls"][0]["measuredLength"], Is.EqualTo(5));
            Assert.That((double)provenance["lengths"][3], Is.EqualTo(5).Within(1e-9));
            capture.Reviewed.Corners = capture.Reviewed.Corners.Skip(2).Concat(capture.Reviewed.Corners.Take(2)).ToArray();
            var shifted = ScanFixtures.Import(capture);
            ScanFixtures.SamePoints(result.Geometry.Points.ToArray(), shifted.Geometry.Points.ToArray());
        }

        [Test]
        public void InvalidFixtureInputsNeverProduceRooms()
        {
            foreach (string name in new[] { "self-intersection", "duplicate", "touching", "unsupported-spans", "nonfinite" })
            {
                Assert.That(ScanImporter.TryImportJson(ScanFixtures.Json(name), out var result, out var error), Is.False, name);
                Assert.That(result, Is.Null, name);
                Assert.That(error, Is.Not.Null.And.Not.Empty, name);
            }
        }

        [Test]
        public void FiniteRangeFloorAndIdentityValidationRejectsInvalidMutations()
        {
            Action<ScanCapture>[] changes =
            {
                c => c.Reviewed.Corners[1].X = double.NaN,
                c => c.Raw.Corners[1].Z = double.PositiveInfinity,
                c => c.Reviewed.Height = double.NegativeInfinity,
                c => c.Reviewed.Height = 2.19,
                c => c.Raw.Height = 5.01,
                c => c.Origin.X = 10001,
                c => c.Raw.Corners[0].Y += .051,
                c => c.Reviewed.Corners[1].Id = "c0",
                c => c.Reviewed.Walls[0].Id = "different-wall",
                c => c.Reviewed.Walls[0].EndCornerId = "c2",
                c => c.Raw.Walls[1].StartCornerId = "c0",
                c => c.Reviewed.Walls[0].MeasuredLength = double.NaN,
                c => c.Reviewed.Walls[0].MeasuredLength = -.5,
                c => c.Timestamp = double.NaN,
                c => c.Timestamp = -1,
                c => c.Generation = -1,
                c => c.Sequence = -1,
                c => c.Units = "cm",
                c => c.CoordinateSystem = "unity",
                c => c.BoundaryKind = "centerline",
                c => c.ScaleStatus = "measured-ish",
                c => c.SessionId = "bad\nidentity",
                c => c.RoomName = new string('x', 33),
                c => c.RoomId = "",
                c => c.Raw = null,
                c => c.Reviewed.Method = "unknown",
                c => c.Reviewed.Corners = Array.Empty<ScanCorner>(),
                c => c.Raw.Walls = null
            };
            foreach (var change in changes)
            {
                var capture = ScanFixtures.Capture();
                change(capture);
                ScanFixtures.Reject(capture);
            }
        }

        [Test]
        public void TooManyCornersAndBacktrackingAreRejected()
        {
            var capture = ScanFixtures.Capture();
            var corners = Enumerable.Range(0, 33).Select(i => new ScanCorner { Id = "p" + i,
                X = 10 + 2 * Math.Cos(i * 2 * Math.PI / 33), Y = 1.2,
                Z = -3 + 2 * Math.Sin(i * 2 * Math.PI / 33) }).ToArray();
            capture.Raw.Corners = corners;
            capture.Raw.Walls = corners.Select((p, i) => new ScanWall { Id = "e" + i,
                StartCornerId = p.Id, EndCornerId = corners[(i + 1) % corners.Length].Id }).ToArray();
            ScanFixtures.Reject(capture);
            capture = ScanFixtures.Capture();
            capture.Raw.Corners[2].X = 12;
            capture.Raw.Corners[2].Z = -3;
            ScanFixtures.Reject(capture);
        }

        [Test]
        public void SpanAndHeightBoundariesAreExplicit()
        {
            foreach (double height in new[] { 2.2, 5.0 })
            {
                var capture = ScanFixtures.Capture();
                capture.Raw.Height = capture.Reviewed.Height = height;
                Assert.That(ScanFixtures.Import(capture).Geometry.Height, Is.EqualTo(height));
            }
            var narrow = ScanFixtures.Capture();
            narrow.Reviewed.Corners[1].X = narrow.Reviewed.Corners[2].X = 10.49;
            narrow.Reviewed.Walls = narrow.Reviewed.Walls.Select(w => new ScanWall { Id = w.Id,
                StartCornerId = w.StartCornerId, EndCornerId = w.EndCornerId }).ToArray();
            ScanFixtures.Reject(narrow);
        }

        [Test]
        public void RawPreviewCannotBecomeAnEditableImport()
        {
            var capture = ScanFixtures.Capture();
            capture.Reviewed = null;
            Assert.That(ScanGeometry.TryProcess(capture, out var preview, out var error), Is.True, error);
            Assert.That(preview.Reviewed, Is.False);
            ScanFixtures.Reject(capture);
            capture = ScanFixtures.Capture();
            capture.Reviewed.Accepted = false;
            ScanFixtures.Reject(capture);
        }

        [Test]
        public void ParserRejectsDuplicateUnknownTruncatedOversizedAndNonfinitePayloads()
        {
            string json = ScanFixtures.Json("rectangle");
            foreach (string bad in new[]
            {
                json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"schemaVersion\": 1"),
                json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"),
                json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"extra\": true"),
                json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"$type\": \"System.Object\""),
                json.Replace("\"schemaVersion\": 1,", ""),
                json.Substring(0, json.Length / 2), json + "{}", "[]", "null",
                new string(' ', ScanCaptureJson.MaxBytes + 1), ScanFixtures.Json("nonfinite")
            })
            {
                Assert.That(ScanCaptureJson.TryRead(bad, out var parsed, out var error), Is.False);
                Assert.That(parsed, Is.Null);
                Assert.That(error, Is.Not.Null.And.Not.Empty);
            }
        }

        [Test]
        public void CyclicShiftsWallArrayOrderAndWindingKeepCanonicalEdgeIdentity()
        {
            var original = ScanFixtures.Import("asymmetric");
            var capture = ScanFixtures.Capture("asymmetric");
            foreach (var outline in new ScanOutline[] { capture.Raw, capture.Reviewed })
            {
                outline.Corners = outline.Corners.Skip(2).Concat(outline.Corners.Take(2)).ToArray();
                outline.Walls = outline.Walls.Reverse().ToArray();
            }
            var shifted = ScanFixtures.Import(capture);
            var reversed = ScanFixtures.Import("reversed-winding");
            foreach (var candidate in new[] { shifted, reversed })
            {
                ScanFixtures.SamePoints(original.Geometry.Points.ToArray(), candidate.Geometry.Points.ToArray());
                Assert.That(candidate.Geometry.RoomId, Is.EqualTo(original.Geometry.RoomId));
                foreach (var wall in original.Walls)
                {
                    Assert.That(candidate.Walls[wall.Key].Edge, Is.EqualTo(wall.Value.Edge));
                    Assert.That(candidate.Walls[wall.Key].Length, Is.EqualTo(wall.Value.Length).Within(1e-9));
                }
                foreach (var corner in original.Corners)
                    Assert.That(candidate.Corners[corner.Key].Corner, Is.EqualTo(corner.Value.Corner));
            }
            Assert.That(original.Walls.Values.All(w => w.Reversed), Is.True);
            Assert.That(reversed.Walls.Values.All(w => !w.Reversed), Is.True);
        }

        [Test]
        public void DomainIdentitiesPersistAcrossCaptureRevisionsAndRemainSessionScoped()
        {
            var capture = ScanFixtures.Capture("asymmetric");
            var original = ScanFixtures.Import(capture);
            capture.CaptureId = "next-reviewed-revision";
            capture.Sequence++;
            capture.Timestamp++;
            var revision = ScanFixtures.Import(capture);
            Assert.That(revision.Level.Id, Is.EqualTo(original.Level.Id));
            Assert.That(revision.Geometry.RoomId, Is.EqualTo(original.Geometry.RoomId));
            Assert.That(revision.Furniture["stool-a"], Is.EqualTo(original.Furniture["stool-a"]));
            Assert.That(revision.Openings["door-a"], Is.EqualTo(original.Openings["door-a"]));
            Assert.That(revision.Level.SourceTag, Is.Not.EqualTo(original.Level.SourceTag));
            capture.SessionId = "another-session";
            Assert.That(ScanFixtures.Import(capture).Geometry.RoomId, Is.Not.EqualTo(original.Geometry.RoomId));
        }

        [Test]
        public void AsymmetricRoomAndFurnitureAreReflectedAndRebasedExactlyOnce()
        {
            var result = ScanFixtures.Import("asymmetric");
            var room = result.Level.Plan.Rooms.Single();
            Assert.That(room.Center.X, Is.EqualTo(2.5).Within(1e-9));
            Assert.That(room.Center.Z, Is.EqualTo(-1.5).Within(1e-9));
            Assert.That(PlanGeometry.Contains(room.Inside(), new PlanPoint(4, -2.8)), Is.True);
            Assert.That(PlanGeometry.Contains(room.Inside(), new PlanPoint(4.8, -2.8)), Is.False);
            var item = room.Furniture.Single();
            Assert.That(item.Center.X, Is.EqualTo(-1.4).Within(1e-9));
            Assert.That(item.Center.Z, Is.EqualTo(.7).Within(1e-9));
            Assert.That(item.Yaw, Is.EqualTo(30).Within(1e-9));
            Assert.That(item.Locked, Is.True);
            Assert.That(item.SlotColours["finish"], Is.EqualTo("A1B2C3"));
            Assert.That(item.Revision, Is.EqualTo("ois.stool@1"));
        }

        [Test]
        public void ProvenanceRetainsRawReviewedEvidenceAndDetachedSnapshot()
        {
            var source = ScanFixtures.Capture("asymmetric");
            var result = ScanFixtures.Import(source);
            var provenance = JObject.Parse(result.ProvenanceJson);
            Assert.That(JToken.DeepEquals(provenance["capture"], JObject.Parse(ScanCaptureJson.Write(source))), Is.True);
            Assert.That((int)provenance["normalizationVersion"], Is.EqualTo(2));
            Assert.That(result.SessionId, Is.EqualTo(source.SessionId));
            Assert.That(result.Generation, Is.EqualTo(2));
            Assert.That(result.Sequence, Is.EqualTo(7));
            Assert.That(result.Timestamp, Is.EqualTo(12.5));
            string frozen = result.ProvenanceJson;
            source.Reviewed.Corners[1].X = 999;
            source.SessionId = "mutated";
            Assert.That(result.ProvenanceJson, Is.EqualTo(frozen));
            Assert.That(result.Geometry.Area, Is.EqualTo(11.5).Within(1e-9));
        }

        static void AssertHeading(ScanCapture capture, ScanImportResult result, string id)
        {
            var wall = capture.Reviewed.Walls.Single(w => w.Id == id);
            var a = capture.Reviewed.Corners.Single(c => c.Id == wall.StartCornerId);
            var b = capture.Reviewed.Corners.Single(c => c.Id == wall.EndCornerId);
            var raw = ScanGeometry.ToUnity(b, capture.Origin) - ScanGeometry.ToUnity(a, capture.Origin);
            var map = result.Walls[id];
            var vector = result.Geometry.Points[(map.Edge + 1) % result.Geometry.Points.Count] - result.Geometry.Points[map.Edge];
            if (map.Reversed) vector *= -1;
            Assert.That(PlanPoint.Cross(raw, vector), Is.EqualTo(0).Within(1e-9));
            Assert.That(PlanPoint.Dot(raw, vector), Is.GreaterThan(0));
        }

        static double FloorArea(PlanPoint[] points)
        {
            var triangles = PlanGeometry.Triangulate(points);
            return Enumerable.Range(0, triangles.Length / 3).Sum(i => PlanGeometry.Area(new[]
                { points[triangles[i * 3]], points[triangles[i * 3 + 1]], points[triangles[i * 3 + 2]] }));
        }
    }
}
