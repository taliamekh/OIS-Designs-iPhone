using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class ProjectCreationRouteTests : CataloguePreferenceFixture
    {
        static readonly string[] ExistingData = { "empty", "saved", "draft", "saved and draft" };
        string folder;
        Touchscreen touch;
        int touchId;
        InputSettings settings;
        InputSettings.UpdateMode update;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
        bool runInBackground;
        int unit;
        MeasuredProject project;
        MeasuredOverlay overlay;
        Dictionary<string, byte[]> originals;

        [TearDown]
        public void Cleanup()
        {
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            touch = null;
            if (settings)
            {
                settings.updateMode = update;
                settings.backgroundBehavior = background;
                settings.editorInputBehaviorInPlayMode = editorInput;
                Application.runInBackground = runInBackground;
                if (unit < 0) PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
                else PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, unit);
                PlayerPrefs.Save();
                settings = null;
            }
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        IEnumerator Prepare(string existing)
        {
            settings = InputSystem.settings;
            (update, background, editorInput) = (settings.updateMode, settings.backgroundBehavior,
                settings.editorInputBehaviorInPlayMode);
            runInBackground = Application.runInBackground;
            unit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            Application.runInBackground = true;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            touch = InputSystem.AddDevice<Touchscreen>();
            folder = Path.Combine(Path.GetTempPath(), "ois-project-routes-" + Guid.NewGuid().ToString("N"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            project.UseStore(new RoomSaveStore(folder));
            if (existing.Contains("saved"))
            {
                Assert.That(project.Create(MeasuredProject.Sample), Is.True);
                Assert.That(project.Save() && project.Close(), Is.True);
            }
            if (existing.Contains("draft"))
            {
                if (project.HomeStore.HasSave) Assert.That(project.OpenSaved(), Is.True);
                Assert.That(project.StartDraft("Existing draft", RoomShape.Drawn), Is.True);
                project.SuspendDraft();
            }
            originals = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json")
                .ToDictionary(path => path, File.ReadAllBytes) : new Dictionary<string, byte[]>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            for (int i = 0; i < 4; i++) yield return null;
            Assert.That(EventSystem.current.currentInputModule, Is.TypeOf<InputSystemUIInputModule>());
            yield return Tap("Settings");
            yield return Tap("Done");
            Assert.That(GameObject.Find("Projects"), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator CreateRoomThroughTouchWithExistingData([ValueSource(nameof(ExistingData))] string existing)
        {
            yield return Prepare(existing);
            yield return Tap("New project");
            yield return Tap("Create room or floor plan");
            Assert.That(GameObject.Find("RoomType"), Is.Not.Null,
                "Create room must navigate even when another project or draft is saved.");
            Assert.That(GameObject.Find("Whole floor plan"), Is.Null);
            yield return Tap("Back");
            yield return Tap("Create room or floor plan");
            yield return Tap("Living room");
            yield return Tap("Rectangle");
            Assert.That(project.Draft?.Shape, Is.EqualTo(RoomShape.Rectangle));
            AssertOriginals();
            yield return Tap("Create room");
            yield return SaveCloseReopenAndEdit();
        }

        [UnityTest]
        public IEnumerator NewShapePresetsCreateAndReopenThroughTouch([Values("T-shape","U-shape","Trapezoid")] string label)
        {
            yield return Prepare("");
            yield return Tap("New project"); yield return Tap("Create room or floor plan"); yield return Tap("Living room");
            Assert.That(GameObject.Find("Square"),Is.Null,"Legacy Square stays readable but is redundant in the picker.");
            yield return Tap(label);
            var shape=label=="T-shape" ? RoomShape.TShape : label=="U-shape" ? RoomShape.UShape : RoomShape.Trapezoid;
            Assert.That(project.Draft.Shape,Is.EqualTo(shape));
            yield return Tap("Create room");
            Assert.That(project.ActiveRoom.Shape,Is.EqualTo(shape)); Assert.That(project.Floor.Validate(),Is.Null);
            Assert.That(project.Save(),Is.True); Assert.That(project.Close(),Is.True); Assert.That(project.OpenSaved(),Is.True);
            Assert.That(project.ActiveRoom.Shape,Is.EqualTo(shape)); Assert.That(project.Floor.Validate(),Is.Null);
        }

        [UnityTest]
        public IEnumerator DrawPlanThroughTouchWithExistingData([ValueSource(nameof(ExistingData))] string existing)
        {
            yield return Prepare(existing);
            yield return Tap("New project");
            yield return Tap("Draw a floor plan");
            Assert.That(GameObject.Find("Draw"), Is.Not.Null,
                "Draw must open a new outline instead of resuming an unrelated saved draft.");
            Assert.That(project.Draft?.Shape, Is.EqualTo(RoomShape.Drawn));
            Assert.That(project.Draft.Name, Is.EqualTo("Room"));
            AssertOriginals();
            yield return Tap("Save draft");
            string resume = ExistingManualButton() ?? "Resume draft";
            yield return Tap(resume);
            Assert.That(GameObject.Find("Draw"), Is.Not.Null);
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            foreach (var point in new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1),
                new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1) })
                yield return TouchAt(preview.Camera.WorldToScreenPoint(point));
            Assert.That(project.Draft.Corners.Count, Is.EqualTo(4), "Scene touch delivery must add the four corners.");
            yield return Tap("Finish outline");
            yield return Tap("Create room");
            yield return SaveCloseReopenAndEdit();
        }

        [UnityTest]
        public IEnumerator AllRoomsViewChangesRetainPositionAndHighlightTheActiveChoice()
        {
            yield return Prepare("");
            yield return Tap("Open demo house");
            yield return Tap("All rooms");
            Button Find(string id) => Object.FindObjectsByType<Button>().Single(item => item.name == id);
            ScrollRect List() => Find("Cutaway").GetComponentInParent<ScrollRect>();
            bool Selected(string id) => Find(id).GetComponentInChildren<TMP_Text>().color == Color.white;
            Assert.That(Selected("House overview"), Is.False);
            Assert.That(Selected("Choose level ground"), Is.True);
            Assert.That(Selected("Choose room ground/" + project.ActiveRoom.Id), Is.True);
            List().verticalNormalizedPosition = 0;
            yield return null;
            float offset = List().content.anchoredPosition.y;
            Assert.That(offset, Is.GreaterThan(100));
            foreach (string action in new[] { "House overview", "Cutaway", "Reset house view", "Exit overview", "Reset floor view" })
            {
                yield return Tap(action);
                Assert.That(List().content.anchoredPosition.y, Is.EqualTo(offset).Within(1), action);
                Assert.That(Selected("Cutaway"), Is.EqualTo(project.Cutaway));
                bool house = Object.FindAnyObjectByType<RoomPreview>().View == RoomView.House;
                Assert.That(Selected(house ? "Exit overview" : "House overview"), Is.EqualTo(house));
                Assert.That(Selected("Choose level ground"), Is.EqualTo(!house));
            }
            List().verticalNormalizedPosition = .5f;
            yield return null;
            float middle = List().content.anchoredPosition.y;
            yield return Tap("Choose level upper");
            Assert.That(project.ActiveLevel.Id, Is.EqualTo("upper"));
            Assert.That(Selected("Choose level upper"), Is.True);
            Assert.That(Selected("Choose level ground"), Is.False);
            Assert.That(List().content.anchoredPosition.y, Is.EqualTo(middle).Within(1));
            string id = "Choose room upper/" + project.ActiveLevel.Plan.Rooms.Last().Id;
            yield return Tap(id);
            Assert.That(Selected(id), Is.True);
            Assert.That(List().content.anchoredPosition.y, Is.EqualTo(middle).Within(1));
            yield return Tap("Close All rooms");
        }

        [UnityTest]
        public IEnumerator PhotoChoiceAndCancelKeepTheProjectName()
        {
            yield return Prepare("");
            var files = new PendingPicker();
            var photos = new PendingPicker();
            overlay.PlanImportProvider = files;
            overlay.PhotoImportProvider = photos;
            yield return Tap("New project");
            GameObject.Find("New project title").GetComponent<TMP_InputField>().text = "Plans";
            yield return Tap("Upload floor plan");
            yield return Tap("Cancel");
            Assert.That(GameObject.Find("New project title").GetComponent<TMP_InputField>().text, Is.EqualTo("Plans"));
            yield return Tap("Upload floor plan");
            yield return Tap("Photos");
            Assert.That(photos.Calls, Is.EqualTo(1));
            Assert.That(files.Calls, Is.Zero);
            yield return Tap("Cancel import");
            AssertOriginals();
        }

        [UnityTest]
        public IEnumerator DrawingGuideIsFirstUseOnlyAndAllowsDrawing()
        {
            yield return Prepare("");
            string draw = MeasuredOverlay.DrawGuideKey;
            int oldDraw = PlayerPrefs.GetInt(draw, -1);
            try
            {
                PlayerPrefs.DeleteKey(draw);
                yield return Tap("New project");
                yield return Tap("Draw a floor plan");
                Assert.That(GameObject.Find("Guide animation"), Is.Not.Null);
                Assert.That(PlayerPrefs.GetInt(draw), Is.EqualTo(1));
                yield return Tap("Draw wall");
                yield return TouchAt(overlay.FramingStage.center);
                Assert.That(project.Draft.Corners.Count, Is.EqualTo(1));
                Assert.That(GameObject.Find("Guide animation"), Is.Not.Null);
                Assert.That(GameObject.Find("Numeric keypad"), Is.Null);
                yield return Tap("Next step");
                yield return Tap("Cancel");
                yield return Tap("Save draft");
                yield return Tap(ExistingManualButton() ?? "Resume draft");
                Assert.That(GameObject.Find("Feature guide"), Is.Null);
                yield return Tap("Guide info");
                yield return Tap("No");
                Assert.That(GameObject.Find("Feature guide"), Is.Null);
                yield return Tap("Guide info");
                yield return Tap("Yes");
                for (int i = 0; i < 4; i++) yield return Tap("Next step");
                yield return Tap("Done");
                Assert.That(project.Draft.Corners.Count, Is.EqualTo(1));
            }
            finally
            {
                if (oldDraw < 0) PlayerPrefs.DeleteKey(draw); else PlayerPrefs.SetInt(draw, oldDraw);
                PlayerPrefs.Save();
            }
        }

        [UnityTest]
        public IEnumerator ImportEntryThroughTouchWithExistingData([ValueSource(nameof(ExistingData))] string existing)
        {
            yield return Prepare(existing);
            var picker = new PendingPicker();
            overlay.PlanImportProvider = picker;
            yield return Tap("New project");
            yield return Tap("Upload floor plan");
            Assert.That(picker.Calls, Is.Zero);
            yield return Tap("Files");
            Assert.That(picker.Calls, Is.EqualTo(1), "The real upload button must reach the picker provider.");
            Assert.That(GameObject.Find("PlanImport"), Is.Not.Null);
            yield return Tap("Cancel import");
            Assert.That(GameObject.Find("Projects"), Is.Not.Null);
            AssertOriginals();
        }

        IEnumerator SaveCloseReopenAndEdit()
        {
            Assert.That(project.IsOpen, Is.True, project.Status);
            var created = project.ActiveRoom.Id;
            yield return Tap("More");
            yield return Tap("Save");
            yield return Tap("All rooms");
            yield return Tap("Projects");
            AssertOriginals();
            yield return Tap(ExistingManualButton() ?? "Open saved room");
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(created));
            if (Object.FindAnyObjectByType<RoomPreview>().View != RoomView.Plan) yield return Tap("2D");
            yield return Tap("Build");
            yield return Tap("Room dimensions");
            GameObject.Find("Width input").GetComponent<TMP_InputField>().text = "5";
            yield return Tap("Apply");
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(created));
            Assert.That(project.State.Width, Is.EqualTo(5));
            yield return Tap("More");
            yield return Tap("Save");
            AssertOriginals();
        }

        static string ExistingManualButton() => Object.FindObjectsByType<Button>()
            .Select(button => button.name).SingleOrDefault(name => name.StartsWith("Open manual project ", StringComparison.Ordinal));

        void AssertOriginals()
        {
            foreach (var item in originals)
                CollectionAssert.AreEqual(item.Value, File.ReadAllBytes(item.Key), "Existing data changed: " + Path.GetFileName(item.Key));
        }

        IEnumerator Tap(string name)
        {
            var button = Object.FindObjectsByType<Button>().SingleOrDefault(item => item.name == name);
            Assert.That(button, Is.Not.Null, "Expected visible button: " + name);
            Assert.That(button.IsInteractable(), Is.True, name);
            var scroll = button.GetComponentInParent<ScrollRect>();
            if (scroll) PhoneLayout.Reveal(scroll, (RectTransform)button.transform);
            yield return null;
            Canvas.ForceUpdateCanvases();
            Vector2 point = PhoneLayoutTests.BoundsInWindow(button.transform).center;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.FirstOrDefault().gameObject?.GetComponentInParent<Button>(), Is.SameAs(button),
                "The button must be the actual raycast target: " + name);
            yield return TouchAt(point);
        }

        IEnumerator TouchAt(Vector2 point)
        {
            int id = ++touchId;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id,
                phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
            yield return null; yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id,
                phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            yield return null; yield return null;
        }

        sealed class PendingPicker : IPlanImportProvider
        {
            internal int Calls;
            public async Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
            {
                Calls++;
                await Task.Delay(Timeout.Infinite, cancellation);
                return new PlanPickResult { Canceled = true };
            }
            public Task<PlanDocumentInfo> InspectAsync(string path, PlanFileKind kind, CancellationToken cancellation) =>
                throw new InvalidOperationException("The entry test does not select files.");
            public Task RenderAsync(string path, PlanFileKind kind, int page, int maxSide, string output, CancellationToken cancellation) =>
                throw new InvalidOperationException("The entry test does not render files.");
        }
    }
}
