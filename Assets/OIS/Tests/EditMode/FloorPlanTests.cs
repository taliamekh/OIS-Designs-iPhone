using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class FloorPlanTests
    {
        // The ground-floor room loops from the audited six-room synthetic fixture.
        static PlanRoom Room(string id, string name, double x, double z, double w, double d, double h,
            double? doorway = null) =>
            new(id, name, RoomShape.Rectangle, new PlanPoint(x, z),
                new RoomState(w - RoomState.WallThickness, d - RoomState.WallThickness, h, doorway));

        static FloorPlan ThreeRooms() => new(new[]
        {
            Room("living", "Living room", 2.4, 2, 4.8, 4, 2.72),
            Room("kitchen", "Kitchen", 6.4, 2, 3.2, 4, 2.55),
            Room("hall", "Hall", 4, 4.9, 8, 1.8, 2.45, 1.55)
        });

        [Test]
        public void PartialWallsJoinOnceAndRetainHeightsAndOpening()
        {
            var floor = ThreeRooms();
            Assert.That(floor.Validate(), Is.Null);
            var shared = floor.Walls().Where(wall => wall.Shared).ToArray();
            Assert.That(shared.Length, Is.EqualTo(3));
            Assert.That(shared.Sum(wall => wall.Length), Is.EqualTo(12).Within(1e-9));
            Assert.That(shared.All(wall => wall.Faces[0].Forward && !wall.Faces[1].Forward), Is.True);
            var opening = shared.Single(wall => wall.Cuts.Any());
            Assert.That(opening.Faces.Select(face => face.Room.Id), Is.EquivalentTo(new[] { "living", "hall" }));
            Assert.That(opening.Height, Is.EqualTo(2.72));
            var slot = opening.Cuts.Single();
            Assert.That(slot.End - slot.Start, Is.EqualTo(.9).Within(1e-9));
            Assert.That(floor.Rooms.Select(room => room.Interior.Height), Is.EqualTo(new[] { 2.72, 2.55, 2.45 }));
            foreach (var room in floor.Rooms)
            {
                var inside = new PlanBounds(room.Inside());
                Assert.That(inside.Width, Is.EqualTo(room.Interior.Width).Within(1e-9));
                Assert.That(inside.Depth, Is.EqualTo(room.Interior.Depth).Within(1e-9));
            }
        }

        [Test]
        public void MoveIsRigidRejectsDetachedOverlapAndUndoesOnce()
        {
            var floor = new FloorPlan(ThreeRooms().Rooms.Take(2)
                .Append(Room("hall", "Hall", 13, 2, 3, 4, 2.45)).ToArray());
            var group = floor.Connected("living");
            Assert.That(group, Is.EquivalentTo(new[] { "living", "kitchen" }));
            var history = new FloorHistory(floor);
            var blocked = floor.Translate(group, new PlanPoint(5, 0));
            Assert.That(history.Apply(blocked, out var error), Is.False);
            Assert.That(error, Does.Contain("overlaps"));
            Assert.That(history.Current, Is.SameAs(floor));
            Assert.That(history.UndoEntries, Is.Empty);
            var moved = floor.Translate(group, new PlanPoint(-1.25, .75));
            Assert.That(moved.Rooms[2], Is.SameAs(floor.Rooms[2]));
            Assert.That(moved.Rooms[0].Interior, Is.SameAs(floor.Rooms[0].Interior));
            Assert.That(moved.Rooms[1].Center.X, Is.EqualTo(floor.Rooms[1].Center.X - 1.25));
            Assert.That(moved.Connected("living"), Is.EquivalentTo(group));
            Assert.That(history.Apply(moved, out _), Is.True);
            Assert.That(history.UndoEntries.Count, Is.EqualTo(1));
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current, Is.SameAs(floor));
            Assert.That(history.Redo(), Is.True);
            Assert.That(history.Current, Is.SameAs(moved));
        }

        [Test]
        public void ConcaveDrawingKeepsItsNotchAndRejectsCrossingWalls()
        {
            PlanPoint[] points = { new(-2.4, -1.3), new(2.6, -1.3), new(2.6, .7),
                new(.6, .7), new(.6, 2.7), new(-2.4, 2.7) };
            Assert.That(PlanRoom.TryDraw("drawn", "Office", points.Reverse().ToArray(), 3.13, out var room, out var error),
                Is.True, error);
            Assert.That(PlanGeometry.Area(room.Reference()), Is.EqualTo(16).Within(1e-9));
            var inside = room.Inside();
            var indices = PlanGeometry.Triangulate(inside);
            double sum = 0;
            for (int i = 0; i < indices.Length; i += 3)
                sum += PlanGeometry.Area(new[] { inside[indices[i]], inside[indices[i + 1]], inside[indices[i + 2]] });
            Assert.That(sum, Is.EqualTo(PlanGeometry.Area(inside)).Within(1e-9));
            Assert.That(PlanGeometry.Contains(inside, new PlanPoint(1.5, 1.5)), Is.False);
            var inset = Room("addition", "Bath", 1.6, 1.7, 2, 2, 2.5);
            var plan = new FloorPlan(new[] { room });
            Assert.That(plan.Add(inset).Validate(), Is.Null);
            Assert.That(plan.Add(inset.Translate(new PlanPoint(-.05, 0))).Validate(), Does.Contain("overlaps"));
            PlanPoint[] crossings = { new(0, 0), new(4, 4), new(0, 4), new(4, 0) };
            Assert.That(PlanRoom.TryDraw("bad", "Room", crossings, 2.6, out _, out _), Is.False);
            PlanPoint[] diagonal = { new(-1, -1), new(3, -1), new(0, 3) };
            Assert.That(PlanRoom.TryDraw("tri", "Room", diagonal, 2.6, out var triangle, out error), Is.True, error);
            Assert.That(PlanGeometry.Area(triangle.Reference()), Is.EqualTo(8).Within(1e-9));
        }

        [Test]
        public void PhaseFiveHistoryMigratesExactlyAndBackupCanOpenReadOnly()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-migrate-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RoomSaveStore(folder);
                var first = new RoomState(4.000000013, 3, 2.6042);
                var bench = first.WithDoor(.4).WithBench(-.45, .55, 15);
                var legacy = new RoomHistory(first, new[] { first.Resize(4, 3, 2.6) }, new[] { bench });
                Assert.That(store.Save(legacy, 0), Is.EqualTo(1));
                string primary = Path.Combine(folder, "room.json");
                var original = File.ReadAllBytes(primary);
                var opened = store.Load();
                Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
                Assert.That(opened.Floor.Current.Rooms[0].Interior.SameAs(first), Is.True);
                Assert.That(opened.Floor.Redo(), Is.True);
                Assert.That(opened.Floor.Current.Rooms[0].Interior.SameAs(bench), Is.True);
                Assert.That(store.Save(opened.Floor, 1), Is.EqualTo(2));
                var readBack = store.Load();
                Assert.That(readBack.Floor.Current.Rooms[0].Interior.SameAs(bench), Is.True);
                Assert.That(readBack.Floor.UndoEntries.Count, Is.EqualTo(2));
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.previous.json")), Is.EqualTo(original));
                File.WriteAllText(primary, "interrupted");
                var recovered = store.Load();
                Assert.That(recovered.Recovered, Is.True);
                Assert.That(recovered.Floor.Current.Rooms[0].Interior.SameAs(first), Is.True);
                Assert.Throws<InvalidDataException>(() => store.Save(recovered.Floor, 1));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Test]
        public void DraftResumesCornersAndUnsavedHistoryAndRejectsStaleWriters()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-draft-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RoomSaveStore(folder);
                var history = new FloorHistory(ThreeRooms());
                var room = history.Current.Rooms[0];
                Assert.That(history.Apply(history.Current.Edit(room.Edit(room.Interior.WithFinish(FloorFinish.Walnut))), out _), Is.True);
                var draft = new RoomDraft("draw", "Office", RoomShape.Drawn, new PlanPoint[] { new(3, 6), new(6, 6) }, null);
                Assert.That(store.SaveDraft(new RoomSaveStore.DraftSession(draft, history, "living", 0, true)), Is.EqualTo(1));
                var reopened = new RoomSaveStore(folder).LoadDraft();
                Assert.That(reopened.Draft.Corners, Is.EqualTo(draft.Corners));
                Assert.That(reopened.ActiveRoom, Is.EqualTo("living"));
                Assert.That(reopened.Dirty, Is.True);
                Assert.That(reopened.Floor.UndoEntries.Count, Is.EqualTo(1));
                var next = new RoomSaveStore.DraftSession(draft.WithCorners(draft.Corners.Append(new PlanPoint(6, 8))),
                    reopened.Floor, "living", 0, true, reopened.Generation);
                Assert.That(store.SaveDraft(next), Is.EqualTo(2));
                Assert.Throws<IOException>(() => store.SaveDraft(next));
                Assert.Throws<IOException>(() => store.ClearDraft("draw", 0, 1));
                Assert.That(store.LoadDraft().Draft.Corners.Count, Is.EqualTo(3));
                store.ClearDraft("draw", 0, 2);
                Assert.That(store.LoadDraft(), Is.Null);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Test]
        public void SignedImperialOffsetsRoundTripWithoutDrift()
        {
            const double original = -.62415612;
            var unit = MeasurementUnit.FeetAndInches;
            Assert.That(Measurement.ReadOffset(Measurement.FormatOffset(original, unit), original, unit, out var value), Is.True);
            Assert.That(value, Is.EqualTo(original));
            Assert.That(Measurement.ReadOffset("-2' 6\"", 0, unit, out value), Is.True);
            Assert.That(value, Is.EqualTo(-.762).Within(1e-12));
        }

        [Test]
        public void DistributedDemoOpensWithThreeConnectedRooms()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-floor-demo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.Copy(Path.Combine("docs", "phase-6", "fixtures", "three-room", "room.json"),
                    Path.Combine(folder, "room.json"));
                var project = new RoomSaveStore(folder).Load().Floor.Current;
                Assert.That(project.Connected("living"), Is.EquivalentTo(new[] { "living", "kitchen", "entry" }));
                Assert.That(project.Walls().Count(wall => wall.Shared), Is.EqualTo(3));
                Assert.That(project.Walls().Count(wall => wall.Shared && wall.Cuts.Any()), Is.EqualTo(1));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
