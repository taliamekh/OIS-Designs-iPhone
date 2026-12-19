using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed partial class MobileCameraGestureTests : CataloguePreferenceFixture
    {
        static readonly RoomView[] CameraViews = { RoomView.Plan, RoomView.Orbit };
        static readonly string[] Phones = { "320 stress", "13 Pro Max" };
        RoomPreview preview;
        MeasuredOverlay overlay;
        MeasuredProject project;
        Touchscreen touch;
        Mouse mouse;
        string folder;
        FloorPlan original;
        byte[] saved;
        InputSettings.BackgroundBehavior previousBackground;
        InputSettings.EditorInputBehaviorInPlayMode previousEditor;
        InputSettings.UpdateMode previousUpdate;
        InputSettings.ScrollDeltaBehavior previousScroll;

        [UnitySetUp]
        public IEnumerator OpenRoom()
        {
            var settings = InputSystem.settings;
            (previousBackground, previousEditor, previousUpdate, previousScroll) = (settings.backgroundBehavior,
                settings.editorInputBehaviorInPlayMode, settings.updateMode, settings.scrollDeltaBehavior);
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            settings.scrollDeltaBehavior = InputSettings.ScrollDeltaBehavior.UniformAcrossAllPlatforms;
            touch = InputSystem.AddDevice<Touchscreen>();
            mouse = InputSystem.AddDevice<Mouse>();

            folder = Path.Combine(Path.GetTempPath(), "ois-camera-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(4, 3.6, 2.6))), 0);
            saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            preview = Object.FindAnyObjectByType<RoomPreview>();
            overlay = preview.Overlay;
            project = Object.FindAnyObjectByType<MeasuredProject>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings");
            yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
            original = project.Floor;
        }

        [TearDown]
        public void RestoreInput()
        {
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            if (mouse?.added == true) InputSystem.RemoveDevice(mouse);
            var settings = InputSystem.settings;
            (settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode, settings.updateMode, settings.scrollDeltaBehavior) =
                (previousBackground, previousEditor, previousUpdate, previousScroll);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator PinchKeepsTheFloorUnderItsMovingMidpoint([ValueSource(nameof(CameraViews))] RoomView view)
        {
            yield return Choose(view);
            float scale = overlay.SceneScale;
            Vector2 center = overlay.FramingStage.center + new Vector2(31, -19) * scale;
            Assert.That(preview.TryFloorPoint(center, out var anchor), Is.True);
            var left = center - Vector2.right * 35 * scale;
            var right = center + Vector2.right * 35 * scale;
            Assert.That(overlay.IsInStage(left) && overlay.IsInStage(right), Is.True);
            QueueTouch(1, TouchPhase.Began, left);
            QueueTouch(2, TouchPhase.Began, right);
            InputSystem.Update();
            yield return null;

            Vector2 shifted = center + new Vector2(14, 11) * scale;
            yield return MovePinch(shifted, 56 * scale);
            Assert.That(preview.Zoom, Is.EqualTo(1.6f).Within(.01f));
            AssertScreenPoint(anchor, shifted);
            yield return MovePinch(shifted, 119 * scale);
            Assert.That(preview.Zoom, Is.EqualTo(view == RoomView.Plan ? 2.25f : 3.4f).Within(.001f));
            AssertScreenPoint(anchor, shifted);
            yield return MovePinch(shifted, 100 * scale);
            Assert.That(preview.Zoom, Is.EqualTo((view == RoomView.Plan ? 2.25f : 3.4f) * 100 / 119).Within(.001f),
                "Reversing direction takes effect immediately, including when Plan has reached its upper limit.");
            AssertScreenPoint(anchor, shifted);
            yield return MovePinch(shifted, 5 * scale);
            Assert.That(preview.Zoom, Is.EqualTo(.55f).Within(.001f));
            AssertScreenPoint(anchor, shifted);
            yield return MovePinch(shifted, 7 * scale);
            Assert.That(preview.Zoom, Is.GreaterThan(.7f), "Reversing direction takes effect immediately at the lower limit.");
            AssertScreenPoint(anchor, shifted);

            SendTouch(2, TouchPhase.Ended, shifted + Vector2.right * 7 * scale);
            yield return null;
            var pose = CameraPose();
            SendTouch(1, TouchPhase.Moved, shifted - Vector2.right * 82 * scale);
            yield return null;
            Assert.That(CameraPose(), Is.EqualTo(pose));
            SendTouch(1, TouchPhase.Ended, shifted - Vector2.right * 82 * scale);
            yield return null;
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator FreeCameraClampsAtTwelveAndWheelReversesWithoutLosingItsAnchor()
        {
            yield return Choose(RoomView.Orbit);
            Vector2 point = overlay.FramingStage.center;
            Assert.That(preview.TryFloorPoint(point, out var anchor), Is.True);
            preview.ZoomScene(100, point, point);
            Assert.That(preview.Zoom, Is.EqualTo(12f).Within(.001f));
            AssertScreenPoint(anchor, point);
            yield return ScrollAt(point, -1);
            Assert.That(preview.Zoom, Is.LessThan(12f),
                "A reverse wheel notch must take effect immediately at the Free-camera upper limit.");
            AssertScreenPoint(anchor, point);
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator MouseWheelZoomsAboutPointerAndLeavesControlsAlone([ValueSource(nameof(CameraViews))] RoomView view)
        {
            yield return Choose(view);
            Vector2 point = overlay.FramingStage.center + new Vector2(29, -17) * overlay.SceneScale;
            Assert.That(preview.TryFloorPoint(point, out var anchor), Is.True);
            yield return ScrollAt(point, 1);
            Assert.That(preview.Zoom, Is.GreaterThan(1.1f), "A normalized physical wheel notch should be perceptible.");
            AssertScreenPoint(anchor, point);
            yield return ScrollAt(point, -1);
            Assert.That(preview.Zoom, Is.EqualTo(1f).Within(.001f));
            AssertScreenPoint(anchor, point);

            var pose = CameraPose();
            var ui = PhoneLayoutTests.BoundsInWindow(GameObject.Find("More").transform).center;
            yield return ScrollAt(ui, 1);
            Assert.That(CameraPose(), Is.EqualTo(pose));
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator OneFingerUsesLogicalPointsAndTracksThePlan([ValueSource(nameof(Phones))] string phone)
        {
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor(phone);
            yield return Choose(RoomView.Plan);
            var scale = overlay.SceneScale;
            var stage = overlay.FramingStage;
            // The gap between the view toggle and the joystick is still part of the scene.
            var start = new Vector2(stage.center.x - 75 * scale, stage.yMin - 12 * scale);
            Assert.That(overlay.IsInStage(start), Is.True);
            Assert.That(preview.TryFloorPoint(start, out var anchor), Is.True);
            var offset = new Vector2(34, 14);
            yield return Drag(start, start + offset * scale);
            AssertScreenPoint(anchor, start + offset * scale);

            yield return Choose(RoomView.Orbit);
            start = overlay.FramingStage.center;
            yield return Drag(start, start + offset * scale);
            var expected = Quaternion.Euler(41f - offset.y * .2f, -37f + offset.x * .25f, 0);
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation, expected), Is.LessThan(.1f));
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator SecondFingerOnControlNeverTakesTheCamera()
        {
            yield return Choose(RoomView.Plan);
            yield return PhoneLayoutTests.Press("Furnish");
            GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "Oak bench";
            yield return PhoneLayoutTests.Press("Preview Oak bench");
            var pending = overlay.PendingFurniture;
            var inserted = project.Floor;
            Vector3 originalPosition = project.FurnitureTransform(pending.Id).position;
            var world = MeasuredGeometry.World(project.ActiveRoom.Center + pending.Center, pending.Asset.Height * .55);
            var start = (Vector2)preview.Camera.WorldToScreenPoint(world);
            var moved = (Vector2)preview.Camera.WorldToScreenPoint(world + new Vector3(.31f, 0, .17f));
            SendTouch(1, TouchPhase.Began, start);
            yield return null;
            SendTouch(1, TouchPhase.Moved, moved);
            yield return null;
            Assert.That(Vector3.Distance(project.FurnitureTransform(pending.Id).position, originalPosition), Is.GreaterThan(.1f));

            var pose = CameraPose();
            var ui = PhoneLayoutTests.BoundsInWindow(GameObject.Find("More").transform).center;
            SendTouch(2, TouchPhase.Began, ui);
            yield return null;
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            Assert.That(project.FurnitureTransform(pending.Id).position, Is.EqualTo(originalPosition), "The interrupted furniture drag restores its starting pose.");
            Vector2 second = overlay.FramingStage.center + 65 * overlay.SceneScale * Vector2.right;
            QueueTouch(2, TouchPhase.Moved, second);
            QueueTouch(1, TouchPhase.Moved, moved - 42 * overlay.SceneScale * Vector2.right);
            InputSystem.Update();
            yield return null;
            Assert.That(CameraPose(), Is.EqualTo(pose), "Moving off the control cannot change its start ownership.");
            SendTouch(2, TouchPhase.Ended, second);
            yield return null;
            SendTouch(1, TouchPhase.Moved, moved + 41 * overlay.SceneScale * Vector2.up);
            yield return null;
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            Assert.That(project.FurnitureTransform(pending.Id).position, Is.EqualTo(originalPosition));
            SendTouch(1, TouchPhase.Ended, moved);
            yield return null;
            AssertCommittedPlacementUnchanged(inserted, pending.Id);
        }

        [UnityTest]
        public IEnumerator PinchRestoresFurnitureSelectionFromBeforeFirstTouch()
        {
            yield return OpenFurnishedPlan();
            var bench = preview.Bench;
            Vector2 first = preview.Camera.WorldToScreenPoint(bench.position + .25f * Vector3.up);
            SendTouch(1, TouchPhase.Began, first);
            yield return null;
            Assert.That(preview.BenchSelected, Is.True);
            Vector2 second = overlay.FramingStage.center + 55 * overlay.SceneScale * Vector2.right;
            SendTouch(2, TouchPhase.Began, second);
            yield return null;
            Assert.That(preview.FurnitureId, Is.Null);
            QueueTouch(1, TouchPhase.Moved, first - 28 * overlay.SceneScale * Vector2.right);
            QueueTouch(2, TouchPhase.Moved, second + 28 * overlay.SceneScale * Vector2.right);
            InputSystem.Update();
            yield return null;
            Assert.That(preview.Zoom, Is.GreaterThan(1.1f));
            Assert.That(preview.FurnitureId, Is.Null);
            QueueTouch(1, TouchPhase.Ended, first);
            QueueTouch(2, TouchPhase.Ended, second);
            InputSystem.Update();
            yield return null;
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator ThirdFingerAndStaggeredReleaseKeepCommittedModelThroughEscape()
        {
            yield return PhoneLayoutTests.Press("Furnish");
            GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "Oak bench";
            yield return PhoneLayoutTests.Press("Preview Oak bench");
            var pending = overlay.PendingFurniture;
            var inserted = project.Floor;
            Assert.That(project.SelectionBox(pending.Id, false, out var model, out _), Is.True);
            Vector2 first = preview.Camera.WorldToScreenPoint(MeasuredGeometry.World(project.ActiveRoom.Center + pending.Center, .3));
            Vector2 second = first + Vector2.right * 60 * overlay.SceneScale;
            SendTouch(1, TouchPhase.Began, first); yield return null;
            SendTouch(2, TouchPhase.Began, second); yield return null;
            SendTouch(3, TouchPhase.Began, first + Vector2.up * 60 * overlay.SceneScale); yield return null;
            SendTouch(2, TouchPhase.Ended, second); yield return null;
            SendTouch(1, TouchPhase.Moved, first + Vector2.left * 40 * overlay.SceneScale); yield return null;
            SendTouch(3, TouchPhase.Ended, first); yield return null;
            SendTouch(1, TouchPhase.Ended, first); yield return null;
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            Assert.That(project.SelectionBox(pending.Id, false, out var after, out _), Is.True);
            Assert.That(after, Is.SameAs(model));
            Assert.That(project.Floor, Is.SameAs(inserted));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(saved));
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape)); InputSystem.Update(); yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update(); yield return null;
                Assert.That(overlay.PendingFurniture, Is.Null, "Escape dismisses interaction UI, never the committed item.");
                Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
                Assert.That(project.SelectionBox(pending.Id, false, out var afterEscape, out _), Is.True);
                Assert.That(afterEscape, Is.SameAs(model));
                AssertCommittedPlacementUnchanged(inserted, pending.Id);
            }
            finally { InputSystem.RemoveDevice(keyboard); }
        }

        [UnityTest]
        public IEnumerator ViewportChangeRollsBackActiveFurnitureDragUntilRelease()
        {
            yield return OpenFurnishedPlan();
            const string id = "gesture-bench";
            preview.SelectFurniture(id);
            yield return null;
            var bench = preview.Bench;
            Vector3 initial = bench.position;
            Vector3 grab = initial + .25f * Vector3.up;
            Vector2 start = preview.Camera.WorldToScreenPoint(grab);
            Vector2 moved = preview.Camera.WorldToScreenPoint(grab + new Vector3(.31f, 0, .17f));
            SendTouch(1, TouchPhase.Began, start);
            yield return null;
            SendTouch(1, TouchPhase.Moved, moved);
            yield return null;
            Assert.That(Vector3.Distance(bench.position, initial), Is.GreaterThan(.1f));

            Rect before = overlay.RenderFrame;
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress");
            yield return null;
            yield return null;
            Assert.That(overlay.RenderFrame, Is.Not.EqualTo(before));
            Assert.That(bench.position, Is.EqualTo(initial));
            Assert.That(preview.FurnitureId, Is.EqualTo(id));
            SendTouch(1, TouchPhase.Moved, moved + 50 * overlay.SceneScale * Vector2.left);
            yield return null;
            Assert.That(bench.position, Is.EqualTo(initial));
            SendTouch(1, TouchPhase.Ended, moved);
            yield return null;
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator OrbitNearHorizonUsesAStableViewPlane()
        {
            yield return Choose(RoomView.Orbit);
            preview.Navigate(new Vector2(0, 150), false);
            var camera = preview.Camera;
            Vector2 start = new(camera.pixelRect.center.x, camera.pixelRect.yMax - 1);
            var ray = camera.ScreenPointToRay(start);
            Assert.That(ray.direction.y, Is.GreaterThan(-.2f));
            var plane = new Plane(camera.transform.forward,
                MeasuredGeometry.World(project.ActiveRoom.Center, project.TallestRoom * .5));
            Assert.That(plane.Raycast(ray, out float distance), Is.True);
            Vector2 moved = start + new Vector2(-16, -3) * overlay.SceneScale;
            preview.ZoomScene(1.7f, start, moved);
            AssertScreenPoint(ray.GetPoint(distance), moved);
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator CameraBallDragStaysInFreeAndTapRestoresTheFreeView([Values(false, true)] bool useMouse)
        {
            yield return PhoneLayoutTests.Press("2D");
            yield return PhoneLayoutTests.Press("3D");
            var centered = CameraPose();
            var ball = PhoneLayoutTests.BoundsInWindow(GameObject.Find("Camera ball").transform).center;
            var zoomPoint = overlay.FramingStage.center;
            yield return ScrollAt(zoomPoint, 1);
            Assert.That(preview.Zoom, Is.GreaterThan(centered.zoom));
            var zoomed = CameraPose();

            Vector2 handle = ball + Vector2.right * (25 * overlay.SceneScale);
            SendBallPointer(useMouse, TouchPhase.Began, ball);
            yield return null;
            SendBallPointer(useMouse, TouchPhase.Moved, handle);
            yield return new WaitForSecondsRealtime(.18f);
            SendBallPointer(useMouse, TouchPhase.Ended, handle);
            yield return null;
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit), "Dragging must not activate Walk on release.");
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation, zoomed.rotation), Is.GreaterThan(1));
            var beforeWalk = CameraPose();
            var lens = (preview.Camera.fieldOfView, preview.Camera.nearClipPlane);

            SendBallPointer(useMouse, TouchPhase.Began, ball);
            yield return null;
            SendBallPointer(useMouse, TouchPhase.Ended, ball);
            yield return null;
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            Assert.That(project.Editable, Is.True, "Walk retains the approved room-editing controls.");
            ball = PhoneLayoutTests.BoundsInWindow(GameObject.Find("Camera ball").transform).center;
            SendBallPointer(useMouse, TouchPhase.Began, ball);
            yield return null;
            SendBallPointer(useMouse, TouchPhase.Ended, ball);
            yield return null;
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            Assert.That(project.Editable, Is.True);
            Assert.That(Vector3.Distance(preview.Camera.transform.position, beforeWalk.position), Is.LessThan(.01f));
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation, beforeWalk.rotation), Is.LessThan(.1f));
            Assert.That(preview.Zoom, Is.EqualTo(beforeWalk.zoom).Within(.001f));
            Assert.That((preview.Camera.fieldOfView, preview.Camera.nearClipPlane), Is.EqualTo(lens));
            AssertProjectUnchanged();
        }

        void SendBallPointer(bool useMouse, TouchPhase phase, Vector2 point)
        {
            if (!useMouse)
            {
                SendTouch(1, phase, point);
                return;
            }
            InputSystem.QueueStateEvent(mouse, new MouseState
            {
                position = point,
                buttons = (ushort)(phase == TouchPhase.Ended ? 0 : 1)
            });
            InputSystem.Update();
        }

        IEnumerator OpenFurnishedPlan()
        {
            var bench = new FurnitureItem("gesture-bench", FurnitureAsset.Bench.Revision, new(-.7, .28), 0);
            var furnished = original.WithFurniture(project.ActiveRoom.Id, bench);
            yield return PhoneLayoutTests.Press("Projects");
            new RoomSaveStore(folder).Save(new FloorHistory(furnished), 1);
            saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return PhoneLayoutTests.Press("Open saved room");
            original = project.Floor;
            yield return Choose(RoomView.Plan);
        }

        IEnumerator Choose(RoomView view)
        {
            yield return PhoneLayoutTests.Press(view == RoomView.Plan ? "2D" : "3D");
            preview.ResetView();
        }

        IEnumerator Drag(Vector2 start, Vector2 end)
        {
            SendTouch(1, TouchPhase.Began, start);
            yield return null;
            SendTouch(1, TouchPhase.Moved, end);
            yield return null;
            SendTouch(1, TouchPhase.Ended, end);
            yield return null;
        }

        IEnumerator MovePinch(Vector2 center, float radius)
        {
            QueueTouch(1, TouchPhase.Moved, center - Vector2.right * radius);
            QueueTouch(2, TouchPhase.Moved, center + Vector2.right * radius);
            InputSystem.Update();
            yield return null;
        }

        IEnumerator ScrollAt(Vector2 point, float delta)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point, scroll = Vector2.up * delta });
            InputSystem.Update();
            yield return null;
            InputSystem.Update();
        }

        void SendTouch(int id, TouchPhase phase, Vector2 point)
        {
            QueueTouch(id, phase, point);
            InputSystem.Update();
        }

        void QueueTouch(int id, TouchPhase phase, Vector2 point) =>
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = phase, position = point });

        (Vector3 position, Quaternion rotation, float zoom) CameraPose() =>
            (preview.Camera.transform.position, preview.Camera.transform.rotation, preview.Zoom);

        void AssertScreenPoint(Vector3 anchor, Vector2 expected) =>
            Assert.That(Vector2.Distance(preview.Camera.WorldToScreenPoint(anchor), expected), Is.LessThan(.5f));

        void AssertCommittedPlacementUnchanged(FloorPlan inserted, string id)
        {
            Assert.That(project.Floor, Is.SameAs(inserted));
            Assert.That(project.Furniture(id), Is.Not.Null);
            Assert.That(project.Dirty && project.CanUndo, Is.True);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(saved));
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(original)); Assert.That(project.CanUndo, Is.False);
            Assert.That(project.Furniture(id), Is.Null, "Camera and cancellation add no insertion history entry.");
            project.Undo(true); Assert.That(project.Floor, Is.SameAs(inserted));
        }

        void AssertProjectUnchanged()
        {
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(saved));
        }
    }
}
