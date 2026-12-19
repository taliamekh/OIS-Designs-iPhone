using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class WallConnectionTests
    {
        static RoomDraft Legacy(params PlanPoint[] corners) => new("draft", "Room", RoomShape.Drawn, corners, null);

        static RoomDraft Place(RoomDraft before, PlanPoint point)
        {
            Assert.That(WallDrawing.TryPoint(before, point, null, out var next, out _, out var error), Is.True, error);
            return next;
        }

        static RoomDraft Join(RoomDraft before, int start, PlanPoint end)
        {
            Assert.That(WallDrawing.TryConnect(before, start, end, null, out var next, out var error), Is.True, error);
            return next;
        }

        static RoomDraft Reopen(RoomDraft draft, LevelHistory[] levels = null)
        {
            var path = Path.Combine(Path.GetTempPath(), "ois-wall-nodes-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RoomSaveStore(path);
                store.SaveDraft(new(draft, null, levels == null ? null : "base", 0, false,
                    levels: levels, activeLevelId: levels?[0].Current.Id));
                var loaded = new RoomSaveStore(path).LoadDraft();
                if (levels != null) Assert.That(loaded.Levels.Count, Is.EqualTo(levels.Length));
                return loaded.Draft;
            }
            finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
        }

        [Test]
        public void IndependentStartsAndEndpointPairsReopenWithoutPhantomLinks()
        {
            var legacy = Reopen(Legacy(new(0, 0), new(4, 0)));
            Assert.That(legacy.ExplicitEdges, Is.False);
            var draft = Place(legacy, new(0, 3));
            Assert.That(draft.Edges.Count, Is.EqualTo(1));
            draft = Reopen(Join(draft, 2, new(4, 3)));
            Assert.That(draft.Edges.Count, Is.EqualTo(2));
            Assert.That(WallDrawing.TryClose(draft, 2.6, out _, out _), Is.False);
            draft = Join(draft, 0, draft.Corners[2]);
            draft = Join(draft, 3, draft.Corners[1]);
            Assert.That(draft.Corners.Count, Is.EqualTo(4));
            Assert.That(draft.Proposed, Is.Null);
            Assert.That(WallDrawing.TryConnect(draft, 1, draft.Corners[3], null, out _, out _), Is.False);
            Assert.That(WallDrawing.TryClose(draft, 2.6, out var closed, out var error), Is.True, error);
            Assert.That(Reopen(closed).Edges, Is.EqualTo(draft.Edges));
            Assert.That(closed.Proposed.Interior.Width, Is.EqualTo(3.88).Within(1e-8));
        }

        [Test]
        public void InteriorSnapAndAnchorSlideMoveConnectedWallAndBothOffsets()
        {
            var draft = Legacy(new(0, 0), new(4, 0), new(4, 3));
            var point = WallDrawing.SnapDraft(draft, new(1.23, .06), null, .2);
            Assert.That(point.X, Is.EqualTo(1.23).Within(1e-8));
            Assert.That(point.Z, Is.Zero);
            draft = Reopen(Join(draft, 2, point));
            Assert.That(draft.Anchors.Single().Wall, Is.Zero);
            Assert.That(draft.Edges[2].B, Is.EqualTo(draft.Anchors[0].Node));
            Assert.That(WallDrawing.TryDistance(draft, 0, false, 1.57, out var a, out var error), Is.True, error);
            Assert.That(a.Span(2).b.X, Is.EqualTo(1.57).Within(1e-8));
            Assert.That(WallDrawing.TryDistance(a, 0, true, .91, out var b, out error), Is.True, error);
            Assert.That(b.Span(2).b.X, Is.EqualTo(3.09).Within(1e-8));
            Assert.That(WallDrawing.TryMoveCorner(b, 3, new(1.5, .75), out var moved, out error), Is.True, error);
            Assert.That(moved.Span(2).b, Is.EqualTo(new PlanPoint(1.5, 0)));
            Assert.That(WallDrawing.TryDistance(moved, 0, true, 4, out _, out _), Is.False);
            Assert.That(WallDrawing.TryRooms(moved, 2.6, out _, out _), Is.False, "A dangling wall cannot be discarded.");
            Assert.That(WallDrawing.TrySetLength(moved, 0, 6, out var longer, out error), Is.True, error);
            Assert.That(longer.Span(2).b, Is.EqualTo(new PlanPoint(2.25, 0)));
        }

        [Test]
        public void DividedOutlineProducesTwoRoomsWithSharedWallAndNoLostSegments()
        {
            var draft = Legacy(new(0, 0), new(4, 0), new(4, 3), new(0, 3));
            draft = Join(draft, 3, draft.Corners[0]);
            draft = Place(draft, new(2, 0));
            draft = Reopen(Join(draft, 4, new(2, 3)));
            Assert.That(draft.Anchors.Count, Is.EqualTo(2));
            Assert.That(WallDrawing.TryClose(draft, 2.6, out _, out _), Is.False);
            Assert.That(WallDrawing.TryRooms(draft, 2.6, out var rooms, out var error), Is.True, error);
            Assert.That(rooms.Count, Is.EqualTo(2));
            var floor = new FloorPlan(rooms);
            Assert.That(floor.Validate(), Is.Null);
            Assert.That(floor.Walls().Single(w => w.Shared).Length, Is.EqualTo(3).Within(1e-8));
            Assert.That(floor.Connected(draft.Id).Count, Is.EqualTo(2));
        }

        [Test]
        public void EndpointBeatsProjectionAndSavedSpanSurvivesLevelReopen()
        {
            var room = new PlanRoom("base", "Base", RoomShape.Rectangle, default, new RoomState(3.88, 3.88, 2.6));
            var floor = new FloorPlan(new[] { room });
            var walls = floor.Walls();
            var wall = walls[0];
            var draft = Legacy();
            var near = wall.A + wall.Axis * .13 + wall.Axis.Left * .02;
            Assert.That(WallDrawing.SnapDraft(draft, near, walls, .2), Is.EqualTo(wall.A));
            var middle = (wall.A + wall.B) * .5;
            var target = WallDrawing.SnapDraft(draft, middle + wall.Axis.Left * .08, walls, .2);
            Assert.That(WallDrawing.TryPoint(draft, target, walls, out var placed, out _, out var error), Is.True, error);
            var upper = new MeasuredLevel("up", "Upper", 3, default, new FloorPlan(new[] {
                new PlanRoom("other", "Other", RoomShape.Rectangle, default, new RoomState(3, 3, 2.6)) }));
            var opened = Reopen(placed, new[] { new LevelHistory(MeasuredLevel.Ground(floor)), new LevelHistory(upper) });
            Assert.That(opened.Anchors.Single().Wall, Is.EqualTo(-1));
            Assert.That(WallDrawing.TryDistance(opened, 0, true, .75, out var moved, out error), Is.True, error);
            Assert.That((moved.Corners[0] - wall.B).Length, Is.EqualTo(.75).Within(1e-8));
            var gap = floor.WithoutWalls(new[] { wall }).Walls();
            var outside = middle + wall.Axis.Left * .11;
            Assert.That((WallDrawing.SnapDraft(draft, outside, gap, .2) - middle).Length, Is.GreaterThan(.05));
        }

        [Test]
        public void MovingAnOlderEndpointOntoANewerHostUpdatesItsDownstreamAnchors()
        {
            var draft = Legacy(new(0, 0), new(2, 0));
            draft = Place(draft, new(1, 0));
            draft = Place(draft, new(4, -2));
            draft = Join(draft, 3, new(4, 2));
            Assert.That(WallDrawing.TryMoveCorner(draft, 1, new(4, 0), out var attached, out var error), Is.True, error);
            var reopened = Reopen(attached);
            Assert.That(reopened.Anchors.Select(pin => pin.Node), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(WallDrawing.TryDistance(reopened, 0, true, 1, out var slid, out error), Is.True, error);
            Assert.That(slid.Corners[1], Is.EqualTo(new PlanPoint(4, 1)));
            Assert.That(slid.Corners[2], Is.EqualTo(new PlanPoint(2, .5)));
            Assert.That(WallDrawing.TryMoveCorner(draft, 1, draft.Corners[3], out var merged, out error), Is.True, error);
            Assert.That(merged.Corners.Count, Is.EqualTo(4));
            Assert.That(merged.Edges[0].B, Is.EqualTo(merged.Edges[1].A));
            Assert.That(merged.Corners[merged.Anchors.Single().Node], Is.EqualTo(new PlanPoint(2, -1)));
        }

        [Test]
        public void ResizingAClosedRectangleOrEitherTArmKeepsPerpendicularRunsStraight()
        {
            var rect = Legacy(new(0, 0), new(4, 0), new(4, 3), new(0, 3));
            rect = Join(rect, 3, rect.Corners[0]);
            Assert.That(WallDrawing.TrySetLength(rect, 0, 6, out var wide, out var error), Is.True, error);
            Assert.That(wide.Corners[2], Is.EqualTo(new PlanPoint(6, 3)));
            var tee = Legacy(new(-4, 0), new(-1, 0), new(-1, -3), new(1, -3),
                new(1, 0), new(4, 0), new(4, 2), new(-4, 2));
            tee = Join(tee, 7, tee.Corners[0]);
            Assert.That(WallDrawing.TrySetLength(tee, 0, 5, out var left, out error), Is.True, error);
            Assert.That(WallDrawing.TrySetLength(left, 4, 4, out var both, out error), Is.True, error);
            Assert.That(both.Corners.Skip(1).Take(4), Is.EqualTo(tee.Corners.Skip(1).Take(4)));
            Assert.That(both.Corners[7], Is.EqualTo(new PlanPoint(-6, 2)));
            Assert.That(both.Corners[6], Is.EqualTo(new PlanPoint(5, 2)));
            Assert.That(WallDrawing.TryClose(both, 2.6, out _, out error), Is.True, error);
        }

        [Test]
        public void RejectsCorruptTopologyAndCrossingsWithoutChangingPreviousDraft()
        {
            var draft = Legacy(new(0, 0), new(4, 0), new(4, 4), new(0, 4));
            var bad = new RoomDraft(draft.Id, draft.Name, draft.Shape, draft.Corners, null, new DraftEdge[] { new(1, 4) });
            Assert.That(bad.IsValid(), Is.False);
            var invalidAnchor = new RoomDraft(draft.Id, draft.Name, draft.Shape, draft.Corners, null, draft.Edges,
                new DraftAnchor[] { new(3, 9) });
            Assert.That(invalidAnchor.IsValid(), Is.False);
            var original = JsonConvert.SerializeObject(draft);
            Assert.That(WallDrawing.TryConnect(draft, 3, new(2, -1), null, out _, out _), Is.False);
            Assert.That(WallDrawing.TryConnect(draft, 1, new(2, 0), null, out _, out _), Is.False);
            Assert.That(JsonConvert.SerializeObject(draft), Is.EqualTo(original));
        }
    }
}
