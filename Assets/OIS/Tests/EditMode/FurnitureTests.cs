using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureTests
    {
        static FurnitureItem Item(string id, double x, double z) =>
            new(id, FurnitureAsset.Table.Revision, new PlanPoint(x, z), 0);

        [Test]
        public void MeasuredFootprintFitsConcaveRoomAndRejectsCrossingWallOrAnotherPiece()
        {
            var room = new PlanRoom("room", "Studio", RoomShape.LShape, default, new RoomState(4, 4, 2.6));
            var plan = new FloorPlan(new[] { room });
            var history = new FloorHistory(plan);
            Assert.That(history.Apply(plan.WithFurniture(room.Id, Item("first", -1, .8).Pose(new(-1, .8), 32)), out var error), Is.True, error);
            var furnished = history.Current;
            Assert.That(furnished.WithFurniture(room.Id, Item("overlap", -.94, .8)).Validate(), Does.Contain("overlap"));
            Assert.That(furnished.WithFurniture(room.Id, Item("outside", 1, 1)).Validate(), Does.Contain("inside"));
            Assert.That(furnished.WithFurniture(room.Id, Item("edge", 1.92, -1)).Validate(), Does.Contain("inside"));
            Assert.That(furnished.WithFurniture(room.Id, new("wrong-asset", "missing@1", default, 0)).Validate(), Does.Contain("revision"));
            var moved = furnished.Translate(furnished.Connected(room.Id), new(7, 2));
            Assert.That(moved.Rooms[0].Furniture.Single(), Is.SameAs(furnished.Rooms[0].Furniture.Single()));
            Assert.That(moved.Validate(), Is.Null);
        }

        [Test]
        public void PlacementAndDoorEditsValidateTheSameSweptArea()
        {
            var room = PlanRoom.FromMeasured(new RoomState(4, 4, 2.6));
            var plan = new FloorPlan(new[] { room });
            var wall = plan.Walls().Single(edge => edge.Faces[0].Edge == 0);
            var door = PlanOpening.OnWall("swing", wall, wall.Faces[0], OpeningKind.SingleSwing, 1.65, 1.15, 2.1);
            var table = Item("table", -.26, -1.62);
            var withDoor = plan.WithOpening(door);
            Assert.That(withDoor.Validate(), Is.Null);
            Assert.That(withDoor.WithFurniture(room.Id, table).Validate(), Does.Contain("swing"));
            Assert.That(plan.WithFurniture(room.Id, table).WithOpening(door).Validate(), Does.Contain("swing"));
            Assert.That(withDoor.WithFurniture(room.Id, table.Pose(new(1, .5), 32)).Validate(), Is.Null);
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void UpgradesOldBenchAndPreservesIdentityHistoryAndDraft(int version)
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-furniture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var store = new RoomSaveStore(folder);
                const string save = "room.json";
                if (version == 1)
                {
                    var measured = new RoomHistory(new RoomState(4, 4, 2.6));
                    measured.Apply(measured.Current.WithBench(-.9, .75, 15), out _);
                    store.Save(measured, 0);
                }
                else
                {
                    string fixture = version == 2
                        ? Path.Combine("docs", "phase-6", "fixtures", "three-room", save)
                        : Path.Combine("docs", "phase-7", "fixtures", "openings", save);
                    File.Copy(fixture, Path.Combine(folder, save));
                }
                var previous = File.ReadAllBytes(Path.Combine(folder, save));
                var opened = store.Load();
                var history = opened.Floor;
                var plan = history.Current;
                var room = plan.Rooms[0];
                var item = room.Furnishings.FirstOrDefault();
                if (item == null)
                {
                    // The Phase 6 fixture has no legacy bench in its active room.
                    Assert.That(version, Is.EqualTo(2));
                    item = Item("added-to-v2", 0, 0);
                    Assert.That(history.Apply(plan.WithFurniture(room.Id, item), out var addedError), Is.True, addedError);
                    plan = history.Current;
                }
                else Assert.That(item.Id, Is.EqualTo(FurnitureItem.LegacyId(room.Id)));
                int olderUndo = history.UndoEntries.Count;
                Assert.That(history.Apply(plan.WithFurniture(room.Id, item.ToggleLock()), out var error), Is.True, error);
                Assert.That(history.Current.WithFurniture(room.Id, item.Pose(new(.7, .3), 80)), Is.SameAs(history.Current));
                Assert.That(history.Undo(), Is.True);
                Assert.That(history.Current.WithFurniture(room.Id, item), Is.SameAs(history.Current));
                store.Save(history, opened.Revision);
                Assert.That(File.ReadAllText(Path.Combine(folder, save)), Does.Contain("\"Version\":4"));
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.previous.json")), Is.EqualTo(previous));
                var reopened = store.Load();
                Assert.That(reopened.Floor.UndoEntries.Count, Is.EqualTo(olderUndo));
                Assert.That(reopened.Floor.Redo(), Is.True);
                var restored = reopened.Floor.Current.Rooms[0].Furnishings.Single(furniture => furniture.Id == item.Id);
                Assert.That(restored.SameAs(item.ToggleLock()), Is.True);
                Assert.That(reopened.Floor.Current.Openings.Select(opening => opening.Id), Is.EqualTo(plan.Openings.Select(opening => opening.Id)));
                var draft = new RoomDraft("draft", "Dining", RoomShape.Drawn, new[] { new PlanPoint(9, 9) }, null);
                store.SaveDraft(new RoomSaveStore.DraftSession(draft, reopened.Floor, room.Id, reopened.Revision, true));
                Assert.That(store.LoadDraft().Floor.Current.Rooms[0].Furnishings.Single(f => f.Id == item.Id).Locked, Is.True);
            }
            finally { Directory.Delete(folder, true); }
        }

        [Test]
        public void PhaseEightReviewFixtureContainsBenchTableLockedStoolAndTwoOpenings()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-furniture-review-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                const string save = "room.json";
                File.Copy(Path.Combine("docs", "phase-8", "fixtures", "living-room", save), Path.Combine(folder, save));
                var floor = new RoomSaveStore(folder).Load().Floor.Current;
                Assert.That(floor.Rooms.Single().Furnishings.Select(item => item.Revision),
                    Is.EqualTo(FurnitureAsset.All.Select(asset => asset.Revision)));
                Assert.That(floor.Rooms.Single().Furnishings.Single(item => item.Locked).Asset, Is.SameAs(FurnitureAsset.Stool));
                Assert.That(floor.Openings.Select(opening => opening.Kind),
                    Is.EqualTo(new[] { OpeningKind.SingleSwing, OpeningKind.Window }));
            }
            finally { Directory.Delete(folder, true); }
        }
    }
}
