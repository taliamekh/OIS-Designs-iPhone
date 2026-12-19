using System;
using System.IO;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class MeasuredRoomTests
    {
        static RoomState Sample => new(4, 3, 2.6);
        string folder;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-measured-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(folder, true);

        [TestCase(4)]
        [TestCase(3)]
        [TestCase(2.6)]
        [TestCase(2.600123456789)]
        public void DisplayedMeasurementsRoundTripExactly(double value)
        {
            foreach (MeasurementUnit unit in Enum.GetValues(typeof(MeasurementUnit)))
            {
                string shown = Measurement.Format(value, unit);
                Assert.That(Measurement.Read(shown, value, unit, out double metres), Is.True);
                Assert.That(BitConverter.DoubleToInt64Bits(metres), Is.EqualTo(BitConverter.DoubleToInt64Bits(value)));
            }
            Assert.That(Measurement.Read("12' 6\"", value, MeasurementUnit.FeetAndInches, out double changed), Is.True);
            Assert.That(changed, Is.EqualTo(3.81).Within(1e-12));
        }

        [Test]
        public void InvalidResizeAndExactNoOpKeepHistoryAndDoorway()
        {
            var room = Sample.WithDoor(.4);
            Assert.That(room.FarDoorOffset.Value, Is.EqualTo(2.7).Within(1e-12));
            var history = new RoomHistory(room);
            Assert.That(history.Apply(room.Resize(4, 3, 2.6), out string error), Is.False);
            Assert.That(error, Is.Null);
            Assert.That(history.Apply(room.WithDoor(3.2), out error), Is.False);
            Assert.That(error, Is.Not.Null);
            Assert.That(history.Current, Is.SameAs(room));
            Assert.That(history.UndoEntries, Is.Empty);
            Assert.That(Measurement.Read("NaN", 4, MeasurementUnit.Metres, out _), Is.False);
            Assert.That(Measurement.Read("3' 12\"", 4, MeasurementUnit.FeetAndInches, out _), Is.False);
        }

        [Test]
        public void RecoveryAndUndoRedoSurviveReopen()
        {
            var first = new RoomSaveStore(folder);
            var history = new RoomHistory(Sample);
            history.Apply(history.Current.WithDoor(.4), out _);
            history.Apply(history.Current.WithBench(-.45, .55, 15), out _);
            history.Apply(history.Current.WithFinish(FloorFinish.Walnut), out _);
            Assert.That(first.Save(history, 0), Is.EqualTo(1));
            history.Undo();
            Assert.That(first.Save(history, 1), Is.EqualTo(2));
            var reopened = new RoomSaveStore(folder).Load();
            Assert.That(reopened.History.Current.Finish, Is.EqualTo(FloorFinish.WhiteOak));
            Assert.That(reopened.History.Redo(), Is.True);
            Assert.That(reopened.History.Current.Finish, Is.EqualTo(FloorFinish.Walnut));
            Assert.That(reopened.History.Current.BenchYaw, Is.EqualTo(15));
            Assert.That(reopened.History.Current.DoorOffset, Is.EqualTo(.4));
            Assert.That(reopened.History.Current.ModelRevision, Is.EqualTo(RoomState.BenchRevision));
            Assert.Throws<IOException>(() => first.Save(history, 1));

            File.WriteAllText(Path.Combine(folder, "room.pending.json"), "{\"Version\":1}");
            Assert.That(first.Load().Revision, Is.EqualTo(2));
            File.WriteAllText(Path.Combine(folder, "room.json"), "incomplete");
            var backup = first.Load();
            Assert.That(backup.Recovered, Is.True);
            Assert.That(backup.Revision, Is.EqualTo(1));
            Assert.That(backup.History.Current.Finish, Is.EqualTo(FloorFinish.Walnut));
            Assert.Throws<InvalidDataException>(() => first.Save(backup.History, backup.Revision));
            Assert.That(File.ReadAllText(Path.Combine(folder, "room.json")), Is.EqualTo("incomplete"));
        }

        [Test]
        public void FutureSchemaIsProtectedEvenWithPreviousSave()
        {
            var store = new RoomSaveStore(folder);
            var history = new RoomHistory(Sample);
            store.Save(history, 0);
            store.Save(history, 1);
            string backup = Path.Combine(folder, "room.previous.json");
            byte[] previous = File.ReadAllBytes(backup);
            const string future = "{\"Version\":8,\"Revision\":3}";
            string primary = Path.Combine(folder, "room.json");
            File.WriteAllText(primary, future);
            Assert.Throws<NotSupportedException>(() => store.Load());
            Assert.Throws<NotSupportedException>(() => store.Save(history, 2));
            Assert.That(File.ReadAllText(primary), Is.EqualTo(future));
            Assert.That(File.ReadAllBytes(backup), Is.EqualTo(previous));
            Assert.That(File.Exists(Path.Combine(folder, "room.pending.json")), Is.False);
        }
    }
}
