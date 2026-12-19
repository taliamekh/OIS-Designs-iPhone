using System;
using System.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class PlanDimensionTests
    {
        static FloorPlan Preset(RoomShape shape) => new(new[]
        {
            new PlanRoom("room", "Room", shape, default, new RoomState(4, 3, 2.6))
        });

        static FloorPlan Resize(FloorPlan floor, int edge, double length)
        {
            Assert.That(WallEditing.TrySetInsideLength(floor, new("room", edge), length,
                out var next, out var error), Is.True, error);
            Assert.That(next.Validate(), Is.Null);
            var points = next.Rooms[0].Inside();
            Assert.That(WallEditing.Length(points, edge), Is.EqualTo(length).Within(1e-8));
            var old = floor.Rooms[0].Inside();
            for (int i = 0; i < points.Length; i++)
            {
                int j = (i + 1) % points.Length;
                Assert.That(PlanPoint.Cross(old[j] - old[i], points[j] - points[i]), Is.Zero.Within(1e-8), $"Edge {i}");
                Assert.That(PlanPoint.Dot(old[j] - old[i], points[j] - points[i]), Is.Positive);
            }
            return next;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void RectangleOppositeTracksEditedInsideFace(int edge)
        {
            var before = Preset(RoomShape.Rectangle);
            var room = Resize(before, edge, 5.123456).Rooms[0];
            Assert.That(room.Shape, Is.EqualTo(RoomShape.Rectangle));
            Assert.That(WallEditing.Length(room.Inside(), (edge + 2) % 4), Is.EqualTo(5.123456).Within(1e-8));
            Assert.That(WallEditing.Length(room.Inside(), (edge + 1) % 4), Is.EqualTo(edge % 2 == 0 ? 3 : 4).Within(1e-8));
            Assert.That(room.Center.Length, Is.Zero.Within(1e-8));
        }

        [Test]
        public void TArmsEditIndependentlyThenGrowTogetherKeepingTheStemFixed()
        {
            var original = Preset(RoomShape.TShape);
            var before = original.Rooms[0].Inside();
            var right = Resize(original, 2, 2);
            Assert.That(WallEditing.Length(right.Rooms[0].Inside(), 6), Is.EqualTo(1.2).Within(1e-8));
            var both = Resize(right, 6, 1.5);
            Assert.That(WallEditing.Length(both.Rooms[0].Inside(), 2), Is.EqualTo(2).Within(1e-8));
            var cap = Resize(both, 4, 6.1);
            var points = cap.Rooms[0].Inside();
            Assert.That(WallEditing.Length(points, 2), Is.EqualTo(2.5).Within(1e-8));
            Assert.That(WallEditing.Length(points, 6), Is.EqualTo(2).Within(1e-8));
            foreach (int corner in new[] { 0, 1, 2, 7 })
                Assert.That((points[corner] - before[corner]).Length, Is.LessThan(1e-8));
            Assert.That(original.Rooms[0].Interior.Width, Is.EqualTo(4));
            Assert.That(WallEditing.TrySetInsideLength(cap, new("room", 4), 1.5, out var invalid, out _), Is.False);
            Assert.That(invalid, Is.Null);
        }

        [TestCase(RoomShape.TShape)]
        [TestCase(RoomShape.UShape)]
        [TestCase(RoomShape.LShape)]
        [TestCase(RoomShape.Trapezoid)]
        public void EveryPresetEdgeAcceptsAClearLengthWithoutChangingWallDirections(RoomShape shape)
        {
            var floor = Preset(shape);
            var points = floor.Rooms[0].Inside();
            for (int i = 0; i < points.Length; i++)
                Resize(floor, i, WallEditing.Length(points, i) + .15);
        }

        [Test]
        public void SplitSharedSideKeepsTheJunctionAndUndoRestoresAllRoomsTogether()
        {
            PlanRoom Room(string id, double x, double z, double depth) =>
                new(id, id, RoomShape.Rectangle, new(x, z), new RoomState(3.88, depth, 2.6));
            var floor = new FloorPlan(new[]
            {
                Room("room", 0, 0, 7.88), Room("bottom", 4, -2, 3.88), Room("top", 4, 2, 3.88)
            });
            var next = Resize(floor, 0, 4.88);
            Assert.That(next.Walls().Count(w => w.Shared), Is.EqualTo(3));
            foreach (var room in next.Rooms.Skip(1))
                Assert.That(room.Interior.Width, Is.EqualTo(3.38).Within(1e-8));
            var history = new FloorHistory(floor);
            Assert.That(history.Apply(next, out var error), Is.True, error);
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current, Is.SameAs(floor));
            Assert.That(history.Redo(), Is.True);
            Assert.That(history.Current, Is.SameAs(next));
        }

        [Test]
        public void InvalidLengthOrUnfittableOpeningDoesNotMutatePlan()
        {
            var floor = Preset(RoomShape.Rectangle);
            var wall = floor.Walls().Single(w => w.Faces[0].Edge == 0);
            floor = floor.WithOpening(PlanOpening.OnWall("door", wall, wall.Faces[0], OpeningKind.Doorway, 2, .9, 2.1));
            Assert.That(floor.Validate(), Is.Null);
            foreach (var length in new[] { double.NaN, double.PositiveInfinity, -1, .8 })
            {
                Assert.That(WallEditing.TrySetInsideLength(floor, new("room", 0), length, out var rejected, out _), Is.False);
                Assert.That(rejected, Is.Null);
            }
            Assert.That(floor.Rooms[0].Interior.Width, Is.EqualTo(4));
            Assert.That(floor.Openings.Count, Is.EqualTo(1));
        }
    }
}
