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
    public sealed class FollowupUiPresentationTests
    {
        GameObject root, events;
        EventSystem previousEvents;

        [TearDown]
        public void TearDown()
        {
            if (root) Object.DestroyImmediate(root);
            if (events) Object.DestroyImmediate(events);
            if (previousEvents) previousEvents.enabled = true;
        }

        [UnityTest]
        public IEnumerator FeatheredLabelsOwnOneMaterialAndRestoreTheSharedFont()
        {
            CanvasHost();
            var label = Child(root.transform, "Free label").gameObject.AddComponent<TextMeshProUGUI>();
            label.font = TMP_Settings.defaultFontAsset;
            label.text = "Free";
            var source = label.fontSharedMaterial;
            Assert.That(source, Is.Not.Null);
            Color before = source.GetColor("_OutlineColor");
            float width = source.GetFloat("_OutlineWidth");
            FeatheredTextOutline.Apply(label);
            Material owned = label.fontSharedMaterial;
            FeatheredTextOutline.Apply(label);
            Assert.That(label.GetComponents<FeatheredTextOutline>().Length, Is.EqualTo(1));
            Assert.That(label.fontSharedMaterial, Is.SameAs(owned));
            Assert.That(owned, Is.Not.SameAs(source));
            Assert.That(owned.GetColor("_OutlineColor").a, Is.GreaterThanOrEqualTo(.85f));
            Assert.That(owned.GetFloat("_OutlineSoftness"), Is.GreaterThan(0));
            Assert.That(owned.GetFloat("_UnderlaySoftness"), Is.GreaterThan(owned.GetFloat("_OutlineSoftness")));
            Assert.That(source.GetColor("_OutlineColor"), Is.EqualTo(before));
            Assert.That(source.GetFloat("_OutlineWidth"), Is.EqualTo(width));
            Object.Destroy(label.GetComponent<FeatheredTextOutline>());
            yield return null;
            Assert.That(label.fontSharedMaterial, Is.SameAs(source));
            yield return null;
            Assert.That(owned == null, Is.True, "The label's private material is released.");
        }

        [UnityTest]
        public IEnumerator FallbackSearchKeysEditSelectionKeepHardwareFocusAndFit390Points()
        {
            CanvasHost();
            var input = SearchField();
            var host = Child(root.transform, "Keyboard host");
            host.sizeDelta = new Vector2(362, FurnitureSearchKeyboard.PreferredHeight);
            var changes = new List<bool>();
            bool platformHidesSoftKeyboard = input.shouldHideSoftKeyboard;
            var keyboard = FurnitureSearchKeyboard.Attach(input, host, TMP_Settings.defaultFontAsset, changes.Add);
            Assert.That(input.readOnly, Is.False);
            // TMP reports true on Windows/Editor even when its setter received
            // false. Preserve its platform decision; actual editing is below.
            Assert.That(input.shouldHideSoftKeyboard, Is.EqualTo(platformHidesSoftKeyboard));
            if (TouchScreenKeyboard.isSupported)
            {
                Assert.That(keyboard, Is.Null, "Native platforms retain TMP's OS keyboard.");
                yield break;
            }
            Assert.That(keyboard, Is.Not.Null);
            EventSystem.current.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
            yield return null;
            yield return null;
            Assert.That(keyboard.IsOpen, Is.True);
            input.text = "oak";
            input.selectionStringAnchorPosition = 0;
            input.selectionStringFocusPosition = 3;
            yield return Click(host, "T");
            yield return Click(host, "E");
            yield return Click(host, "A");
            Assert.That(input.text, Is.EqualTo("tea"));
            yield return Click(host, "Space");
            yield return Click(host, "C");
            yield return Click(host, "Backspace");
            Assert.That(input.text, Is.EqualTo("tea "));
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(input.gameObject));
            Assert.That(input.isFocused, Is.True);
            input.ProcessEvent(new Event { type = EventType.KeyDown, character = 's' });
            Assert.That(input.text, Is.EqualTo("tea s"), "Physical keyboard entry remains available after pointer keys.");
            Canvas.ForceUpdateCanvases();
            foreach (var button in host.GetComponentsInChildren<SearchKeyboardButton>())
            {
                var rect = button.GetComponent<RectTransform>();
                Assert.That(rect.rect.width, Is.GreaterThanOrEqualTo(26), "Ten-column QWERTY fits compact phone widths.");
                Assert.That(rect.rect.height, Is.GreaterThanOrEqualTo(44));
                var bounds = new Bounds(rect.TransformPoint(rect.rect.center), Vector3.zero);
                var corners = new Vector3[4]; rect.GetWorldCorners(corners);
                foreach (var corner in corners) bounds.Encapsulate(corner);
                var localLeft = host.InverseTransformPoint(bounds.min);
                var localRight = host.InverseTransformPoint(bounds.max);
                Assert.That(localLeft.x, Is.GreaterThanOrEqualTo(host.rect.xMin - .01f));
                Assert.That(localRight.x, Is.LessThanOrEqualTo(host.rect.xMax + .01f));
                Assert.That(localLeft.y, Is.GreaterThanOrEqualTo(host.rect.yMin - .01f));
                Assert.That(localRight.y, Is.LessThanOrEqualTo(host.rect.yMax + .01f));
            }
            yield return Click(host, "Done");
            Assert.That(keyboard.IsOpen, Is.False);
            Assert.That(changes, Is.EqualTo(new[] { true, false }));
            Assert.That(input.text, Is.EqualTo("tea s"));
        }

        [UnityTest]
        public IEnumerator KeyboardLifecycleCleanupDoesNotNotifyATornDownLayoutOwner()
        {
            CanvasHost();
            var input = SearchField();
            var host = Child(root.transform, "Keyboard host"); host.sizeDelta = new(362, 275);
            var changes = new List<bool>();
            bool ownerAlive = true;
            var keyboard = FurnitureSearchKeyboard.Attach(input, host, TMP_Settings.defaultFontAsset, open =>
            {
                Assert.That(ownerAlive, Is.True, "Lifecycle cleanup must not call a destroyed layout owner.");
                changes.Add(open);
            });
            if (!keyboard) yield break;
            EventSystem.current.SetSelectedGameObject(input.gameObject); input.ActivateInputField();
            yield return null; yield return null;
            Assert.That(keyboard.IsOpen, Is.True);
            ownerAlive = false;
            input.gameObject.SetActive(false);
            Assert.That(keyboard.IsOpen, Is.False);
            Object.Destroy(input.gameObject);
            yield return null;
            Assert.That(changes, Is.EqualTo(new[] { true }));
        }

        [UnityTest]
        public IEnumerator SearchBackspaceRemovesAUnicodeCharacterAndHonoursLimits()
        {
            CanvasHost();
            var input = SearchField();
            var host = Child(root.transform, "Keyboard host"); host.sizeDelta = new(362, 275);
            var keyboard = FurnitureSearchKeyboard.Attach(input, host, TMP_Settings.defaultFontAsset, null);
            if (!keyboard) yield break;
            EventSystem.current.SetSelectedGameObject(input.gameObject); input.ActivateInputField();
            yield return null; yield return null;
            input.text = "a\U0001F33F";
            input.selectionStringAnchorPosition = input.selectionStringFocusPosition = input.text.Length;
            yield return Click(host, "Backspace");
            Assert.That(input.text, Is.EqualTo("a"));
            input.characterLimit = 2;
            yield return Click(host, "B"); yield return Click(host, "C");
            Assert.That(input.text, Is.EqualTo("ab"));
        }

        void CanvasHost()
        {
            root = new GameObject("UI presentation fixture", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            previousEvents = EventSystem.current;
            if (previousEvents) previousEvents.enabled = false;
            events = new GameObject("UI presentation event system", typeof(EventSystem));
        }

        TMP_InputField SearchField()
        {
            var rect = Child(root.transform, "Furniture search fixture"); rect.sizeDelta = new(300, 44);
            rect.anchoredPosition = new(0, 180);
            rect.gameObject.AddComponent<Image>();
            var input = rect.gameObject.AddComponent<TMP_InputField>();
            var text = Child(rect, "Text").gameObject.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset; text.fontSize = 16;
            text.rectTransform.anchorMin = Vector2.zero; text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
            input.textViewport = rect; input.textComponent = text;
            input.shouldHideSoftKeyboard = false;
            input.lineType = TMP_InputField.LineType.SingleLine;
            return input;
        }

        static IEnumerator Click(RectTransform host, string key)
        {
            var target = host.GetComponentsInChildren<SearchKeyboardButton>().Single(value => value.name == "Search key " + key);
            Canvas.ForceUpdateCanvases();
            var rect = target.GetComponent<RectTransform>();
            var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var data = new PointerEventData(EventSystem.current) { position = point, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject == target.gameObject || hits[0].gameObject.transform.IsChildOf(target.transform), Is.True);
            // Match the real input module's pre-dispatch deselection, rather
            // than bypassing the part that can break keyboard focus.
            if (ExecuteEvents.GetEventHandler<ISelectHandler>(hits[0].gameObject) != EventSystem.current.currentSelectedGameObject)
                EventSystem.current.SetSelectedGameObject(null, data);
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerClickHandler);
            yield return null;
        }

        static RectTransform Child(Transform parent, string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }
    }
}
