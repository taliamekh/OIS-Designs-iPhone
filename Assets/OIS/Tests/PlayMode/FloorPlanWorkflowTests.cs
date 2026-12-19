using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FloorPlanWorkflowTests : CataloguePreferenceFixture
    {
        InputSettings.BackgroundBehavior backgroundBefore;
        InputSettings.EditorInputBehaviorInPlayMode editorInputBefore;
        InputSettings.UpdateMode updateBefore;

        [SetUp]
        public void OwnQueuedPointerDelivery()
        {
            var settings = InputSystem.settings;
            (backgroundBefore, editorInputBefore, updateBefore) =
                (settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode, settings.updateMode);
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        }

        [TearDown]
        public void RestoreQueuedPointerDelivery()
        {
            var settings = InputSystem.settings;
            (settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode, settings.updateMode) =
                (backgroundBefore, editorInputBefore, updateBefore);
        }
        static readonly string[] Portraits = { "SE", "13", "13 Pro Max" };
        static string UnitKey => MeasuredOverlay.UnitKey;

        [UnityTest]
        public IEnumerator ThreeRoomsThroughCreationDrawingResumptionAndMove([ValueSource(nameof(Portraits))] string phone)
        {
            var folder = Path.Combine(Path.GetTempPath(), "ois-floor-workflow-" + Guid.NewGuid().ToString("N"));
            var profile = PhoneLayoutTests.ProfileFor(phone);
            string evidence = Environment.GetEnvironmentVariable("OIS_PHASE6_CAPTURE");
            string captureDir = Application.isEditor || string.IsNullOrEmpty(evidence)
                ? null : Path.Combine(evidence, phone.Replace(' ', '-'));
            bool hadUnit = PlayerPrefs.HasKey(UnitKey);
            int previousUnit = PlayerPrefs.GetInt(UnitKey);
            PlayerPrefs.SetInt(UnitKey, 0);
            InputDevice pointer = null;
            bool captureResolution = captureDir != null;
            var initialWindow = (Screen.width, Screen.height, Screen.fullScreenMode);
            try
            {
                if (captureResolution)
                {
                    Directory.CreateDirectory(captureDir);
                    Screen.SetResolution(profile.Width, profile.Height, FullScreenMode.Windowed);
                    for (int frame = 0; frame < 30 && (Screen.width != profile.Width || Screen.height != profile.Height); frame++)
                        yield return null;
                }
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                yield return null;
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
                project.UseStore(new RoomSaveStore(folder));
                overlay.PreviewProfile = profile;
                yield return PhoneLayoutTests.Press("Create room or floor plan");
                yield return Capture(captureDir, "room-type");
                yield return PhoneLayoutTests.Press("Living room");
                yield return Capture(captureDir, "shape");
                yield return PhoneLayoutTests.Press("Square");
                var width = Input("Width input");
                PhoneLayoutTests.CheckTarget(width);
                var canvas = overlay.GetComponent<Canvas>();
                Assert.That(PhoneLayoutTests.BoundsInWindow(width.transform).height,
                    Is.EqualTo(PhoneLayout.Target * canvas.scaleFactor).Within(.1f));
                Input("Ceiling height input").text = "2.72";
                Assert.That(Input("Depth input").interactable, Is.False);
                yield return Capture(captureDir, "dimensions");
                yield return PhoneLayoutTests.Press("Create room");
                Assert.That(project.ActiveRoom.Shape, Is.EqualTo(RoomShape.Square));
                Assert.That(project.State.Width, Is.EqualTo(project.State.Depth));
                Assert.That(project.CanUndo, Is.False);

                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Add room");
                yield return PhoneLayoutTests.Press("Kitchen");
                yield return PhoneLayoutTests.Press("L-shape");
                Input("Depth input").text = "3.20";
                Input("Ceiling height input").text = "2.55";
                yield return PhoneLayoutTests.Press("Place room");
                CheckPlanFit(preview, project.Floor.Rooms.Append(project.Draft.Proposed));
                PhoneLayoutTests.CheckTarget(Input("X offset input"));
                yield return Capture(captureDir, "place");
                Input("X offset input").text = "-0.50";
                Assert.That(Button("Add room").interactable, Is.False);
                Assert.That(project.Status, Does.Contain("overlaps"));
                Input("X offset input").text = "0.00";
                yield return PhoneLayoutTests.Press("Add room");
                Assert.That(project.Floor.Rooms.Count, Is.EqualTo(2));
                Assert.That(project.Walls.Count(wall => wall.Shared), Is.EqualTo(1));
                Assert.That(project.ActiveRoom.Shape, Is.EqualTo(RoomShape.LShape));

                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Add room");
                yield return PhoneLayoutTests.Press("Entry");
                yield return PhoneLayoutTests.Press("Draw from scratch");
                yield return null;
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    var at = (Vector2)preview.Camera.WorldToScreenPoint(new Vector3(1.8f, 0, 0));
                    Assert.That(preview.Overlay.IsInStage(at), Is.True);
                    if (Application.isEditor)
                    {
                        var touch = InputSystem.AddDevice<Touchscreen>();
                        pointer = touch;
                        InputSystem.QueueStateEvent(touch, new TouchState
                        {
                            touchId = 1, position = at, phase = UnityEngine.InputSystem.TouchPhase.Began
                        });
                        yield return null;
                        InputSystem.QueueStateEvent(touch, new TouchState
                        {
                            touchId = 1, position = at, phase = UnityEngine.InputSystem.TouchPhase.Ended
                        });
                    }
                    else
                    {
                        var mouse = InputSystem.AddDevice<Mouse>();
                        pointer = mouse;
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = at }.WithButton(MouseButton.Left));
                        yield return null;
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
                    }
                    yield return null;
                    Assert.That(project.Draft.Corners.Count, Is.EqualTo(1), "Click the viewport through RoomInput.");
                    yield return PhoneLayoutTests.Press("Undo corner");
                }
                const double edge = 2.06;
                Assert.That(project.AddCorner(new PlanPoint(-edge, edge)), Is.True);
                Assert.That(project.AddCorner(new PlanPoint(edge, edge)), Is.True);
                yield return PhoneLayoutTests.Press("Save draft");
                var resumed = new RoomSaveStore(folder).LoadDraft();
                Assert.That(resumed.Draft.Corners.Count, Is.EqualTo(2));
                Assert.That(resumed.Floor.Current.Rooms.Count, Is.EqualTo(2));
                Assert.That(project.IsOpen, Is.False);
                yield return PhoneLayoutTests.Press("Resume draft");
                Assert.That(project.Draft.Corners.Count, Is.EqualTo(2));
                Assert.That(project.AddCorner(new PlanPoint(edge, 3.86)), Is.True);
                Assert.That(project.AddCorner(new PlanPoint(-edge, 3.86)), Is.True);
                yield return PhoneLayoutTests.Press("Fit");
                yield return Capture(captureDir, "draw");
                yield return PhoneLayoutTests.Press("Finish outline");
                Input("Ceiling height input").text = "2.45";
                yield return PhoneLayoutTests.Press("Place room");
                yield return PhoneLayoutTests.Press("Add room");
                Assert.That(project.Floor.Rooms.Count, Is.EqualTo(3));
                Assert.That(project.ActiveRoom.Shape, Is.EqualTo(RoomShape.Drawn));
                Assert.That(project.Floor.Rooms.Select(room => room.Interior.Height), Is.EqualTo(new[] { 2.72, 2.55, 2.45 }));
                Assert.That(project.Floor.Connected(project.ActiveRoom.Id).Count, Is.EqualTo(3));
                Assert.That(project.Walls.Count(wall => wall.Shared), Is.EqualTo(2));
                Assert.That(GameObject.Find("Context"), Is.Null, "Idle plan has no room dimensions strip.");
                yield return Capture(captureDir, "plan");

                var savedPositions = project.Floor;
                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Move room");
                Input("X offset input").text = "-0.60";
                Input("Z offset input").text = "0.35";
                Assert.That(project.Floor, Is.SameAs(savedPositions));
                yield return PhoneLayoutTests.Press("Fit");
                var movedRooms = savedPositions.Rooms.Select(room => room.Translate(new PlanPoint(-.60, .35)));
                CheckPlanFit(preview, savedPositions.Rooms.Concat(movedRooms));
                yield return Capture(captureDir, "move");
                overlay.PreviewProfile = new PhoneLayout.Profile(profile.Width, profile.Height, profile.Top,
                    profile.Height - profile.Top - 235);
                yield return null;
                var scroll = Object.FindAnyObjectByType<ScrollRect>();
                var zOffset = Input("Z offset input");
                PhoneLayout.Reveal(scroll, zOffset.GetComponent<RectTransform>());
                PhoneLayoutTests.CheckTarget(zOffset, reveal: false);
                yield return PhoneLayoutTests.Press("Cancel");
                overlay.PreviewProfile = profile;
                yield return null;
                Assert.That(project.Floor, Is.SameAs(savedPositions));
                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Move room");
                Input("X offset input").text = "-0.60";
                Input("Z offset input").text = "0.35";
                yield return PhoneLayoutTests.Press("Apply move");
                for (int i = 0; i < savedPositions.Rooms.Count; i++)
                {
                    var room = project.Floor.Rooms[i];
                    Assert.That(room.Center.X, Is.EqualTo(savedPositions.Rooms[i].Center.X - .60).Within(1e-9));
                    Assert.That(room.Center.Z, Is.EqualTo(savedPositions.Rooms[i].Center.Z + .35).Within(1e-9));
                }
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(savedPositions));
                yield return PhoneLayoutTests.Press("Redo");
                var moved = project.Floor;
                yield return PhoneLayoutTests.Press("3D");
                yield return PhoneLayoutTests.Press("All rooms");
                yield return PhoneLayoutTests.Press("Reset floor view");
                yield return PhoneLayoutTests.Press("Close All rooms");
                var visible = preview.Overlay.FramingStage;
                foreach (var room in moved.Rooms)
                foreach (var point in room.Reference())
                {
                    CheckProjection(preview.Camera, visible, point, 0);
                    CheckProjection(preview.Camera, visible, point, (float)room.Interior.Height);
                }
                yield return Capture(captureDir, "3d");
                yield return PhoneLayoutTests.Press("Walk");
                Assert.That(GameObject.Find("Living room ceiling").GetComponent<MeshFilter>().sharedMesh.bounds.min.y,
                    Is.EqualTo(2.72).Within(.001));
                Assert.That(GameObject.Find("Kitchen ceiling").GetComponent<MeshFilter>().sharedMesh.bounds.min.y,
                    Is.EqualTo(2.55).Within(.001));
                Assert.That(GameObject.Find("Entry ceiling").GetComponent<MeshFilter>().sharedMesh.bounds.min.y,
                    Is.EqualTo(2.45).Within(.001));
                Assert.That(project.BeginMove(), Is.Null);
                Assert.That(project.StartDraft("Room", RoomShape.Square), Is.False);
                Assert.That(project.Save(), Is.False);
                Assert.That(project.Floor, Is.SameAs(moved));
                yield return PhoneLayoutTests.Press("Exit Walk");
                yield return PhoneLayoutTests.Press("Save");
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(project.Floor.Rooms.Select(room => room.Center), Is.EqualTo(moved.Rooms.Select(room => room.Center)));
                Assert.That(project.CanUndo, Is.True);
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor.Rooms.Select(room => room.Center),
                    Is.EqualTo(savedPositions.Rooms.Select(room => room.Center)));
            }
            finally
            {
                if (captureResolution) Screen.SetResolution(initialWindow.width, initialWindow.height, initialWindow.fullScreenMode);
                if (pointer != null) InputSystem.RemoveDevice(pointer);
                if (hadUnit) PlayerPrefs.SetInt(UnitKey, previousUnit);
                else PlayerPrefs.DeleteKey(UnitKey);
                PlayerPrefs.Save();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        static void CheckPlanFit(RoomPreview preview, IEnumerable<PlanRoom> rooms)
        {
            var visible = PhoneLayoutTests.BoundsInWindow(GameObject.Find("Plan markings").transform);
            foreach (var point in rooms.SelectMany(room => room.Reference()))
                CheckProjection(preview.Camera, visible, point, 0);
        }

        static void CheckProjection(Camera camera, Rect visible, PlanPoint point, float height)
        {
            var pixel = camera.WorldToScreenPoint(new Vector3((float)point.X, height, (float)point.Z));
            Assert.That(visible.Contains(pixel), Is.True, $"Point {point.X}, {height}, {point.Z} projects to {pixel} outside {visible}.");
        }

        [UnityTest]
        public IEnumerator CompactRoomPickerScrollsToLastRoom()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-room-picker-" + Guid.NewGuid().ToString("N"));
            try
            {
                var rooms = Enumerable.Range(1, 7).Select(i => new PlanRoom($"room-{i}", $"Room {i}",
                    RoomShape.Rectangle, new PlanPoint(i * 4.12, 0), new RoomState(4, 3, 2.6))).ToArray();
                var store = new RoomSaveStore(folder);
                store.Save(new FloorHistory(new FloorPlan(rooms)), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                Object.FindAnyObjectByType<MeasuredOverlay>().PreviewProfile = PhoneLayoutTests.ProfileFor("SE");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(store);
                Press("Settings");
                Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                yield return PhoneLayoutTests.Press("Room");
                var scroll = Object.FindObjectsByType<ScrollRect>().Single();
                var last = Button("Select Room 7");
                var viewport = PhoneLayoutTests.BoundsInWindow(scroll.viewport);
                Canvas.ForceUpdateCanvases();
                Assert.That(PhoneLayoutTests.BoundsInWindow(last.transform).yMax, Is.LessThan(viewport.yMin));
                var wheel = new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0, -400) };
                ExecuteEvents.Execute(scroll.gameObject, wheel, ExecuteEvents.scrollHandler);
                yield return null;
                var click = PhoneLayoutTests.CheckTarget(last, reveal: false);
                ExecuteEvents.Execute(last.gameObject, click, ExecuteEvents.pointerClickHandler);
                Assert.That(project.ActiveRoom.Id, Is.EqualTo("room-7"));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator MoveCannotOverlapASeparateRoom()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-floor-overlap-" + Guid.NewGuid().ToString("N"));
            bool hadUnit = PlayerPrefs.HasKey(UnitKey);
            int previous = PlayerPrefs.GetInt(UnitKey);
            PlayerPrefs.SetInt(UnitKey, 0);
            try
            {
                var size = new RoomState(4, 3, 2.6);
                var living = new PlanRoom("living", "Living room", RoomShape.Rectangle, default, size);
                var kitchen = new PlanRoom("kitchen", "Kitchen", RoomShape.Rectangle, new PlanPoint(4.12, 0), size);
                var office = new PlanRoom("office", "Office", RoomShape.Rectangle, new PlanPoint(10, 0), size);
                var store = new RoomSaveStore(folder);
                store.Save(new FloorHistory(new FloorPlan(new[] { living, kitchen, office })), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(store);
                Press("Settings");
                Press("Done");
                Press("Open saved room");
                var before = project.Floor;
                Press("Add");
                Press("Build");
                Press("Move room");
                Input("X offset input").text = "2.00";
                Assert.That(Button("Apply move").interactable, Is.False);
                Assert.That(project.Status, Does.Contain("overlaps"));
                Press("Cancel");
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.CanUndo, Is.False);
                Press("Add");
                Press("Build");
                Press("Move room");
                Input("X offset input").text = "-0.25";
                Press("Apply move");
                Assert.That(project.Floor.Rooms[2], Is.SameAs(before.Rooms[2]));
                Press("Undo");
                Assert.That(project.Floor, Is.SameAs(before));
            }
            finally
            {
                if (hadUnit) PlayerPrefs.SetInt(UnitKey, previous);
                else PlayerPrefs.DeleteKey(UnitKey);
                PlayerPrefs.Save();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator OpenPhaseFiveSaveAndRetainItsRoomEdits()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-phase5-bridge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string primary = Path.Combine(folder, "room.json");
                string sample = Environment.GetEnvironmentVariable("OIS_PHASE5_FIXTURE");
                var store = new RoomSaveStore(folder);
                if (sample != null) File.Copy(sample, primary);
                else
                {
                    var legacy = new RoomHistory(new RoomState(4, 3, 2.6));
                    legacy.Apply(legacy.Current.WithDoor(.4).WithBench(-.45, .55, 15).WithFinish(FloorFinish.Walnut), out _);
                    store.Save(legacy, 0);
                }
                var original = File.ReadAllBytes(primary);
                var saved = store.Load().History.Current;
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(store);
                Press("Settings");
                Press("Done");
                Press("Open saved room");
                Assert.That(project.State.SameAs(saved), Is.True);
                Assert.That(project.Floor.Rooms.Count, Is.EqualTo(1));
                Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
                Assert.That(GameObject.Find("Clear inside slab").transform.localScale.x, Is.EqualTo((float)saved.Width));
                Assert.That(project.Apply(saved.WithFinish(saved.Finish == FloorFinish.Walnut ? FloorFinish.WhiteOak :
                    FloorFinish.Walnut)), Is.True);
                Press("Save");
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.previous.json")), Is.EqualTo(original));
                Press("Projects");
                Press("Open saved room");
                Press("Undo");
                Assert.That(project.State.SameAs(saved), Is.True);
                Assert.That(saved.HasBench, Is.True);
                Assert.That(saved.DoorOffset, Is.Not.Null);
                Press("Walk");
                Assert.That(GameObject.Find("Doorway header"), Is.Not.Null);
                Press("Exit Walk");
                Assert.That(Object.FindAnyObjectByType<RoomPreview>().Bench.gameObject.activeInHierarchy, Is.True);
                foreach (var name in new[] { "Kitchen", "Entry" })
                {
                    Assert.That(project.StartDraft(name, RoomShape.Rectangle), Is.True);
                    var added = project.SizeDraft(3, 3, 2.45);
                    Assert.That(project.AddDraftRoom(added), Is.True, project.Status);
                }
                Assert.That(project.Floor.Connected(project.Floor.Rooms[0].Id).Count, Is.EqualTo(3));
                Press("Save");
                Press("Projects");
                Press("Open saved room");
                Assert.That(project.Floor.Rooms.Count, Is.EqualTo(3));
                Assert.That(project.State.SameAs(saved), Is.True);
                if (sample != null) Assert.That(File.ReadAllBytes(sample), Is.EqualTo(original));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        static IEnumerator Capture(string directory, string name)
        {
            if (directory == null) yield break;
            yield return null;
            yield return new WaitForEndOfFrame();
            var shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            shot.Apply();
            File.WriteAllBytes(Path.Combine(directory, name + ".png"), shot.EncodeToPNG());
            Object.Destroy(shot);
        }

        static TMP_InputField Input(string name) =>
            Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == name);

        static Button Button(string name) => Object.FindObjectsByType<Button>().Single(button => button.name == name);

        static void Press(string name) => PhoneLayoutTests.PressImmediately(name);
    }
}
