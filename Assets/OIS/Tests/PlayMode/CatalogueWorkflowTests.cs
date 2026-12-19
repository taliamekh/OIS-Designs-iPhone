using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // NUnit runs TearDown even when a yielded nested coroutine fails before its
    // parent iterator is disposed. Keep shared preferences outside that iterator.
    public abstract class CataloguePreferenceFixture
    {
        string catalogueKey, catalogue;
        bool hadCatalogue;
        string paint;
        bool hadPaint;
        InputSettings.UpdateMode inputUpdate;
        InputSettings.BackgroundBehavior inputBackground;
        InputSettings.EditorInputBehaviorInPlayMode inputEditor;
        bool inputRunInBackground;
        int[] inputDevices;
        System.Collections.Generic.Dictionary<string, int?> commonPreferences;

        [SetUp]
        public void CaptureCataloguePreference()
        {
            catalogueKey = MeasuredOverlay.CataloguePreferenceKey;
            hadCatalogue = PlayerPrefs.HasKey(catalogueKey);
            catalogue = PlayerPrefs.GetString(catalogueKey);
            hadPaint = PlayerPrefs.HasKey(MeasuredOverlay.PaintKey);
            paint = PlayerPrefs.GetString(MeasuredOverlay.PaintKey);
            var settings = InputSystem.settings;
            (inputUpdate, inputBackground, inputEditor) = (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode);
            inputRunInBackground = Application.runInBackground;
            inputDevices = InputSystem.devices.Select(device => device.deviceId).ToArray();
            commonPreferences = new[] { MeasuredOverlay.UnitKey, MeasuredOverlay.FurnitureGridKey, MeasuredOverlay.QuickMoveKey }
                .ToDictionary(key => key, key => PlayerPrefs.HasKey(key) ? (int?)PlayerPrefs.GetInt(key) : null);
        }

        [TearDown]
        public void RestoreCataloguePreference()
        {
            if (hadCatalogue) PlayerPrefs.SetString(catalogueKey, catalogue);
            else PlayerPrefs.DeleteKey(catalogueKey);
            if (hadPaint) PlayerPrefs.SetString(MeasuredOverlay.PaintKey, paint);
            else PlayerPrefs.DeleteKey(MeasuredOverlay.PaintKey);
            foreach (var pair in commonPreferences)
                if (pair.Value.HasValue) PlayerPrefs.SetInt(pair.Key, pair.Value.Value); else PlayerPrefs.DeleteKey(pair.Key);
            var input = Object.FindAnyObjectByType<RoomInput>();
            if (input) input.enabled = false;
            foreach (var device in InputSystem.devices.Where(device => !device.native && !inputDevices.Contains(device.deviceId) &&
                device is Touchscreen or Keyboard or Mouse).ToArray()) InputSystem.RemoveDevice(device);
            var settings = InputSystem.settings;
            (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode) = (inputUpdate, inputBackground, inputEditor);
            Application.runInBackground = inputRunInBackground;
            PlayerPrefs.Save();
        }
    }

    public sealed class CatalogueWorkflowTests : CataloguePreferenceFixture
    {
        static readonly string[] Phones = { "320 stress", "13", "13 Pro Max" };

        [UnityTest]
        public IEnumerator CatalogueFiltersPreviewAndPlacedFinishes([ValueSource(nameof(Phones))] string phone)
        {
            var files = TestFolder();
            var window = (Screen.width, Screen.height, Screen.fullScreenMode);
            var profile = PhoneLayoutTests.ProfileFor(phone);
            string evidence = Application.isEditor ? null : Environment.GetEnvironmentVariable("OIS_PHASE9_CAPTURE");
            string preferenceKey = MeasuredOverlay.CataloguePreferenceKey;
            string preferences = PlayerPrefs.GetString(preferenceKey, "");
            int unit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            try
            {
                PlayerPrefs.DeleteKey(preferenceKey);
                PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
                if (!string.IsNullOrEmpty(evidence))
                {
                    Screen.SetResolution(profile.Width, profile.Height, FullScreenMode.Windowed);
                    for (int i = 0; i < 30 && (Screen.width != profile.Width || Screen.height != profile.Height); ++i)
                        yield return null;
                }
                if (phone == "13" && !string.IsNullOrEmpty(evidence))
                {
                    string target = Path.Combine(evidence, "fixture");
                    Directory.CreateDirectory(target);
                    Seed(target);
                }
                var store = Seed(files);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var overlay = preview.Overlay;
                overlay.PreviewProfile = profile;
                project.UseStore(store);
                yield return Press("Settings");
                yield return Press("Done");
                yield return Press("Open saved room");
                yield return WaitForModel(project, "chaise");
                yield return Press("3D");
                yield return Press("Furnish");
                Search("chaise return sofa");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Preview Chaise return sofa")
                    ?.GetComponentInChildren<RawImage>()?.texture != null);
                yield return Capture("compact");
                Search("");
                yield return Press("Expand furniture");

                var list = GameObject.Find("Sheet body").GetComponent<ScrollRect>();
                Canvas.ForceUpdateCanvases();
                list.StopMovement();
                list.verticalNormalizedPosition = .48f;
                Button chosen = null;
                yield return CatalogueImportTests.Until(() =>
                {
                    var viewport = PhoneLayoutTests.BoundsInWindow(list.viewport);
                    chosen = Object.FindObjectsByType<Button>().FirstOrDefault(button =>
                        button.name.StartsWith("Preview ", StringComparison.Ordinal) &&
                        viewport.Contains(PhoneLayoutTests.BoundsInWindow(button.transform).center));
                    return chosen != null && Mathf.Abs(list.verticalNormalizedPosition - .48f) < .01f;
                });
                string previousResult = chosen.name;
                // Click a real row in a scrolled window, then come back without moving it.
                yield return Press(previousResult);
                string scrolledItem = overlay.PendingFurniture.Id;
                var scrolledInsertion = project.Floor;
                yield return Press("Back to furniture");
                Assert.That(project.Floor, Is.SameAs(scrolledInsertion));
                Assert.That(project.Furniture(scrolledItem), Is.Not.Null);
                Assert.That(GameObject.Find("Sheet body").GetComponent<ScrollRect>().verticalNormalizedPosition,
                    Is.EqualTo(.48f).Within(.01f));
                Assert.That(GameObject.Find(previousResult), Is.Not.Null);
                yield return Press("Close Furniture"); yield return Press("Undo");
                Assert.That(project.Furniture(scrolledItem), Is.Null, "The selection, not Back, owns insertion history.");
                yield return Press("Furnish");
                GameObject.Find("Sheet body").GetComponent<ScrollRect>().verticalNormalizedPosition = 1;
                yield return null;
                yield return Capture("expanded");

                Search("woven headboard");
                yield return Press("Filter furniture");
                yield return Pick("Category", "Beds");
                yield return Pick("Theme", "Coastal Linen");
                yield return Pick("Bed size", "King");
                yield return Press("Results");
                Assert.That(GameObject.Find("Preview Woven headboard bed"), Is.Null);
                yield return Press("Save favourite Woven headboard bed — King");
                yield return Press("Favourites");
                yield return Capture("catalogue");
                yield return Press("Preview Woven headboard bed — King");
                yield return ModelReady();
                var king = overlay.PendingFurniture.Asset;
                Assert.That(king.Entry.BedSize, Is.EqualTo("king"));
                yield return Press("2D");
                var title = GameObject.Find("Placement name").GetComponentInChildren<TMP_Text>();
                title.ForceMeshUpdate();
                Assert.That(title.isTextTruncated, Is.False,
                    "The preview title keeps the King size visible on compact screens.");
                yield return Capture("king-plan");
                yield return Press("3D");
                yield return Capture("king-orbit");
                yield return Press("Delete");
                Assert.That(GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text, Is.EqualTo("woven headboard"));
                Assert.That(GameObject.Find("Remove favourite Woven headboard bed — King"), Is.Not.Null);
                yield return Press("Preview Woven headboard bed — King");
                yield return ModelReady();
                yield return PhoneLayoutTests.TapAwayToKeepFurniture(selectAfter: true);
                Assert.That(project.Furniture(preview.FurnitureId).Revision, Is.EqualTo(king.Revision));
                yield return Press("Undo");
                yield return Press("Furnish");
                yield return Press("Filter furniture");
                yield return Press("Clear filters");
                yield return Press("Recent furniture");
                Assert.That(GameObject.Find("Preview Woven headboard bed — King"), Is.Not.Null);
                yield return Press("Filter furniture");
                yield return Press("Clear filters");
                yield return Pick("Bed size", "Queen");
                yield return Press("Results");
                Search("woven headboard bed");
                yield return Press("Preview Woven headboard bed");
                yield return ModelReady();
                var queen = overlay.PendingFurniture.Asset;
                Assert.That(queen.Entry.BedSize, Is.EqualTo("queen"));
                Assert.That(king.Width - queen.Width, Is.GreaterThan(.39));
                yield return Capture("queen-orbit");
                yield return Press("Delete");
                yield return Press("Filter furniture");
                yield return Press("Clear filters");
                yield return Pick("Bed type", "Bunk");
                yield return Pick("Bed size", "Twin");
                yield return Press("Results");
                Search("pullout third bunk");
                yield return Press("Preview Pullout third bunk");
                yield return ModelReady();
                Assert.That(overlay.PendingFurniture.Asset.Entry.BedType, Is.EqualTo("bunk"));
                yield return Press("Delete");
                yield return Press("Filter furniture");
                yield return Press("Clear filters");
                yield return Pick("Bed type", "Loft");
                yield return Press("Results");
                Search("desk under loft");
                yield return Press("Preview Desk under loft");
                yield return ModelReady();
                Assert.That(overlay.PendingFurniture.Asset.Entry.BedType, Is.EqualTo("loft"));
                yield return Press("Delete");

                yield return Press("Filter furniture");
                yield return Press("Clear filters");
                yield return Pick("Filter room", "Living");
                yield return Pick("Category", "Seating");
                yield return Pick("Subtype", "Chaise Sectional");
                yield return Pick("Material", "Wood");
                yield return Pick("Colour", "Mist blue");
                yield return Capture("filters");
                var maximum = GameObject.Find("Maximum width").GetComponent<TMP_InputField>();
                PhoneLayoutTests.CheckTarget(maximum);
                maximum.text = "2.20";
                yield return Press("Results");
                Search("chaise return sofa");
                Assert.That(GameObject.Find("Preview Chaise return sofa"), Is.Null);
                yield return Press("Filter furniture");
                GameObject.Find("Maximum width").GetComponent<TMP_InputField>().text = "2.30";
                yield return Press("Results");
                Search("chaise return sofa");
                yield return Press("2D");
                yield return Press("Preview Chaise return sofa");
                yield return ModelReady();
                Assert.That(overlay.PendingFurniture.Asset.Entry.Slots, Does.Contain("fabric"));
                yield return Press("Furniture finishes");
                yield return Press("Slot fabric");
                yield return Press("Sage");
                Assert.That(overlay.PendingFurniture.SlotColours["fabric"], Is.EqualTo("80947B"));
                yield return Press("Done with finishes");
                yield return PhoneLayoutTests.TapAwayToKeepFurniture(selectAfter: true);
                string id = preview.FurnitureId;
                yield return WaitForModel(project, id);
                AssertDistinctTint(project, id);
                yield return Press("3D");
                yield return Capture("two-finishes");
                yield return Press("Lock furniture");
                Assert.That(project.Furniture(id).Locked, Is.True);
                Assert.That(GameObject.Find("Remove furniture"), Is.Null);
                yield return Press("Save");
                yield return Press("Projects");
                Assert.That(FurniturePayload.Shared.ModelCount, Is.Zero);
                Assert.That(FurniturePayload.Shared.ThumbnailCount, Is.Zero);
                yield return Press("Open saved room");
                yield return WaitForModel(project, id);
                Assert.That(project.Furniture(id).Locked, Is.True);
                Assert.That(store.Load().Floor.Current.Rooms[0].Furniture.Single(item => item.Id == id).Revision,
                    Is.EqualTo(Asset("chaise-return-sofa").Revision));
                AssertDistinctTint(project, id);
                Assert.That(project.CanUndo, Is.True);
                yield return Press("Undo");
                Assert.That(project.Furniture(id).Locked, Is.False);
                preview.SelectFurniture(id);
                yield return Press("Remove furniture");
                Assert.That(project.FurnitureTransform(id), Is.Null);
                Assert.That(FurniturePayload.Shared.ModelCount, Is.EqualTo(3), "The original sofa still owns its shared model.");



                IEnumerator ModelReady()
                {
                    string addedId = overlay.PendingFurniture.Id;
                    return CatalogueImportTests.Until(() => project.FurnitureReady(addedId));
                }
                IEnumerator Capture(string state) => CatalogueWorkflowTests.Capture(evidence, phone, state);
            }
            finally
            {
                if (preferences.Length == 0) PlayerPrefs.DeleteKey(preferenceKey);
                else PlayerPrefs.SetString(preferenceKey, preferences);
                if (unit < 0) PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
                else PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, unit);
                PlayerPrefs.Save();
                if (!string.IsNullOrEmpty(evidence)) Screen.SetResolution(window.width, window.height, window.fullScreenMode);
                Directory.Delete(files, true);
            }
        }

        [UnityTest]
        public IEnumerator CatalogueTransitionsReleaseModelAndThumbnailLeases()
        {
            var files = TestFolder();
            string evidence = Application.isEditor ? null : Environment.GetEnvironmentVariable("OIS_PHASE9_CAPTURE");
            try
            {
                var store = Seed(files);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(store);
                yield return Press("Settings");
                yield return Press("Done");
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
                var payload = FurniturePayload.Shared;
                var allocated = new List<long>();
                var privateBytes = new List<long>();
                double coldProjectMs = 0, coldCatalogueMs = 0, coldPreviewMs = 0;
                var timer = new Stopwatch();

                for (int i = 0; i < 10; ++i)
                {
                    timer.Restart();
                    yield return Press("Open saved room");
                    yield return WaitForModel(project, "chaise");
                    yield return WaitForModel(project, "table");
                    yield return WaitForModel(project, "hutch");
                    if (i == 0) coldProjectMs = timer.Elapsed.TotalMilliseconds;
                    Assert.That(payload.ModelCount, Is.EqualTo(3));

                    timer.Restart();
                    yield return Press("Furnish");
                    Search("desk under loft");
                    yield return CatalogueImportTests.Until(() => GameObject.Find("Preview Desk under loft")
                        ?.GetComponentInChildren<RawImage>()?.texture != null);
                    if (i == 0) coldCatalogueMs = timer.Elapsed.TotalMilliseconds;
                    Assert.That(payload.ModelCount, Is.EqualTo(3));
                    Assert.That(payload.ThumbnailCount, Is.LessThanOrEqualTo(8));

                    timer.Restart();
                    yield return Press("Preview Desk under loft");
                    string addedId = preview.Overlay.PendingFurniture.Id;
                    yield return CatalogueImportTests.Until(() => project.FurnitureReady(addedId));
                    if (i == 0) coldPreviewMs = timer.Elapsed.TotalMilliseconds;
                    Assert.That(payload.ModelCount, Is.EqualTo(4));
                    Assert.That(payload.ThumbnailCount, Is.Zero);
                    yield return Press("Delete");
                    Assert.That(project.Furniture(addedId), Is.Null, "Only explicit Delete releases the added instance.");
                    Assert.That(payload.ModelCount, Is.EqualTo(3));
                    yield return Press("Close Furniture");
                    yield return Press("Projects");
                    yield return Press("Discard changes");
                    Assert.That(payload.ModelCount, Is.Zero);
                    Assert.That(payload.ThumbnailCount, Is.Zero);
                    yield return null;
                    allocated.Add(Profiler.GetTotalAllocatedMemoryLong());
                    privateBytes.Add(PrivateBytes());
                }

                string observations = FormattableString.Invariant(
                    $"Fixture 7.4 × 6.8 × 2.8 m, one room, three resident furnishings, swing door and window\n{SystemInfo.operatingSystem}; {SystemInfo.processorType}; {SystemInfo.graphicsDeviceName}; {SystemInfo.graphicsDeviceType}\nFirst room open/READY ms={coldProjectMs:F0}; first filtered thumbnail ms={coldCatalogueMs:F0}; first loft preview ms={coldPreviewMs:F0}");
                observations += "\nUnity allocator bytes after ten closes=" + string.Join(", ", allocated);
                observations += "\nProcess private bytes after ten closes=" + string.Join(", ", privateBytes);
                TestContext.WriteLine(observations);
                if (!string.IsNullOrEmpty(evidence))
                {
                    Directory.CreateDirectory(evidence);
                    File.WriteAllText(Path.Combine(evidence, "windows-transitions.txt"), observations);
                }
            }
            finally { Directory.Delete(files, true); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessCounters
        {
            public uint Length, PageFaults;
            public UIntPtr PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool;
            public UIntPtr PageFile, PeakPageFile, PrivateUsage;
        }

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("psapi.dll")]
        static extern bool GetProcessMemoryInfo(IntPtr process, out ProcessCounters counters, uint size);

        internal static long PrivateBytes()
        {
            if (Application.platform is not (RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor)) return 0;
            return GetProcessMemoryInfo(GetCurrentProcess(), out var counters, (uint)Marshal.SizeOf<ProcessCounters>())
                ? (long)counters.PrivateUsage.ToUInt64() : 0;
        }
        static FurnitureAsset Asset(string suffix) =>
            FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.design." + suffix);

        static RoomSaveStore Seed(string folder)
        {
            var store = new RoomSaveStore(folder);
            if (store.HasSave) return store;
            var room = new PlanRoom("catalogue-room", "Catalogue living room", RoomShape.Rectangle, default, new(7.4, 6.8, 2.8));
            var plan = new FloorPlan(new[] { room })
                .WithFurniture(room.Id, new FurnitureItem("chaise", Asset("chaise-return-sofa").Revision, new(-1.7, 2.37), 0))
                .WithFurniture(room.Id, new FurnitureItem("table", Asset("oval-trestle-coffee").Revision, new(-1.7, .76), 0))
                .WithFurniture(room.Id, new FurnitureItem("hutch", Asset("glass-display-hutch").Revision, new(2.6, 2.7), 0));
            var south = plan.Walls().Single(wall => wall.Faces[0].Edge == 0);
            var north = plan.Walls().Single(wall => wall.Faces[0].Edge == 2);
            plan = plan.WithOpening(PlanOpening.OnWall("catalogue-door", south, south.Faces[0], OpeningKind.SingleSwing, 1.1, .9, 2.1))
                .WithOpening(PlanOpening.OnWall("catalogue-window", north, north.Faces[0], OpeningKind.Window, 3.5, 1.45, 1.05, .94));
            Assert.That(plan.Validate(), Is.Null);
            store.Save(new FloorHistory(plan), 0);
            return store;
        }

        static IEnumerator WaitForModel(MeasuredProject project, string id) => CatalogueImportTests.Until(() =>
            project.FurnitureTransform(id)?.GetComponentInChildren<MeshRenderer>() != null);

        static void AssertDistinctTint(MeasuredProject project, string id)
        {
            var item = project.Furniture(id);
            Assert.That(item.SlotColours["fabric"], Is.EqualTo("80947B"));
            var (tinted, index) = Fabric(project.FurnitureTransform(id));
            var (untinted, same) = Fabric(project.FurnitureTransform("chaise"));
            Assert.That(tinted.sharedMaterials[index], Is.SameAs(untinted.sharedMaterials[same]));
            var block = new MaterialPropertyBlock();
            tinted.GetPropertyBlock(block, index);
            Assert.That(block.GetVector("baseColorFactor").y, Is.EqualTo(148f / 255).Within(.001));
            untinted.GetPropertyBlock(block, same);
            Assert.That(block.isEmpty, Is.True);

            static (Renderer renderer, int index) Fabric(Transform root)
            {
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                {
                    int index = Array.FindIndex(renderer.sharedMaterials, material => material.name == "fabric");
                    if (index >= 0) return (renderer, index);
                }
                throw new AssertionException("The named fabric slot is missing.");
            }
        }

        static string TestFolder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ois-catalogue-" +
            Guid.NewGuid().ToString("N"))).FullName;

        static IEnumerator Pick(string facet, string value)
        {
            yield return Press(facet);
            yield return Press(value);
        }

        static IEnumerator Press(string button) => PhoneLayoutTests.Press(button);

        static void Search(string text) => GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = text;

        static IEnumerator Capture(string folder, string phone, string state)
        {
            if (string.IsNullOrEmpty(folder)) yield break;
            yield return new WaitForEndOfFrame();
            var frame = PhoneLayoutTests.ProfileFor(phone).Fit(new Rect(0, 0, Screen.width, Screen.height));
            var image = new Texture2D(Mathf.RoundToInt(frame.width), Mathf.RoundToInt(frame.height), TextureFormat.RGB24, false);
            image.ReadPixels(frame, 0, 0);
            image.Apply();
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, phone.Replace(' ', '-') + "-" + state + ".png"), image.EncodeToPNG());
            Object.Destroy(image);
        }
    }
}
