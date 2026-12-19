using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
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
    public sealed class WallEditingWorkflowTests : CataloguePreferenceFixture
    {
        string folder;
        Touchscreen touch;
        int touchId, originalUnit;
        InputSettings settings;
        InputSettings.UpdateMode update;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
        bool runInBackground;
        MeasuredProject project;
        MeasuredOverlay overlay;
        RoomPreview preview;

        [TearDown]
        public void Cleanup()
        {
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            if (settings)
            {
                settings.updateMode = update;
                settings.backgroundBehavior = background;
                settings.editorInputBehaviorInPlayMode = editorInput;
                Application.runInBackground = runInBackground;
                if (originalUnit < 0) PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
                else PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, originalUnit);
                PlayerPrefs.Save();
            }
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        IEnumerator Prepare()
        {
            settings = InputSystem.settings;
            (update, background, editorInput) = (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode);
            runInBackground = Application.runInBackground;
            originalUnit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            touch = InputSystem.AddDevice<Touchscreen>();
            folder = Path.Combine(Path.GetTempPath(), "ois-wall-ui-" + Guid.NewGuid().ToString("N"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            preview = Object.FindAnyObjectByType<RoomPreview>();
            project.UseStore(new RoomSaveStore(folder));
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            for (int i = 0; i < 4; i++) yield return null;
            yield return Tap("Settings");
            yield return Tap("Done");
        }

        static void AssertDrawingRows(bool hasValue = false)
        {
            var sheet = GameObject.Find("Drawing controls").GetComponentInChildren<ScrollRect>().content;
            var draw = (RectTransform)sheet.Find("Draw wall");
            var undo = (RectTransform)sheet.Find("Undo corner");
            Assert.That(draw.offsetMax.y - undo.offsetMax.y, Is.EqualTo(hasValue ? 98f : 49f).Within(.1f));
            Assert.That(sheet.rect.height, Is.EqualTo(hasValue ? 238f : 189f).Within(.1f));
            Assert.That(sheet.GetComponentsInChildren<TextMeshProUGUI>()
                .Where(label => !label.GetComponentInParent<Button>() && !string.IsNullOrEmpty(label.text))
                .Select(label => label.text), Is.Empty);
        }

        [UnityTest]
        public IEnumerator DrawingTouchUsesKeypadCorrectionEndpointDragUndoAndSnappedClosure()
        {
            yield return Prepare();
            yield return Tap("New project");
            yield return Tap("Draw a floor plan");
            AssertDrawingRows();
            var a = new PlanPoint(-1, -1);
            var b = new PlanPoint(1, -1);
            var c = new PlanPoint(1, 1);
            var d = new PlanPoint(-1, 1);
            yield return SceneTap(a);
            AssertDrawingRows();
            yield return SceneDrag(a, b);
            Assert.That(project.Draft.Corners.Count, Is.EqualTo(2));
            Assert.That(Object.FindObjectsByType<TextMeshProUGUI>().Any(label => label.name == "Wall length label" && label.text.Contains("2")), Is.True);
            yield return Tap("Resize");
            AssertDrawingRows(hasValue: true);
            yield return DrawingNumber("Wall length", "2", ".", "7", "5");
            Assert.That((project.Draft.Corners[1] - project.Draft.Corners[0]).Length, Is.EqualTo(2.75).Within(1e-8));
            yield return Tap("Undo corner");
            Assert.That(project.Draft.Corners.Count, Is.EqualTo(2), "Undo corrects the length rather than deleting the wall.");
            Assert.That((project.Draft.Corners[1] - project.Draft.Corners[0]).Length, Is.EqualTo(2).Within(1e-8));
            yield return Tap("Draw wall");
            yield return SceneTap(c);
            Assert.That(project.Draft.Edges.Count, Is.EqualTo(1), "A new start cannot extend the last wall.");
            yield return SceneTap(d);
            yield return SceneTap(b);
            yield return SceneTap(c + new PlanPoint(.03, -.03));
            Assert.That(project.Draft.Edges.Count, Is.EqualTo(3));
            Assert.That(project.Draft.Corners.Count, Is.EqualTo(4));
            yield return Tap("Edit wall placement");
            AssertDrawingRows();
            yield return SceneDrag(c, c + new PlanPoint(.3, .2));
            Assert.That((project.Draft.Corners[2] - c).Length, Is.GreaterThan(.1));
            Assert.That(project.Draft.Span(1).a, Is.EqualTo(project.Draft.Span(2).b));
            yield return Tap("Undo corner");
            Assert.That((project.Draft.Corners[2] - c).Length, Is.LessThan(1e-8));
            yield return Tap("Draw wall");
            yield return SceneTap(d);
            yield return SceneTap(a + new PlanPoint(.03, .03));
            Assert.That(project.Draft.Edges.Count, Is.EqualTo(4));
            Assert.That(project.Draft.Proposed, Is.Null);
            Assert.That(GameObject.Find("Dimensions"), Is.Null);
            Assert.That(GameObject.Find("Numeric keypad"), Is.Null);
            yield return Tap("Finish outline");
            Assert.That(project.Draft.Corners.Count, Is.EqualTo(4));
            Assert.That(project.Draft.Proposed.Validate(), Is.Null);
            Assert.That(GameObject.Find("Dimensions"), Is.Not.Null);
            Assert.That(GameObject.Find("Dialog backdrop"), Is.Null);
            yield return TouchObject(GameObject.Find("Ceiling height input").transform);
            Assert.That(GameObject.Find("Dialog backdrop"), Is.Null);
            yield return Tap("Keypad Cancel");
            yield return Tap("Create room");
            Assert.That(project.IsOpen, Is.True);
        }

        [UnityTest]
        public IEnumerator CanceledDragAndAnchoredPartitionSurviveDraftAndProjectReopen()
        {
            yield return Prepare();
            yield return Tap("New project");
            yield return Tap("Draw a floor plan");
            var a = new PlanPoint(-1, -1);
            var b = new PlanPoint(1, -1);
            var c = new PlanPoint(1, 1);
            var d = new PlanPoint(-1, 1);
            yield return SceneTap(a);
            var start = project.Draft;
            yield return Touch(ScreenPoint(a), ScreenPoint(b), true, canceled: true);
            Assert.That(project.Draft, Is.SameAs(start));
            yield return SceneDrag(a, b);
            yield return SceneDrag(b, c);
            yield return SceneDrag(c, d);
            yield return SceneDrag(d, a);
            Assert.That(project.Draft.Edges.Count, Is.EqualTo(4));
            yield return Tap("Anchor");
            AssertDrawingRows();
            yield return SceneTap(new(0, -.97));
            AssertDrawingRows(hasValue: true);
            Assert.That(project.Draft.Anchors.Single().Wall, Is.Zero);
            yield return SceneDrag(new(0, -1), new(.3, -.8));
            Assert.That(project.Draft.Corners[4].Z, Is.EqualTo(-1).Within(.001));
            Assert.That(project.Draft.Corners[4].X, Is.EqualTo(.3).Within(.03));
            yield return DrawingNumber("From A", "0", ".", "7", "5");
            Assert.That(project.Draft.Corners[4].X, Is.EqualTo(-.25).Within(1e-8));
            yield return DrawingNumber("From B", "1");
            Assert.That(project.Draft.Corners[4].X, Is.EqualTo(0).Within(1e-8));
            yield return Tap("Draw wall");
            yield return SceneDrag(new(0, -1), new(0, .96));
            Assert.That(project.Draft.Edges.Count, Is.EqualTo(5));
            Assert.That(project.Draft.Anchors.Count, Is.EqualTo(2));
            Assert.That(project.Draft.Corners[5].Z, Is.EqualTo(1).Within(1e-8));
            yield return Tap("Save draft");
            yield return Tap("Resume draft");
            Assert.That(project.Draft.Edges.Count, Is.EqualTo(5));
            Assert.That(project.Draft.Anchors.Count, Is.EqualTo(2));
            yield return Tap("Finish outline");
            Assert.That(project.IsOpen, Is.True, project.Status);
            Assert.That(project.Floor.Rooms.Count, Is.EqualTo(2));
            Assert.That(project.Save(), Is.True, project.Status);
            var floor = new RoomSaveStore(folder).Load().Floor.Current;
            Assert.That(floor.Walls().Single(w => w.Shared).Length, Is.EqualTo(2).Within(.001));
        }

        IEnumerator DrawingNumber(string name, params string[] keys)
        {
            yield return Tap(name);
            Assert.That(GameObject.Find("Numeric keypad"), Is.Null);
            Assert.That(GameObject.Find("Dialog backdrop"), Is.Null);
            Assert.That(overlay.IsInStage(ScreenPoint(default)), Is.True);
            foreach (var key in keys) yield return Tap("Key " + key);
            yield return Tap("Keypad Done");
        }

        [UnityTest]
        public IEnumerator SavedWallTouchMoveDeleteUndoAndReopenPreserveOtherLevel()
        {
            yield return Prepare();
            var room = new PlanRoom("ground-room", "Ground room", RoomShape.Rectangle, default, new RoomState(4, 4, 2.6));
            var ground = new MeasuredLevel("ground", "Ground", 0, default, new FloorPlan(new[] { room }));
            var upper = new MeasuredLevel("upper", "Upper", 3.1, new(1, 2),
                new FloorPlan(new[] { new PlanRoom("up", "Up", RoomShape.Rectangle, default, new RoomState(3, 3, 2.7)) }));
            Assert.That(project.CreateHouse(new[] { ground, upper }, ground.Id), Is.True);
            Assert.That(project.Save() && project.Close(), Is.True);
            yield return Tap("Settings");
            yield return Tap("Done");
            yield return Tap("Open saved room");
            yield return Tap("2D");
            yield return Tap("Build");
            yield return Tap("Edit wall placement");
            Assert.That(GameObject.Find("WallEdit"), Is.Not.Null);
            var before = project.Floor;
            var wall = before.Walls().Single(current => current.Faces[0].Edge == 1);
            yield return SceneTap((wall.A + wall.B) * .5);
            yield return Measurement("Wall X offset input", "0", ".", "3");
            yield return Tap("Move walls");
            Assert.That(project.Floor, Is.Not.SameAs(before));
            Assert.That(project.Floor.Validate(), Is.Null);
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(room.Id));
            Assert.That(JsonConvert.SerializeObject(project.Levels.Single(level => level.Id == "upper")), Is.EqualTo(JsonConvert.SerializeObject(upper)));
            var moved = project.Floor;
            yield return Tap("Undo wall edit");
            Assert.That(project.Floor, Is.SameAs(before));
            yield return Tap("Redo wall edit");
            Assert.That(project.Floor, Is.SameAs(moved));
            wall = moved.Walls().Single(current => current.Faces[0].Edge == 1);
            yield return SceneTap((wall.A + wall.B) * .5);
            yield return Tap("Delete walls");
            Assert.That(project.Walls.Any(current => current.Removed), Is.True);
            yield return Tap("Undo wall edit");
            Assert.That(project.Walls.All(current => !current.Removed), Is.True);
            yield return Tap("Redo wall edit");
            Assert.That(project.Save(), Is.True, project.Status);
            var saved = new RoomSaveStore(folder).Load();
            Assert.That(JsonConvert.SerializeObject(saved.Levels.Single(level => level.Current.Id == ground.Id).Current.Plan),
                Is.EqualTo(JsonConvert.SerializeObject(project.Floor)));
            Assert.That(JsonConvert.SerializeObject(saved.Levels.Single(level => level.Current.Id == upper.Id).Current),
                Is.EqualTo(JsonConvert.SerializeObject(upper)));
        }

        IEnumerator Measurement(string input, params string[] keys)
        {
            var field = GameObject.Find(input).GetComponent<TMP_InputField>();
            Assert.That(field.shouldHideSoftKeyboard, Is.True);
            yield return TouchObject(field.transform);
            Assert.That(GameObject.Find("Numeric keypad"), Is.Not.Null);
            foreach (var key in keys) yield return Tap("Key " + key);
            var display = GameObject.Find("Keypad value").GetComponentInChildren<TMP_Text>();
            var positive = display.text;
            yield return Tap("Keypad sign");
            Assert.That(display.text, Is.EqualTo("−" + positive));
            yield return Tap("Keypad sign");
            Assert.That(display.text, Is.EqualTo(positive));
            yield return Tap("Keypad Done");
            Assert.That(GameObject.Find("Numeric keypad"), Is.Null);
        }

        IEnumerator Tap(string name)
        {
            var button = Object.FindObjectsByType<Button>().SingleOrDefault(current => current.name == name);
            Assert.That(button, Is.Not.Null, name);
            Assert.That(button.IsInteractable(), Is.True, name);
            yield return TouchObject(button.transform);
        }

        IEnumerator TouchObject(Transform target)
        {
            var scrolling = target.GetComponentInParent<ScrollRect>();
            if (scrolling) PhoneLayout.Reveal(scrolling, (RectTransform)target);
            yield return null;
            Canvas.ForceUpdateCanvases();
            Vector2 point = PhoneLayoutTests.BoundsInWindow(target).center;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject.transform == target || hits[0].gameObject.transform.IsChildOf(target), Is.True,
                "Actual target must receive the touch: " + target.name);
            yield return Touch(point, point, false);
        }

        IEnumerator SceneTap(PlanPoint point) => Touch(ScreenPoint(point), ScreenPoint(point), false);
        IEnumerator SceneDrag(PlanPoint from, PlanPoint to) => Touch(ScreenPoint(from), ScreenPoint(to), true);
        Vector2 ScreenPoint(PlanPoint point) => preview.Camera.WorldToScreenPoint(project.LevelOffset + MeasuredGeometry.World(point));

        IEnumerator Touch(Vector2 from, Vector2 to, bool drag, bool canceled = false)
        {
            int id = ++touchId;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Began, position = from });
            yield return null; yield return null;
            if (drag)
            {
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = to });
                yield return null; yield return null;
            }
            var end = canceled ? UnityEngine.InputSystem.TouchPhase.Canceled : UnityEngine.InputSystem.TouchPhase.Ended;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = end, position = to });
            yield return null; yield return null;
        }
    }
}
