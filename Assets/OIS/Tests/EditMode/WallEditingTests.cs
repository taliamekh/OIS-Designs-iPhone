using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class WallEditingTests
    {
        static PlanRoom Room(string id, double x = 0, double z = 0, double width = 4, double depth = 4) =>
            new(id, id, RoomShape.Rectangle, new(x, z), new(width - .12, depth - .12, 2.6));

        static RoomDraft Draft(params PlanPoint[] points) => new("draw", "Room", RoomShape.Drawn, points, null);

        [Test]
        public void EndpointsWinOverGridAndClosureNeverAddsDuplicateCorner()
        {
            var draft = Draft(new(.033, .047), new(4.033, .047), new(4.033, 4.047), new(.033, 4.047));
            var snapped = WallDrawing.Snap(new(.09, .11), draft.Corners);
            Assert.That(snapped, Is.EqualTo(draft.Corners[0]));
            Assert.That(WallDrawing.TryClose(draft, 2.6, out var closed, out var error), Is.True, error);
            Assert.That(closed.Corners.Count, Is.EqualTo(4));
            Assert.That(closed.Proposed.Validate(), Is.Null);
            var walls = new FloorPlan(new[] { Room("saved") }).Walls();
            var endpoint = walls[0].A;
            Assert.That(WallDrawing.Snap(endpoint + new PlanPoint(.07, .06), Array.Empty<PlanPoint>(), walls), Is.EqualTo(endpoint));
        }

        [Test]
        public void DraftLengthAndEndpointCorrectionRetainPrecisionAndRejectCrossings()
        {
            var draft = Draft(new(0, 0), new(4, 0), new(4, 4));
            Assert.That(WallDrawing.TrySetLength(draft, 0, 4.123456789, out var next, out var error), Is.True, error);
            Assert.That(next.Corners[1].X, Is.EqualTo(4.123456789).Within(1e-12));
            Assert.That(draft.Corners[1].X, Is.EqualTo(4));
            Assert.That(WallDrawing.TryAppend(draft, new(2, -2), out _, out error), Is.False);
            Assert.That(error, Does.Contain("cross"));
            Assert.That(WallDrawing.TrySetLength(draft, 0, double.NaN, out _, out _), Is.False);
            Assert.That(WallDrawing.TryMoveCorner(draft, 1, draft.Corners[0], out _, out _), Is.False);
            Assert.That(WallDrawing.TryClose(Draft(new(0, 0), new(4, 0)), 2.6, out _, out _), Is.False);
        }

        [Test]
        public void SharedWallTranslationKeepsRoomsOpeningsMaterialsAndFurnitureIdentities()
        {
            var a = Room("a").WithSurfaces(new RoomSurfaces().WithWall(1,
                new WallCoating(WallMaterial.Brick, "AB805C", FinishSheen.Matte)));
            var stool = new FurnitureItem("stool", FurnitureAsset.Stool.Revision, new(-.7, 0), 0);
            a = new PlanRoom(a.Id, a.Name, a.Shape, a.Center, a.Interior, a.Profile, new[] { stool }, a.Surfaces);
            var b = Room("b", 4);
            var floor = new FloorPlan(new[] { a, b });
            var shared = floor.Walls().Single(wall => wall.Shared);
            floor = floor.WithOpening(PlanOpening.OnWall("join", shared, shared.Faces[0], OpeningKind.Doorway, 1, .9, 2.1));
            Assert.That(WallEditing.TryTranslate(floor, new[] { WallEditing.Key(shared) }, new(.5, 0),
                out var next, out var error), Is.True, error);
            Assert.That(next.Validate(), Is.Null);
            Assert.That(next.Rooms.Select(room => room.Id), Is.EqualTo(new[] { "a", "b" }));
            Assert.That(next.Rooms[0].Surfaces, Is.SameAs(a.Surfaces));
            Assert.That(next.Openings.Single(), Is.SameAs(floor.Openings.Single()));
            Assert.That(next.Walls().Single(wall => wall.Shared).A.X, Is.EqualTo(2.5).Within(1e-9));
            var kept = next.Rooms[0].Furniture.Single();
            Assert.That(kept.Id, Is.EqualTo(stool.Id));
            Assert.That((next.Rooms[0].Center + kept.Center - a.Center - stool.Center).Length, Is.LessThan(1e-9));
            Assert.That(next.Rooms.Select(room => room.Interior.Height), Is.EqualTo(new[] { 2.6, 2.6 }));
            var history = new FloorHistory(floor);
            Assert.That(history.Apply(next, out error), Is.True, error);
            Assert.That(history.UndoEntries.Count, Is.EqualTo(1));
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current, Is.SameAs(floor));
            Assert.That(history.Redo(), Is.True);
            Assert.That(history.Current, Is.SameAs(next));
        }

        [Test]
        public void MultiSelectionMovesEachSharedCornerOnceAndRejectsCollapsedGeometry()
        {
            var floor = new FloorPlan(new[] { Room("a") });
            Assert.That(WallEditing.TryTranslate(floor, new[] { new WallEdgeKey("a", 0), new("a", 1) },
                new(.2, .3), out var next, out var error), Is.True, error);
            Assert.That((next.Rooms[0].Reference()[1] - floor.Rooms[0].Reference()[1] - new PlanPoint(.2, .3)).Length,
                Is.LessThan(1e-9));
            Assert.That(WallEditing.TryTranslate(floor, new[] { new WallEdgeKey("a", 1) }, new(-4, 0), out _, out _), Is.False);
            Assert.That(WallEditing.TryTranslate(floor, new[] { new WallEdgeKey("missing", 0) }, default, out _, out _), Is.False);
            Assert.That(WallEditing.TrySetLength(floor, new("a", 0), 4.287654321, out next, out error), Is.True, error);
            Assert.That((next.Rooms[0].Reference()[1] - next.Rooms[0].Reference()[0]).Length,
                Is.EqualTo(4.287654321).Within(1e-9));
        }

        [Test]
        public void SplitSharedBoundarySelectionExpandsWithoutChangingOrderedEdgeSlots()
        {
            var floor = new FloorPlan(new[] { Room("long", 0, 0, 4, 8), Room("low", 4, -2), Room("high", 4, 2) });
            var selected = floor.Walls().First(wall => wall.Shared && wall.Faces.Any(face => face.Room.Id == "long"));
            var selection = WallEditing.Selection(floor, new[] { WallEditing.Key(selected) });
            Assert.That(selection.Count, Is.EqualTo(2));
            Assert.That(WallEditing.TryTranslate(floor, new[] { WallEditing.Key(selected) }, new(.3, 0),
                out var next, out var error), Is.True, error);
            Assert.That(next.Validate(), Is.Null);
            Assert.That(next.Rooms.Select(room => room.Reference().Length), Is.EqualTo(new[] { 4, 4, 4 }));
            Assert.That(next.Walls().Count(wall => wall.Shared), Is.EqualTo(floor.Walls().Count(wall => wall.Shared)));
        }

    }
}
