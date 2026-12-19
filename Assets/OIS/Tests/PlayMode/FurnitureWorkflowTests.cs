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
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureWorkflowTests : CataloguePreferenceFixture
    {
        static readonly string[] Phones = { "320 stress", "13", "13 Pro Max" };

        [UnityTest]
        public IEnumerator PlacementAndCameraOwnTheirGestures([ValueSource(nameof(Phones))] string phone)
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-placement-" + Guid.NewGuid().ToString("N"));
            string evidence = Application.isEditor ? null : Environment.GetEnvironmentVariable("OIS_PHASE8_CAPTURE");
            var window = (Screen.width, Screen.height, Screen.fullScreenMode);
            var profile = PhoneLayoutTests.ProfileFor(phone);
            var keys = new[] { MeasuredOverlay.UnitKey, MeasuredOverlay.FurnitureGridKey, MeasuredOverlay.QuickMoveKey };
            var preferences = keys.ToDictionary(key => key, key => PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : (int?)null);
            bool hadCataloguePreference = PlayerPrefs.HasKey(MeasuredOverlay.CataloguePreferenceKey);
            string cataloguePreference = PlayerPrefs.GetString(MeasuredOverlay.CataloguePreferenceKey);
            var settings = InputSystem.settings;
            var inputBefore = (settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode, settings.updateMode);
            Touchscreen touchscreen = null;
            try
            {
                PlayerPrefs.SetInt(keys[0], 0);
                PlayerPrefs.SetInt(keys[1], 1);
                PlayerPrefs.SetInt(keys[2], 1);
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
                touchscreen = InputSystem.AddDevice<Touchscreen>();
                if (!string.IsNullOrEmpty(evidence))
                {
                    Screen.SetResolution(profile.Width, profile.Height, FullScreenMode.Windowed);
                    for (int i = 0; i < 30 && (Screen.width != profile.Width || Screen.height != profile.Height); i++)
                        yield return null;
                }
                var store = new RoomSaveStore(folder);
                var room = PlanRoom.FromMeasured(new RoomState(4, 3.6, 2.6));
                var barePlan = new FloorPlan(new[] { room });
                var wall = barePlan.Walls().Single(w => w.Faces[0].Edge == 0);
                var door = PlanOpening.OnWall("entry", wall, wall.Faces[0], OpeningKind.SingleSwing, .5, .9, 2.1);
                store.Save(new FloorHistory(barePlan.WithOpening(door)), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var overlay = preview.Overlay;
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                overlay.PreviewProfile = profile;
                project.UseStore(store);
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                yield return PhoneLayoutTests.Press("2D");
                var before = project.Floor;
                var file = Path.Combine(folder, "room.json");
                var savedBytes = File.ReadAllBytes(file);

                yield return PhoneLayoutTests.Press("Furnish");
                var search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
                search.text = "Oak bench";
                yield return PhoneLayoutTests.Press("Expand furniture");
                yield return PhoneLayoutTests.Press("Filter furniture");
                yield return PhoneLayoutTests.Press("Category");
                yield return PhoneLayoutTests.Press("Tables");
                yield return PhoneLayoutTests.Press("Results");
                Assert.That(GameObject.Find("Preview Oak bench"), Is.Null);
                yield return PhoneLayoutTests.Press("Filter furniture");
                yield return PhoneLayoutTests.Press("Category");
                yield return PhoneLayoutTests.Press("Seating");
                yield return PhoneLayoutTests.Press("Results");
                Assert.That(GameObject.Find("Preview Oak bench"), Is.Not.Null);
                yield return PhoneLayoutTests.Press("Preview Oak bench");
                var canceledId = overlay.PendingFurniture.Id;
                var firstInsertion = project.Floor;
                yield return PhoneLayoutTests.Press("Back to furniture");
                Assert.That(GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text, Is.EqualTo("Oak bench"));
                Assert.That(GameObject.Find("Collapse furniture"), Is.Not.Null);
                Assert.That(overlay.PendingFurniture, Is.Null);
                Assert.That(project.Furniture(canceledId), Is.Not.Null, "Back dismisses the placement UI but retains its insertion.");
                Assert.That(project.Floor, Is.SameAs(firstInsertion));
                yield return PhoneLayoutTests.Press("Close Furniture");
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.Furniture(canceledId), Is.Null);
                yield return PhoneLayoutTests.Press("Furnish");
                yield return PhoneLayoutTests.Press("Preview Oak bench");
                Assert.That(overlay.PendingFurniture.Id, Is.Not.EqualTo(canceledId));
                var cameraPlacement = project.Floor;
                yield return PinchDuringNewPreview();
                Assert.That(project.Floor, Is.SameAs(cameraPlacement));
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.Dirty, Is.True, "Unsaved insertion/Undo history is distinct from persisted bytes.");
                Assert.That(project.CanUndo, Is.False);
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(savedBytes));
                preview.ResetView();
                yield return null;
                yield return NavigateAfterPinch();

                yield return PhoneLayoutTests.Press("Furnish");
                yield return PhoneLayoutTests.Press("Preview Oak bench");
                var bench = overlay.PendingFurniture;
                var benchInsertion = project.Floor;
                Assert.That(project.Furniture(bench.Id).SameAs(bench), Is.True);
                Assert.That(bench.Center.X, Is.EqualTo(-.5));
                Assert.That(bench.Center.Z, Is.EqualTo(.6));
                var start = ItemPoint(bench);
                yield return Drag(start, Destination(start, new(.37f, 0, .24f)));
                Assert.That(project.Furniture(bench.Id).Center.X, Is.EqualTo(-.1));
                Assert.That(project.Furniture(bench.Id).Center.Z, Is.EqualTo(.8));
                Assert.That(project.CanUndo, Is.True);
                yield return PhoneLayoutTests.TapAwayToKeepFurniture(selectAfter: true);
                var placed = project.Floor;
                bench = project.ActiveRoom.Furnishings.Single();
                Assert.That(bench.Id, Is.EqualTo(preview.FurnitureId));
                var box = project.FurnitureTransform(bench.Id).GetComponent<BoxCollider>();
                Assert.That(box.size, Is.EqualTo(new Vector3(1, .521f, .46f)));
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(benchInsertion), "The drag is one edit after insertion.");
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.CanUndo, Is.False);
                yield return PhoneLayoutTests.Press("Redo");
                Assert.That(project.Floor, Is.SameAs(benchInsertion));
                yield return PhoneLayoutTests.Press("Redo");
                Assert.That(project.Floor, Is.SameAs(placed));
                preview.ClearSelection();
                yield return null;
                start = ItemPoint(bench);
                yield return Drag(start, Destination(start, new(-.29f, 0, 0)));
                Assert.That(project.Furniture(bench.Id).Center.X, Is.EqualTo(-.4));
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(placed));

                yield return Rotate(bench, 65);
                Assert.That(project.Furniture(bench.Id).Yaw, Is.EqualTo(65).Within(.1));
                var rotated = project.Floor;
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(placed));
                yield return PhoneLayoutTests.Press("Redo");
                Assert.That(project.Floor, Is.SameAs(rotated));
                yield return PhoneLayoutTests.Press("Lock furniture");
                Assert.That(overlay.RotationHandlePoint, Is.Null);
                var locked = project.Floor;
                start = ItemPoint(project.Furniture(bench.Id));
                yield return Drag(start, Destination(start, new(.3f, 0, 0)));
                preview.RotateBench();
                Assert.That(project.Floor, Is.SameAs(locked));
                Assert.That(project.Move(project.BeginMove(), new PlanPoint(.5, .5)), Is.False);
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(rotated));
                yield return PhoneLayoutTests.Press("Redo");
                Assert.That(project.Floor, Is.SameAs(locked));
                yield return PhoneLayoutTests.Press("Unlock furniture");

                yield return PhoneLayoutTests.Press("3D");
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Free Move");
                yield return PhoneLayoutTests.Press("Quick move");
                yield return PhoneLayoutTests.Press("Done");
                Assert.That(overlay.FurnitureGrid || overlay.QuickMove, Is.False);
                preview.ClearSelection();
                yield return null;
                var unlocked = project.Floor;
                start = ItemPoint(project.Furniture(bench.Id));
                yield return Drag(start, Destination(start, new(.34f, 0, -.23f)));
                Assert.That(project.Floor, Is.SameAs(unlocked));
                Assert.That(preview.FurnitureId, Is.EqualTo(bench.Id));
                start = ItemPoint(project.Furniture(bench.Id));
                yield return Drag(start, Destination(start, new(.34f, 0, -.23f)));
                var moved = project.Furniture(bench.Id);
                Assert.That(moved.Center.X - bench.Center.X, Is.EqualTo(.34).Within(.002));
                Assert.That(moved.Center.Z - bench.Center.Z, Is.EqualTo(-.23).Within(.002));
                var movedPlan = project.Floor;
                start = ItemPoint(moved);
                yield return Drag(start, Destination(start, new(4, 0, 0)));
                Assert.That(project.Floor.Validate(),Is.Null);
                var constrainedPlan=project.Floor;
                Assert.That(project.Furniture(bench.Id).Center.X,Is.GreaterThan(moved.Center.X));
                project.Undo(false); Assert.That(project.Floor,Is.SameAs(movedPlan));
                project.Undo(true); Assert.That(project.Floor,Is.SameAs(constrainedPlan));
                moved=project.Furniture(bench.Id); movedPlan=project.Floor;
                start = ItemPoint(moved);
                Send(1, TouchPhase.Began, start);
                yield return null;
                Send(1, TouchPhase.Moved, Destination(start, new(-.25f, 0, 0)));
                yield return null;
                Assert.That(project.FurnitureTransform(bench.Id).position.x, Is.LessThan((float)moved.Center.X - .1f));
                Send(1, TouchPhase.Canceled, start);
                yield return null;
                Assert.That(project.Floor, Is.SameAs(movedPlan));
                Assert.That(project.FurnitureTransform(bench.Id).position.x, Is.EqualTo(moved.Center.X).Within(.001));

                yield return PhoneLayoutTests.Press("Furnish");
                yield return PhoneLayoutTests.Press("Filter furniture");
                yield return PhoneLayoutTests.Press("Clear filters");
                yield return PhoneLayoutTests.Press("Results");
                GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "Side table";
                yield return PhoneLayoutTests.Press("Preview Side table");
                var tableInsertion = project.Floor;
                yield return PinchDuringNewPreview();
                Assert.That(project.Floor, Is.SameAs(tableInsertion));
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(movedPlan));
                preview.ResetView();
                yield return null;
                yield return NavigateAfterPinch();
                preview.ResetView();
                yield return null;
                yield return PhoneLayoutTests.Press("Furnish");
                yield return PhoneLayoutTests.Press("Preview Side table");
                var table = overlay.PendingFurniture;
                yield return PhoneLayoutTests.TapAwayToKeepFurniture(selectAfter: true);
                yield return Rotate(table, 32);
                Assert.That(project.Furniture(table.Id).Yaw, Is.EqualTo(32).Within(.1));
                Assert.That(project.Floor.Openings.Single().Id, Is.EqualTo(door.Id));
                yield return PhoneLayoutTests.Press("Lock furniture");

                preview.Navigate(new Vector2(30, 12), false);
                preview.SetZoom(1.15f);
                var beforeWalk = project.Floor;
                var editorPosition = preview.Camera.transform.position;
                var editorRotation = preview.Camera.transform.rotation;
                float editorLens = preview.Camera.fieldOfView;
                yield return PhoneLayoutTests.Press("Walk");
                Assert.That(project.Editable, Is.True);
                Assert.That(project.ToggleFurnitureLock(table.Id), Is.True);
                project.Undo(false);
                Assert.That(project.SetFurniture(project.Floor, table), Is.False);
                Assert.That(GameObject.Find("Furnish"), Is.Null);
                yield return PhoneLayoutTests.Press("Exit Walk");
                Assert.That(preview.FurnitureId, Is.EqualTo(table.Id));
                Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
                Assert.That(preview.Zoom, Is.EqualTo(1.15f).Within(.0001), "Normal Walk exit preserves the chosen Free framing.");
                Assert.That(Vector3.Distance(preview.Camera.transform.position, editorPosition), Is.LessThan(.001));
                Assert.That(Quaternion.Angle(preview.Camera.transform.rotation, editorRotation), Is.LessThan(.01));
                Assert.That(preview.Camera.fieldOfView, Is.EqualTo(editorLens).Within(.001));
                Assert.That(project.Floor, Is.SameAs(beforeWalk));

                yield return PhoneLayoutTests.Press("Save");
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(project.Furniture(bench.Id).SameAs(moved), Is.True);
                Assert.That(project.Furniture(table.Id).Locked, Is.True);
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Furniture(table.Id).Locked, Is.False);
                yield return PhoneLayoutTests.Press("Undo");
                // Insertion and rotation are separate history entries, including after reopen.
                Assert.That(project.Furniture(table.Id).SameAs(table), Is.True);
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Furniture(table.Id), Is.Null);
                yield return PhoneLayoutTests.Press("Redo");
                Assert.That(project.Furniture(table.Id).SameAs(table), Is.True);
                yield return PhoneLayoutTests.Press("Redo");
                Assert.That(project.Furniture(table.Id).Yaw, Is.EqualTo(32).Within(.1));
                Assert.That(project.Floor.Openings.Single().Id, Is.EqualTo(door.Id));

                if (!string.IsNullOrEmpty(evidence)) yield return CaptureReview();
            }
            finally
            {
                if (touchscreen != null) InputSystem.RemoveDevice(touchscreen);
                (settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode, settings.updateMode) = inputBefore;
                foreach (var (key, value) in preferences)
                    if (value.HasValue) PlayerPrefs.SetInt(key, value.Value); else PlayerPrefs.DeleteKey(key);
                if (hadCataloguePreference) PlayerPrefs.SetString(MeasuredOverlay.CataloguePreferenceKey, cataloguePreference);
                else PlayerPrefs.DeleteKey(MeasuredOverlay.CataloguePreferenceKey);
                PlayerPrefs.Save();
                if (!string.IsNullOrEmpty(evidence)) Screen.SetResolution(window.width, window.height, window.fullScreenMode);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }

            void Send(int id, TouchPhase phase, Vector2 point)
            {
                InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = id, phase = phase, position = point });
                InputSystem.Update();
            }

            Vector2 ItemPoint(FurnitureItem item)
            {
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var room = Object.FindAnyObjectByType<MeasuredProject>().ActiveRoom;
                return preview.Camera.WorldToScreenPoint(MeasuredGeometry.World(room.Center + item.Center, item.Asset.Height * .55));
            }

            Vector2 Destination(Vector2 point, Vector3 delta)
            {
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                Assert.That(preview.TryFloorPoint(point, out var start), Is.True);
                return preview.Camera.WorldToScreenPoint(start + delta);
            }

            IEnumerator Drag(Vector2 start, Vector2 end)
            {
                Send(1, TouchPhase.Began, start);
                yield return null;
                Send(1, TouchPhase.Moved, end);
                yield return null;
                Send(1, TouchPhase.Ended, end);
                yield return null;
            }

            IEnumerator Rotate(FurnitureItem item, float degrees)
            {
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                Assert.That(preview.Overlay.RotationHandlePoint.HasValue, Is.True, "The visible item has a rotation handle.");
                Vector2 start = preview.Overlay.RotationHandlePoint.Value;
                Assert.That(preview.TryFloorPoint(start, out var ground), Is.True);
                var center = MeasuredGeometry.World(project.ActiveRoom.Center + item.Center);
                Vector2 end = preview.Camera.WorldToScreenPoint(center + Quaternion.Euler(0, degrees, 0) * (ground - center));
                yield return Drag(start, end);
            }

            IEnumerator PinchDuringNewPreview()
            {
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var overlay = preview.Overlay;
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var item = overlay.PendingFurniture;
                var inserted = project.Floor;
                Assert.That(project.Furniture(item.Id).SameAs(item), Is.True);
                Assert.That(GameObject.Find("Delete"), Is.Not.Null, "The placement sheet exposes an actual Delete action.");
                Assert.That(GameObject.Find("Tap away to keep"), Is.Null);
                Assert.That(project.SelectionBox(item.Id, false, out var modelBefore, out _), Is.True);
                Vector3 originalPosition = modelBefore.position;
                float scale = overlay.GetComponent<Canvas>().scaleFactor;
                Vector2 first = ItemPoint(item);
                Vector2 moved = Destination(first, new(-.37f, 0, -.18f));
                Vector2 second = first + 62 * scale * Vector2.right;
                float zoom = preview.Zoom;
                Assert.That(overlay.IsInStage(first) && overlay.IsInStage(second), Is.True);
                Assert.That(preview.HitFurniture(first)?.Id, Is.EqualTo(item.Id), "The drag starts on the committed collider.");
                var hits = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { position = first }, hits);
                Assert.That(hits.Count, Is.Zero, "A scene drag cannot begin over UI.");
                Send(1, TouchPhase.Began, first);
                yield return null;
                Send(1, TouchPhase.Moved, moved);
                yield return null;
                Assert.That(Vector3.Distance(modelBefore.position, originalPosition), Is.GreaterThan(.1f), "The first finger owns a real rendered drag preview.");
                Assert.That(project.Floor, Is.SameAs(inserted));
                Send(2, TouchPhase.Began, second);
                yield return null;
                Assert.That(project.Furniture(item.Id).SameAs(item), Is.True);
                Assert.That(modelBefore.position, Is.EqualTo(originalPosition), "Camera handoff cancels the transient committed-item drag.");
                Assert.That(project.SelectionBox(item.Id, false, out var modelAfter, out _), Is.True);
                Assert.That(modelAfter, Is.SameAs(modelBefore), "Camera handoff keeps the loaded model instance.");
                Vector2 spreadLeft = moved - 21 * scale * Vector2.right;
                Vector2 spreadRight = second + 25 * scale * Vector2.right;
                Send(1, TouchPhase.Moved, spreadLeft);
                Send(2, TouchPhase.Moved, spreadRight);
                yield return null;
                Assert.That(preview.Zoom, Is.GreaterThan(zoom + .05f));
                Send(2, TouchPhase.Ended, spreadRight);
                yield return null;
                var camera = (preview.Camera.transform.position, preview.Camera.transform.rotation);
                Send(1, TouchPhase.Moved, spreadLeft + 50 * scale * Vector2.up);
                yield return null;
                Assert.That((preview.Camera.transform.position, preview.Camera.transform.rotation), Is.EqualTo(camera));
                Send(1, TouchPhase.Ended, spreadLeft);
                yield return null;
                Assert.That(modelBefore.position, Is.EqualTo(originalPosition));
                Assert.That(project.Furniture(item.Id).SameAs(item), Is.True);
                overlay.CancelPlacement(); // Dismiss interaction without deleting an already committed item.
                yield return null;
                Assert.That(overlay.PendingFurniture, Is.Null);
                Assert.That(project.Floor, Is.SameAs(inserted));
                Assert.That(project.Furniture(item.Id).SameAs(item), Is.True);
            }

            IEnumerator NavigateAfterPinch()
            {
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var before = (preview.Camera.transform.position, preview.Camera.transform.rotation);
                var scale = preview.Overlay.GetComponent<Canvas>().scaleFactor;
                Vector2 start = preview.Camera.WorldToScreenPoint(new Vector3(1.25f, 0, -.15f));
                Assert.That(preview.Overlay.IsInStage(start), Is.True);
                yield return Drag(start, start + new Vector2(25, 10) * scale);
                if (preview.View == RoomView.Plan)
                {
                    Assert.That(preview.Camera.transform.position, Is.Not.EqualTo(before.position));
                    Assert.That(preview.Camera.transform.rotation, Is.EqualTo(before.rotation));
                }
                else Assert.That(preview.Camera.transform.rotation, Is.Not.EqualTo(before.rotation));
            }

            IEnumerator CaptureReview()
            {
                string source = Environment.GetEnvironmentVariable("OIS_PHASE8_FIXTURE");
                Assert.That(File.Exists(source), Is.True, "Set OIS_PHASE8_FIXTURE to the seeded room for capture.");
                string seeded = Path.Combine(folder, "seeded");
                Directory.CreateDirectory(seeded);
                string file = Path.Combine(seeded, "room.json");
                File.Copy(source, file);
                var original = File.ReadAllBytes(file);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                preview.Overlay.PreviewProfile = profile;
                project.UseStore(new RoomSaveStore(seeded));
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Grid Snap");
                yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(project.ActiveRoom.Furnishings.Count(), Is.EqualTo(3));
                Assert.That(project.Floor.Openings.Count, Is.EqualTo(2));
                yield return PhoneLayoutTests.Press("2D");
                yield return PhoneLayoutTests.Press("Furnish");
                GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "Oak bench";
                yield return Capture("furniture", preview.Camera);
                yield return PhoneLayoutTests.Press("Preview Oak bench");
                yield return Capture("plan-preview", preview.Camera);
                yield return PhoneLayoutTests.Press("3D");
                yield return Capture("orbit-preview", preview.Camera);
                yield return PhoneLayoutTests.Press("Delete");
                yield return PhoneLayoutTests.Press("Close Furniture");
                var locked = project.ActiveRoom.Furnishings.Single(item => item.Locked);
                preview.SelectFurniture(locked.Id);
                yield return null;
                yield return Capture("locked-edit", preview.Camera);
                yield return PhoneLayoutTests.Press("Walk");
                Assert.That(project.Editable, Is.True);
                yield return Capture("walk", preview.Camera);
                yield return PhoneLayoutTests.Press("Exit Walk");
                Assert.That(preview.FurnitureId, Is.EqualTo(locked.Id));
                Assert.That(project.Dirty, Is.False);
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(original));
            }

            IEnumerator Capture(string name, Camera camera)
            {
                yield return new WaitForEndOfFrame();
                var frame = camera.pixelRect;
                int x = Mathf.RoundToInt(frame.xMin), y = Mathf.RoundToInt(frame.yMin);
                int width = Mathf.Min(Screen.width - x, Mathf.RoundToInt(frame.width));
                int height = Mathf.Min(Screen.height - y, Mathf.RoundToInt(frame.height));
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(x, y, width, height), 0, 0);
                image.Apply();
                string path = Path.Combine(evidence, phone.Replace(' ', '-'));
                Directory.CreateDirectory(path);
                File.WriteAllBytes(Path.Combine(path, name + ".png"), image.EncodeToPNG());
                Object.Destroy(image);
            }
        }
    }
}
