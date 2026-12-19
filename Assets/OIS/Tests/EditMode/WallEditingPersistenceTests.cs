using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class WallEditingPersistenceTests
    {
        static PlanRoom Room(string id, double x = 0) => new(id, id, RoomShape.Rectangle,
            new(x, 0), new RoomState(3.88, 3.88, 2.6));

        [Test]
        public void DeleteSharedWallKeepsRoomIdentitiesAndOneUndoRestoresWallAndOpening()
        {
            var floor = new FloorPlan(new[] { Room("a"), Room("b", 4) });
            var wall = floor.Walls().Single(current => current.Shared);
            floor = floor.WithOpening(PlanOpening.OnWall("door", wall, wall.Faces[0], OpeningKind.Doorway, .8, .9, 2.1));
            wall = floor.Walls().Single(current => current.Shared);
            var next = floor.WithoutWalls(new[] { wall });
            Assert.That(next.Validate(), Is.Null);
            Assert.That(next.Rooms.Select(room => room.Id), Is.EqualTo(floor.Rooms.Select(room => room.Id)));
            Assert.That(next.Rooms.Select(room => room.Reference().Length), Is.EqualTo(new[] { 4, 4 }));
            Assert.That(next.Walls().Count(current => current.Removed), Is.GreaterThan(0));
            Assert.That(next.Openings, Is.Empty, "Door anchored to the removed wall is part of the same delete command.");
            var history = new FloorHistory(floor);
            Assert.That(history.Apply(next, out var error), Is.True, error);
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current, Is.SameAs(floor));
            Assert.That(history.Current.Openings.Single().Id, Is.EqualTo("door"));
            Assert.That(history.Redo(), Is.True);
            Assert.That(history.Current, Is.SameAs(next));
        }

        [Test]
        public void OldSaveEditsAndNewGapSaveReopenExactlyWithHistory()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-wall-reopen-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.Copy(Path.Combine("docs", "phase-6", "fixtures", "three-room", "room.json"), Path.Combine(folder, "room.json"));
                var store = new RoomSaveStore(folder);
                var opened = store.Load();
                var history = opened.Floor;
                var original = history.Current;
                var wall = original.Walls().First(current => !current.Shared && current.Cuts.Count == 0);
                var edited = original.WithoutWalls(new[] { wall });
                Assert.That(history.Apply(edited, out var error), Is.True, error);
                store.Save(history, opened.Revision);
                var reopened = new RoomSaveStore(folder).Load();
                Assert.That(JsonConvert.SerializeObject(reopened.Floor.Current), Is.EqualTo(JsonConvert.SerializeObject(edited)));
                Assert.That(reopened.Floor.Undo(), Is.True);
                Assert.That(JsonConvert.SerializeObject(reopened.Floor.Current), Is.EqualTo(JsonConvert.SerializeObject(original)));
                Assert.That(reopened.Floor.Redo(), Is.True);
                Assert.That(JsonConvert.SerializeObject(reopened.Floor.Current), Is.EqualTo(JsonConvert.SerializeObject(edited)));
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [Test]
        public void EditedGroundAndUpperLevelAndUnfinishedDraftRemainSeparateAfterReopen()
        {
            var floor = new FloorPlan(new[] { Room("a") });
            var upper = new MeasuredLevel("upper", "Upper", 3.1, new(2, 1),
                new FloorPlan(new[] { Room("up") }), "wall-test");
            var ground = new MeasuredLevel("ground", "Ground", 0, default, floor);
            var levels = new[] { new LevelHistory(ground), new LevelHistory(upper) };
            var removed = floor.WithoutWalls(new[] { floor.Walls()[0] });
            Assert.That(levels[0].Apply(ground.WithPlan(removed), out var error), Is.True, error);
            string folder = Path.Combine(Path.GetTempPath(), "ois-wall-levels-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RoomSaveStore(folder);
                long revision = store.SaveHouse(levels, ground.Id, 0);
                var draft = new RoomDraft("new-room", "New room", RoomShape.Drawn, new PlanPoint[] { new(8, 1), new(11, 1) }, null);
                store.SaveDraft(new(draft, null, "a", revision, false, levels: levels, activeLevelId: ground.Id));
                var saved = store.Load();
                Assert.That(saved.ActiveLevelId, Is.EqualTo(ground.Id));
                Assert.That(JsonConvert.SerializeObject(saved.Levels.Single(level => level.Current.Id == "upper").Current),
                    Is.EqualTo(JsonConvert.SerializeObject(upper)));
                var reopened = store.LoadDraft();
                Assert.That(reopened.Draft.Proposed, Is.Null);
                Assert.That(reopened.Draft.Corners, Is.EqualTo(draft.Corners));
                Assert.That(reopened.Levels.Single(level => level.Current.Id == ground.Id).Current.Plan.Walls().Any(wall => wall.Removed), Is.True);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }
    }
}
