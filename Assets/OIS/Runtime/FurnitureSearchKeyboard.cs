using System;
using System.Collections.Generic;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Desktop/Remote only: native TMP keyboards and numeric entry keep their routes.
    [DisallowMultipleComponent]
    internal sealed class FurnitureSearchKeyboard : MonoBehaviour
    {
        internal const float PreferredHeight = 251;
        const float Gap = 4, Padding = 6;
        const string Alphabet = "QWERTYUIOPASDFGHJKLZXCVBNM";
        const string Numbers = "1234567890-/:;()$&@.,?!'\"#";
        const string Symbols = "[]{}#%^*+=_\\|~<>`:$.,?!'\"-";
        static readonly Color KeyFill = MeasuredUiTheme.KeyboardFill;
        static readonly Color KeyInk = MeasuredUiTheme.Ink;
        static readonly ProfilerMarker TextMarker = new("OIS.Catalogue.KeyboardText");
        static readonly ProfilerMarker FocusMarker = new("OIS.Catalogue.KeyboardFocus");
        static readonly ProfilerMarker ReflowMarker = new("OIS.Catalogue.KeyboardReflow");
        readonly List<RectTransform> letters = new();
        readonly List<TMP_Text> captions = new();
        TMP_InputField search;
        RectTransform panel, viewport, content, backspace, space, done, shift, numbers;
        MeasuredIcon shiftIcon;
        TMP_Text shiftCaption, numbersCaption;
        ScrollRect scroll;
        Action<bool> visibilityChanged;
        Action submitted;
        bool open, closing, uppercase, numeric, symbols, restoringFocus, previousSelectAll;
        int openedFrame;
        float lastWidth = -1, lastHeight = -1;
        internal bool IsOpen => open;
        internal bool ContainsPointer(BaseEventData data) => open && panel && data is PointerEventData pointer &&
            RectTransformUtility.RectangleContainsScreenPoint(panel, pointer.position, pointer.enterEventCamera);

        internal static FurnitureSearchKeyboard Attach(TMP_InputField search, RectTransform host,
            TMP_FontAsset font, Action<bool> visibilityChanged)
            => Attach(search, host, font, visibilityChanged, "Search", null);

        // Submission emits TMP.onSubmit followed by the optional extra intent.
        internal static FurnitureSearchKeyboard Attach(TMP_InputField search, RectTransform host,
            TMP_FontAsset font, Action<bool> visibilityChanged, string returnCaption, Action submitted)
        {
            if (!search || !host || TouchScreenKeyboard.isSupported || IsNumeric(search) || search.GetComponent<NumericKeypadBinding>()) return null;
            var keyboard = search.GetComponent<FurnitureSearchKeyboard>();
            if (!keyboard) keyboard = search.gameObject.AddComponent<FurnitureSearchKeyboard>();
            keyboard.Configure(search, host, font, visibilityChanged, returnCaption, submitted);
            return keyboard;
        }

        static bool IsNumeric(TMP_InputField field) =>
            field.contentType is TMP_InputField.ContentType.IntegerNumber or TMP_InputField.ContentType.DecimalNumber or TMP_InputField.ContentType.Pin ||
            field.characterValidation is TMP_InputField.CharacterValidation.Integer or TMP_InputField.CharacterValidation.Decimal or TMP_InputField.CharacterValidation.Digit ||
            field.keyboardType is TouchScreenKeyboardType.NumberPad or TouchScreenKeyboardType.DecimalPad or TouchScreenKeyboardType.PhonePad;

        void Configure(TMP_InputField field, RectTransform host, TMP_FontAsset font,
            Action<bool> visibility, string returnCaption, Action submit)
        {
            Release();
            search = field; visibilityChanged = visibility; submitted = submit;
            panel = Child(host, "Furniture search keyboard"); Stretch(panel);
            // Block gaps only inside this reserved rectangle.
            panel.gameObject.AddComponent<Image>().color = Color.clear;
            viewport = Child(panel, "Search keyboard viewport");
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new(0, 4); viewport.offsetMax = Vector2.zero;
            viewport.gameObject.AddComponent<RectMask2D>();
            content = Child(viewport, "Search keyboard keys");
            content.anchorMin = new(0, 1); content.anchorMax = Vector2.one; content.pivot = new(.5f, 1);
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false; scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 25;
            for (int i = 0; i < Alphabet.Length; i++)
            {
                int index = i;
                var rect = Key(Alphabet[i].ToString(), "", font, () => PressCharacter(index));
                letters.Add(rect); captions.Add(rect.GetComponentInChildren<TMP_Text>());
            }
            shift = Key("Shift", "", font, ToggleShift);
            shiftCaption = shift.GetComponentInChildren<TMP_Text>();
            shiftIcon = Icon(shift, MeasuredIcon.Kind.Shift);
            backspace = Key("Backspace", "", font, Backspace);
            Icon(backspace, MeasuredIcon.Kind.Backspace);
            numbers = Key("Numbers", "123", font, ToggleNumbers);
            numbersCaption = numbers.GetComponentInChildren<TMP_Text>();
            space = Key("Space", "space", font, () => Insert(" "));
            // Stable legacy object ID; the visible action is Search or the caller's caption.
            done = Key("Done", string.IsNullOrWhiteSpace(returnCaption) ? "Done" : returnCaption, font, Submit);
            search.onSelect.AddListener(Selected);
            search.onEndEdit.AddListener(EndedEdit);
            panel.gameObject.SetActive(false);
            RefreshKeys(); Reflow();
        }

        void Selected(string _) => Open();
        void EndedEdit(string _)
        {
            // Escape can finish TMP editing while EventSystem still selects
            // the field. Close its reserved keyboard and release selection so
            // the next real field tap can start a fresh edit normally.
            if (open && search && search.wasCanceled) Close(true);
        }
        internal void Open()
        {
            if (open || !search || !panel || !isActiveAndEnabled) return;
            open = true; openedFrame = Time.frameCount; panel.gameObject.SetActive(true);
            visibilityChanged?.Invoke(true); Reflow(); scroll.verticalNormalizedPosition = 1;
        }
        internal void Close(bool deactivateField = false) => CloseInternal(deactivateField, true);
        void CloseInternal(bool deactivateField, bool notifyOwner)
        {
            if (closing) return;
            closing = true;
            bool changed = open; open = false;
            if (panel) panel.gameObject.SetActive(false);
            RestoreFocusPreference();
            if (deactivateField && search)
            {
                search.DeactivateInputField();
                if (EventSystem.current && EventSystem.current.currentSelectedGameObject == search.gameObject)
                    EventSystem.current.SetSelectedGameObject(null);
            }
            if (changed && notifyOwner) visibilityChanged?.Invoke(false);
            closing = false;
        }
        void Submit()
        {
            if (!search || !open) return;
            var field = search; string value = field.text; var intent = submitted;
            Close(true);
            if (field) field.onSubmit.Invoke(value);
            intent?.Invoke();
        }
        void PressCharacter(int index)
        {
            string page = numeric ? (symbols ? Symbols : Numbers) : Alphabet;
            string value = page[index].ToString();
            Insert(numeric || uppercase ? value : value.ToLowerInvariant());
            if (!numeric && uppercase) { uppercase = false; RefreshKeys(); }
        }
        void ToggleShift() { if (numeric) symbols = !symbols; else uppercase = !uppercase; RefreshKeys(); }
        void ToggleNumbers() { numeric = !numeric; symbols = false; RefreshKeys(); }
        void RefreshKeys()
        {
            string page = numeric ? (symbols ? Symbols : Numbers) : Alphabet;
            for (int i = 0; i < letters.Count; i++)
            {
                string value = page[i].ToString();
                letters[i].name = "Search key " + (numeric ? value : Alphabet[i].ToString());
                captions[i].text = numeric || uppercase ? value : value.ToLowerInvariant();
            }
            shiftIcon.gameObject.SetActive(!numeric);
            shiftIcon.color = uppercase && !numeric ? Color.white : KeyInk;
            shift.GetComponent<Image>().color = uppercase && !numeric ? MeasuredUiTheme.KeyboardActive : KeyFill;
            shiftCaption.text = numeric ? (symbols ? "123" : "#+=") : "";
            numbersCaption.text = numeric ? "ABC" : "123";
        }

        void Insert(string value)
        {
            if (!search || !open || search.readOnly || !search.interactable) return;
            using var sample = TextMarker.Auto();
            string before = search.text ?? "";
            int start = Mathf.Clamp(Mathf.Min(search.selectionStringAnchorPosition, search.selectionStringFocusPosition), 0, before.Length);
            int end = Mathf.Clamp(Mathf.Max(search.selectionStringAnchorPosition, search.selectionStringFocusPosition), start, before.Length);
            if (search.characterLimit > 0)
            {
                int available = search.characterLimit - (before.Length - (end - start));
                if (available <= 0) return;
                if (value.Length > available) value = value.Substring(0, available);
            }
            search.text = before.Substring(0, start) + value + before.Substring(end);
            int caret = Mathf.Min(start + value.Length, search.text.Length);
            search.selectionStringAnchorPosition = search.selectionStringFocusPosition = caret;
            search.ForceLabelUpdate();
        }
        void Backspace()
        {
            if (!search || !open || search.readOnly || !search.interactable) return;
            using var sample = TextMarker.Auto();
            string before = search.text ?? "";
            int start = Mathf.Clamp(Mathf.Min(search.selectionStringAnchorPosition, search.selectionStringFocusPosition), 0, before.Length);
            int end = Mathf.Clamp(Mathf.Max(search.selectionStringAnchorPosition, search.selectionStringFocusPosition), start, before.Length);
            if (start == end)
            {
                if (start == 0) return;
                start--;
                if (start > 0 && char.IsLowSurrogate(before[start]) && char.IsHighSurrogate(before[start - 1])) start--;
            }
            search.text = before.Remove(start, end - start);
            search.selectionStringAnchorPosition = search.selectionStringFocusPosition = start;
            search.ForceLabelUpdate();
        }

        RectTransform Key(string id, string caption, TMP_FontAsset font, Action press)
        {
            var rect = Child(content, "Search key " + id);
            var image = rect.gameObject.AddComponent<Image>(); image.color = KeyFill;
            var button = rect.gameObject.AddComponent<SearchKeyboardButton>(); button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colours = button.colors;
            colours.normalColor = Color.white; colours.highlightedColor = MeasuredUiTheme.KeyboardHover;
            colours.pressedColor = MeasuredUiTheme.KeyboardPressed; colours.colorMultiplier = 1; button.colors = colours;
            button.BeforePress = id == "Done" ? null : KeepInputFocus;
            button.onClick.AddListener(() => press());
            var label = Text(Child(rect, "Caption"), caption, font, 17); Stretch(label.rectTransform);
            label.alignment = TextAlignmentOptions.Center; return rect;
        }
        static MeasuredIcon Icon(RectTransform parent, MeasuredIcon.Kind kind)
        {
            var rect = Child(parent, kind + " vector");
            rect.anchorMin = rect.anchorMax = Vector2.one * .5f; rect.sizeDelta = Vector2.one * 23;
            var icon = rect.gameObject.AddComponent<MeasuredIcon>(); icon.Shape = kind;
            icon.color = KeyInk; icon.raycastTarget = false; return icon;
        }
        void LateUpdate()
        {
            if (!open) return;
            if (!search || !search.isActiveAndEnabled) { Close(); return; }
            if (restoringFocus && search.isFocused) RestoreFocusPreference();
            if (Time.frameCount > openedFrame && !search.isFocused &&
                (!EventSystem.current || EventSystem.current.currentSelectedGameObject != search.gameObject))
            { Close(); return; }
            Reflow();
        }
        void KeepInputFocus()
        {
            if (!search || !open) return;
            using var sample = FocusMarker.Auto();
            if (search.isFocused && (!EventSystem.current || EventSystem.current.currentSelectedGameObject == search.gameObject)) return;
            if (!restoringFocus)
            {
                previousSelectAll = search.onFocusSelectAll; restoringFocus = true; search.onFocusSelectAll = false;
            }
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(search.gameObject);
            if (!search.isFocused) search.ActivateInputField();
        }
        void RestoreFocusPreference()
        {
            if (restoringFocus && search) search.onFocusSelectAll = previousSelectAll;
            restoringFocus = false;
        }
        void Reflow()
        {
            if (!panel || !content) return;
            float width = panel.rect.width, height = panel.rect.height;
            if (Mathf.Approximately(width, lastWidth) && Mathf.Approximately(height, lastHeight)) return;
            using var sample = ReflowMarker.Auto();
            lastWidth = width; lastHeight = height;
            float usable = Mathf.Max(1, width - 2 * Padding), keyWidth = Mathf.Max(1, (usable - 9 * Gap) / 10);
            float keyHeight = Mathf.Clamp((height - 4 - 3 * Gap) / 4, 44, 54);
            for (int i = 0; i < 10; i++) Frame(letters[i], Padding + i * (keyWidth + Gap), 0, keyWidth, keyHeight);
            float stagger = (keyWidth + Gap) / 2;
            for (int i = 0; i < 9; i++) Frame(letters[10 + i], Padding + stagger + i * (keyWidth + Gap), keyHeight + Gap, keyWidth, keyHeight);
            float sideWidth = Mathf.Max(1, (usable - 7 * keyWidth - 8 * Gap) / 2), y = 2 * (keyHeight + Gap);
            Frame(shift, Padding, y, sideWidth, keyHeight);
            for (int i = 0; i < 7; i++) Frame(letters[19 + i], Padding + sideWidth + Gap + i * (keyWidth + Gap), y, keyWidth, keyHeight);
            Frame(backspace, width - Padding - sideWidth, y, sideWidth, keyHeight);
            y = 3 * (keyHeight + Gap);
            float modeWidth = Mathf.Max(keyWidth, usable * .15f), returnWidth = usable * .28f;
            Frame(numbers, Padding, y, modeWidth, keyHeight);
            Frame(space, Padding + modeWidth + Gap, y, usable - modeWidth - returnWidth - 2 * Gap, keyHeight);
            Frame(done, width - Padding - returnWidth, y, returnWidth, keyHeight);
            content.sizeDelta = new(0, y + keyHeight);
        }
        void OnDisable() => CloseInternal(false, false);
        void OnDestroy() => Release();
        void Release()
        {
            CloseInternal(false, false);
            if (search)
            {
                search.onSelect.RemoveListener(Selected);
                search.onEndEdit.RemoveListener(EndedEdit);
            }
            if (panel) { panel.gameObject.SetActive(false); Destroy(panel.gameObject); }
            letters.Clear(); captions.Clear();
            search = null; panel = viewport = content = backspace = space = done = shift = numbers = null;
            shiftIcon = null; shiftCaption = numbersCaption = null;
            scroll = null; visibilityChanged = null; submitted = null;
            uppercase = numeric = symbols = false; lastWidth = lastHeight = -1;
        }
        static RectTransform Child(Transform parent, string title)
        {
            var rect = new GameObject(title, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); return rect;
        }
        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
        static void Frame(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = Vector2.up; rect.pivot = Vector2.up;
            rect.anchoredPosition = new(x, -y); rect.sizeDelta = new(width, height);
        }
        static TextMeshProUGUI Text(RectTransform rect, string value, TMP_FontAsset font, float size)
        {
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>(); text.font = font; text.text = value; text.fontSize = size;
            text.color = KeyInk; text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false; return text;
        }
    }
    internal sealed class SearchKeyboardButton : Button
    {
        internal Action BeforePress;
        public override void OnPointerDown(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left && IsActive() && IsInteractable())
            { BeforePress?.Invoke(); DoStateTransition(SelectionState.Pressed, false); }
        }
        public override void OnPointerUp(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left && IsActive()) DoStateTransition(SelectionState.Normal, false);
        }
    }
}
