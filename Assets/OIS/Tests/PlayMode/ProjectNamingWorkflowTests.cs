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
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class ProjectNamingWorkflowTests : CataloguePreferenceFixture
    {
        string folder;
        MeasuredProject project;
        MeasuredOverlay overlay;
        RoomSaveStore home;

        [TearDown] public void CleanupNamingStore()
        {
            if (project)
            {
                if (project.Draft != null) project.SuspendDraft();
                if (project.IsOpen) project.Close(true);
            }
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        IEnumerator Prepare(Action<RoomSaveStore> seed = null)
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-project-naming-" + Guid.NewGuid().ToString("N"));
            home = new RoomSaveStore(folder); seed?.Invoke(home);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            project.UseStore(home); overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return null;
            yield return Tap("Settings"); yield return Tap("Done");
        }

        [UnityTest]
        public IEnumerator InlineCreationTitleUsesRealTextKeysSurvivesBackAndDoesNotNameTheRoom()
        {
            yield return Prepare(); yield return Tap("New project");
            var field = Field("New project title");
            Assert.That(field.keyboardType, Is.EqualTo(TouchScreenKeyboardType.Default));
            Assert.That(field.readOnly, Is.False); Assert.That(field.GetComponent<NumericKeypadBinding>(), Is.Null);
            yield return Tap(field.gameObject);
            if (!TouchScreenKeyboard.isSupported)
            {
                yield return Tap("Search key Shift"); yield return Tap("Search key L");
                yield return Tap("Search key O"); yield return Tap("Search key F"); yield return Tap("Search key T");
                Assert.That(field.text, Is.EqualTo("Loft"));
                var host = GameObject.Find("New project title keyboard").GetComponent<RectTransform>();
                CheckWithinSafe(host);
                overlay.PreviewProfile = new PhoneLayout.Profile(844, 390, 0, 21, 47, 47);
                yield return null; Canvas.ForceUpdateCanvases();
                CheckWithinSafe(host);
                Assert.That(GameObject.Find("Page body").GetComponent<RectTransform>().rect.height, Is.GreaterThanOrEqualTo(79.9f));
                overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13"); yield return null;
                yield return Tap("Search key Done");
            }
            else field.text = "Loft"; // Platform keyboard itself requires real-phone acceptance.
            Assert.That(File.Exists(Path.Combine(folder, "project.json")), Is.False, "Typing alone cannot persist metadata.");
            yield return Tap("Create room or floor plan");
            Assert.That(home.ReadProjectTitle("missing"), Is.EqualTo("Loft"));
            yield return Tap("Back");
            Assert.That(Field("New project title").text, Is.EqualTo("Loft"), "Returning from room type must keep the explicit creation draft.");
            yield return Tap("Create room or floor plan"); yield return Tap("Kitchen");
            yield return Tap("Rectangle"); yield return Tap("Create room");
            Assert.That(project.ProjectTitle, Is.EqualTo("Loft"));
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Kitchen"));
            string roomId = project.ActiveRoom.Id;
            Assert.That(project.Save(), Is.True, project.Status);
            yield return ReturnToProjects(); yield return Tap("Open saved room");
            Assert.That(project.ProjectTitle, Is.EqualTo("Loft"));
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Kitchen")); Assert.That(project.ActiveRoom.Id, Is.EqualTo(roomId));
        }

        [UnityTest]
        public IEnumerator EmptyOptionalTitleDrawsAnUntitledProjectWithoutAnotherNavigationStep()
        {
            yield return Prepare(); yield return Tap("New project");
            Field("New project title").text = "   ";
            yield return Tap("Draw a floor plan");
            Assert.That(GameObject.Find("Draw"), Is.Not.Null);
            Assert.That(project.Draft.Name, Is.EqualTo("Room"));
            Assert.That(project.ProjectTitle, Is.EqualTo("Untitled project"));
            Assert.That(home.LoadDraft().Draft.Name, Is.EqualTo("Room"));
        }

        [UnityTest]
        public IEnumerator InlineNameKeepsEditingAcrossRealKeyboardTaps([Values("mouse", "touch")] string pointer)
        {
            var settings = InputSystem.settings;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            Mouse mouse = pointer == "mouse" ? InputSystem.AddDevice<Mouse>() : null;
            Touchscreen touch = pointer == "touch" ? InputSystem.AddDevice<Touchscreen>() : null;
            int touchId = 9200;
            yield return Prepare(store => store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(5, 4, 2.6))), 0));
            if (TouchScreenKeyboard.isSupported) yield break;
            byte[] roomBefore = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            var field = Field("Project name home");
            yield return QueuedTap(field.gameObject);
            field.selectionStringAnchorPosition = 0; field.selectionStringFocusPosition = field.text.Length;
            foreach (string key in new[] { "Shift", "L", "O", "F", "T", "Space", "Numbers", "2", "3", "Backspace", "Numbers" })
            {
                var button = Button("Search key " + key);
                Assert.That(button, Is.Not.Null, key);
                yield return QueuedTap(button.gameObject);
                Assert.That(field.GetComponent<FurnitureSearchKeyboard>().IsOpen, Is.True, key + " must not close the keyboard.");
                Assert.That(field.isFocused, Is.True, key + " must keep the name focused.");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(field.gameObject));
                Assert.That(project.IsOpen, Is.False);
            }
            Assert.That(field.text, Is.EqualTo("Loft 2"));
            Assert.That(File.Exists(Path.Combine(folder, "project.json")), Is.False, "Key taps must not submit partial names.");
            Assert.That(Labels().Any(label => label.text == "Text keyboard"), Is.False);
            Assert.That(GameObject.Find("Search keyboard title"), Is.Null);
            yield return QueuedTap(Button("Search key Done").gameObject);
            Assert.That(home.ReadProjectTitle("missing"), Is.EqualTo("Loft 2"));
            Assert.That(field.GetComponent<FurnitureSearchKeyboard>().IsOpen, Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(roomBefore));
            yield return Tap("Settings"); yield return Tap("Done");
            Assert.That(Field("Project name home").text, Is.EqualTo("Loft 2"));

            IEnumerator QueuedTap(GameObject target)
            {
                var rect = target.GetComponent<RectTransform>();
                var parentScroll = target.GetComponentInParent<ScrollRect>();
                Canvas.ForceUpdateCanvases();
                if (parentScroll) PhoneLayout.Reveal(parentScroll, rect);
                yield return null; Canvas.ForceUpdateCanvases();
                Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
                Assert.That(hits.Count > 0 && (hits[0].gameObject == target || hits[0].gameObject.transform.IsChildOf(target.transform)), Is.True, target.name);
                int id = touchId++;
                if (mouse != null) InputSystem.QueueStateEvent(mouse, new MouseState { position = point }.WithButton(MouseButton.Left));
                else InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                yield return null; yield return null;
                if (mouse != null) InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                else InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                yield return null; yield return null;
            }
        }

        [UnityTest]
        public IEnumerator LegacySavedCardCancelDoesNotWriteAndRenamePreservesRoomBytesAndHistory()
        {
            yield return Prepare(store =>
            {
                var room = PlanRoom.FromMeasured(new RoomState(5, 4, 2.6)).WithName("Kitchen original");
                var previous = new FloorPlan(new[] { room.Edit(room.Interior.Resize(4, 4, 2.6)) });
                var next = new FloorPlan(new[] { room.Edit(room.Interior.Resize(6, 4, 2.6)) });
                store.Save(new FloorHistory(new FloorPlan(new[] { room }), new[] { previous }, new[] { next }), 0);
            });
            byte[] roomBefore = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            var before = home.Load();
            Assert.That(before.Floor.UndoEntries.Count, Is.EqualTo(1)); Assert.That(before.Floor.RedoEntries.Count, Is.EqualTo(1));
            var title = Field("Project name home");
            Assert.That(title.text, Is.EqualTo("Kitchen original"));
            Assert.That(Object.FindObjectsByType<Button>().Any(button => button.name.StartsWith("Rename project")), Is.False);
            Assert.That(Labels().Any(label => label.text.Contains("Saved on this device")), Is.False);
            yield return Tap(title.gameObject);
            Assert.That(project.IsOpen, Is.False, "Tapping the name must not open its parent card.");
            Assert.That(GameObject.Find("Project rename modal"), Is.Null);
            title.text = "Canceled title";
            Assert.That(title.isFocused, Is.True);
            // TMP consumes legacy Event key presses; queued InputSystem state
            // does not populate that queue in a batch Editor.
            title.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
            title.DeactivateInputField(); yield return null;
            Assert.That(title.text, Is.EqualTo("Kitchen original"));
            Assert.That(File.Exists(Path.Combine(folder, "project.json")), Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(roomBefore));
            yield return Tap(title.gameObject);
            title.text = "Independent home project";
            // Tapping away saves the inline title without another menu or action.
            yield return Tap("Settings"); yield return Tap("Done");
            Assert.That(home.ReadProjectTitle("missing"), Is.EqualTo("Independent home project"));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(roomBefore));
            var after = home.Load();
            Assert.That(after.Revision, Is.EqualTo(before.Revision));
            Assert.That(after.Floor.Current.Rooms[0].Name, Is.EqualTo("Kitchen original"));
            Assert.That(after.Floor.Current.Rooms[0].Id, Is.EqualTo(before.Floor.Current.Rooms[0].Id));
            Assert.That(after.Floor.UndoEntries.Count, Is.EqualTo(before.Floor.UndoEntries.Count));
            var displayed = Field("Project name home");
            Assert.That(displayed.text, Is.EqualTo("Independent home project"));
            Assert.That(displayed.textComponent.text.TrimEnd('\u200B'), Is.EqualTo("Independent home project"));
            yield return Tap("Open saved room");
            Assert.That(project.ProjectTitle, Is.EqualTo("Independent home project"));
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Kitchen original"));
        }

        [UnityTest]
        public IEnumerator DraftCardsRenameWithoutChangingDraftOrFolderAndRemainResumable([Values("home", "manual", "imported")] string kind)
        {
            string id = kind == "home" ? null : (kind == "manual" ? "room-" : "plan-") + Guid.NewGuid().ToString("N");
            RoomSaveStore target = null; string directory = null;
            yield return Prepare(store =>
            {
                target = id == null ? store : store.ForProject(id); directory = Path.GetDirectoryName(target.ReferenceDirectory);
                FloorHistory committed = null; long revision = 0;
                if (kind == "imported")
                {
                    var room = PlanRoom.FromMeasured(new RoomState(5, 4, 2.6));
                    committed = new FloorHistory(new FloorPlan(new[] { room })); revision = target.Save(committed, 0);
                    File.WriteAllText(Path.Combine(directory, "title.txt"), "Legacy imported project");
                }
                var draft = new RoomDraft("draft-room", "Original room draft", RoomShape.Drawn, Array.Empty<PlanPoint>(), null);
                target.SaveDraft(new RoomSaveStore.DraftSession(draft, committed,
                    committed?.Current.Rooms[0].Id, revision, false));
            });
            var original = Directory.GetFiles(directory, "*.json").ToDictionary(path => path, File.ReadAllBytes);
            var title = Field("Project name " + (id ?? "home"));
            yield return Tap(title.gameObject);
            Assert.That(project.Draft, Is.Null, "Name editing must leave the draft unopened.");
            Assert.That(title.text, Is.EqualTo(kind == "imported" ? "Legacy imported project" : "Original room draft"));
            title.text = "Renamed " + kind + " project";
            yield return FinishName(title);
            Assert.That(Path.GetDirectoryName(target.ReferenceDirectory), Is.EqualTo(directory));
            foreach (var item in original) Assert.That(File.ReadAllBytes(item.Key), Is.EqualTo(item.Value), item.Key);
            Assert.That(target.LoadDraft().Draft.Name, Is.EqualTo("Original room draft"));
            string open = kind == "home" ? "Resume draft" : kind == "manual" ? "Open manual project " + id : "Open imported house " + id;
            yield return Tap(open);
            Assert.That(project.Draft.Id, Is.EqualTo("draft-room"));
            Assert.That(project.Draft.Name, Is.EqualTo("Original room draft"));
            Assert.That(project.ProjectTitle, Is.EqualTo("Renamed " + kind + " project"));
        }

        [UnityTest]
        public IEnumerator ImportedCreationUsesChosenProjectTitleAndRenameKeepsImportedRoomIdentity()
        {
            yield return Prepare();
            string source = Path.Combine(folder, "ground-source.png"); Directory.CreateDirectory(folder);
            var image = new Texture2D(400, 300, TextureFormat.RGBA32, false);
            byte[] raster;
            try { image.SetPixels32(Enumerable.Repeat(new Color32(255, 255, 255, 255), 400 * 300).ToArray()); image.Apply(); raster = image.EncodeToPNG(); }
            finally { Object.Destroy(image); }
            File.WriteAllBytes(source, raster);
            overlay.PlanImportProvider = new NamingPageProvider(source, raster);
            yield return Tap("New project"); Field("New project title").text = "River house";
            yield return Tap("Upload floor plan");
            yield return Tap("Files");
            yield return CatalogueImportTests.Until(() => GameObject.Find("Review level 1"));
            yield return Tap("Review level 1");
            yield return CatalogueImportTests.Until(() => GameObject.Find("Known span"));
            yield return Tap("Known span");
            yield return RasterTap(.2f, .2f); yield return RasterTap(.8f, .2f); Field("Measurement").text = Length(6);
            yield return Tap("Set length");
            yield return RasterTap(.2f, .2f); yield return RasterTap(.2f, .8f); Field("Measurement").text = Length(4.5);
            yield return Tap("Set and trace"); yield return Tap("Set alignment point");
            yield return RasterTap(.2f, .2f);
            foreach (Vector2 point in new[] { new Vector2(.2f, .2f), new(.8f, .2f), new(.8f, .8f), new(.2f, .8f) })
                yield return RasterTap(point.x, point.y);
            Field("Room name").text = "Ground room";
            yield return Tap("Finish room"); yield return Tap("Review levels"); yield return Tap("Create house");
            Assert.That(project.IsImportedHouse, Is.True, project.Status);
            Assert.That(project.ProjectTitle, Is.EqualTo("River house"));
            string roomId = project.ActiveRoom.Id;
            var item = project.ImportedHouses().Single(); var target = home.ForProject(item.Id);
            string directory = Path.GetDirectoryName(target.ReferenceDirectory);
            byte[] roomBefore = File.ReadAllBytes(Path.Combine(directory, "room.json"));
            yield return ReturnToProjects();
            var title = Field("Project name " + item.Id);
            yield return Tap(title.gameObject);
            title.text = "Renamed river house"; yield return FinishName(title);
            Assert.That(File.ReadAllBytes(Path.Combine(directory, "room.json")), Is.EqualTo(roomBefore));
            Assert.That(File.ReadAllBytes(source), Is.EqualTo(raster));
            yield return Tap("Open imported house " + item.Id);
            Assert.That(project.ProjectTitle, Is.EqualTo("Renamed river house"));
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Ground room")); Assert.That(project.ActiveRoom.Id, Is.EqualTo(roomId));
        }

        static IEnumerator FinishName(TMP_InputField field)
        {
            if (!TouchScreenKeyboard.isSupported) yield return Tap("Search key Done");
            else { field.DeactivateInputField(); yield return null; }
        }

        static string Length(double metres) => Measurement.Format(metres, PlayerPrefs.GetInt(MeasuredOverlay.UnitKey) == 1 ? MeasurementUnit.FeetAndInches : MeasurementUnit.Metres);
        static TMP_InputField Field(string name) => GameObject.Find(name).GetComponent<TMP_InputField>();
        static IEnumerable<TMP_Text> Labels() => Object.FindObjectsByType<TMP_Text>();
        static Button Button(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(item => item.name == name);
        static IEnumerator ReturnToProjects()
        {
            yield return Tap("All rooms");
            yield return Tap(Button("All projects") ? "All projects" : "Projects");
        }
        static IEnumerator Tap(string name)
        {
            var button = Button(name); Assert.That(button, Is.Not.Null, name); Assert.That(button.IsInteractable(), Is.True, name);
            return Tap(button.gameObject);
        }
        static IEnumerator Tap(GameObject target)
        {
            var rect = target.GetComponent<RectTransform>(); var scroll = target.GetComponentInParent<ScrollRect>();
            if (scroll) { Canvas.ForceUpdateCanvases(); PhoneLayout.Reveal(scroll, rect); }
            yield return null; Canvas.ForceUpdateCanvases();
            yield return Pointer(target, RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)));
        }
        static IEnumerator Pointer(GameObject target, Vector2 position)
        {
            var data = new PointerEventData(EventSystem.current) { position = position, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(data, hits);
            var hit = hits.FirstOrDefault().gameObject;
            Assert.That(hit && (hit == target || hit.transform.IsChildOf(target.transform)), Is.True, target.name + " must receive the top raycast.");
            if (ExecuteEvents.GetEventHandler<ISelectHandler>(hit) != EventSystem.current.currentSelectedGameObject)
                EventSystem.current.SetSelectedGameObject(null, data);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerClickHandler);
            yield return null;
        }
        static IEnumerator RasterTap(float u, float v)
        {
            var image = GameObject.Find("Page raster").GetComponent<RawImage>().rectTransform;
            var surface = Object.FindAnyObjectByType<PlanImportPreview>(); var scroll = surface.GetComponentInParent<ScrollRect>();
            Canvas.ForceUpdateCanvases(); PhoneLayout.Reveal(scroll, surface.rectTransform); Canvas.ForceUpdateCanvases();
            var box = image.rect;
            var world = image.TransformPoint(new Vector3(Mathf.Lerp(box.xMin, box.xMax, u), Mathf.Lerp(box.yMax, box.yMin, v)));
            yield return Pointer(surface.gameObject, RectTransformUtility.WorldToScreenPoint(null, world));
        }
        static void CheckWithinSafe(RectTransform rect)
        {
            var safe = GameObject.Find("Safe area").GetComponent<RectTransform>();
            var corners = new Vector3[4]; rect.GetWorldCorners(corners);
            foreach (var point in corners)
            {
                var local = safe.InverseTransformPoint(point);
                Assert.That(local.x, Is.InRange(safe.rect.xMin - .1f, safe.rect.xMax + .1f));
                Assert.That(local.y, Is.InRange(safe.rect.yMin - .1f, safe.rect.yMax + .1f));
            }
        }
        sealed class NamingPageProvider : IPlanImportProvider
        {
            readonly string path;
            readonly byte[] raster;
            internal NamingPageProvider(string path, byte[] raster) { this.path = path; this.raster = raster; }
            public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation) => Task.FromResult(new PlanPickResult
            { Files = new[] { new PlanPickedFile { Path = path, DisplayName = "Ground floor.png" } } });
            public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation) => Task.FromResult(new PlanDocumentInfo { PageCount = 1 });
            public Task RenderAsync(string localPath, PlanFileKind kind, int page, int maxSide, string output, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                int width = Math.Min(400, maxSide), height = width * 3 / 4;
                var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
                try
                {
                    image.SetPixels32(Enumerable.Repeat(new Color32(255, 255, 255, 255), width * height).ToArray()); image.Apply();
                    File.WriteAllBytes(output, image.EncodeToPNG());
                }
                finally { Object.Destroy(image); }
                return Task.CompletedTask;
            }
        }
    }
}
