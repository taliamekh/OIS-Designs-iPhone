using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Original rounded controls; the caller owns the enclosing Glass surface.
    internal static class MeasuredIntentUi
    {
        internal static readonly Color Ink = MeasuredUiTheme.Ink;
        internal static RectTransform Child(Transform parent, string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); return rect;
        }
        internal static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
        internal static void Row(RectTransform rect, float y, float height, float left = 0, float right = 0)
        {
            rect.anchorMin = Vector2.up; rect.anchorMax = Vector2.one; rect.pivot = Vector2.up;
            rect.offsetMin = new(left, -y - height); rect.offsetMax = new(-right, -y);
        }
        internal static TextMeshProUGUI Label(RectTransform rect, string value, TMP_FontAsset font, float size,
            TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>(); text.font = font;
            text.text = value; text.fontSize = size; text.color = Ink; text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap; text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false; return text;
        }
        internal static Button Button(RectTransform rect, string caption, TMP_FontAsset font, Action press, bool primary = false)
        {
            var sprite = IntentPillResources.For(rect);
            var image = rect.gameObject.AddComponent<Image>(); image.sprite = sprite; image.type = Image.Type.Sliced;
            var fill = Child(rect, "Fill"); Stretch(fill); fill.offsetMin = Vector2.one; fill.offsetMax = -Vector2.one;
            var body = fill.gameObject.AddComponent<Image>(); body.sprite = sprite; body.type = Image.Type.Sliced;
            body.raycastTarget = false;
            var button = rect.gameObject.AddComponent<Button>(); button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.normalColor = Color.white; colors.highlightedColor = MeasuredUiTheme.Warm;
            colors.selectedColor = colors.highlightedColor;
            button.colors = colors; button.onClick.AddListener(() => press?.Invoke());
            var label = Child(rect, "Caption"); Stretch(label); label.offsetMin = new(8, 0); label.offsetMax = new(-8, 0);
            Label(label, caption, font, 14, TextAlignmentOptions.Center);
            SetChosen(button, false, primary);
            var opacity = rect.gameObject.AddComponent<CanvasGroup>();
            rect.gameObject.AddComponent<MeasuredButtonOpacity>().Configure(button, opacity);
            return button;
        }
        internal static void SetChosen(Button button, bool selected, bool primary = false)
        {
            if (!button) return;
            var overlay = button.GetComponentInParent<MeasuredOverlay>();
            bool editor = !overlay || overlay.PresentationInEditor;
            var edge = (Image)button.targetGraphic;
            var fill = button.transform.Find("Fill").GetComponent<Image>();
            edge.color = selected ? MeasuredUiTheme.Accent : editor ? MeasuredUiTheme.EditorEdge
                : primary ? MeasuredUiTheme.Accent : MeasuredUiTheme.Line;
            fill.color = editor ? primary ? MeasuredUiTheme.EditorPrimary : selected ? MeasuredUiTheme.EditorChosen : MeasuredUiTheme.EditorFill
                : primary ? MeasuredUiTheme.Accent : selected ? MeasuredUiTheme.Warm : MeasuredUiTheme.Surface;
            var text = button.GetComponentInChildren<TMP_Text>();
            text.color = primary ? Color.white : Ink;
            text.fontStyle = selected || primary ? FontStyles.Bold : FontStyles.Normal;
        }
        internal static void Remove(RectTransform rect)
        {
            if (!rect) return;
            rect.gameObject.SetActive(false); UnityEngine.Object.Destroy(rect.gameObject);
        }
    }
}
