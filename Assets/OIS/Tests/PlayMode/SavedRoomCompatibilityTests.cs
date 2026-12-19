using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Ois.RoomPreview.Tests
{
    public sealed class SavedRoomCompatibilityTests : CataloguePreferenceFixture
    {
        // Opt-in, read-only audit of a preserved COPY. Never writes/re-saves/migrates user rooms.
        [UnityTest]
        public IEnumerator PreservedCopiesLoadWithCurrentProfilesWithoutChangingBytes()
        {
            string root = Environment.GetEnvironmentVariable("OIS_PRESERVED_SAVE_COPY");
            if (string.IsNullOrEmpty(root)) Assert.Ignore("No preserved save copy requested.");
            Assert.That(Directory.Exists(root), Is.True);
            var bytes = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            int count = 0;
            foreach (string path in bytes.Keys.Where(path => Path.GetFileName(path) == "room.json"))
            {
                var store = new RoomSaveStore(Path.GetDirectoryName(path));
                TestContext.WriteLine("Opening preserved copy: " + Path.GetRelativePath(root, path));
                var opened = store.Load();
                Assert.That(opened, Is.Not.Null, path);
                foreach (var level in opened.Levels)
                foreach (var floor in level.UndoEntries.Concat(level.RedoEntries).Append(level.Current))
                    Assert.That(floor.Plan.Validate(), Is.Null, path);
                ++count;
            }
            foreach (string path in bytes.Keys.Where(path => Path.GetFileName(path) == "draft.json"))
                Assert.That(new RoomSaveStore(Path.GetDirectoryName(path)).LoadDraft(), Is.Not.Null, path);
            Assert.That(count, Is.GreaterThan(0));
            foreach (var file in bytes) Assert.That(File.ReadAllBytes(file.Key), Is.EqualTo(file.Value), file.Key);
            TestContext.WriteLine("Loaded preserved committed room stores: " + count + "; JSON bytes unchanged.");
        }
    }
}
