using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class LatencyCatalogueTests : CataloguePreferenceFixture
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        string folder;
        MeasuredOverlay ownedOverlay;

        [TearDown]
        public void CleanupFiles()
        {
            if (ownedOverlay) ownedOverlay.enabled = false;
            ownedOverlay = null;
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Test]
        public void CompletedReadsAreReusedWithinTheBoundAndEvictTheLeastRecentlyReleased()
        {
            var files = new FurniturePayload.SharedFiles<object>();
            var disposed = new List<object>();
            int reads = 0;
            using var retention = files.RetainCompleted(2);
            var a = Open("a"); var first = a.Ready.Result; a.Dispose();
            var b = Open("b"); var second = b.Ready.Result; b.Dispose();
            Assert.That(files.Count, Is.Zero, "Retained completed previews do not own an active row lease.");
            Assert.That(files.RetainedCount, Is.EqualTo(2));
            var again = Open("a");
            Assert.That(again.Ready.Result, Is.SameAs(first));
            Assert.That(a.Released, Is.True, "A reused backing texture cannot revive the old row's stale-result guard.");
            Assert.That(files.Count, Is.EqualTo(1));
            again.Dispose();
            var c = Open("c"); c.Dispose();
            Assert.That(files.RetainedCount, Is.EqualTo(2));
            CollectionAssert.AreEqual(new[] { second }, disposed);
            Assert.That(reads, Is.EqualTo(3));
            retention.Dispose();
            Assert.That(files.Count, Is.Zero);
            Assert.That(files.RetainedCount, Is.Zero);
            Assert.That(disposed.Count, Is.EqualTo(3));

            FurniturePayload.SharedFiles<object>.Lease Open(string key) =>
                files.Open(key, _ => { reads++; return Task.FromResult(new object()); }, disposed.Add);
        }

        [Test]
        public void EndingRetentionDisposesDormantReadsAndKeepsLiveLeaseOwnership()
        {
            var files = new FurniturePayload.SharedFiles<object>();
            var disposed = new List<object>();
            var retention = files.RetainCompleted(2);
            var live = files.Open("live", _ => Task.FromResult(new object()), disposed.Add);
            var dormant = files.Open("dormant", _ => Task.FromResult(new object()), disposed.Add);
            dormant.Dispose();
            retention.Dispose(); retention.Dispose();
            Assert.That(files.Count, Is.EqualTo(1));
            Assert.That(files.RetainedCount, Is.Zero);
            CollectionAssert.AreEqual(new[] { dormant.Ready.Result }, disposed);
            live.Dispose();
            CollectionAssert.AreEquivalent(new[] { dormant.Ready.Result, live.Ready.Result }, disposed);
            Assert.That(files.Count, Is.Zero);
        }

        [Test]
        public void PendingAndFaultedReadsStillReleaseImmediatelyAndNeverEnterRetention()
        {
            var files = new FurniturePayload.SharedFiles<object>();
            using var retention = files.RetainCompleted(16);
            var completion = new TaskCompletionSource<object>();
            CancellationToken observed = default;
            int disposed = 0;
            var pending = files.Open("pending", token =>
            {
                observed = token;
                token.Register(() => completion.TrySetCanceled());
                return completion.Task;
            }, _ => disposed++);
            pending.Dispose();
            Assert.That(pending.Released, Is.True);
            Assert.That(observed.IsCancellationRequested, Is.True);
            Assert.That(pending.Ready.IsCanceled, Is.True);
            var faulted = files.Open("faulted", _ => Task.FromException<object>(new IOException("fixture")),
                _ => disposed++);
            faulted.Dispose();
            Assert.That(files.Count, Is.Zero);
            Assert.That(files.RetainedCount, Is.Zero);
            Assert.That(disposed, Is.Zero);
        }

        [UnityTest]
        public IEnumerator AReadCompletingAfterItsLastLeaseWasReleasedIsDisposed()
        {
            var files = new FurniturePayload.SharedFiles<object>();
            using var retention = files.RetainCompleted(16);
            var completion = new TaskCompletionSource<object>();
            object disposed = null;
            var read = files.Open("late", _ => completion.Task, value => disposed = value);
            read.Dispose();
            var resource = new object();
            completion.SetResult(resource);
            yield return CatalogueImportTests.Until(() => disposed != null);
            Assert.That(disposed, Is.SameAs(resource));
            Assert.That(read.Released, Is.True);
            Assert.That(files.Count, Is.Zero);
            Assert.That(files.RetainedCount, Is.Zero);
        }

        [Test]
        public void DefaultSharedFilesKeepModelStyleImmediateDisposalAndSharing()
        {
            var files = new FurniturePayload.SharedFiles<object>();
            int loads = 0, releases = 0;
            var a = Open(); var b = Open();
            Assert.That(a.Ready, Is.SameAs(b.Ready));
            a.Dispose(); Assert.That(releases, Is.Zero);
            b.Dispose(); Assert.That(releases, Is.EqualTo(1));
            var c = Open();
            Assert.That(c.Ready.Result, Is.Not.SameAs(a.Ready.Result));
            c.Dispose();
            Assert.That(loads, Is.EqualTo(2));
            Assert.That(releases, Is.EqualTo(2));
            Assert.That(files.Count, Is.Zero);
            Assert.That(files.RetainedCount, Is.Zero);

            FurniturePayload.SharedFiles<object>.Lease Open() => files.Open("model",
                _ => { loads++; return Task.FromResult(new object()); }, _ => releases++);
        }

        [UnityTest]
        public IEnumerator ReverseScrollReusesCompletedTexturesRefilterInvalidatesRowsAndPageExitReleasesAll()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-latency-catalogue-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(7.4, 6.8, 2.8))), 0);
            var saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var overlay = ownedOverlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room"); yield return PhoneLayoutTests.Press("Furnish");
            yield return PhoneLayoutTests.Press("Expand furniture");
            var list = GameObject.Find("Sheet body").GetComponent<ScrollRect>();
            list.StopMovement(); list.verticalNormalizedPosition = 1;
            yield return CatalogueImportTests.Until(Ready);
            var initial = Active().Where(row => row.asset.Entry != null).ToDictionary(row => row.asset.CatalogueId, row => row.image.texture);
            Assert.That(initial.Count, Is.GreaterThan(0));
            for (int step = 1; step <= 8; ++step) yield return Visit(step);
            for (int step = 7; step >= 0; --step) yield return Visit(step);
            foreach (var row in Active().Where(row => row.asset.Entry != null))
                Assert.That(row.image.texture, Is.SameAs(initial[row.asset.CatalogueId]), "Reverse scrolling reuses the completed texture for " + row.asset.CatalogueId);

            var search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
            search.text = "chaise return sofa";
            yield return CatalogueImportTests.Until(Ready);
            Assert.That(Active().Single().asset.CatalogueId, Is.EqualTo("ois.design.chaise-return-sofa"));
            search.text = "glass display hutch";
            yield return CatalogueImportTests.Until(Ready);
            Assert.That(Active().Single().asset.CatalogueId, Is.EqualTo("ois.design.glass-display-hutch"),
                "Two one-result queries have the same visible range; filtering must still rebind its asset.");
            Assert.That(FurniturePayload.Shared.RetainedThumbnailCount, Is.LessThanOrEqualTo(16));
            Assert.That(FurniturePayload.Shared.ModelCount, Is.Zero);
            yield return PhoneLayoutTests.Press("Close Furniture");
            Assert.That(FurniturePayload.Shared.ThumbnailCount, Is.Zero);
            Assert.That(FurniturePayload.Shared.RetainedThumbnailCount, Is.Zero);
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));

            IEnumerator Visit(int step)
            {
                float range = list.content.rect.height - list.viewport.rect.height;
                Assert.That(range, Is.GreaterThan(8 * 164));
                list.StopMovement(); list.verticalNormalizedPosition = 1 - step * 164f / range;
                yield return null;
                yield return CatalogueImportTests.Until(Ready);
                Assert.That(FurniturePayload.Shared.RetainedThumbnailCount, Is.LessThanOrEqualTo(16));
            }

            bool Ready() => Active().Any() && Active().All(row => row.asset.Entry == null || row.image.texture);
            IEnumerable<(FurnitureAsset asset, RawImage image)> Active()
            {
                var rows = (IList)typeof(MeasuredOverlay).GetField("furnitureRows", Private).GetValue(overlay);
                foreach (var row in rows)
                {
                    var type = row.GetType();
                    if (!((RectTransform)type.GetField("Rect", Private).GetValue(row)).gameObject.activeInHierarchy) continue;
                    yield return ((FurnitureAsset)type.GetField("Asset", Private).GetValue(row),
                        (RawImage)type.GetField("Thumbnail", Private).GetValue(row));
                }
            }
        }
    }
}
