using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // A project-title field only: never derives or changes room names or IDs.
    [DisallowMultipleComponent]
    internal sealed class ProjectTitleEditor : MonoBehaviour
    {
        internal const float PreferredHeight = 152;
        internal const float PreferredHeightWithKeyboard = PreferredHeight + FurnitureSearchKeyboard.PreferredHeight;
        internal const int CharacterLimit = 80;
        RectTransform root, keyboardHost;
        TMP_InputField input;
        TMP_Text heading, submitCaption;
        Button submitButton;
        FurnitureSearchKeyboard keyboard;
        Action<string> titleChanged, submit;
        Action cancel;
        Action<bool> keyboardVisibilityChanged;
        bool ownerCanSubmit = true;

        internal TMP_InputField Input => input;
        internal string Title => input ? (input.text ?? "").Trim() : "";
        internal bool CanSubmit => ownerCanSubmit && !string.IsNullOrWhiteSpace(Title) && Title.Length <= CharacterLimit;

        internal static ProjectTitleEditor Attach(RectTransform host, TMP_FontAsset font,
            Action<string> titleChanged, Action<string> submit, Action cancel, Action<bool> keyboardVisibilityChanged = null)
        {
            if (!host) return null;
            var editor = host.GetComponent<ProjectTitleEditor>();
            if (!editor) editor = host.gameObject.AddComponent<ProjectTitleEditor>();
            editor.Configure(host, font, titleChanged, submit, cancel, keyboardVisibilityChanged); return editor;
        }
        void Configure(RectTransform host, TMP_FontAsset font, Action<string> changed,
            Action<string> submitted, Action cancelled, Action<bool> visibility)
        {
            MeasuredIntentUi.Remove(root);
            titleChanged = changed; submit = submitted; cancel = cancelled; keyboardVisibilityChanged = visibility;
            root = MeasuredIntentUi.Child(host, "Project title editor"); MeasuredIntentUi.Stretch(root);
            var title = MeasuredIntentUi.Child(root, "Project title heading"); MeasuredIntentUi.Row(title, 0, 26);
            heading = MeasuredIntentUi.Label(title, "Name project", font, 18);
            var field = MeasuredIntentUi.Child(root, "Project title input"); MeasuredIntentUi.Row(field, 34, 48);
            var image = field.gameObject.AddComponent<Image>(); image.color = new(1, 1, 1, .65f);
            input = field.gameObject.AddComponent<TMP_InputField>(); input.targetGraphic = image;
            var viewport = MeasuredIntentUi.Child(field, "Project title text viewport");
            MeasuredIntentUi.Stretch(viewport); viewport.offsetMin = new(12, 4); viewport.offsetMax = new(-12, -4);
            viewport.gameObject.AddComponent<RectMask2D>();
            var textRect = MeasuredIntentUi.Child(viewport, "Project title text"); MeasuredIntentUi.Stretch(textRect);
            input.textViewport = viewport; input.textComponent = MeasuredIntentUi.Label(textRect, "", font, 17);
            var placeholderRect = MeasuredIntentUi.Child(viewport, "Project title placeholder"); MeasuredIntentUi.Stretch(placeholderRect);
            var placeholder = MeasuredIntentUi.Label(placeholderRect, "Project name", font, 17);
            placeholder.color = new(.4f, .4f, .4f, 1); input.placeholder = placeholder;
            input.contentType = TMP_InputField.ContentType.Standard; input.lineType = TMP_InputField.LineType.SingleLine;
            input.keyboardType = TouchScreenKeyboardType.Default; input.characterLimit = CharacterLimit;
            input.onValueChanged.AddListener(Changed); input.onSubmit.AddListener(SubmitFromField);
            var hint = MeasuredIntentUi.Child(root, "Project title hint"); MeasuredIntentUi.Row(hint, 86, 20);
            MeasuredIntentUi.Label(hint, "Room names stay separate.", font, 12);
            var accept = MeasuredIntentUi.Child(root, "Project title submit");
            accept.anchorMin = new(0, 1); accept.anchorMax = new(.66f, 1); accept.offsetMin = new(0, -152); accept.offsetMax = new(-3, -108);
            submitButton = MeasuredIntentUi.Button(accept, "Create project", font, Submit);
            submitCaption = accept.GetComponentInChildren<TMP_Text>();
            var dismiss = MeasuredIntentUi.Child(root, "Project title cancel");
            dismiss.anchorMin = new(.66f, 1); dismiss.anchorMax = Vector2.one; dismiss.offsetMin = new(3, -152); dismiss.offsetMax = new(0, -108);
            MeasuredIntentUi.Button(dismiss, "Cancel", font, Cancel);
            keyboardHost = MeasuredIntentUi.Child(root, "Project title keyboard host");
            MeasuredIntentUi.Row(keyboardHost, PreferredHeight, FurnitureSearchKeyboard.PreferredHeight);
            keyboard = FurnitureSearchKeyboard.Attach(input, keyboardHost, font, KeyboardVisible, "Done", null);
            SetSnapshot("", true);
        }
        internal void SetSnapshot(string title, bool creating, bool canSubmit = true)
        {
            if (!input) return;
            ownerCanSubmit = canSubmit;
            // A selection update with the same draft must not reset the caret.
            if (!string.Equals(input.text, title ?? "", StringComparison.Ordinal)) input.SetTextWithoutNotify(title ?? "");
            heading.text = creating ? "Name project" : "Rename project";
            submitCaption.text = creating ? "Create project" : "Rename project";
            Refresh();
        }
        void Changed(string value) { Refresh(); titleChanged?.Invoke(value); }
        void Refresh() { if (submitButton) submitButton.interactable = CanSubmit; }
        void SubmitFromField(string _) => Submit();
        void Submit()
        {
            if (!CanSubmit) return;
            string value = Title; var intent = submit;
            if (keyboard) keyboard.Close(true);
            intent?.Invoke(value);
        }
        void Cancel()
        {
            var intent = cancel;
            if (keyboard) keyboard.Close(true);
            intent?.Invoke();
        }
        void KeyboardVisible(bool visible) => keyboardVisibilityChanged?.Invoke(visible);
    }
}
