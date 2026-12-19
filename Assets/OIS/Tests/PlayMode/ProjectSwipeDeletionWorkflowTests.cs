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
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed class ProjectSwipeDeletionWorkflowTests : CataloguePreferenceFixture
    {
        const string Manual = "room-11111111111111111111111111111111";
        const string Draft = "room-22222222222222222222222222222222";
        const string Imported = "plan-33333333333333333333333333333333";
        const string Recommended = "plan-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        string folder, evidence, pointer;
        RoomSaveStore home;
        MeasuredProject project;
        MeasuredOverlay overlay;
        Mouse mouse;
        Touchscreen touch;
        int touchId = 300;
        bool oldBackground;
        InputSettings.UpdateMode oldUpdate;
        InputSettings.BackgroundBehavior oldInputBackground;
        InputSettings.EditorInputBehaviorInPlayMode oldFocus;
#if UNITY_EDITOR
        GlassAppRenderingTests.EditorGameViewScope view;
#endif

        IEnumerator Prepare(string pointerKind, string only = null)
        {
            Assert.That(Application.isBatchMode, Is.True, "Synthetic store and queued input belong to the sole isolated runner.");
            pointer = pointerKind;
            mouse = null; touch = null;
            oldBackground = Application.runInBackground; Application.runInBackground = true;
            var settings = InputSystem.settings;
            oldUpdate = settings.updateMode; oldInputBackground = settings.backgroundBehavior; oldFocus = settings.editorInputBehaviorInPlayMode;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            if (pointer == "mouse") mouse = InputSystem.AddDevice<Mouse>(); else touch = InputSystem.AddDevice<Touchscreen>();
            folder = Path.Combine(Path.GetTempPath(), "ois-swipe-workflow-" + Guid.NewGuid().ToString("N"));
            home = new RoomSaveStore(folder);
            if (only == null || only == "home") Seed(home, "Home kitchen");
            if (only == null || only == "manual") Seed(home.ForProject(Manual), "Manual office");
            if (only == null || only == "draft") SeedDraft(home.ForProject(Draft), "Draft bedroom");
            if (only == null || only == "imported") Seed(home.ForProject(Imported), "Imported loft", true);
            if (only == "imported-draft") SeedDraft(home.ForProject(Imported), "Imported draft");
            var recommended = home.ForProject(Recommended);
            Seed(recommended, "Recommended anchor", true);
            Directory.SetCreationTimeUtc(Path.GetDirectoryName(recommended.ReferenceDirectory), DateTime.UtcNow.AddMinutes(1));
            Directory.CreateDirectory(Path.Combine(folder, "projects", "unrelated-assets"));
            File.WriteAllText(Path.Combine(folder, "projects", "unrelated-assets", "keep.bin"), "unrelated directory");
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>(); overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            project.UseStore(home); overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
#if UNITY_EDITOR
            view = GlassAppRenderingTests.EditorGameViewScope.ConfigureCanonical();
            for (int i = 0; i < 120 && !view.HasActualPixels; ++i) { view.Repaint(); yield return new WaitForSecondsRealtime(.025f); }
            Assert.That(view.HasActualPixels, Is.True);
#endif
            yield return RefreshPage();
            Assert.That(overlay.GetComponent<Canvas>().scaleFactor, Is.EqualTo(3).Within(.01f));
            evidence = Environment.GetEnvironmentVariable("OIS_SWIPE_EVIDENCE");
            if (!string.IsNullOrEmpty(evidence)) Directory.CreateDirectory(evidence);
        }

        [TearDown] public void Cleanup()
        {
            if (overlay) overlay.enabled = false;
            if (project) { if (project.Draft != null) project.SuspendDraft(); if (project.IsOpen) project.Close(true); project.enabled = false; }
            if (mouse?.added == true) InputSystem.RemoveDevice(mouse);
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            mouse = null; touch = null;
#if UNITY_EDITOR
            view?.Dispose(); view = null;
#endif
            InputSystem.settings.updateMode = oldUpdate; InputSystem.settings.backgroundBehavior = oldInputBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = oldFocus; Application.runInBackground = oldBackground;
            if (folder != null)
            {
                Assert.That(Path.GetFullPath(folder), Does.StartWith(Path.GetFullPath(Path.GetTempPath()) + "ois-swipe-workflow-"));
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator ActualSwipeCloseScrollAndInlineEditingPreserveProjects([Values("mouse", "touch")] string kind)
        {
            yield return Prepare(kind);
            var before = OriginalBytes();
            var big = Button("Open imported house " + Recommended);
            Assert.That(big.GetComponent<ProjectCardSwipe>(), Is.Null, "The big recommended card is unchanged.");
            Assert.That(Button("Delete project " + Recommended), Is.Null);
            yield return Drag(big.gameObject, new(100, 0), new(.55f, .75f));
            Assert.That(Object.FindObjectsByType<ProjectCardSwipe>().Any(card => card.IsRevealed), Is.False);
            Assert.That(project.IsOpen, Is.False); AssertOriginals(before);
            var featured = Card(Imported);
            Assert.That(featured.GetComponent<RectTransform>().rect.height, Is.EqualTo(84).Within(.1f));
            yield return Swipe(featured, new(110, 0));
            Assert.That(featured.IsRevealed, Is.True); Assert.That(project.IsOpen, Is.False);
            Assert.That(Field(Imported).isFocused, Is.False); AssertOriginals(before);
            Assert.That(Object.FindObjectsByType<ProjectCardSwipe>().Count(card => card.IsRevealed), Is.EqualTo(1));
            yield return Capture(kind + "-row-reveal");
            yield return Swipe(featured, new(-110, 0)); Assert.That(featured.IsRevealed, Is.False); AssertOriginals(before);

            // A previously unfocused name is a swipe surface, not a focus/rename shortcut.
            var name = Field(Imported);
            yield return Drag(name.gameObject, new(100, 0), new(.65f, .5f));
            Assert.That(featured.IsRevealed, Is.True); Assert.That(name.isFocused, Is.False);
            Assert.That(GameObject.Find("Project name keyboard"), Is.Null); Assert.That(project.IsOpen, Is.False);
            yield return Press(Button("Delete project " + Imported).gameObject);
            Assert.That(GameObject.Find("Project deletion confirmation"), Is.Not.Null);
            Assert.That(Button("Confirm project deletion"), Is.Not.Null); AssertOriginals(before);
            Assert.That(Object.FindObjectsByType<Button>().Count(button => button.name == "Undo project deletion"), Is.EqualTo(1));
            yield return Capture(kind + "-confirmation");
            yield return Press(Button("Undo project deletion").gameObject);
            Assert.That(GameObject.Find("Project deletion confirmation"), Is.Null); Assert.That(home.ForProject(Imported).IsProjectArchived, Is.False);
            Assert.That(Button("Undo project deletion"), Is.Null, "No standalone Undo control is added to Projects.");
            AssertOriginals(before);

            yield return Swipe(featured, new(110, 0));
            var ordinary = Card(Manual);
            yield return Swipe(ordinary, new(110, 0));
            Assert.That(ordinary.IsRevealed, Is.True); Assert.That(featured.IsRevealed, Is.False);
            Assert.That(Object.FindObjectsByType<ProjectCardSwipe>().Count(card => card.IsRevealed), Is.EqualTo(1));
            var list = ordinary.GetComponentInParent<ScrollRect>();
            float start = list.content.anchoredPosition.y;
            yield return Swipe(ordinary, new(3, 65));
            Assert.That(ordinary.IsRevealed, Is.False); Assert.That(Mathf.Abs(list.content.anchoredPosition.y - start), Is.GreaterThan(5));
            Assert.That(project.IsOpen, Is.False); AssertOriginals(before);
            list.StopMovement();

            // An outside pointer start closes a reveal without performing another action.
            yield return Swipe(ordinary, new(110, 0));
            var header = GameObject.Find("App header").GetComponent<RectTransform>();
            yield return TouchOrMouse(Point(header, new(.5f, .04f)), Vector2.zero);
            Assert.That(ordinary.IsRevealed, Is.False); AssertOriginals(before);

            yield return Press(name.gameObject);
            Assert.That(name.isFocused, Is.True); Assert.That(project.IsOpen, Is.False);
            yield return Drag(name.gameObject, new(70, 0), new(.12f, .5f));
            Assert.That(name.isFocused, Is.True); Assert.That(featured.IsRevealed, Is.False);
            Assert.That(name.selectionStringAnchorPosition, Is.Not.EqualTo(name.selectionStringFocusPosition), "Focused text must retain selection dragging.");
            if (!TouchScreenKeyboard.isSupported)
            {
                name.selectionStringAnchorPosition = 0; name.selectionStringFocusPosition = name.text.Length;
                yield return Press(Button("Search key A").gameObject);
                Assert.That(name.text.ToLowerInvariant(), Is.EqualTo("a")); Assert.That(name.isFocused, Is.True);
                yield return Press(Button("Search key Done").gameObject);
                Assert.That(home.ForProject(Imported).ReadProjectTitle("missing").ToLowerInvariant(), Is.EqualTo("a"));
            }
            // Ordinary taps still open the stable card identity after prior swipe suppression.
            yield return Press(featured.gameObject, new(.96f, .5f));
            Assert.That(project.IsOpen, Is.True); Assert.That(project.IsImportedHouse, Is.True);
            Assert.That(project.ReferenceDirectory, Is.EqualTo(home.ForProject(Imported).ReferenceDirectory));
            if (!string.IsNullOrEmpty(evidence)) File.WriteAllText(Path.Combine(evidence, kind + "-interaction.json"), JsonConvert.SerializeObject(new {
                sourceCommit = Environment.GetEnvironmentVariable("OIS_SWIPE_SOURCE_COMMIT"), pointer = kind, pixels = new[] { Screen.width, Screen.height },
                scale = overlay.GetComponent<Canvas>().scaleFactor, scope = "Synthetic queued InputSystem -> actual UI raycasts/handlers; desktop-only; isolated store.",
                bigCardUnchanged = true, smallRowReveal = true, leftClose = true, outsideClose = true, singleReveal = true, verticalScroll = true,
                noDeletionOnSwipe = true, popupUndoPreservesBytes = true, noStandaloneUndo = true, unfocusedNameSwipe = true,
                focusedNameSelection = true, keyboardEditing = true, tapOpenStableId = Imported }, Formatting.Indented));
        }

        [UnityTest]
        public IEnumerator ConfirmDeleteAndRecoveryKeepExactOtherBytesAcrossProjectKinds(
            [Values("home", "manual", "draft", "imported", "imported-draft")] string type)
        {
            yield return Prepare("touch", type);
            string id = type == "home" ? null : type == "manual" ? Manual : type == "draft" ? Draft : Imported;
            var target = id == null ? home : home.ForProject(id);
            var before = OriginalBytes();
            yield return Swipe(Card(id), new(110, 0)); Assert.That(target.IsProjectArchived, Is.False);
            yield return Press(Button("Delete project " + (id ?? "home")).gameObject);
            Assert.That(target.IsProjectArchived, Is.False); AssertOriginals(before);
            yield return Press(Button("Confirm project deletion").gameObject);
            Assert.That(target.IsProjectArchived, Is.True); Assert.That(target.HasSave || target.HasDraft, Is.False);
            Assert.That(Object.FindObjectsByType<ProjectNameInputField>().Any(field => field.name == "Project name " + (id ?? "home")), Is.False);
            Assert.That(Button("Undo project deletion"), Is.Null);
            Assert.That(Button("Open demo house"), Is.Not.Null); AssertOriginals(before);
            project.UseStore(new RoomSaveStore(folder)); yield return RefreshPage();
            Assert.That(Object.FindObjectsByType<ProjectNameInputField>().Any(field => field.name == "Project name " + (id ?? "home")), Is.False);
            // Storage recovery is tested without adding a user-facing Trash/Undo screen.
            home.RestoreProject(home.LastArchivedProject()); yield return RefreshPage();
            Assert.That(Card(id), Is.Not.Null); AssertOriginals(before);
            Assert.That(Object.FindObjectsByType<TMP_Text>().Any(text => text.text == "Swipe to delete"), Is.False);
        }

        [UnityTest]
        public IEnumerator ProjectsOffsetSurvivesSettingsChangesAndBothExits()
        {
            yield return Prepare("mouse");
            overlay.PreviewProfile = new PhoneLayout.Profile(568, 320, 0, 0);
            yield return null;
            foreach (string exit in new[] { "Back", "Done" })
            {
                var list = Card(Manual).GetComponentInParent<ScrollRect>();
                list.content.anchoredPosition = Vector2.up * (exit == "Back" ? 120 : 280);
                yield return null;
                float offset = list.content.anchoredPosition.y;
                Assert.That(offset, Is.GreaterThan(100));
                yield return PhoneLayoutTests.Press("Settings");
                var settings = Button("Quick move").GetComponentInParent<ScrollRect>();
                settings.content.anchoredPosition = Vector2.up * 85;
                foreach (string option in new[] { "Quick move", "Feet and inches", "Metres" })
                {
                    yield return PhoneLayoutTests.Press(option);
                    settings = Button(option).GetComponentInParent<ScrollRect>();
                    Assert.That(settings.content.anchoredPosition.y, Is.EqualTo(85).Within(1), option);
                }
                yield return PhoneLayoutTests.Press(exit);
                var returned = Card(Manual).GetComponentInParent<ScrollRect>();
                Assert.That(returned.content.anchoredPosition.y, Is.EqualTo(offset).Within(1), exit);
            }
        }

        [UnityTest]
        public IEnumerator DeletionKeepsScrollThroughUndoAndClampsAfterConfirmation([Values(false, true)] bool atEnd)
        {
            yield return Prepare("touch");
            string id = atEnd ? null : Imported;
            var list = Card(id).GetComponentInParent<ScrollRect>();
            list.verticalNormalizedPosition = atEnd ? 0 : .65f;
            yield return null;
            yield return Swipe(Card(id), new(110, 0));
            var delete = Button("Delete project " + (id ?? "home"));
            float before = list.content.anchoredPosition.y;
            Assert.That(before, Is.GreaterThan(5));
            yield return Press(delete.gameObject);
            yield return Press(Button("Undo project deletion").gameObject);
            Assert.That(list.content.anchoredPosition.y, Is.EqualTo(before).Within(1));
            yield return Swipe(Card(id), new(110, 0));
            yield return Press(delete.gameObject);
            yield return Press(Button("Confirm project deletion").gameObject);
            Assert.That((id == null ? home : home.ForProject(id)).IsProjectArchived, Is.True);
            var after = Card(Manual).GetComponentInParent<ScrollRect>();
            float end = after.content.rect.height - after.viewport.rect.height;
            Assert.That(end, Is.GreaterThan(5));
            Assert.That(before > end, Is.EqualTo(atEnd));
            Assert.That(after.content.anchoredPosition.y, Is.EqualTo(Mathf.Min(before, end)).Within(1));
        }

        [UnityTest]
        public IEnumerator ConfirmedOrdinaryRowReflowCannotRedirectNextDeletionToAnotherProject()
        {
            yield return Prepare("mouse"); var before = OriginalBytes();
            foreach (string id in new[] { Manual, (string)null })
            {
                yield return Swipe(Card(id), new(110, 0));
                yield return Press(Button("Delete project " + (id ?? "home")).gameObject);
                yield return Press(Button("Confirm project deletion").gameObject);
                Assert.That((id == null ? home : home.ForProject(id)).IsProjectArchived, Is.True);
                Assert.That(home.ForProject(Imported).HasSave, Is.True); Assert.That(home.ForProject(Draft).HasDraft, Is.True);
                Assert.That(Card(Imported), Is.Not.Null); Assert.That(Card(Draft), Is.Not.Null); AssertOriginals(before);
            }
        }

        [UnityTest]
        public IEnumerator CreatingAfterHomeDeletionUsesNewSlotAndKeepsArchivedHomeBytes()
        {
            yield return Prepare("touch", "home"); var before = OriginalBytes();
            yield return Swipe(Card(null), new(110, 0));
            yield return Press(Button("Delete project home").gameObject);
            yield return Press(Button("Confirm project deletion").gameObject);
            yield return Press(Button("New project").gameObject);
            var name = Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == "New project title");
            name.text = "Fresh project";
            yield return Press(Button("Create room or floor plan").gameObject);
            Assert.That(project.ReferenceDirectory, Is.Not.EqualTo(home.ReferenceDirectory));
            Assert.That(project.ReferenceDirectory, Does.Contain("p-room-"));
            Assert.That(home.IsProjectArchived, Is.True); AssertOriginals(before);
        }

        [UnityTest]
        public IEnumerator ASecondFingerCancelsTheFirstSwipeInsteadOfLeavingTwoActionsOpen()
        {
            yield return Prepare("touch"); var before = OriginalBytes();
            var first = Card(Imported); var second = Card(Draft);
            Vector2 a = Point(first.GetComponent<RectTransform>(), new(.65f, .9f));
            Vector2 b = Point(second.GetComponent<RectTransform>(), new(.65f, .9f));
            Queue(a, true, TouchPhase.Began, 700); yield return null; yield return null;
            Queue(a + Vector2.right * 260, true, TouchPhase.Moved, 700); yield return null; yield return null;
            Assert.That(first.IsRevealed, Is.True);
            Queue(b, true, TouchPhase.Began, 701); yield return null; yield return null;
            Queue(b + Vector2.right * 260, true, TouchPhase.Moved, 701); yield return null; yield return null;
            Queue(a + Vector2.right * 300, true, TouchPhase.Moved, 700); yield return null; yield return null;
            Assert.That(first.IsRevealed, Is.False); Assert.That(second.IsRevealed, Is.True);
            Assert.That(Object.FindObjectsByType<ProjectCardSwipe>().Count(card => card.IsRevealed), Is.EqualTo(1));
            Queue(a + Vector2.right * 300, false, TouchPhase.Ended, 700); yield return null;
            Queue(b + Vector2.right * 260, false, TouchPhase.Ended, 701); yield return null; yield return null;
            Assert.That(project.IsOpen, Is.False); AssertOriginals(before);
        }

        static void Seed(RoomSaveStore store, string title, bool house = false)
        {
            var floor = FloorPlan.FromMeasured(new RoomState(5, 4, 2.6));
            if (house) store.SaveHouse(new[] { new LevelHistory(new MeasuredLevel("ground", "Ground", 0, default, floor)) }, "ground", 0);
            else store.Save(new FloorHistory(floor), 0);
            store.SaveProjectTitle(title);
        }
        static void SeedDraft(RoomSaveStore store, string title)
        {
            store.SaveDraft(new RoomSaveStore.DraftSession(new RoomDraft("drawing", "Drawing", RoomShape.Drawn, Array.Empty<PlanPoint>(), null), null, null, 0, false));
            store.SaveProjectTitle(title);
        }
        IEnumerator RefreshPage() { yield return Press(Button("Settings").gameObject); yield return Press(Button("Done").gameObject); }
        static Button Button(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(value => value.name == name);
        static ProjectNameInputField Field(string id) => Object.FindObjectsByType<ProjectNameInputField>().Single(value => value.name == "Project name " + (id ?? "home"));
        static ProjectCardSwipe Card(string id) => Field(id).GetComponentInParent<ProjectCardSwipe>();
        IEnumerator Swipe(ProjectCardSwipe card, Vector2 delta) => Drag(card.gameObject, delta, new(.65f, .9f));
        IEnumerator Press(GameObject target, Vector2? position = null) => Drag(target, Vector2.zero, position ?? new Vector2(.5f, .5f));
        IEnumerator Drag(GameObject target, Vector2 logicalDelta, Vector2 position)
        {
            Assert.That(target, Is.Not.Null);
            var rect = target.GetComponent<RectTransform>(); var list = target.GetComponentInParent<ScrollRect>();
            if (list) { list.StopMovement(); Canvas.ForceUpdateCanvases(); PhoneLayout.Reveal(list, rect); }
            yield return null; yield return null; Canvas.ForceUpdateCanvases();
            Vector2 point = Point(rect, position);
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.Count > 0 && (hits[0].gameObject == target || hits[0].gameObject.transform.IsChildOf(target.transform)), Is.True, target.name + " actual top hit");
            yield return TouchOrMouse(point, logicalDelta * overlay.GetComponent<Canvas>().scaleFactor);
        }
        IEnumerator TouchOrMouse(Vector2 start, Vector2 delta)
        {
            int id = ++touchId;
            Queue(start, true, TouchPhase.Began, id); yield return null; yield return null;
            if (delta != Vector2.zero)
                for (int i = 1; i <= 8; ++i) { Queue(start + delta * i / 8, true, TouchPhase.Moved, id); yield return null; yield return null; }
            Queue(start + delta, false, TouchPhase.Ended, id); yield return null; yield return null;
        }
        void Queue(Vector2 point, bool down, TouchPhase phase, int id)
        {
            if (mouse != null) InputSystem.QueueStateEvent(mouse, down ? new MouseState { position = point }.WithButton(MouseButton.Left) : new MouseState { position = point });
            else InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = phase, position = point });
        }
        static Vector2 Point(RectTransform rect, Vector2 position) => RectTransformUtility.WorldToScreenPoint(null,
            rect.TransformPoint(new Vector3(Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, position.x), Mathf.Lerp(rect.rect.yMin, rect.rect.yMax, position.y))));
        Dictionary<string, byte[]> OriginalBytes() => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
        static void AssertOriginals(Dictionary<string, byte[]> before) { foreach (var file in before) CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key), file.Key); }
        IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(evidence)) yield break;
#if UNITY_EDITOR
            view.Repaint(); yield return new WaitForSecondsRealtime(.05f);
            var target = view.ActualTarget; var previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                if (SystemInfo.graphicsUVStartsAtTop)
                {
                    var pixels = image.GetPixels32(); var row = new Color32[target.width];
                    for (int y = 0; y < target.height / 2; ++y) { int other = target.height - 1 - y;
                        Array.Copy(pixels, y * target.width, row, 0, target.width); Array.Copy(pixels, other * target.width, pixels, y * target.width, target.width); Array.Copy(row, 0, pixels, other * target.width, target.width); }
                    image.SetPixels32(pixels); image.Apply();
                }
                File.WriteAllBytes(Path.Combine(evidence, name + ".png"), image.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
#endif
        }
    }
}
