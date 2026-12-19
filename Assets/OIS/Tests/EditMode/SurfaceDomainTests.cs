using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class SurfaceDomainTests
    {
        [TestCase(.015, true)]
        [TestCase(.08, false)]
        public void OpposingTrimMustFitTheMeasuredNarrowCorridor(double projection, bool fits)
        {
            var room = NarrowCorridor(.15);
            var plan = new FloorPlan(new[] { room });
            Assert.That(plan.Validate(), Is.Null, "The untrimmed 150 mm connection is valid measured geometry.");
            var surfaces = RoomSurfaces.Default.WithTrim(null, Trim(projection));
            var history = new FloorHistory(plan);
            Assert.That(history.Apply(plan.Edit(room.WithSurfaces(surfaces)), out string error), Is.EqualTo(fits));
            if (fits) Assert.That(error, Is.Null);
            else
            {
                Assert.That(error, Does.Contain("opposing wall trims overlap"));
                Assert.That(history.Current, Is.SameAs(plan));
                Assert.That(history.UndoEntries, Is.Empty);
            }
            // Narrow the entire bottom strip. Narrowing only the opposing horizontal
            // edge leaves its neighbours' 80 mm concave mitre tips at z = 70 mm,
            // which still intersect an 80 mm bottom strip.
            var overridePlan = plan.Edit(room.WithSurfaces(surfaces.WithTrim(0, Trim(.015))));
            Assert.That(overridePlan.Validate(), Is.Null, "A narrower bottom-wall override clears the opposing strip and its corner returns.");
        }

        [Test]
        public void AnIsolatedTrimCannotProjectOutsideTheInsidePolygon()
        {
            var room = NarrowCorridor(.05);
            var plan = new FloorPlan(new[] { room });
            Assert.That(plan.Validate(), Is.Null);
            Assert.That(plan.Edit(room.WithSurfaces(RoomSurfaces.Default.WithTrim(0, Trim(.08)))).Validate(),
                Does.Contain("stays inside the room"));
            Assert.That(plan.Edit(room.WithSurfaces(RoomSurfaces.Default.WithTrim(0, Trim(.015)))).Validate(), Is.Null);
        }

        [Test]
        public void NeighbouringConvexAndConcaveMitresRemainValidWithFaceOverrides()
        {
            var room = new PlanRoom("mitres", "Mitres", RoomShape.LShape, default, new RoomState(4, 3, 2.6));
            var surfaces = RoomSurfaces.Default.WithTrim(null, Trim(.08))
                .WithTrim(2, new TrimSpec(TrimProfile.Ogee, .16, .025, "F2EFE9", FinishSheen.Matte));
            var plan = new FloorPlan(new[] { room.WithSurfaces(surfaces) });
            Assert.That(plan.Validate(), Is.Null, "Shared corner bisectors meet; differing profiles retain their capped returns.");
            var wall = plan.Walls().Single(item => item.Faces.Any(face => face.Edge == 0));
            plan = plan.WithOpening(PlanOpening.OnWall("opening", wall, wall.Faces[0], OpeningKind.Doorway, .5, .9, 2.1));
            Assert.That(plan.Validate(), Is.Null, "Opening gaps remain independent runs with valid caps.");
        }

        static TrimSpec Trim(double projection) => new(TrimProfile.Flat, .1, projection, "FFFFFF", FinishSheen.Satin);

        static PlanRoom NarrowCorridor(double width)
        {
            var loop = new[] { new PlanPoint(0, 0), new PlanPoint(4, 0), new PlanPoint(4, 3), new PlanPoint(3, 3),
                new PlanPoint(3, width), new PlanPoint(1, width), new PlanPoint(1, 3), new PlanPoint(0, 3) };
            var center = new PlanPoint(2, 1.5);
            var profile = loop.Select(p => new PlanPoint((p.X - center.X) / 4, (p.Z - center.Z) / 3)).ToArray();
            return new PlanRoom("corridor", "Narrow connection", RoomShape.Drawn, center, new RoomState(4, 3, 2.6), profile);
        }

        [TestCase(MeasurementUnit.Metres)]
        [TestCase(MeasurementUnit.FeetAndInches)]
        public void TrimProjectionReappliesItsExactCanonicalMeasurement(MeasurementUnit unit)
        {
            const double original = .015923456789;
            string shown = Measurement.Format(original, unit, 3);
            Assert.That(Measurement.Read(shown, original, unit, out double unchanged, 3), Is.True);
            Assert.That(unchanged, Is.EqualTo(original));
            Assert.That(Measurement.Read(unit == MeasurementUnit.Metres ? "0.018" : "0' 0.7\"",
                original, unit, out double edited, 3), Is.True);
            Assert.That(edited, Is.Not.EqualTo(original));
        }

        [Test]
        public void SurfaceValueComparisonRetainsExactSettingsAndInheritance()
        {
            var photo = new TrimPhoto(new string('a', 64), .123456789, 600);
            var trim = new TrimSpec(TrimProfile.Ogee, .123456, .015923456789, "F2EFE9", FinishSheen.Satin, photo);
            var state = RoomSurfaces.Default.WithTrim(null, trim).WithWall(1, WallCoating.Default);
            var same = new RoomSurfaces(2, 0,
                new TrimSpec(trim.Profile, trim.Height, trim.Projection, "f2efe9", trim.Sheen,
                    new TrimPhoto(new string('A', 64), photo.ReferenceMetres, photo.ReferencePixels)),
                new[] { new WallDecoration(1, new WallCoating(WallMaterial.SmoothPaint, "d9d3c7", FinishSheen.Eggshell)) });
            Assert.That(state.SameAs(same), Is.True);
            Assert.That(RoomSurfaces.Default.SameAs(null), Is.True);
            Assert.That(state.SameAs(state.WithFloor(2.00000001, 0)), Is.False);
            Assert.That(state.SameAs(state.WithTrim(0, trim)), Is.False, "An explicit override has different inheritance.");
            Assert.That(trim.SameAs(new TrimSpec(trim.Profile, trim.Height, .016, trim.Colour, trim.Sheen, photo)), Is.False);
        }

        [TestCase(true, .015)]
        [TestCase(false, .015)]
        [TestCase(true, .01)]
        public void SlidingDoorTravelClearsTrimOnlyOnItsFacingRoom(bool atStart, double projection)
        {
            var trim = new TrimSpec(TrimProfile.Flat, .1, projection, "FFFFFF", FinishSheen.Satin);
            var surfaces = RoomSurfaces.Default.WithTrim(null, trim);
            var first = new PlanRoom("first", "First", RoomShape.Rectangle, default, new RoomState(4, 3, 2.6), surfaces: surfaces);
            var other = new PlanRoom("other", "Other", RoomShape.Rectangle, new PlanPoint(0, -3.12), new RoomState(4, 3, 2.6), surfaces: surfaces);
            var plan = new FloorPlan(new[] { first, other });
            var shared = plan.Walls().Single(wall => wall.Shared);
            var face = shared.Faces.Single(item => item.Room.Id == first.Id);
            plan = plan.WithOpening(PlanOpening.OnWall("slider", shared, face, OpeningKind.SurfaceSliding,
                1.3, .9, 2.1, atStart: atStart));
            Assert.That(plan.Validate(), Is.Null);
            var walls = plan.Walls();
            var cut = walls.Single(wall => wall.Shared).Cuts.Single();
            var front = TrimRun.Along(first, face.Edge, trim, walls).ToArray();
            var backFace = shared.Faces.Single(item => item.Room.Id == other.Id);
            var back = TrimRun.Along(other, backFace.Edge, trim, walls).ToArray();
            Assert.That(front.All(run => cut.Panels().All(panel => !PlanGeometry.Overlaps(run.Strip(projection), panel))), Is.True);
            double backLength = back.Sum(run => run.End - run.Start), frontLength = front.Sum(run => run.End - run.Start);
            Assert.That(backLength, Is.EqualTo(4 - .9 - 2 * WallOpening.FrameExtent).Within(.00001));
            if (projection > cut.PanelWallClearance) Assert.That(frontLength, Is.LessThan(backLength - .8));
            else Assert.That(frontLength, Is.EqualTo(backLength).Within(.00001));
        }

        [Test]
        public void TrimProjectionBlocksFloorFurnitureWithMeasuredClearance()
        {
            var bare = PlanRoom.FromMeasured(new RoomState(4, 3, 2.6));
            var plan = new FloorPlan(new[] { bare });
            var stool = new FurnitureItem("stool", FurnitureAsset.Stool.Revision, new PlanPoint(0, -1.30), 0);
            Assert.That(plan.WithFurniture(bare.Id, stool).Validate(), Is.Null);
            // The stool's feet sit inside its wider seat. A 30 mm baseboard is
            // physically clear; 80 mm intersects the real inset feet here.
            var decorations = RoomSurfaces.Default.WithTrim(null, new TrimSpec(TrimProfile.Flat, .1, .08, "FFFFFF", FinishSheen.Satin));
            var trimmed = plan.Edit(bare.WithSurfaces(decorations));
            Assert.That(trimmed.WithFurniture(bare.Id, stool).Validate(), Does.Contain("trim projection"));
            Assert.That(trimmed.WithFurniture(bare.Id, stool.Pose(new PlanPoint(0, -1.20), 0)).Validate(), Is.Null);
        }

        [Test]
        public void VersionFivePreservesWallIsolationAndHistory()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-surface-version-" + Guid.NewGuid().ToString("N"));
            try
            {
                var room = PlanRoom.FromMeasured(new RoomState(4, 3, 2.6));
                var plan = new FloorPlan(new[] { room });
                var state = RoomSurfaces.Default.WithFloor(1.5, 90)
                    .WithWall(2, new WallCoating(WallMaterial.Brick, "526451", FinishSheen.Matte))
                    .WithTrim(0, new TrimSpec(TrimProfile.Ogee, .12, .02, "FFFFFF", FinishSheen.Satin));
                var history = new FloorHistory(plan);
                Assert.That(history.Apply(plan.Edit(room.WithSurfaces(state)), out _), Is.True);
                var store = new RoomSaveStore(folder);
                store.Save(history, 0);
                var restored = store.Load().Floor;
                var finishes = restored.Current.Rooms[0].Surfaces;
                Assert.That(finishes.Wall(2).Colour, Is.EqualTo("526451"));
                Assert.That(finishes.Wall(0), Is.Null);
                Assert.That(finishes.Trim(0).Profile, Is.EqualTo(TrimProfile.Ogee));
                Assert.That(finishes.Trim(2).Profile, Is.EqualTo(TrimProfile.None));
                Assert.That(restored.Undo(), Is.True);
                Assert.That(restored.Current.Rooms[0].Surfaces, Is.Null);
                Assert.That(restored.Redo(), Is.True);
                Assert.That(restored.Current.Rooms[0].Surfaces.Repeat, Is.EqualTo(1.5));
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }
    }
}
