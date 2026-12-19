using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class ProjectDeletionStoreTests
    {
        const string Manual = "room-11111111111111111111111111111111";
        const string Imported = "plan-22222222222222222222222222222222";
        string folder, root;
        RoomSaveStore home;

        [SetUp] public void Prepare()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-project-deletion-" + Guid.NewGuid().ToString("N"));
            root = Path.Combine(folder, "store"); home = new RoomSaveStore(root);
            Seed(home); Seed(home.ForProject(Manual)); Seed(home.ForProject(Imported));
            File.WriteAllText(Path.Combine(folder, "original-upload.png"), "external upload must survive");
            File.WriteAllText(Path.Combine(folder, "shared-catalogue.bin"), "shared data must survive");
        }
        [TearDown] public void Cleanup()
        {
            string resolved = Path.GetFullPath(folder);
            Assert.That(resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()) + "ois-project-deletion-", StringComparison.OrdinalIgnoreCase), Is.True);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
        static void Seed(RoomSaveStore store)
        {
            var floor = FloorPlan.FromMeasured(new RoomState(5, 4, 2.6));
            store.Save(new FloorHistory(floor, new[] { FloorPlan.FromMeasured(new RoomState(4, 4, 2.6)) },
                new[] { FloorPlan.FromMeasured(new RoomState(6, 4, 2.6)) }), 0);
            store.SaveProjectTitle("Synthetic project");
            Directory.CreateDirectory(store.ReferenceDirectory);
            File.WriteAllText(Path.Combine(store.ReferenceDirectory, "local-copy.png"), "owned reference copy");
        }
        [TestCase(null)] [TestCase(Manual)] [TestCase(Imported)]
        public void ArchiveAndRestartRecoveryPreserveEveryOriginalByteAndOtherProject(string id)
        {
            var target = id == null ? home : home.ForProject(id);
            var before = Bytes(folder);
            var opened = target.Load();
            var receipt = home.ArchiveProject(id);
            Assert.That(target.HasSave || target.HasDraft, Is.False);
            Assert.That(target.IsProjectArchived, Is.True);
            Assert.Throws<IOException>(() => target.Load());
            Assert.Throws<IOException>(() => target.Save(opened.Floor, opened.Revision));
            Assert.Throws<IOException>(() => target.SaveProjectTitle("stale writer"));
            OriginalsUnchanged(before);
            var restarted = new RoomSaveStore(root);
            var discovered = restarted.LastArchivedProject();
            Assert.That(discovered.ProjectId, Is.EqualTo(id)); Assert.That(discovered.Token, Is.EqualTo(receipt.Token));
            restarted.RestoreProject(discovered);
            Assert.That(target.HasSave, Is.True); Assert.That(target.IsProjectArchived, Is.False);
            var restored = target.Load();
            Assert.That(restored.Revision, Is.EqualTo(opened.Revision));
            Assert.That(restored.Floor.UndoEntries.Count, Is.EqualTo(1)); Assert.That(restored.Floor.RedoEntries.Count, Is.EqualTo(1));
            OriginalsUnchanged(before);
            Assert.That(Directory.Exists(Path.Combine(root, "projects")), Is.True);
            Assert.That(restarted.LastArchivedProject(), Is.Null);
        }
        [Test]
        public void DraftOnlySlotCanBeArchivedAndRestoredWithoutCreatingACommittedSave()
        {
            string id = "room-33333333333333333333333333333333";
            var slot = home.ForProject(id);
            slot.SaveDraft(new RoomSaveStore.DraftSession(new RoomDraft("draft", "Drawing", RoomShape.Drawn,
                new[] { new PlanPoint(1, 2) }, null), null, null, 0, false));
            var before = Bytes(folder); var receipt = home.ArchiveProject(id);
            Assert.That(slot.HasDraft || slot.HasSave, Is.False); OriginalsUnchanged(before);
            home.RestoreProject(receipt); Assert.That(slot.HasDraft, Is.True); Assert.That(slot.HasSave, Is.False);
            Assert.That(slot.LoadDraft().Draft.Name, Is.EqualTo("Drawing")); OriginalsUnchanged(before);
        }
        [TestCase("../outside")] [TestCase("phase11-demo")] [TestCase("unknown")]
        [TestCase("room-44444444444444444444444444444444")]
        public void UnknownTraversalAndBuiltinIdsAreRejectedWithoutAnyFileChange(string id)
        {
            var before = Bytes(folder);
            Assert.That(() => home.ArchiveProject(id), Throws.Exception);
            Assert.That(Bytes(folder).Keys, Is.EquivalentTo(before.Keys)); OriginalsUnchanged(before);
        }
        [Test]
        public void WrongStoreAndStaleReceiptCannotRestoreAnotherDeletion()
        {
            var receipt = home.ArchiveProject(Manual);
            Assert.Throws<ArgumentException>(() => new RoomSaveStore(Path.Combine(folder, "other-store")).RestoreProject(receipt));
            home.RestoreProject(receipt);
            var again = home.ArchiveProject(Manual); var before = Bytes(folder);
            Assert.Throws<IOException>(() => home.RestoreProject(receipt)); OriginalsUnchanged(before);
            Assert.That(home.ForProject(Manual).IsProjectArchived, Is.True);
            home.RestoreProject(again);
        }
        [Test]
        public void RelativeAndFilesystemRootStoresCannotBeDeletionTargets()
        {
            Assert.Throws<ArgumentException>(() => new RoomSaveStore("relative-store").ArchiveProject(null));
            Assert.Throws<ArgumentException>(() => new RoomSaveStore(Path.GetPathRoot(root)).ArchiveProject(null));
        }
        [Test]
        public void LinkedProjectDirectoryIsRejectedWithoutTouchingItsSyntheticExternalTarget()
        {
            string supplied = Environment.GetEnvironmentVariable("OIS_SWIPE_LINK_FIXTURE");
            if (string.IsNullOrEmpty(supplied)) Assert.Ignore("The bounded Windows runner supplies its own synthetic junction fixture.");
            Assert.That(Path.GetFullPath(supplied), Does.Contain("Logs" + Path.DirectorySeparatorChar + "project-swipe"));
            var before = Bytes(Path.Combine(supplied, "outside"));
            Assert.Throws<IOException>(() => new RoomSaveStore(Path.Combine(supplied, "store")).ArchiveProject(Manual));
            foreach (var entry in before) CollectionAssert.AreEqual(entry.Value, File.ReadAllBytes(entry.Key));
        }
        static Dictionary<string, byte[]> Bytes(string directory) => Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllBytes);
        static void OriginalsUnchanged(Dictionary<string, byte[]> expected)
        {
            foreach (var file in expected) CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key), file.Key);
        }
    }
}
