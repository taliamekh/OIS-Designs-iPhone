using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class PlanImportWorkflowTests
    {
        [UnityTest]
        public IEnumerator ImportKeypadKeepsEndpointsAndUnitsThroughCorrection()
        {
            string home = Path.Combine(Path.GetTempPath(), "ois-span-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            string key = MeasuredOverlay.UnitKey;
            bool hadPreference = PlayerPrefs.HasKey(key);
            int before = PlayerPrefs.GetInt(key);
            try
            {
                PlayerPrefs.SetInt(key, 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var overlay = Object.FindAnyObjectByType<RoomPreview>().Overlay;
                Object.FindAnyObjectByType<MeasuredProject>().UseStore(new RoomSaveStore(home));
                overlay.PreviewProfile = new PhoneLayout.Profile(320, 568, 0, 0);
                yield return PhoneLayoutTests.Press("New project");
                string pdf = Path.Combine(home, "Synthetic duplex.pdf");
                File.WriteAllText(pdf, "%PDF-1.4\nSynthetic keypad test.");
                overlay.StartPlanImport(new ExamplePages(pdf));
                yield return CatalogueImportTests.Until(() => GameObject.Find("Review level 1"));
                yield return PhoneLayoutTests.Press("Review level 1");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Known span"));
                yield return PhoneLayoutTests.Press("Known span");
                Tap(.2, .15); Tap(.8, .15);
                PhoneLayoutTests.CheckTarget(Field("Measurement"), reveal: false);
                yield return PhoneLayoutTests.Press("2×");
                yield return PhoneLayoutTests.Press("Import feet");
                yield return Enter("Key 1", "Key 8", "Keypad inches", "Key 3");
                Assert.That(Field("Measurement").text, Is.EqualTo("18' 3\""));
                yield return PhoneLayoutTests.Press("Import metres");
                Assert.That(Field("Measurement").text, Is.EqualTo("5.5626"));
                yield return Enter("Key 5", "Key .", "Key 5", "Key 6", "Key 2", "Key 6");
                Assert.That(Object.FindAnyObjectByType<PlanImportPreview>().Viewport.scale, Is.EqualTo(2));
                yield return PhoneLayoutTests.Press("Set length");
                yield return PhoneLayoutTests.Press("Fit");
                // The synthetic page is 400 × 300. Match the second span to the first one's scale.
                Tap(.2, .15); Tap(.2, .15 + .8 * 191 / 219);
                yield return PhoneLayoutTests.Press("Import feet");
                yield return Enter("Key 1", "Key 5");
                yield return PhoneLayoutTests.Press("Set length");
                Assert.That(GameObject.Find("Correct drawing proportions"), Is.Not.Null);
                Assert.That(Field("Measurement").text, Is.EqualTo("15' 0\""));
                yield return PhoneLayoutTests.Press("Known span");
                Assert.That(Field("Measurement").text, Is.EqualTo("18' 3\""));
                yield return PhoneLayoutTests.Press("Check span");
                yield return Enter("Keypad inches", "Key 1", "Key 1");
                Assert.That(Field("Measurement").text, Is.EqualTo("15' 11\""));
                yield return PhoneLayoutTests.Press("Set length");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Trace rooms manually"));
                Assert.That(GameObject.Find("Suggest").GetComponent<Button>().interactable, Is.True);
                Assert.That(PlayerPrefs.GetInt(key, -1), Is.Zero);
                yield return PhoneLayoutTests.Press("Back");
                yield return PhoneLayoutTests.Press("Back");
            }
            finally
            {
                if (hadPreference) PlayerPrefs.SetInt(key, before);
                else PlayerPrefs.DeleteKey(key);
                Directory.Delete(home, true);
            }

            static IEnumerator Enter(params string[] keys)
            {
                var field = Field("Measurement");
                var data = PhoneLayoutTests.CheckTarget(field);
                ExecuteEvents.Execute(field.gameObject, data, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(field.gameObject, data, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(field.gameObject, data, ExecuteEvents.pointerClickHandler);
                yield return null;
                Assert.That(GameObject.Find("Numeric keypad"), Is.Not.Null);
                foreach (string button in keys) yield return PhoneLayoutTests.Press(button);
                yield return PhoneLayoutTests.Press("Keypad Done");
                Assert.That(GameObject.Find("Numeric keypad"), Is.Null);
            }
        }

        [UnityTest]
        public IEnumerator ReviewTwoPagesThenTraceSaveEditAndReopenThroughProjects()
        {
            string home = Path.Combine(Path.GetTempPath(), "ois-plan-workflow-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                project.UseStore(new RoomSaveStore(home));
                Assert.That(project.Create(MeasuredProject.Sample), Is.True);
                Assert.That(project.Save(), Is.True);
                Assert.That(project.Close(), Is.True);
                string original = Path.Combine(home, "room.json");
                var before = File.ReadAllBytes(original);
                var phone = PhoneLayoutTests.ProfileFor("13");
                var tablet = new PhoneLayout.Profile(1180, 820, 24, 20);
                preview.Overlay.PreviewProfile = phone;
                yield return null;
                yield return PhoneLayoutTests.Press("New project");
                var upload = GameObject.Find("Upload floor plan").GetComponent<Button>();
                PhoneLayoutTests.CheckTarget(upload);

                var pdf = Path.Combine(home, "Synthetic duplex.pdf");
                File.WriteAllText(pdf, "%PDF-1.4\nSynthetic selection for an in-game interaction test.");
                preview.Overlay.StartPlanImport(new ExamplePages(pdf));
                yield return CatalogueImportTests.Until(() => GameObject.Find("Review level 2"));
                Assert.That(Field("Assigned level name 1").text, Is.EqualTo("Ground floor"));
                Assert.That(Field("Assigned level name 2").text, Is.EqualTo("First floor"));
                Assert.That(Object.FindObjectsByType<RawImage>().Count(art => art.name == "Thumbnail"), Is.EqualTo(3));
                yield return Capture("pages-iphone13", preview);

                yield return PhoneLayoutTests.Press("Move level 2 earlier");
                Assert.That(Field("Assigned level name 1").text, Is.EqualTo("First floor"));
                yield return PhoneLayoutTests.Press("Move level 1 later");
                Assert.That(Field("Assigned level name 1").text, Is.EqualTo("Ground floor"));
                Field("Assigned level name 2").text = "Upper flat";

                yield return PhoneLayoutTests.Press("Create house");
                Assert.That(project.IsOpen, Is.False, "Review cannot publish an uncalibrated house.");
                Assert.That(project.ImportedHouses(), Is.Empty);
                yield return PhoneLayoutTests.Press("Review level 1");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Known span"));
                yield return PhoneLayoutTests.Press("Align page");
                yield return PhoneLayoutTests.Press("Rotate right");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Reset page")?.GetComponent<Button>().interactable == true);
                yield return PhoneLayoutTests.Press("Reset page");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Set scale"));
                yield return PhoneLayoutTests.Press("Mark corners");
                Tap(.1, .1); Tap(.9, .1); Tap(.9, .9); Tap(.1, .9);
                Field("Paper width divided by height").text = "1.333333333333";
                yield return PhoneLayoutTests.Press("Apply crop");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Set scale"));
                yield return CalibrateAndTrace("Ground living", preview, "trace-iphone13");
                yield return PhoneLayoutTests.Press("Review levels");

                preview.Overlay.PreviewProfile = tablet;
                yield return null;
                yield return PhoneLayoutTests.Press("Review level 2");
                yield return CatalogueImportTests.Until(() => GameObject.Find("Known span"));
                yield return CalibrateAndTrace("Upper living", preview, "trace-wide");
                yield return PhoneLayoutTests.Press("Review levels");
                yield return PhoneLayoutTests.Press("Create house");

                Assert.That(project.IsImportedHouse, Is.True, project.Status);
                Assert.That(project.Levels.Select(level => level.Name), Is.EqualTo(new[] { "Ground floor", "Upper flat" }));
                Assert.That(project.Levels.Select(level => level.Plan.Rooms[0].Name), Is.EqualTo(new[] { "Ground living", "Upper living" }));
                Assert.That(project.Levels[1].Elevation, Is.EqualTo(2.75).Within(.001));
                string ground = project.ActiveLevel.Id, upper = project.Levels[1].Id;
                Assert.That(project.Levels.All(level => level.SourceTag == level.Id), Is.True);
                Assert.That(project.Dirty, Is.False, "A completed import saves all levels and references together.");
                var imported = project.ImportedHouses().Single();
                var importedStore = project.HomeStore.ForProject(imported.Id);
                Assert.That(File.ReadAllBytes(original), Is.EqualTo(before));
                Assert.That(File.Exists(pdf), Is.True);
                Assert.That(Directory.GetFiles(importedStore.ReferenceDirectory).Length, Is.EqualTo(4));
                Assert.That(importedStore.Load().Levels.Count, Is.EqualTo(2));

                var groundReference = ImportedPlanReference.Open(importedStore.ReferenceDirectory, ground);
                Assert.That(groundReference.reference.PageIndex, Is.EqualTo(1));
                Assert.That(groundReference.reference.AssignedLevelOrder, Is.Zero);
                Assert.That(groundReference.reference.SourceCorners.Length, Is.EqualTo(4));
                Assert.That(groundReference.reference.PixelToLevel.Origin.X, Is.GreaterThan(0));
                Assert.That(Math.Abs(groundReference.reference.Check.Length * groundReference.reference.PixelToLevel.MetresPerPixel - 4.5), Is.LessThan(.02));
                Object.Destroy(groundReference.image);
                AssertVisibleReference();
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Hide plan reference");
                yield return PhoneLayoutTests.Press("Close All rooms");
                Assert.That(GameObject.Find("Imported plan reference").GetComponent<RawImage>().enabled, Is.False);
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Show plan reference");
                yield return PhoneLayoutTests.Press("Close All rooms");
                AssertVisibleReference();

                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Choose level " + upper);
                yield return PhoneLayoutTests.Press("Close All rooms");
                Assert.That(project.ActiveLevel.Id, Is.EqualTo(upper));
                Assert.That(project.EditLevel("Upper flat", 3.1, new PlanPoint(.34, -.28)), Is.True);
                yield return null;
                AssertVisibleReference();
                Assert.That(project.Apply(project.State.WithFinish(FloorFinish.Walnut).WithBench(0, 0, 0)), Is.True, project.Status);
                Assert.That(project.ActiveRoom.Furnishings.Count(), Is.EqualTo(1));
                project.Undo(false);
                Assert.That(project.ActiveRoom.Furnishings.Count(), Is.Zero);
                project.Undo(true);
                Assert.That(project.Save(), Is.True);
                yield return Capture("saved-overlay-wide", preview);
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Open imported house " + imported.Id);
                Assert.That(project.ActiveLevel.Id, Is.EqualTo(upper));
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
                Assert.That(project.ActiveLevel.Alignment.X, Is.EqualTo(.34));
                Assert.That(project.ActiveLevel.Elevation, Is.EqualTo(3.1));
                Assert.That(project.ActiveRoom.Furnishings.Count(), Is.EqualTo(1));
                AssertVisibleReference();
                var upperReference = ImportedPlanReference.Open(importedStore.ReferenceDirectory, upper);
                var overlay = GameObject.Find("Imported plan reference").GetComponent<RawImage>().rectTransform;
                var actual = RectTransformUtility.WorldToScreenPoint(null, overlay.TransformPoint(overlay.rect.center));
                var expected = preview.Camera.WorldToScreenPoint(project.LevelOffset + MeasuredGeometry.World(
                    upperReference.reference.PixelToLevel.ToLevel(new PlanPixel(upperReference.image.width / 2.0, upperReference.image.height / 2.0))));
                Assert.That(Vector2.Distance(expected, actual), Is.LessThan(1), "Saved pixels remain aligned at the elevated and translated level.");
                Object.Destroy(upperReference.image);
                Assert.That(File.ReadAllBytes(original), Is.EqualTo(before));
                Assert.That(project.Close(), Is.True);
            }
            finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
        }

        [UnityTest]
        public IEnumerator CancelImportFromProjectsPreservesExistingRoomAndDraft()
        {
            string home = Path.Combine(Path.GetTempPath(), "ois-plan-cancel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                project.UseStore(new RoomSaveStore(home));
                Assert.That(project.Create(MeasuredProject.Sample), Is.True);
                Assert.That(project.Apply(project.State.WithFinish(FloorFinish.Walnut)), Is.True);
                Assert.That(project.Save(), Is.True);
                Assert.That(project.StartDraft("Other room", RoomShape.Rectangle), Is.True);
                project.SuspendDraft();
                string original = Path.Combine(home, "room.json"), draft = Path.Combine(home, "draft.json");
                var before = File.ReadAllBytes(original);
                var draftBefore = File.ReadAllBytes(draft);
                var provider = new PendingPicker();
                preview.Overlay.StartPlanImport(provider);
                yield return PhoneLayoutTests.Press("Cancel import");
                yield return CatalogueImportTests.Until(() => provider.Canceled && !Directory.Exists(provider.Workspace));
                Assert.That(project.IsOpen, Is.False);
                Assert.That(project.ImportedHouses(), Is.Empty);
                Assert.That(File.ReadAllBytes(original), Is.EqualTo(before));
                Assert.That(File.ReadAllBytes(draft), Is.EqualTo(draftBefore));
                Assert.That(project.OpenSaved(), Is.True);
                Assert.That(project.CanUndo, Is.True);
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
                Assert.That(project.Close(), Is.True);
            }
            finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [UnityTest]
        public IEnumerator RealWindowsProviderPreviewsMixedAndMultiPageSourcesInUnity()
        {
            string fixtures = Environment.GetEnvironmentVariable("OIS_PLAN_FIXTURES");
            if (string.IsNullOrEmpty(fixtures) && Application.isEditor)
                fixtures = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Tools", "FloorPlanFixtures", "fixtures");
            if (string.IsNullOrEmpty(fixtures) || !Directory.Exists(fixtures))
                Assert.Ignore("Point OIS_PLAN_FIXTURES to Tools/FloorPlanFixtures/fixtures for the native provider matrix.");
            var paths = new[] { "05-annotated-two-floor-pack.pdf", "08-duplex-upper-24mp.png", "17-password-required.pdf" }
                .Select(name => Path.Combine(fixtures, name)).ToArray();
            var session = new PlanImportSession(Application.temporaryCachePath, new NativeExamples(paths));
            Task current = null;
            try
            {
                current = session.OpenAsync();
                yield return CatalogueImportTests.Until(() => current.IsCompleted);
                current.GetAwaiter().GetResult();
                Assert.That(session.Errors.Count, Is.EqualTo(1));
                Assert.That(session.Errors.Single(), Does.Contain("17-password-required.pdf"));
                Assert.That(session.Pages.Count, Is.EqualTo(4));
                var cover = session.Pages.Single(page => page.PageIndex == 0 && page.Kind == PlanFileKind.Pdf);
                Assert.That(cover.Selected, Is.False);
                Assert.That(cover.Flags.HasFlag(PlanReviewFlags.ExplicitNonFloorPage), Is.True);
                var ground = session.Pages.Single(page => page.Kind == PlanFileKind.Pdf && page.PageIndex == 1);
                var image = session.Pages.Single(page => page.Kind == PlanFileKind.Png);
                foreach (var page in session.Assigned.ToArray()) Assert.That(session.Toggle(page), Is.Null);
                Assert.That(session.Toggle(ground), Is.Null);
                Assert.That(session.Toggle(image), Is.Null);
                foreach (var page in session.Assigned)
                {
                    current = session.PrepareAsync(page);
                    yield return CatalogueImportTests.Until(() => current.IsCompleted);
                    current.GetAwaiter().GetResult();
                }
                var inputs = session.ProposalInputs();
                Assert.That(inputs.Count, Is.EqualTo(2));
                foreach (var snapshot in inputs)
                {
                    var texture = PlanRaster.Read(snapshot.RectifiedPngPath, PlanImportLimits.MaxSide, readable: false);
                    Assert.That(texture.width, Is.EqualTo(snapshot.Width));
                    Assert.That(texture.height, Is.EqualTo(snapshot.Height));
                    Object.Destroy(texture);
                }
            }
            finally { _ = session.CloseAsync(current); }
        }

        sealed class NativeExamples : IPlanImportProvider
        {
            readonly string[] paths;
            readonly PlatformPlanImport native = new();
            internal NativeExamples(string[] paths) => this.paths = paths;
            public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation) =>
                Task.FromResult(new PlanPickResult
                {
                    Files = paths.Select(path => new PlanPickedFile { Path = path, DisplayName = Path.GetFileName(path) }).ToArray()
                });
            public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation) =>
                native.InspectAsync(localPath, kind, cancellation);
            public Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng,
                CancellationToken cancellation) => native.RenderAsync(localPath, kind, pageIndex, maxSide, outputPng, cancellation);
        }
#endif

        static IEnumerator CalibrateAndTrace(string name, RoomPreview preview, string capture)
        {
            yield return PhoneLayoutTests.Press("Scale");
            yield return CatalogueImportTests.Until(() => GameObject.Find("Known span"));
            yield return PhoneLayoutTests.Press("Known span");
            Tap(.2, .2); Tap(.8, .2);
            Field("Measurement").text = Length(6);
            yield return PhoneLayoutTests.Press("Set length");
            Tap(.2, .2); Tap(.2, .8);
            Field("Measurement").text = Length(4.5);
            yield return PhoneLayoutTests.Press("Set and trace");
            yield return PhoneLayoutTests.Press("Set alignment point");
            Tap(.2, .2);
            Tap(.2, .2); Tap(.8, .2); Tap(.8, .8); Tap(.2, .8);
            Field("Room name").text = name;
            yield return Capture(capture, preview);
            yield return PhoneLayoutTests.Press("Finish room");
        }

        static string Length(double metres) => Measurement.Format(metres, PlayerPrefs.GetInt(MeasuredOverlay.UnitKey) == 1
            ? MeasurementUnit.FeetAndInches : MeasurementUnit.Metres);

        static TMP_InputField Field(string name) => GameObject.Find(name).GetComponent<TMP_InputField>();

        static void Tap(double u, double v)
        {
            var image = GameObject.Find("Page raster").GetComponent<RawImage>().rectTransform;
            var surface = Object.FindAnyObjectByType<PlanImportPreview>();
            var scroll = surface.GetComponentInParent<ScrollRect>();
            Canvas.ForceUpdateCanvases();
            PhoneLayout.Reveal(scroll, surface.rectTransform);
            Canvas.ForceUpdateCanvases();
            var box = image.rect;
            var world = image.TransformPoint(new Vector3(Mathf.Lerp(box.xMin, box.xMax, (float)u), Mathf.Lerp(box.yMax, box.yMin, (float)v)));
            var point = new PointerEventData(EventSystem.current)
                { position = RectTransformUtility.WorldToScreenPoint(null, world), button = PointerEventData.InputButton.Left };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(point, hits);
            Assert.That(hits.FirstOrDefault().gameObject, Is.EqualTo(surface.gameObject), $"Cannot mark raster at {u}, {v}.");
            ExecuteEvents.Execute(surface.gameObject, point, ExecuteEvents.pointerClickHandler);
        }

        static void AssertVisibleReference()
        {
            var image = GameObject.Find("Imported plan reference").GetComponent<RawImage>();
            Assert.That(image.enabled && image.texture && image.rectTransform.rect.width > 0 && image.rectTransform.rect.height > 0, Is.True);
        }

        static IEnumerator Capture(string name, RoomPreview preview)
        {
            string directory = Environment.GetEnvironmentVariable("OIS_PLAN_CAPTURES");
            if (string.IsNullOrEmpty(directory) || (Application.isEditor && Application.isBatchMode)) yield break;
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(directory);
            var frame = preview.Camera.pixelRect;
            var image = new Texture2D((int)frame.width, (int)frame.height, TextureFormat.RGB24, false);
            image.ReadPixels(frame, 0, 0);
            image.Apply();
            File.WriteAllBytes(Path.Combine(directory, name + ".png"), image.EncodeToPNG());
            Object.Destroy(image);
        }

        sealed class ExamplePages : IPlanImportProvider
        {
            readonly string path;
            internal ExamplePages(string path) => this.path = path;
            public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation) =>
                Task.FromResult(new PlanPickResult { Files = new[] { new PlanPickedFile { Path = path, DisplayName = Path.GetFileName(path) } } });

            public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation) =>
                Task.FromResult(new PlanDocumentInfo { PageCount = 3, PageLabels = new[] { "Cover", "Ground floor", "First floor" } });

            public Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                int width = Math.Min(maxSide, 400), height = width * 3 / 4;
                var pixels = Enumerable.Repeat(new Color32(250, 249, 244, 255), width * height).ToArray();
                var ink = new Color32(33, 52, 68, 255);
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double u = x / (double)width, v = y / (double)height;
                    if (u is >= .19 and <= .81 && v is >= .19 and <= .81 &&
                        (u < .21 || u > .79 || v < .21 || v > .79)) pixels[y * width + x] = ink;
                    if (u >= .10 * pageIndex && u < .10 * pageIndex + .06 && v is >= .90 and <= .94)
                        pixels[y * width + x] = ink; // Keep each scripted sheet distinct outside the traced area.
                }
                var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
                image.SetPixels32(pixels);
                File.WriteAllBytes(outputPng, image.EncodeToPNG());
                Object.Destroy(image);
                return Task.CompletedTask;
            }
        }

        sealed class PendingPicker : IPlanImportProvider
        {
            internal string Workspace;
            internal bool Canceled;
            public async Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
            {
                Workspace = stagingDirectory;
                try { await Task.Delay(Timeout.Infinite, cancellation); }
                finally { Canceled = cancellation.IsCancellationRequested; }
                return new PlanPickResult();
            }

            public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation) =>
                throw new InvalidOperationException("Canceled picker should not inspect.");
            public Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng, CancellationToken cancellation) =>
                throw new InvalidOperationException("Canceled picker should not render.");
        }
    }
}
