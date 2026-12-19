
using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class OpeningWorkflowTests
    {
        static readonly string[] Profiles = { "320 stress", "13", "13 Pro Max" };

        [UnityTest]
        public IEnumerator PlaceAdjustRepeatSaveAndWalk([ValueSource(nameof(Profiles))] string phone)
        {
            var folder = Path.Combine(Path.GetTempPath(), "ois-opening-workflow-" + Guid.NewGuid().ToString("N"));
            var profile = PhoneLayoutTests.ProfileFor(phone);
            var initialWindow = (Screen.width, Screen.height, Screen.fullScreenMode);
            string evidence = Application.isEditor ? null : Environment.GetEnvironmentVariable("OIS_PHASE7_CAPTURE");
            string unit = MeasuredOverlay.UnitKey;
            bool hadUnit = PlayerPrefs.HasKey(unit);
            int initialUnit = PlayerPrefs.GetInt(unit);
            PlayerPrefs.SetInt(unit, 0);
            Mouse mouse = null;
            var settings = InputSystem.settings;
            var inputBefore = (settings.backgroundBehavior, settings.updateMode);
            try
            {
                if (!string.IsNullOrEmpty(evidence))
                {
                    Screen.SetResolution(profile.Width, profile.Height, FullScreenMode.Windowed);
                    for (int i = 0; i < 30 && (Screen.width != profile.Width || Screen.height != profile.Height); i++) yield return null;
                }
                var living = new PlanRoom("living", "Living room", RoomShape.Rectangle, default, new RoomState(5, 4, 2.72));
                var kitchen = new PlanRoom("kitchen", "Kitchen", RoomShape.Rectangle, new PlanPoint(4.62, -.35),
                    new RoomState(4, 3, 2.45));
                var floor = new FloorPlan(new[] { living, kitchen });
                var store = new RoomSaveStore(folder);
                store.Save(new FloorHistory(floor), 0);

                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                yield return null;
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var overlay = preview.Overlay;
                project.UseStore(store);
                overlay.PreviewProfile = profile;
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                yield return PhoneLayoutTests.Press("2D"); // This fixture deliberately exercises the legacy plan route.
                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Doors / openings");
                yield return Capture("choose", preview.Camera);
                Assert.That(GameObject.Find("Width input"), Is.Null, "Choosing a visual preset does not require a dimensions form.");
                yield return PhoneLayoutTests.Press("Opening choice SingleSwing door.plain");
                Assert.That(preview.View, Is.EqualTo(RoomView.Plan), "Visual selection preserves the deliberate plan-input route.");
                Assert.That(overlay.OpeningProposal, Is.Not.Null, "The card immediately primes a real wall opening preview.");
                Assert.That(overlay.OpeningProposal.VisualStyleId, Is.EqualTo("door.plain"));
                Assert.That(overlay.OpeningProposal.Width, Is.EqualTo(.90));
                Assert.That(GameObject.Find("Width input"), Is.Null, "Precision fields stay closed during direct placement.");
                var at = preview.Camera.WorldToScreenPoint(new Vector3(2.56f, 0, -.80f));
                Assert.That(overlay.IsInStage(at), Is.True);
                if (Application.isEditor) overlay.PickOpeningWall(new PlanPoint(2.56, -.80));
                else
                {
                    settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
                    mouse = InputSystem.AddDevice<Mouse>();
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = at }.WithButton(MouseButton.Left));
                    InputSystem.Update();
                    yield return null;
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
                    InputSystem.Update();
                    yield return null;
                }
                yield return null;
                Assert.That(overlay.OpeningProposal.OtherRoomId, Is.EqualTo("kitchen"), "The real RoomInput click picks the shared wall.");
                Assert.That(GameObject.Find("From Kitchen corner B input"), Is.Null, "Shared-wall picking does not automatically open precision fields.");
                var controls = PhoneLayoutTests.BoundsInWindow(GameObject.Find("Opening controls").transform);
                float scale = overlay.GetComponent<Canvas>().scaleFactor;
                Assert.That((PhoneLayoutTests.BoundsInWindow(GameObject.Find("Safe area").transform).yMax - 66 * scale - controls.yMax)
                    / scale, Is.GreaterThanOrEqualTo(159), "The compact sheet keeps a usable plan stage.");
                yield return PhoneLayoutTests.Press("Advanced opening dimensions");
                Assert.That(GameObject.Find("From Kitchen corner B input"), Is.Not.Null, "Advanced dimensions exposes both room-side corner fields.");
                Input("Width input").text = ".95";
                yield return PhoneLayoutTests.Press("Repeat openings");
                controls = PhoneLayoutTests.BoundsInWindow(GameObject.Find("Opening controls").transform);
                Assert.That((PhoneLayoutTests.BoundsInWindow(GameObject.Find("Safe area").transform).yMax - 66 * scale - controls.yMax)
                    / scale, Is.GreaterThanOrEqualTo(159), "Optional precision controls also keep the original usable plan-stage minimum.");
                var firstOffset = Input("From Living room corner A input");
                var secondOffset = Input("From Kitchen corner B input");
                PhoneLayoutTests.CheckTarget(firstOffset);
                if (mouse != null)
                {
                    Assert.That(Measurement.Read(firstOffset.text, 0, MeasurementUnit.Metres, out double initial), Is.True);
                    var dragStart = preview.Camera.WorldToScreenPoint(new Vector3(2.56f, 0, -.80f));
                    var dragEnd = preview.Camera.WorldToScreenPoint(new Vector3(2.56f, 0, -.48f));
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = dragStart }.WithButton(MouseButton.Left));
                    InputSystem.Update();
                    yield return null;
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = dragEnd }.WithButton(MouseButton.Left));
                    InputSystem.Update();
                    yield return null;
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = dragEnd });
                    InputSystem.Update();
                    yield return null;
                    Assert.That(Measurement.Read(firstOffset.text, 0, MeasurementUnit.Metres, out double dragged), Is.True);
                    Assert.That(dragged - initial, Is.EqualTo(.32).Within(.015), "Drag adjusts the cut along the selected wall.");
                }
                firstOffset.text = "0";
                yield return PhoneLayoutTests.Press("Commit opening", false);
                Assert.That(project.CanUndo, Is.False);
                Assert.That(project.Floor.Openings, Is.Empty);
                secondOffset.text = "1.50";
                Assert.That(firstOffset.text, Is.EqualTo("0.70"));
                yield return PhoneLayoutTests.Press("Opening direction");
                yield return PhoneLayoutTests.Press("Opening side");
                var corner = Input("From Living room corner A input");
                PhoneLayoutTests.CheckTarget(corner);
                corner.GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 1;
                yield return null;
                yield return Capture("place-shared", preview.Camera);

                yield return PhoneLayoutTests.Press("Commit opening");
                var first = project.Floor.Openings.Single();
                Assert.That(first.Offset, Is.EqualTo(.7).Within(1e-12));
                Assert.That(first.Width, Is.EqualTo(.95));
                Assert.That(first.VisualStyleId, Is.EqualTo("door.plain"));
                Assert.That(first.AtStart, Is.False);
                Assert.That(first.IntoAnchorRoom, Is.False);
                overlay.PickOpeningWall(new PlanPoint(-.3, -2.06));
                yield return PhoneLayoutTests.Press("Commit opening");
                var another = project.Floor.Openings.Last();
                Assert.That(another.Width, Is.EqualTo(first.Width));
                Assert.That(another.Height, Is.EqualTo(first.Height));
                Assert.That(another.AtStart, Is.EqualTo(first.AtStart));
                Assert.That(another.IntoAnchorRoom, Is.EqualTo(first.IntoAnchorRoom));
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor.Openings.Single().Id, Is.EqualTo(first.Id));
                yield return PhoneLayoutTests.Press("Redo");
                Assert.That(project.Floor.Openings.Count, Is.EqualTo(2));
                yield return PhoneLayoutTests.Press("Done");

                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Windows");
                yield return Capture("choose-window", preview.Camera);
                yield return PhoneLayoutTests.Press("Opening choice Window window.fixed");
                Assert.That(overlay.OpeningProposal, Is.Not.Null);
                Assert.That(overlay.OpeningProposal.VisualStyleId, Is.EqualTo("window.fixed"));
                Assert.That(GameObject.Find("Sill height input"), Is.Null, "The window preset also places without a mandatory sill form.");
                overlay.PickOpeningWall(new PlanPoint(5, 1.21));
                yield return PhoneLayoutTests.Press("Advanced opening dimensions");
                PhoneLayoutTests.CheckTarget(Input("Sill height input"));
                Input("Sill height input").text = "1.50";
                yield return PhoneLayoutTests.Press("Commit opening", false);
                Input("Sill height input").text = ".85";
                PhoneLayoutTests.CheckTarget(Input("From Kitchen corner A input"));
                yield return Capture("place-window", preview.Camera);
                yield return PhoneLayoutTests.Press("Commit opening");
                if (GameObject.Find("Opening controls")) yield return PhoneLayoutTests.Press("Done");
                var window = project.Floor.Openings.Single(item => item.Kind == OpeningKind.Window);
                Assert.That(window.Sill, Is.EqualTo(.85));
                Assert.That(window.VisualStyleId, Is.EqualTo("window.fixed"));

                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Doors / openings");
                yield return PhoneLayoutTests.Press("Edit existing opening");
                var cut = project.Walls.Single(wall => wall.Shared).Cuts.Single();
                overlay.PickOpeningWall(cut.Point((cut.Start + cut.End) / 2));
                var before = project.Floor;
                yield return PhoneLayoutTests.Press("Commit opening");
                Assert.That(project.Floor, Is.SameAs(before));
                yield return PhoneLayoutTests.Press("2D");
                yield return Capture("plan", preview.Camera);
                yield return PhoneLayoutTests.Press("3D");
                yield return Capture("orbit", preview.Camera);
                // Creation is independent of camera cutaway; explicitly show
                // the shell before finding its active architectural pieces.
                project.SetCutaway(false);
                Assert.That(GameObject.Find("Fixed glazing"), Is.Not.Null, "The selected saved window style renders its real glazing in the wall hole.");
                Assert.That(GameObject.Find("Plain slab"), Is.Not.Null, "The selected saved door style renders a real leaf at the validated open pose.");
                project.SetCutaway(true);
                yield return PhoneLayoutTests.Press("Walk");
                Assert.That(project.Editable, Is.True, "Walk keeps the same editing commands available.");
                Assert.That(project.ApplyOpening(first.WithOffset(1)), Is.True);
                Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(before));
                yield return Capture("walk", preview.Camera);
                yield return PhoneLayoutTests.Press("Exit Walk");
                yield return PhoneLayoutTests.Press("Save");
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Open saved room");
                var reopened = project.Floor.Openings.ToArray();
                Assert.That(reopened.Select(item => item.Id), Is.EqualTo(new[] { first.Id, another.Id, window.Id }));
                Assert.That(reopened[0].Offset, Is.EqualTo(first.Offset));
                Assert.That(reopened.Select(item => item.VisualStyleId), Is.EqualTo(new[] { first.VisualStyleId, another.VisualStyleId, window.VisualStyleId }));
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor.Openings.Count, Is.EqualTo(2));

                string sample = Environment.GetEnvironmentVariable("OIS_PHASE7_FIXTURE");
                if (phone == "13" && !string.IsNullOrEmpty(sample))
                    yield return CheckSeededReview(sample);
            }
            finally
            {
                if (mouse != null) InputSystem.RemoveDevice(mouse);
                (settings.backgroundBehavior, settings.updateMode) = inputBefore;
                if (hadUnit) PlayerPrefs.SetInt(unit, initialUnit); else PlayerPrefs.DeleteKey(unit);
                if (!string.IsNullOrEmpty(evidence))
                    Screen.SetResolution(initialWindow.width, initialWindow.height, initialWindow.fullScreenMode);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }

            IEnumerator CheckSeededReview(string source)
            {
                string seeded = Path.Combine(folder, "seeded");
                Directory.CreateDirectory(seeded);
                string path = Path.Combine(seeded, "room.json");
                File.Copy(source, path);
                byte[] bytes = File.ReadAllBytes(path);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                yield return null;
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                preview.Overlay.PreviewProfile = profile;
                project.UseStore(new RoomSaveStore(seeded));
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(project.Floor.Rooms.Count, Is.EqualTo(3));
                Assert.That(project.Floor.Openings.Select(opening => opening.Kind).Distinct().Count(), Is.EqualTo(6));
                Assert.That(project.Walls.Where(wall => wall.Shared).SelectMany(wall => wall.Cuts).Count(), Is.EqualTo(2));
                Assert.That(GameObject.Find("Pocket wall skin"), Is.Not.Null);
                Assert.That(GameObject.Find("Window glazing"), Is.Not.Null);
                Assert.That(Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Any(renderer => renderer.name == "Doorway sill"), Is.True);
                yield return Capture("seeded-orbit", preview.Camera);

                yield return PhoneLayoutTests.Press("2D");
                Assert.That(GameObject.Find("Plan window"), Is.Not.Null);
                Assert.That(GameObject.Find("Plan door panel"), Is.Not.Null);
                yield return Capture("seeded-plan", preview.Camera);

                yield return PhoneLayoutTests.Press("Walk");
                Assert.That(GameObject.Find("Flat ceilings").transform.childCount, Is.EqualTo(3));
                Assert.That(project.Editable, Is.False);
                preview.Navigate(new Vector2(312.5f, 0), false); // Face north and line up with the shared door.
                for (int i = 0; i < 3; i++) preview.Step(1);
                preview.Navigate(new Vector2(562.5f, 0), false); // Face east and pass through the cut.
                for (int i = 0; i < 3; i++) preview.Step(1);
                var eye = preview.Camera.transform.position;
                var kitchen = project.Floor.Rooms.Single(room => room.Id == "kitchen");
                Assert.That(PlanGeometry.Contains(kitchen.Inside(), new PlanPoint(eye.x, eye.z), .17), Is.True,
                    "Walk can cross the shared opening and its open leaf.");
                yield return PhoneLayoutTests.Press("Exit Walk");
                yield return PhoneLayoutTests.Press("Room");
                yield return PhoneLayoutTests.Press("Select Kitchen");
                yield return PhoneLayoutTests.Press("Walk");
                preview.Navigate(new Vector2(136, 107), false);
                Assert.That(project.Dirty, Is.False);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
                yield return Capture("seeded-walk", preview.Camera);
            }

            IEnumerator Capture(string name, Camera camera)
            {
                if (string.IsNullOrEmpty(evidence)) yield break;
                yield return new WaitForEndOfFrame();
                var frame = camera.pixelRect;
                int x = Mathf.RoundToInt(frame.xMin), y = Mathf.RoundToInt(frame.yMin);
                int width = Mathf.Min(Screen.width - x, Mathf.RoundToInt(frame.width));
                int height = Mathf.Min(Screen.height - y, Mathf.RoundToInt(frame.height));
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(x, y, width, height), 0, 0);
                image.Apply();
                string destination = Path.Combine(evidence, phone.Replace(' ', '-'));
                Directory.CreateDirectory(destination);
                File.WriteAllBytes(Path.Combine(destination, name + ".png"), image.EncodeToPNG());
                Object.Destroy(image);
            }
        }

        static TMP_InputField Input(string name) =>
            Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == name);
    }
}
