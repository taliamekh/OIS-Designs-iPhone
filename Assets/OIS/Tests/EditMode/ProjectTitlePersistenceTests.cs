using System;
using System.IO;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class ProjectTitlePersistenceTests
    {
        string folder;
        [SetUp] public void CreateFolder() => folder = Path.Combine(Path.GetTempPath(), "ois-project-title-" + Guid.NewGuid().ToString("N"));
        [TearDown] public void Cleanup()
        {
            string absolute = Path.GetFullPath(folder);
            Assert.That(absolute.StartsWith(Path.Combine(Path.GetFullPath(Path.GetTempPath()), "ois-project-title-"), StringComparison.OrdinalIgnoreCase));
            if (Directory.Exists(absolute)) Directory.Delete(absolute, true);
        }

        [TestCase(false)] [TestCase(true)]
        public void ProjectRenameNeverChangesRoomBytesHistoryIdentityOrLegacyContent(bool legacy)
        {
            var home = new RoomSaveStore(folder);
            var store = home.ForProject("room-fixed-identity");
            if (legacy) store.Save(new RoomHistory(new RoomState(5, 4, 3)), 0);
            else store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(5, 4, 3))), 0);
            string primary = Path.Combine(folder, "projects", "p-room-fixed-identity", "room.json");
            var before = File.ReadAllBytes(primary);
            var opened = store.Load();
            string roomName = opened.Floor.Current.Rooms[0].Name;
            string roomId = opened.Floor.Current.Rooms[0].Id;
            Assert.That(store.ReadProjectTitle(roomName), Is.EqualTo(roomName));
            store.SaveProjectTitle("My entire house");
            Assert.That(store.ReadProjectTitle(roomName), Is.EqualTo("My entire house"));
            store.SaveProjectTitle("A new title <home> 🏠");
            Assert.That(store.ReadProjectTitle(roomName), Is.EqualTo("A new title <home> 🏠"));
            var restored = store.Load();
            Assert.That(restored.Revision, Is.EqualTo(opened.Revision));
            Assert.That(restored.Floor.Current.Rooms[0].Name, Is.EqualTo(roomName));
            Assert.That(restored.Floor.Current.Rooms[0].Id, Is.EqualTo(roomId));
            Assert.That(File.ReadAllBytes(primary), Is.EqualTo(before));
            Assert.That(Directory.GetDirectories(Path.Combine(folder, "projects")).Length, Is.EqualTo(1));
        }

        [Test]
        public void DraftAndImportedLegacyTitlesAreIndependentWithRecoverableMetadata()
        {
            var store = new RoomSaveStore(folder);
            store.SaveDraft(new RoomSaveStore.DraftSession(new RoomDraft("draft", "Bedroom", RoomShape.Drawn,
                Array.Empty<PlanPoint>(), null), null, null, 0, false));
            File.WriteAllText(Path.Combine(folder, "title.txt"), "Old imported plan");
            var draft = File.ReadAllBytes(Path.Combine(folder, "draft.json"));
            Assert.That(store.ReadProjectTitle("Bedroom"), Is.EqualTo("Old imported plan"));
            store.SaveProjectTitle("Renamed house");
            store.SaveProjectTitle("Latest house");
            File.WriteAllText(Path.Combine(folder, "project.json"), "truncated {");
            Assert.That(store.ReadProjectTitle("Bedroom"), Is.EqualTo("Renamed house"));
            Assert.That(store.LoadDraft().Draft.Name, Is.EqualTo("Bedroom"));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "draft.json")), Is.EqualTo(draft));
            Assert.That(File.ReadAllText(Path.Combine(folder, "title.txt")), Is.EqualTo("Old imported plan"));
        }

        [TestCase("")] [TestCase("  ")] [TestCase("one\ntwo")]
        public void InvalidNamesDoNotPublishMetadata(string title)
        {
            var store = new RoomSaveStore(folder);
            Assert.Throws<ArgumentException>(() => store.SaveProjectTitle(title));
            Assert.That(Directory.Exists(folder), Is.False);
        }
    }
}
