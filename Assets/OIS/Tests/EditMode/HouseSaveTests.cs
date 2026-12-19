using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class HouseSaveTests
    {
        [Test]
        public void LegacyBytesRemainIntactUntilSaveAndHouseHistoryRestoresIndependently()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ois-house-" + Guid.NewGuid().ToString("N")));
            try
            {
                var store = new RoomSaveStore(directory.FullName);
                var state = new RoomState(4, 3, 2.6);
                var legacy = new RoomHistory(state);
                legacy.Apply(state.WithFinish(FloorFinish.Walnut), out _);
                store.Save(legacy, 0);
                var path = Path.Combine(directory.FullName, "room.json");
                byte[] original = File.ReadAllBytes(path);
                var opened = store.Load();
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
                var ground = opened.Levels.Single();
                Assert.That(ground.Current.Alignment.X, Is.Zero);
                Assert.That(ground.UndoEntries.Count, Is.EqualTo(1));
                var upper = new LevelHistory(new MeasuredLevel("upper", "Upper", 3.142857, new(-.318, 1.72),
                    FloorPlan.FromMeasured(state.Resize(3.4, 4.2, 2.7)), "sheet:2"));
                Assert.That(upper.Apply(upper.Current.WithPlacement("Renamed", 3.75, new(.1, .2)), out _), Is.True);
                Assert.That(store.SaveHouse(new[] { ground, upper }, "upper", 1), Is.EqualTo(2));
                var house = store.Load();
                Assert.Throws<InvalidDataException>(() => store.Save(house.Floor, 2));
                Assert.That(house.ActiveLevelId, Is.EqualTo("upper"));
                Assert.That(house.Levels.Select(level => level.Current.Id), Is.EqualTo(new[] { "ground", "upper" }));
                Assert.That(house.Levels[1].Undo(), Is.True);
                Assert.That(house.Levels[1].Current.SourceTag, Is.EqualTo("sheet:2"));
                Assert.That(house.Levels[1].Current.Elevation, Is.EqualTo(3.142857));
                Assert.That(house.Levels[1].Current.Alignment.X, Is.EqualTo(-.318));
                Assert.That(house.Levels[1].Current.Plan.Rooms[0].Interior.Width, Is.EqualTo(3.4));
                Assert.That(house.Levels[0].Current.Plan.Rooms[0].Interior.Finish, Is.EqualTo(FloorFinish.Walnut));
                Assert.That(house.Levels[1].Redo(), Is.True);

                // Invalid duplicate IDs fail before publishing and the previous legacy save remains available.
                Assert.Throws<InvalidDataException>(() => store.SaveHouse(new[] { ground, ground }, "ground", 2));
                Assert.That(store.Load().Revision, Is.EqualTo(2));
                Assert.That(File.ReadAllBytes(Path.Combine(directory.FullName, "room.previous.json")), Is.EqualTo(original));
                File.WriteAllText(path, "{ malformed");
                Assert.That(store.Load().Recovered, Is.True);
                Assert.Throws<InvalidDataException>(() => store.SaveHouse(new[] { ground, upper }, "upper", 1));
            }
            finally { directory.Delete(true); }
        }

        [Test]
        public void DraftResumesWithItsFullHouseAndActiveLevel()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ois-draft-house-" + Guid.NewGuid().ToString("N")));
            try
            {
                var store = new RoomSaveStore(directory.FullName);
                var floor = FloorPlan.FromMeasured(new RoomState(4, 3, 2.6));
                var ground = new LevelHistory(MeasuredLevel.Ground(floor));
                var upper = new LevelHistory(new MeasuredLevel("upper", "Upper", 3.2, new(.3, .4), floor, "source-b"));
                var draft = new RoomDraft("new-room", "New room", RoomShape.Drawn, Array.Empty<PlanPoint>(), null);
                string room = floor.Rooms.Single().Id;
                long generation = store.SaveDraft(new RoomSaveStore.DraftSession(draft, null, room, 0, true,
                    levels: new[] { ground, upper }, activeLevelId: "upper"));
                var reopened = store.LoadDraft();
                Assert.That(reopened.Generation, Is.EqualTo(generation));
                Assert.That(reopened.ActiveLevelId, Is.EqualTo("upper"));
                Assert.That(reopened.ActiveRoom, Is.EqualTo(room));
                Assert.That(reopened.Levels.Select(level => level.Current.SourceTag), Is.EqualTo(new[] { null, "source-b" }));
                store.ClearDraft(draft.Id, 0, generation);
                Assert.That(store.HasDraft, Is.False);
            }
            finally { directory.Delete(true); }
        }
    }
}
