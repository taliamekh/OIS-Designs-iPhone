using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Isolated component/event-route fixtures. No scenes, project, saves or prefs.
    public sealed class PhoneEditingUiComponentTests
    {
        GameObject root, events;
        EventSystem previousEvents;
        [SetUp] public void SetUp()
        {
            root = new GameObject("Phone editing component fixture", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            previousEvents = EventSystem.current;
            if (previousEvents) previousEvents.enabled = false;
            events = new GameObject("Phone editing component events", typeof(EventSystem));
        }
        [TearDown] public void TearDown()
        {
            if (root) Object.DestroyImmediate(root);
            if (events) Object.DestroyImmediate(events);
            if (previousEvents) previousEvents.enabled = true;
        }

        [UnityTest]
        public IEnumerator QwertyPointerKeysReplaceSelectionShiftTypeNumbersKeepFocusAndSubmitOnce()
        {
            var input = Field("Search input", new(0, 210));
            bool hidden = input.shouldHideSoftKeyboard;
            var host = Host("Search keyboard host", new(362, FurnitureSearchKeyboard.PreferredHeight));
            var visibility = new List<bool>(); var submissions = new List<string>();
            input.onSubmit.AddListener(submissions.Add);
            var keyboard = FurnitureSearchKeyboard.Attach(input, host, TMP_Settings.defaultFontAsset, visibility.Add);
            Assert.That(input.shouldHideSoftKeyboard, Is.EqualTo(hidden));
            Assert.That(input.readOnly, Is.False);
            if (TouchScreenKeyboard.isSupported) { Assert.That(keyboard, Is.Null); yield break; }
            yield return Focus(input);
            Assert.That(keyboard.IsOpen, Is.True);
            CheckQwertyRowsAndBounds(host);
            host.sizeDelta = new(320, FurnitureSearchKeyboard.PreferredHeight); yield return null;
            CheckQwertyRowsAndBounds(host);
            input.text = "oak"; input.selectionStringAnchorPosition = 0; input.selectionStringFocusPosition = 3;
            yield return Press(Key(host, "Shift")); yield return Press(Key(host, "T"));
            yield return Press(Key(host, "E")); yield return Press(Key(host, "A"));
            Assert.That(input.text, Is.EqualTo("Tea"), "Shift is one-shot and selection replacement preserves the caret.");
            yield return Press(Key(host, "Space")); yield return Press(Key(host, "Numbers"));
            yield return Press(Key(host, "1")); yield return Press(Key(host, "2"));
            yield return Press(Key(host, "Backspace"));
            Assert.That(Key(host, "Backspace").GetComponentInChildren<MeasuredIcon>().Shape, Is.EqualTo(MeasuredIcon.Kind.Backspace));
            Assert.That(input.text, Is.EqualTo("Tea 1"));
            yield return Press(Key(host, "Shift")); yield return Press(Key(host, "]"));
            Assert.That(input.text, Is.EqualTo("Tea 1]"));
            yield return Press(Key(host, "Backspace")); yield return Press(Key(host, "Numbers"));
            Assert.That(input.isFocused, Is.True);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(input.gameObject));
            input.ProcessEvent(new Event { type = EventType.KeyDown, character = 'k' });
            Assert.That(input.text, Is.EqualTo("Tea 1k"));
            Assert.That(Key(host, "Done").GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Search"));
            yield return Press(Key(host, "Done"));
            Assert.That(submissions, Is.EqualTo(new[] { "Tea 1k" }));
            Assert.That(visibility, Is.EqualTo(new[] { true, false }));
            Assert.That(keyboard.IsOpen, Is.False);
        }

        [UnityTest]
        public IEnumerator NumericBindingAndNativeKeyboardConfigurationStaySeparateFromTextFallback()
        {
            var field = Field("Dimension input", Vector2.zero);
            int numericOpened = 0;
            NumericKeypadBinding.Bind(field, () => numericOpened++);
            var host = Host("Unused text keyboard", new(362, 275));
            Assert.That(FurnitureSearchKeyboard.Attach(field, host, TMP_Settings.defaultFontAsset, null), Is.Null);
            yield return Press(field.gameObject);
            Assert.That(numericOpened, Is.EqualTo(1), "A dimension field still dispatches the dedicated numeric route.");
            Assert.That(field.readOnly && field.shouldHideSoftKeyboard, Is.True);
            Assert.That(host.childCount, Is.Zero);
            var decimalField = Field("Decimal dimension", new(0, 80));
            decimalField.contentType = TMP_InputField.ContentType.DecimalNumber;
            Assert.That(FurnitureSearchKeyboard.Attach(decimalField, host, TMP_Settings.defaultFontAsset, null), Is.Null);
            Assert.That(decimalField.contentType, Is.EqualTo(TMP_InputField.ContentType.DecimalNumber));
            var nativeField = Field("Native text", new(0, 150));
            nativeField.keyboardType = TouchScreenKeyboardType.Default;
            nativeField.shouldHideMobileInput = false;
            bool mobileInput = nativeField.shouldHideMobileInput, softKeyboard = nativeField.shouldHideSoftKeyboard;
            var fallback = FurnitureSearchKeyboard.Attach(nativeField, host, TMP_Settings.defaultFontAsset, null);
            Assert.That(nativeField.keyboardType, Is.EqualTo(TouchScreenKeyboardType.Default));
            Assert.That(nativeField.shouldHideMobileInput, Is.EqualTo(mobileInput));
            Assert.That(nativeField.shouldHideSoftKeyboard, Is.EqualTo(softKeyboard));
            if (TouchScreenKeyboard.isSupported) Assert.That(fallback, Is.Null);
        }

        [UnityTest]
        public IEnumerator FinishTargetsEmitStableRoomSideIntentsKeepSnapshotAndLeaveStagePickable()
        {
            int stagePicks = 0, whole = 0, apply = 0, done = 0, cancel = 0;
            var stage = Host("3D stage receiver", Vector2.zero);
            MeasuredIntentUi.Stretch(stage);
            var stageButton = MeasuredIntentUi.Button(stage, "", TMP_Settings.defaultFontAsset, () => stagePicks++);
            var host = Host("Finish panel host", new(362, FinishTargetPanel.PreferredHeight));
            var toggles = new List<string>();
            var panel = FinishTargetPanel.Attach(host, TMP_Settings.defaultFontAsset, toggles.Add,
                () => whole++, () => apply++, () => done++, () => cancel++);
            var source = new List<FinishTargetOption>
            {
                new("room-a:wall-1:inside", "North wall", false),
                new("room-a:shared-wall:inside", "Shared wall, this room", false)
            };
            var original = new FinishTargetSnapshot("Project room", source, false, true);
            source.Clear(); panel.SetSnapshot(original);
            Assert.That(original.Targets.Count, Is.EqualTo(2), "Snapshots own their copied option list.");
            yield return Press(Find(host, "Finish target room-a:shared-wall:inside"));
            Assert.That(toggles, Is.EqualTo(new[] { "room-a:shared-wall:inside" }));
            Assert.That(original.Targets[1].Selected, Is.False, "The UI emits selection intent without changing the owner snapshot.");
            panel.SetSnapshot(new FinishTargetSnapshot("Project room", new[]
            {
                new FinishTargetOption("room-a:wall-1:inside", "North wall", true),
                new FinishTargetOption("room-a:shared-wall:inside", "Shared wall, this room", true)
            }, false, true));
            yield return null;
            Assert.That(host.GetComponentsInChildren<Transform>(true).Any(child => child.name == "Finish target count"), Is.False);
            Assert.That(Find(host, "Finish target room-a:wall-1:inside"), Is.Not.Null);
            yield return Press(Find(host, "Finish whole room"));
            yield return Press(Find(host, "Finish Apply")); yield return Press(Find(host, "Finish Done"));
            Assert.That(whole, Is.EqualTo(1)); Assert.That(apply, Is.EqualTo(1)); Assert.That(done, Is.EqualTo(1));
            Assert.That(Find(host, "Finish targets").activeSelf, Is.True, "Only Core decides whether a commit closes the editor.");
            panel.SetSnapshot(new FinishTargetSnapshot("Project room", original.Targets, false, false));
            yield return Press(Find(host, "Finish Done"));
            Assert.That(done, Is.EqualTo(1), "Invalid drafts cannot emit a commit intent.");
            yield return Press(Find(host, "Finish Cancel")); Assert.That(cancel, Is.EqualTo(1));
            // A point outside the panel reaches the real underlying stage receiver.
            yield return PressAt(stageButton.gameObject, new Vector2(2, 2), false);
            Assert.That(stagePicks, Is.EqualTo(1));
            Assert.That(Find(host, "Finish targets").GetComponent<Image>(), Is.Null);
        }

        [UnityTest]
        public IEnumerator ProjectTitlePointerEditingCreationRenameAndCancelEmitOnlyTitleIntents()
        {
            var host = Host("Project name host", new(362, ProjectTitleEditor.PreferredHeightWithKeyboard));
            var changes = new List<string>(); var submissions = new List<string>(); var visibility = new List<bool>(); int cancelled = 0;
            var editor = ProjectTitleEditor.Attach(host, TMP_Settings.defaultFontAsset, changes.Add, submissions.Add, () => cancelled++, visibility.Add);
            editor.SetSnapshot("Old project", true);
            Assert.That(editor.Input.keyboardType, Is.EqualTo(TouchScreenKeyboardType.Default));
            Assert.That(editor.Input.readOnly, Is.False);
            Assert.That(editor.Input.GetComponent<NumericKeypadBinding>(), Is.Null);
            if (!TouchScreenKeyboard.isSupported)
            {
                yield return Focus(editor.Input);
                editor.Input.selectionStringAnchorPosition = 0; editor.Input.selectionStringFocusPosition = editor.Input.text.Length;
                yield return Press(Key(host, "Shift")); yield return Press(Key(host, "L"));
                yield return Press(Key(host, "O")); yield return Press(Key(host, "F")); yield return Press(Key(host, "T"));
                Assert.That(editor.Title, Is.EqualTo("Loft"));
                int caret = editor.Input.selectionStringFocusPosition;
                editor.SetSnapshot("Loft", true);
                Assert.That(editor.Input.selectionStringFocusPosition, Is.EqualTo(caret));
                yield return Press(Key(host, "Done"));
                Assert.That(submissions, Is.EqualTo(new[] { "Loft" }), "Fallback Done submits once through the field route.");
                Assert.That(visibility, Is.EqualTo(new[] { true, false }));
                Assert.That(changes.Last(), Is.EqualTo("Loft"));
            }
            editor.SetSnapshot("  Villa project  ", false);
            Assert.That(Find(host, "Project title submit").GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Rename project"));
            yield return Press(Find(host, "Project title submit"));
            Assert.That(submissions.Last(), Is.EqualTo("Villa project"));
            editor.SetSnapshot("   ", true);
            Assert.That(editor.CanSubmit, Is.False);
            int before = submissions.Count; yield return Press(Find(host, "Project title submit"));
            Assert.That(submissions.Count, Is.EqualTo(before));
            yield return Press(Find(host, "Project title cancel")); Assert.That(cancelled, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator HistoryVectorStaysAboveGlassUsesPhysicalPixelEdgesAndRetainsActions()
        {
            var host = Host("Undo button", new(48, 48)); int presses = 0;
            var button = MeasuredIntentUi.Button(host, "", TMP_Settings.defaultFontAsset, () => presses++);
            var glass = MeasuredIntentUi.Child(host, "Existing Glass"); MeasuredIntentUi.Stretch(glass);
            var surface = glass.gameObject.AddComponent<Image>(); surface.color = Color.clear; surface.raycastTarget = false;
            var glyph = MeasuredIntentUi.Child(host, "Existing Undo").gameObject.AddComponent<MeasuredIcon>(); glyph.Shape = MeasuredIcon.Kind.Undo;
            Color enabled = new(.12f, .12f, .12f, 1), disabled = new(.45f, .45f, .45f, 1);
            var control = CrispHistoryControl.Attach(button, false, enabled, disabled);
            Assert.That(host.GetComponentsInChildren<MeasuredIcon>().Single(), Is.SameAs(glyph));
            Assert.That(glyph.rectTransform.sizeDelta, Is.EqualTo(Vector2.one * 26));
            Assert.That(glyph.transform.GetSiblingIndex(), Is.EqualTo(host.childCount - 1));
            Assert.That(surface, Is.Not.Null); Assert.That(glyph.raycastTarget, Is.False);
            yield return Press(button.gameObject); Assert.That(presses, Is.EqualTo(1));
            control.SetAvailable(false); yield return Press(button.gameObject);
            Assert.That(presses, Is.EqualTo(1)); Assert.That(glyph.color, Is.EqualTo(disabled));
            button.interactable = true; yield return null; Assert.That(glyph.color, Is.EqualTo(enabled));
            foreach (float factor in new[] { 1f, 3f })
            {
                root.GetComponent<Canvas>().scaleFactor = factor; glyph.SetVerticesDirty(); Canvas.ForceUpdateCanvases();
                var mesh = glyph.canvasRenderer.GetMesh();
                Assert.That(mesh.vertexCount, Is.GreaterThan(300), "History is a resolved curve, not a tiny glyph texture.");
                Assert.That(Vector3.Distance(mesh.vertices[4], mesh.vertices[7]) * factor, Is.EqualTo(.75f).Within(.02f),
                    "The edge fringe stays subpixel at both logical and full phone rendering resolution.");
            }
            CrispHistoryControl.Attach(button, true, enabled, disabled);
            Assert.That(host.GetComponentsInChildren<MeasuredIcon>().Length, Is.EqualTo(1));
            Assert.That(glyph.Shape, Is.EqualTo(MeasuredIcon.Kind.Redo));
            yield return Press(button.gameObject); Assert.That(presses, Is.EqualTo(2));
        }

        static void CheckQwertyRowsAndBounds(RectTransform host)
        {
            foreach (string row in new[] { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" })
            {
                var keys = row.Select(c => Key(host, c.ToString()).GetComponent<RectTransform>()).ToArray();
                Assert.That(keys.Select(r => r.anchoredPosition.y).Distinct().Count(), Is.EqualTo(1));
                for (int i = 1; i < keys.Length; i++) Assert.That(keys[i].anchoredPosition.x, Is.GreaterThan(keys[i - 1].anchoredPosition.x));
            }
            Assert.That(Key(host, "A").GetComponent<RectTransform>().anchoredPosition.x, Is.GreaterThan(Key(host, "Q").GetComponent<RectTransform>().anchoredPosition.x));
            Assert.That(Key(host, "Z").GetComponent<RectTransform>().anchoredPosition.x, Is.GreaterThan(Key(host, "A").GetComponent<RectTransform>().anchoredPosition.x));
            Canvas.ForceUpdateCanvases();
            foreach (var key in host.GetComponentsInChildren<SearchKeyboardButton>())
            {
                var rect = key.GetComponent<RectTransform>();
                Assert.That(rect.rect.width, Is.GreaterThanOrEqualTo(26)); Assert.That(rect.rect.height, Is.GreaterThanOrEqualTo(44));
                var corners = new Vector3[4]; rect.GetWorldCorners(corners);
                foreach (var point in corners)
                {
                    Vector3 local = host.InverseTransformPoint(point);
                    Assert.That(local.x, Is.InRange(host.rect.xMin - .01f, host.rect.xMax + .01f));
                    Assert.That(local.y, Is.InRange(host.rect.yMin - .01f, host.rect.yMax + .01f));
                }
            }
        }
        RectTransform Host(string name, Vector2 size)
        {
            var rect = MeasuredIntentUi.Child(root.transform, name); rect.sizeDelta = size; return rect;
        }
        TMP_InputField Field(string name, Vector2 position)
        {
            var rect = Host(name, new(300, 44)); rect.anchoredPosition = position;
            var image = rect.gameObject.AddComponent<Image>();
            var field = rect.gameObject.AddComponent<TMP_InputField>(); field.targetGraphic = image;
            var text = MeasuredIntentUi.Child(rect, "Text"); MeasuredIntentUi.Stretch(text);
            field.textViewport = rect; field.textComponent = MeasuredIntentUi.Label(text, "", TMP_Settings.defaultFontAsset, 16);
            field.lineType = TMP_InputField.LineType.SingleLine; return field;
        }
        static IEnumerator Focus(TMP_InputField field)
        {
            EventSystem.current.SetSelectedGameObject(field.gameObject); field.ActivateInputField(); yield return null; yield return null;
        }
        static GameObject Find(RectTransform root, string name) => root.GetComponentsInChildren<RectTransform>(true).Single(t => t.name == name && t.gameObject.activeInHierarchy).gameObject;
        static GameObject Key(RectTransform root, string id) => Find(root, "Search key " + id);
        static IEnumerator Press(GameObject target)
        {
            // Newly enabled Canvas graphics acquire raycast depth at the next
            // layout/render pass, before a user's next pointer event can arrive.
            yield return null;
            Canvas.ForceUpdateCanvases(); var rect = target.GetComponent<RectTransform>();
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            yield return PressAt(target, point, true);
        }
        static IEnumerator PressAt(GameObject target, Vector2 point, bool deselectInput)
        {
            Canvas.ForceUpdateCanvases();
            var data = new PointerEventData(EventSystem.current) { position = point, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0)); var hit = hits[0].gameObject;
            Assert.That(hit == target || hit.transform.IsChildOf(target.transform), Is.True, target.name + " must receive the top UI raycast.");
            if (deselectInput && ExecuteEvents.GetEventHandler<ISelectHandler>(hit) != EventSystem.current.currentSelectedGameObject)
                EventSystem.current.SetSelectedGameObject(null, data);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerClickHandler);
            yield return null;
        }
    }
}
