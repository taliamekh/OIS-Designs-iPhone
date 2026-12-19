#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ois.Recognition;
using Ois.RecognitionFloor;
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
    public sealed class PlanJpegWorkflowTests
    {
        string home, captures, route, unitKey;
        int previousUnit;
        bool hadUnit;
        Selection selection;
        MeasuredOverlay overlay;
        MeasuredProject project;
        GlassAppRenderingTests.EditorGameViewScope view;

        [UnityTest]
        public IEnumerator AutomaticScaleCreatesEditableHouse() => Workflow(null);

        [UnityTest]
        public IEnumerator FeetAndInchesKeypadCreatesEditableHouse() => Workflow(MeasurementUnit.FeetAndInches);

        [UnityTest]
        public IEnumerator MetresKeypadCreatesEditableHouse() => Workflow(MeasurementUnit.Metres);

        IEnumerator Workflow(MeasurementUnit? manual)
        {
            string path = Environment.GetEnvironmentVariable("OIS_PLAN_JPG");
            if (string.IsNullOrWhiteSpace(path))
                Assert.Ignore("Set OIS_PLAN_JPG to the absolute path of floor plan test.jpg.");
            Assert.That(Path.IsPathFullyQualified(path) && File.Exists(path), Is.True, path);
            captures = Environment.GetEnvironmentVariable("OIS_PLAN_CAPTURES");
            route = manual?.ToString() ?? "automatic";
            home = Path.Combine(Path.GetTempPath(), "ois-plan-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            unitKey = MeasuredOverlay.UnitKey;
            hadUnit = PlayerPrefs.HasKey(unitKey);
            previousUnit = PlayerPrefs.GetInt(unitKey);
            // Start in the opposite unit so an inert switch cannot pass.
            PlayerPrefs.SetInt(unitKey, manual == MeasurementUnit.FeetAndInches ? 0 : 1);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(new RoomSaveStore(home));
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = new PhoneLayout.Profile(390, 844, 47, 34);
            if (!string.IsNullOrWhiteSpace(captures) && Application.isBatchMode)
            {
                view = GlassAppRenderingTests.EditorGameViewScope.ConfigureCanonical();
                for (int i = 0; i < 120 && !view.HasActualPixels; i++)
                {
                    view.Repaint();
                    yield return new WaitForSecondsRealtime(.025f);
                }
                Assert.That(view.HasActualPixels, Is.True, view.Diagnostics);
            }

            selection = new Selection(path);
            overlay.PlanImportProvider = selection;
            yield return null;
            yield return Tap("New project");
            yield return Tap("Upload floor plan");
            yield return Tap("Files");
            yield return Idle();
            yield return Capture("01-upload");
            yield return Tap("Auto-detect rooms");
            yield return Idle();
            yield return Capture("02-scale");
            Debug.Log(route + " " + overlay.PlanReviewStatus);
            Assert.That(GameObject.Find("Known span"), Is.Not.Null, overlay.PlanReviewStatus);
            Assert.That(overlay.CurrentPlanReview, Is.Null, "Scale must be confirmed before recognition.");
            if (manual is MeasurementUnit unit)
            {
                yield return Tap("Known span");
                yield return EnterSpan(unit, first: true);
                Assert.That(GameObject.Find("Check span").GetComponent<Button>().IsInteractable(), Is.True,
                    overlay.PlanReviewStatus);
                yield return EnterSpan(unit, first: false);
            }
            else
            {
                Assert.That(GameObject.Find("Confirm & detect rooms"), Is.Not.Null, overlay.PlanReviewStatus);
                yield return Tap("Confirm & detect rooms");
            }
            yield return Idle();
            yield return Capture("05-recognition");
            var review = overlay.CurrentPlanReview;
            Assert.That(review, Is.Not.Null, overlay.PlanReviewStatus);
            var result = review.Result;
            Debug.Log($"{route}: {overlay.PlanReviewStatus}, {result.Frame.PixelsPerMetre:F2} px/m, " +
                string.Join(" | ", review.Diagnostics) + " " + review.Build.Error);
            Assert.That(result.Scale, Is.EqualTo(ScaleCheck.Verified));
            Assert.That(result.Rooms.Count, Is.EqualTo(3), overlay.PlanReviewStatus);
            Assert.That(GameObject.Find("Use suggested floor"), Is.Not.Null, overlay.PlanReviewStatus);
            foreach (var opening in review.Build.Openings.Where(o => o.Status == OpeningReviewStatus.Pending).ToArray())
            {
                var choice = RecognitionFloorBuilder.Recommend(result.Openings[opening.Index]);
                if (choice == OpeningDecision.Pending) choice = OpeningDecision.Omit;
                yield return Tap($"Opening {opening.Index + 1} {choice}");
            }
            Assert.That(review.Build.Error, Is.Null);
            Assert.That(project.ImportedHouses(), Is.Empty);
            CheckDrawing(review.Build.Floor);
            yield return Tap("Use suggested floor");
            yield return Capture("06-ready");
            Assert.That(GameObject.Find("Create house"), Is.Not.Null, overlay.PlanReviewStatus);
            yield return Tap("Create house");
            yield return Capture("07-editor");
            Assert.That(project.IsImportedHouse, Is.True, project.Status);
            Assert.That(project.Editable, Is.True, project.Status);
            Assert.That(project.Floor.Validate(), Is.Null);
            CheckDrawing(project.Floor);
            var window = project.Floor.Openings.First(o => o.Kind == OpeningKind.Window);
            var resized = window.WithSize(window.Width - .03, window.Height, window.Sill);
            Assert.That(project.ApplyOpening(resized), Is.True, project.Status);
            double Width() => project.Floor.Openings.Single(o => o.Id == window.Id).Width;
            Assert.That(Width(), Is.EqualTo(resized.Width).Within(.0001));
            project.Undo(redo: false);
            Assert.That(Width(), Is.EqualTo(window.Width).Within(.0001));
        }

        static void CheckDrawing(FloorPlan floor)
        {
            // Register the drawing by its outer wall axes, independent of the editor's origin.
            const double metresPerPixel = 18.25 * .3048 / 271;
            var corners = floor.Rooms.SelectMany(room => room.Reference()).ToArray();
            double left = corners.Min(p => p.X), top = corners.Max(p => p.Z);
            PlanPoint At(double x, double y) => new(left + (x - 114) * metresPerPixel, top - (y - 27) * metresPerPixel);
            PlanRoom Room(int x, int y)
            {
                var matches = floor.Rooms.Where(r => PlanGeometry.Contains(r.Inside(), At(x, y))).ToArray();
                Assert.That(matches.Length, Is.EqualTo(1), $"Room at ({x}, {y})");
                return matches[0];
            }

            Assert.That(floor.Rooms.Count, Is.EqualTo(3));
            Assert.That(corners.Max(p => p.X) - left, Is.EqualTo(9.10).Within(.30), "Width [m]");
            Assert.That(top - corners.Min(p => p.Z), Is.EqualTo(6.95).Within(.25), "Depth [m]");
            var main = Room(220, 90);
            Assert.That(Room(220, 305), Is.SameAs(main));
            Assert.That(Room(520, 190), Is.SameAs(main), "The passage to the right entrance is open.");
            Assert.That(new[] { main, Room(430, 90), Room(470, 300) }.Distinct().Count(), Is.EqualTo(3));
            Assert.That(floor.Rooms.Any(r => PlanGeometry.Contains(r.Inside(), At(520, 55))), Is.False,
                "Keep the upper right exterior setback.");

            var cuts = floor.Walls().SelectMany(w => w.Cuts).ToArray();
            PlanPoint Centre(WallOpening cut) => cut.Wall.A + cut.Wall.Axis * ((cut.Start + cut.End) / 2);
            string locations = string.Join(", ", cuts.Select(c =>
                $"{c.Opening.Kind} ({(Centre(c).X - left) / metresPerPixel + 114:F0}, {(top - Centre(c).Z) / metresPerPixel + 27:F0})"));
            Debug.Log("Editable opening centres [px] " + locations);
            void Opening(OpeningKind kind, int x, int y, bool shared = false)
            {
                Assert.That(cuts.Count(c => c.Opening.Kind == kind && (Centre(c) - At(x, y)).Length < .30 &&
                    !string.IsNullOrEmpty(c.Opening.OtherRoomId) == shared), Is.EqualTo(1),
                    $"Expected {kind} at ({x}, {y}). Found {locations}");
            }
            Opening(OpeningKind.Doorway, 114, 219);
            Opening(OpeningKind.Doorway, 560, 202);
            Opening(OpeningKind.Doorway, 447, 166, shared: true);
            Opening(OpeningKind.Doorway, 412, 230, shared: true);
            Opening(OpeningKind.Window, 114, 90);
            Opening(OpeningKind.Window, 114, 315);
            Opening(OpeningKind.Window, 194, 367);
            Opening(OpeningKind.Window, 314, 367);
            Opening(OpeningKind.Window, 560, 305);
            Assert.That(floor.Openings.Count, Is.EqualTo(9), locations);
        }

        IEnumerator EnterSpan(MeasurementUnit unit, bool first)
        {
            // Printed dimension arrows in the 600 x 394 JPEG, measured from top left.
            if (first)
            {
                yield return Mark(114, 15);
                yield return Mark(385, 15);
            }
            else
            {
                yield return Mark(102, 129);
                yield return Mark(102, 367);
            }
            bool imperial = unit == MeasurementUnit.FeetAndInches;
            string stage = first ? "03-primary" : "04-check";
            yield return Capture(stage + "-marks");
            yield return Tap(imperial ? "Import feet" : "Import metres");
            yield return Tap("Measurement");
            yield return Capture(stage + "-opened");
            Assert.That(overlay.NumericKeypadOpen, Is.True);
            string major = imperial ? (first ? "18" : "15") : (first ? "5.56" : "4.85");
            foreach (char key in major) yield return Tap("Key " + key);
            if (imperial)
            {
                yield return Tap("Keypad inches");
                foreach (char key in first ? "3" : "11") yield return Tap("Key " + key);
            }
            yield return Capture(stage + "-keypad");
            yield return Tap("Keypad Done");
            Assert.That(overlay.NumericKeypadOpen, Is.False);
            var field = GameObject.Find("Measurement").GetComponent<TMP_InputField>();
            yield return Capture(stage + "-entered");
            Assert.That(field.text, Is.Not.Empty);
            Assert.That(Measurement.Read(field.text, 0, unit, out double metres), Is.True, field.text);
            double expected = imperial ? (first ? 219 : 191) * .0254 : (first ? 5.56 : 4.85);
            Assert.That(metres, Is.EqualTo(expected).Within(.0001), field.text);
            Debug.Log($"{route} {stage} field '{field.text}' = {metres:F4} m");
            yield return Tap("Set length");
        }

        static IEnumerator Mark(float x, float y)
        {
            var surface = Object.FindAnyObjectByType<PlanImportPreview>();
            var image = GameObject.Find("Page raster").GetComponent<RawImage>().rectTransform;
            Reveal(surface.rectTransform);
            Vector2 local = image.rect.min + Vector2.Scale(image.rect.size, new Vector2(x / 600, 1 - y / 394));
            yield return Pointer(surface.gameObject, image.TransformPoint(local));
        }

        static IEnumerator Tap(string name)
        {
            var control = Object.FindObjectsByType<Selectable>().SingleOrDefault(s => s.name == name);
            Assert.That(control, Is.Not.Null, name);
            Assert.That(control.IsInteractable(), Is.True, name);
            var rect = (RectTransform)control.transform;
            Reveal(rect);
            yield return Pointer(control.gameObject, rect.TransformPoint(rect.rect.center));
        }

        static void Reveal(RectTransform rect)
        {
            Canvas.ForceUpdateCanvases();
            PhoneLayout.Reveal(rect.GetComponentInParent<ScrollRect>(), rect);
            Canvas.ForceUpdateCanvases();
        }

        static IEnumerator Pointer(GameObject target, Vector3 world)
        {
            var data = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(null, world),
                button = PointerEventData.InputButton.Left,
                clickCount = 1
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits, Is.Not.Empty, target.name);
            var hit = hits[0].gameObject;
            Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit), Is.SameAs(target),
                $"{target.name} at {data.position} hit {hit.name}");
            data.pressPosition = data.position;
            data.pointerPressRaycast = data.pointerCurrentRaycast = hits[0];
            data.pointerPress = ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerClickHandler);
            yield return null;
        }

        IEnumerator Idle()
        {
            float deadline = Time.realtimeSinceStartup + 90;
            while (overlay.RecognizingPlan && Time.realtimeSinceStartup < deadline) yield return null;
            yield return null;
            Assert.That(overlay.RecognizingPlan, Is.False, overlay.PlanReviewStatus);
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (home == null) yield break;
            try
            {
                if (hadUnit) PlayerPrefs.SetInt(unitKey, previousUnit);
                else PlayerPrefs.DeleteKey(unitKey);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                float deadline = Time.realtimeSinceStartup + 30;
                while (Directory.Exists(selection?.Workspace) && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(Directory.Exists(selection?.Workspace), Is.False, "Import staging directory still exists.");
            }
            finally
            {
                view?.Dispose();
                view = null;
                if (Directory.Exists(home)) Directory.Delete(home, true);
                home = null;
            }
        }

        IEnumerator Capture(string stage)
        {
            if (string.IsNullOrWhiteSpace(captures)) yield break;
            Directory.CreateDirectory(captures);
            string path = Path.Combine(captures, route + "-" + stage + ".png");
            if (view == null)
            {
                yield return new WaitForEndOfFrame();
                var shot = ScreenCapture.CaptureScreenshotAsTexture();
                try { File.WriteAllBytes(path, shot.EncodeToPNG()); }
                finally { Object.Destroy(shot); }
                yield break;
            }
            Canvas.ForceUpdateCanvases();
            for (int i = 0; i < 3; i++)
            {
                view.Repaint();
                yield return new WaitForSecondsRealtime(.05f);
            }
            Assert.That(view.HasActualPixels, Is.True, view.Diagnostics);
            var target = view.ActualTarget;
            var previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, !target.sRGB);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                // The D3D GameView has a top-left origin, as in ScanPreviewTests.
                if (SystemInfo.graphicsUVStartsAtTop)
                {
                    var pixels = image.GetPixels32();
                    for (int y = 0; y < image.height / 2; y++)
                    for (int x = 0; x < image.width; x++)
                    {
                        int a = y * image.width + x, b = (image.height - y - 1) * image.width + x;
                        (pixels[a], pixels[b]) = (pixels[b], pixels[a]);
                    }
                    image.SetPixels32(pixels);
                }
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Object.Destroy(image); }
        }

        sealed class Selection : IPlanImportProvider
        {
            readonly string path;
            readonly PlatformPlanImport native = new();
            internal string Workspace { get; private set; }
            internal Selection(string path) => this.path = path;

            public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
            {
                Workspace = stagingDirectory;
                cancellation.ThrowIfCancellationRequested();
                return Task.FromResult(new PlanPickResult
                {
                    Files = new[] { new PlanPickedFile { Path = path, DisplayName = Path.GetFileName(path) } }
                });
            }

            public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation) =>
                native.InspectAsync(localPath, kind, cancellation);

            public Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng,
                CancellationToken cancellation) => native.RenderAsync(localPath, kind, pageIndex, maxSide, outputPng, cancellation);
        }
    }
}
#endif
