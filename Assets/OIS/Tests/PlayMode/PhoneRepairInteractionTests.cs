using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class PhoneRepairInteractionTests : CataloguePreferenceFixture
    {
        static readonly string[] Phones = { "320 stress", "13", "13 Pro Max" };
        string folder;
        TouchFocusDiagnostics touchDiagnostics;
        InputSettings scopedInput;
        Touchscreen scopedTouch;
        (InputSettings.UpdateMode update, InputSettings.BackgroundBehavior background,
            InputSettings.EditorInputBehaviorInPlayMode editor) previousInput;
        bool previousRunInBackground;
        [TearDown] public void Cleanup()
        {
            RestoreTouchScope();
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        void RestoreTouchScope()
        {
            touchDiagnostics?.Dispose();
            touchDiagnostics = null;
            if (scopedTouch?.added == true) InputSystem.RemoveDevice(scopedTouch);
            scopedTouch = null;
            if (!scopedInput) return;
            (scopedInput.updateMode, scopedInput.backgroundBehavior, scopedInput.editorInputBehaviorInPlayMode) = previousInput;
            Application.runInBackground = previousRunInBackground;
            scopedInput = null;
        }

        [UnityTest]
        public IEnumerator PointerFocusAndTmpKeyEventsFilterAndRecoverWithoutLosingQuery([ValueSource(nameof(Phones))] string phone)
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-search-input-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(6, 6, 3))), 0);
            var saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor(phone);
            project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
            yield return PhoneLayoutTests.Press("Furnish");
            var search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
            yield return Focus(search, rightEdge: true);
            Type(search, "couch"); yield return null;
            Assert.That(search.isFocused, Is.True);
            Assert.That(Matches(overlay).Any(item => item.CatalogueId == "ois.design.chaise-return-sofa"), Is.True,
                "The alias must work through the input event path.");
            Assert.That(GameObject.Find("Search furniture").GetComponent<TMP_InputField>(), Is.SameAs(search));
            Assert.That(search.textComponent.text, Does.Contain("couch"));
            Assert.That(search.stringPosition, Is.EqualTo(search.text.Length), "Typing advances the insertion position.");
            yield return PhoneLayoutTests.Press("Filter furniture");
            search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
            Assert.That(search.text, Is.EqualTo("couch"));
            yield return Focus(search);
            for (int i = 0; i < 5; i++) search.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Backspace });
            Type(search, "nothingmatchesxyz"); yield return null;
            Assert.That(Matches(overlay).Count, Is.Zero, "Filter view updates matching state even without a result viewport.");
            Assert.That(GameObject.Find("Catalogue result summary").GetComponentInChildren<TMP_Text>().text, Does.StartWith("0 matches"));
            yield return PhoneLayoutTests.Press("Results");
            Assert.That(Object.FindObjectsByType<TMP_Text>().Any(label => label.text == "No matching furniture" && label.gameObject.activeInHierarchy), Is.True);
            yield return PhoneLayoutTests.Press("Clear search & filters");
            Assert.That(Matches(overlay).Count, Is.GreaterThan(400));
            yield return PhoneLayoutTests.Press("Filter furniture");
            yield return PhoneLayoutTests.Press("Category");
            yield return PhoneLayoutTests.Press("Seating");
            yield return PhoneLayoutTests.Press("Results");
            search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
            yield return Focus(search); Type(search, "nothingmatchesxyz"); yield return null;
            Assert.That(Matches(overlay).Count, Is.Zero);
            yield return PhoneLayoutTests.Press("Clear search"); yield return null;
            Assert.That(search.text, Is.Empty);
            Assert.That(Matches(overlay).Count, Is.GreaterThan(0));
            Assert.That(Matches(overlay).All(item => string.Equals(item.Category, "seating", StringComparison.OrdinalIgnoreCase)), Is.True);
            Assert.That(GameObject.Find("Catalogue result summary").GetComponentInChildren<TMP_Text>().text, Does.Contain("Seating"));
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));
        }

        static IReadOnlyList<FurnitureAsset> Matches(MeasuredOverlay overlay) =>
            (IReadOnlyList<FurnitureAsset>)typeof(MeasuredOverlay).GetField("matches", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(overlay);

        [UnityTest]
        public IEnumerator TouchModuleSelectsSearchAndProducesVisibleFocusAndCaret([ValueSource(nameof(Phones))] string phone) =>
            VerifyTouchModuleSearch(phone, manualWarmup: false);

        [UnityTest]
        public IEnumerator TouchModuleManualWarmupControl() => VerifyTouchModuleSearch("13", manualWarmup: true);

        IEnumerator VerifyTouchModuleSearch(string phone, bool manualWarmup)
        {
            var settings = scopedInput = InputSystem.settings;
            previousInput = (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode);
            previousRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            settings.updateMode = manualWarmup ? InputSettings.UpdateMode.ProcessEventsManually : InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var touch = scopedTouch = InputSystem.AddDevice<Touchscreen>();
            try
            {
                folder = Path.Combine(Path.GetTempPath(), "ois-touch-search-" + Guid.NewGuid().ToString("N"));
                var store = new RoomSaveStore(folder); store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(6, 6, 3))), 0);
                var saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var overlay = Object.FindAnyObjectByType<MeasuredOverlay>(); var project = Object.FindAnyObjectByType<MeasuredProject>();
                overlay.PreviewProfile = PhoneLayoutTests.ProfileFor(phone); project.UseStore(store);
                yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room"); yield return PhoneLayoutTests.Press("Furnish");
                var field = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
                field.caretBlinkRate = 0; // Inspect the visible phase deterministically; do not alter the input path.
                var border = field.targetGraphic.color;
                Canvas.ForceUpdateCanvases(); var area = PhoneLayoutTests.BoundsInWindow(field.transform);
                var point = new Vector2(area.xMax - 18 * overlay.SceneScale, area.center.y);
                touchDiagnostics = new TouchFocusDiagnostics(phone, touch, field, point);
                if (manualWarmup)
                {
                    // Drain the newly enabled mouse action's initial-state check
                    // before the module sees a first synthetic touch in this fixture.
                    touchDiagnostics.Mark("before neutral manual warmup");
                    InputSystem.Update();
                    touchDiagnostics.Mark("after neutral manual warmup");
                    yield return ObserveInputFrames(2, "manual warmup");
                }
                else yield return ObserveInputFrames(3, "dynamic field and device warmup");
                touchDiagnostics.Mark("before began");
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                if (manualWarmup) InputSystem.Update();
                touchDiagnostics.Mark("after began queued" + (manualWarmup ? " and manually processed" : ""));
                yield return ObserveInputFrames(manualWarmup ? 1 : 2, "began");
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                if (manualWarmup) InputSystem.Update();
                touchDiagnostics.Mark("after ended queued" + (manualWarmup ? " and manually processed" : ""));
                yield return ObserveInputFrames(2, "ended");
                touchDiagnostics.Mark("before focus assertion");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(field.gameObject));
                Assert.That(field.isFocused, Is.True, "Touch press/release must travel through InputSystemUIInputModule, not direct pointer callbacks.");
                Assert.That(field.targetGraphic.color, Is.Not.EqualTo(border), "Touch focus must have a visible ring, even without a software keyboard.");
                Canvas.ForceUpdateCanvases(); yield return null;
                var caret = field.textViewport.GetComponentsInChildren<CanvasRenderer>(true).SingleOrDefault(renderer => renderer.name == "Caret");
                Assert.That(caret, Is.Not.Null);
                Assert.That(caret.GetComponent<TMP_SelectionCaret>().raycastTarget, Is.False);
                Assert.That(caret.GetMesh().vertexCount, Is.GreaterThan(0), "Focused empty search must render a caret.");
                TestContext.WriteLine("Keyboard route: " + Application.platform + "; software keyboard supported: " + TouchScreenKeyboard.isSupported + "; native iOS and physical Remote typing not exercised.");
                Assert.That(project.Dirty || project.CanUndo, Is.False);
                CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));
            }
            finally
            {
                RestoreTouchScope();
            }
        }

        IEnumerator ObserveInputFrames(int count, string stage)
        {
            int first = Time.frameCount;
            float deadline = Time.realtimeSinceStartup + 5;
            while (Time.frameCount - first < count && Time.realtimeSinceStartup < deadline) yield return null;
            touchDiagnostics?.Mark(stage + " observed " + (Time.frameCount - first) + " frames");
            Assert.That(Time.frameCount - first, Is.GreaterThanOrEqualTo(count), "The PlayerLoop did not advance for " + stage);
        }

        // Bounded test-only observation: this never forwards pointer events,
        // selects the field, changes focus or changes the original sequencing.
        sealed class TouchFocusDiagnostics : IDisposable
        {
            readonly Touchscreen touch;
            readonly TMP_InputField field;
            readonly Vector2 point;
            readonly InputSystemUIInputModule module;
            readonly InputAction pointAction, clickAction;
            readonly UnityAction<string> selected, deselected;
            readonly FocusReport report;
            bool disposed;

            internal TouchFocusDiagnostics(string phone, Touchscreen touch, TMP_InputField field, Vector2 point)
            {
                (this.touch, this.field, this.point) = (touch, field, point);
                module = EventSystem.current?.currentInputModule as InputSystemUIInputModule;
                pointAction = module?.point?.action;
                clickAction = module?.leftClick?.action;
                report = new FocusReport { phone = phone, platform = Application.platform.ToString(),
                    screen = Screen.width + "x" + Screen.height, point = point.ToString(),
                    updateMode = InputSystem.settings.updateMode.ToString(),
                    background = InputSystem.settings.backgroundBehavior.ToString() };
                InputSystem.onEvent += Delivered;
                if (pointAction != null) pointAction.performed += PointChanged;
                if (clickAction != null) { clickAction.performed += ClickChanged; clickAction.canceled += ClickChanged; }
                selected = _ => Mark("field selected");
                deselected = _ => Mark("field deselected");
                field.onSelect.AddListener(selected);
                field.onDeselect.AddListener(deselected);
            }

            void Delivered(InputEventPtr input, InputDevice device)
            {
                if (device != touch) return;
                report.delivered++;
                Mark("delivered " + input.type);
            }
            void PointChanged(InputAction.CallbackContext context) => Mark("point " + context.control.path);
            void ClickChanged(InputAction.CallbackContext context) => Mark("click " + context.phase + " " + context.control.path);

            internal void Mark(string stage)
            {
                if (report.observations.Count >= 32) return;
                var events = EventSystem.current;
                var hits = new List<RaycastResult>();
                if (events) events.RaycastAll(new PointerEventData(events) { position = point }, hits);
                var current = events ? events.currentSelectedGameObject : null;
                report.observations.Add(new FocusObservation { stage = stage, frame = Time.frameCount,
                    applicationFocused = Application.isFocused, eventSystemFocused = events && events.isFocused,
                    module = events?.currentInputModule?.GetType().Name,
                    moduleEnabled = module && module.isActiveAndEnabled,
                    pointEnabled = pointAction?.enabled == true, clickEnabled = clickAction?.enabled == true,
                    delivered = report.delivered, phase = touch.primaryTouch.phase.ReadValue().ToString(),
                    selected = current ? current.name : null, fieldFocused = field && field.isFocused,
                    inputUpdate = InputState.currentUpdateType.ToString(),
                    raycast = string.Join(" | ", hits.Take(4).Select(hit => hit.gameObject.name)) });
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                InputSystem.onEvent -= Delivered;
                if (pointAction != null) pointAction.performed -= PointChanged;
                if (clickAction != null) { clickAction.performed -= ClickChanged; clickAction.canceled -= ClickChanged; }
                if (field) { field.onSelect.RemoveListener(selected); field.onDeselect.RemoveListener(deselected); }
                TestContext.WriteLine("Touch focus diagnostics: " + JsonUtility.ToJson(report));
            }
        }

        [Serializable] sealed class FocusReport
        {
            public string phone, platform, screen, point, updateMode, background;
            public int delivered;
            public List<FocusObservation> observations = new();
        }
        [Serializable] sealed class FocusObservation
        {
            public string stage, module, phase, selected, inputUpdate, raycast;
            public int frame, delivered;
            public bool applicationFocused, eventSystemFocused, moduleEnabled, pointEnabled, clickEnabled, fieldFocused;
        }

        [UnityTest]
        public IEnumerator LevelChangeDismissesPlacementUiAndRetainsCommittedItemWithoutSaving()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-pending-context-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            var ground = new MeasuredLevel("ground", "Ground", 0, default, FloorPlan.FromMeasured(new RoomState(6, 6, 3)));
            var upper = new MeasuredLevel("upper", "Upper", 3.4, new(.2, .3), FloorPlan.FromMeasured(new RoomState(6, 6, 3)));
            store.SaveHouse(new[] { new LevelHistory(ground), new LevelHistory(upper) }, ground.Id, 0);
            var saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>(); var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(store); yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room"); yield return PhoneLayoutTests.Press("Furnish");
            string preferenceKey = MeasuredOverlay.CataloguePreferenceKey;
            bool hadPreference = PlayerPrefs.HasKey(preferenceKey); string preference = PlayerPrefs.GetString(preferenceKey);
            try
            {
                GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "Oak bench";
                var beforeInsertion = project.Floor;
                yield return PhoneLayoutTests.Press("Preview Oak bench"); var id = overlay.PendingFurniture.Id;
                var inserted = project.Floor;
                var added = project.Furniture(id); Assert.That(added, Is.Not.Null);
                Assert.That(project.SelectLevel(upper.Id), Is.True); yield return null;
                Assert.That(overlay.PendingFurniture, Is.Null);
                Assert.That(project.Furniture(id), Is.Null); Assert.That(project.CanUndo, Is.False);
                Assert.That(project.Dirty, Is.True, "The insertion belongs to the ground level, not the upper level.");
                Assert.That(project.SelectLevel(ground.Id), Is.True); yield return null;
                Assert.That(project.Floor, Is.SameAs(inserted));
                Assert.That(project.Furniture(id).SameAs(added), Is.True);
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(beforeInsertion)); Assert.That(project.Furniture(id), Is.Null);
                Assert.That(project.CanUndo, Is.False);
                project.Undo(true); Assert.That(project.Furniture(id).SameAs(added), Is.True);
                CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));
            }
            finally
            {
                if (hadPreference) PlayerPrefs.SetString(preferenceKey, preference);
                else PlayerPrefs.DeleteKey(preferenceKey);
                PlayerPrefs.Save();
            }
        }

        internal static IEnumerator Focus(TMP_InputField field, bool rightEdge = false)
        {
            Canvas.ForceUpdateCanvases();
            var box = PhoneLayoutTests.BoundsInWindow(field.transform);
            var pointer = new PointerEventData(EventSystem.current) { position = new Vector2(rightEdge ? box.xMax - 18 : box.xMin + 18, box.center.y), button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(pointer, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject.GetComponentInParent<TMP_InputField>(), Is.SameAs(field));
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer, ExecuteEvents.pointerClickHandler);
            yield return null; yield return null;
            Assert.That(field.isFocused, Is.True, "A real pointer event must focus the field before typing.");
        }
        internal static void Type(TMP_InputField field, string text)
        {
            foreach (char character in text) field.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
            // ProcessEvent is TMP's low-level key processor. Its ordinary
            // OnUpdateSelected caller refreshes the label after a batch of keys.
            field.ForceLabelUpdate();
        }

        [Test]
        public void SelectionAggregatesChildBoundsInCanonicalLocalSpace()
        {
            var root = new GameObject("asymmetric authored object").transform;
            try
            {
                var a = GameObject.CreatePrimitive(PrimitiveType.Cube).transform; a.SetParent(root, false);
                a.localPosition = new Vector3(1, .75f, -.4f); a.localRotation = Quaternion.Euler(0, 90, 0); a.localScale = new Vector3(2, 1, 4);
                var b = GameObject.CreatePrimitive(PrimitiveType.Cube).transform; b.SetParent(root, false);
                b.localPosition = new Vector3(-1, 2, 0); b.localScale = Vector3.one * .4f;
                root.SetPositionAndRotation(new Vector3(4, 3.4f, -7), Quaternion.Euler(0, 37, 0)); root.localScale = new Vector3(1.3f, .7f, 2);
                var bounds = FurnitureSelectionBounds.Calculate(root);
                Assert.That(bounds.min.x, Is.EqualTo(-1.2f).Within(.0001)); Assert.That(bounds.max.x, Is.EqualTo(3).Within(.0001));
                Assert.That(bounds.min.y, Is.EqualTo(.25f).Within(.0001)); Assert.That(bounds.max.y, Is.EqualTo(2.2f).Within(.0001));
                Assert.That(bounds.min.z, Is.EqualTo(-1.4f).Within(.0001)); Assert.That(bounds.max.z, Is.EqualTo(.6f).Within(.0001));
            }
            finally { Object.DestroyImmediate(root.gameObject); }
        }

        [UnityTest]
        public IEnumerator SilhouetteReprojectsTranslatedViewportAndClipsNearPlane()
        {
            var host = new GameObject("selection test canvas", typeof(Canvas));
            var canvas = host.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var graphicObject = new GameObject("cage", typeof(RectTransform)); graphicObject.transform.SetParent(host.transform, false);
            var rect = graphicObject.GetComponent<RectTransform>(); rect.sizeDelta = new Vector2(4096, 4096);
            var graphic = graphicObject.AddComponent<FurnitureSelectionGraphic>();
            var camera = new GameObject("selection test camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.position = new Vector3(0, 0, -6); camera.orthographic = true; camera.orthographicSize = 3;
            camera.pixelRect = new Rect(50, 60, 300, 400);
            var root = new GameObject("selection test object").transform;
            var solid = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            solid.SetParent(root, false); solid.localScale = Vector3.one * 2;
            Mesh mesh;
            try
            {
                var bounds = new Bounds(Vector3.zero, new Vector3(2, 2, 2));
                graphic.Show(camera, root, bounds, Color.green, 1); Canvas.ForceUpdateCanvases(); yield return null;
                mesh = graphic.canvasRenderer.GetMesh(); var before = mesh.vertices;
                Assert.That(before.Length, Is.GreaterThan(0));
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, camera.WorldToScreenPoint(graphic.WorldCorner(0)), null, out var beforeProjection);
                camera.pixelRect = new Rect(87, 89, 300, 400);
                graphic.Show(camera, root, bounds, Color.green, 1); Canvas.ForceUpdateCanvases(); yield return null;
                mesh = graphic.canvasRenderer.GetMesh(); var after = mesh.vertices;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, camera.WorldToScreenPoint(graphic.WorldCorner(0)), null, out var afterProjection);
                Assert.That(after.Length, Is.EqualTo(before.Length));
                Assert.That((afterProjection - beforeProjection).magnitude, Is.GreaterThan(20));
                Assert.That(after[0].x - before[0].x, Is.EqualTo(afterProjection.x - beforeProjection.x).Within(.1));
                Assert.That(after[0].y - before[0].y, Is.EqualTo(afterProjection.y - beforeProjection.y).Within(.1));
                camera.orthographic = false; root.position = camera.transform.position + Vector3.forward * .4f;
                graphic.Show(camera, root, bounds, Color.red, 1); Canvas.ForceUpdateCanvases(); yield return null;
                mesh = graphic.canvasRenderer.GetMesh();
                Assert.That(mesh.vertices.All(v => float.IsFinite(v.x) && float.IsFinite(v.y)), Is.True);
                Assert.That(graphic.VisibleSegments, Is.GreaterThan(0));
                Assert.That(graphic.TryHandle(new Rect(0, 0, 390, 844), out var handle), Is.True);
                Assert.That(handle.x, Is.InRange(24, 366)); Assert.That(handle.y, Is.InRange(24, 820));
            }
            finally { Object.Destroy(host); Object.Destroy(camera.gameObject); Object.Destroy(root.gameObject); }
        }

        [UnityTest]
        public IEnumerator CameraControlsKeepSolidContrastAndPhoneTargets([ValueSource(nameof(Phones))] string phone)
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-control-contrast-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder); store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(6, 6, 3))), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>(); var project = Object.FindAnyObjectByType<MeasuredProject>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor(phone); project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
            yield return null;
            Assert.That(GameObject.Find("Camera contrast"), Is.Null);
            var ball = GameObject.Find("Camera ball");
            Assert.That(ball.GetComponentsInChildren<GlassPlate>(true), Is.Empty);
            var surface = ball.transform.Find("Fill").GetComponent<Image>().color;
            var thumb = GameObject.Find("Joystick thumb").GetComponent<Image>().color;
            var mode = GameObject.Find("Movement mode");
            var background = mode.GetComponent<Image>().color;
            var label = mode.GetComponentInChildren<TMP_Text>();
            Assert.That(label.GetComponent<FeatheredTextOutline>(), Is.Null);
            Assert.That(label.fontMaterial.IsKeywordEnabled("OUTLINE_ON"), Is.False);
            foreach (var colour in new[] { surface, thumb, background, label.color })
                Assert.That(colour.a, Is.EqualTo(1f));
            Assert.That(Contrast(thumb, surface), Is.GreaterThanOrEqualTo(3f));
            Assert.That(Contrast(label.color, background), Is.GreaterThanOrEqualTo(4.5f));
            Assert.That(PhoneLayoutTests.BoundsInWindow(GameObject.Find("Camera ball").transform).width / overlay.SceneScale, Is.GreaterThanOrEqualTo(44));
            yield return PhoneLayoutTests.Press("Walk");
            Assert.That(GameObject.Find("Movement mode").GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Walk"));
        }
        static float Contrast(Color a, Color b)
        {
            float L(Color c) => .2126f * Mathf.GammaToLinearSpace(c.r) + .7152f * Mathf.GammaToLinearSpace(c.g) + .0722f * Mathf.GammaToLinearSpace(c.b);
            return (Mathf.Max(L(a), L(b)) + .05f) / (Mathf.Min(L(a), L(b)) + .05f);
        }
    }
}
