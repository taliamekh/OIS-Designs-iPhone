using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // No navigation, history, dimensions form or placement state lives here.
    [DisallowMultipleComponent]
    internal sealed class OpeningVisualPalette : MonoBehaviour
    {
        internal const float PreferredHeight = 430;
        const float CardHeight = 132, Gap = 8;
        RectTransform root, viewport, content;
        RectTransform[] cards;
        TMP_FontAsset font;
        IReadOnlyList<OpeningPaletteChoice> choices;
        Action<OpeningPaletteChoice> choose;
        Action advanced;
        bool configuring;

        internal static OpeningVisualPalette Attach(RectTransform host, TMP_FontAsset font,
            IReadOnlyList<OpeningPaletteChoice> choices, Action<OpeningPaletteChoice> choose, Action advanced = null)
        {
            if (!host) return null;
            if (choices == null) throw new ArgumentNullException(nameof(choices));
            if (choose == null) throw new ArgumentNullException(nameof(choose));
            var palette = host.GetComponent<OpeningVisualPalette>();
            if (!palette) palette = host.gameObject.AddComponent<OpeningVisualPalette>();
            palette.Configure(host, font, choices, choose, advanced); return palette;
        }
        void Configure(RectTransform host, TMP_FontAsset typeface, IReadOnlyList<OpeningPaletteChoice> values,
            Action<OpeningPaletteChoice> selected, Action advancedIntent)
        {
            configuring = true;
            MeasuredIntentUi.Remove(root); font = typeface; choices = values; choose = selected; advanced = advancedIntent;
            root = MeasuredIntentUi.Child(host, "Opening visual palette"); MeasuredIntentUi.Stretch(root);
            viewport = MeasuredIntentUi.Child(root, "Opening palette viewport"); MeasuredIntentUi.Stretch(viewport);
            viewport.offsetMin = new(0, advanced == null ? 0 : 52);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            content = MeasuredIntentUi.Child(viewport, "Opening palette cards");
            content.anchorMin = Vector2.up; content.anchorMax = Vector2.one; content.pivot = Vector2.up;
            content.offsetMin = content.offsetMax = Vector2.zero;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 28;
            cards = new RectTransform[choices.Count];
            for (int i = 0; i < choices.Count; i++)
            {
                var choice = choices[i];
                if (choice == null) throw new ArgumentException("Palette choices cannot contain null.", nameof(values));
                var card = cards[i] = MeasuredIntentUi.Child(content, "Opening choice " + choice.Kind + " " + (choice.StyleId ?? "legacy"));
                var button = MeasuredIntentUi.Button(card, "", font, () => choose?.Invoke(choice));
                var caption = button.GetComponentInChildren<TMP_Text>();
                MeasuredIntentUi.Row(caption.rectTransform, 101, 27, 4, 4);
                caption.text = choice.Title; caption.fontSize = 13;
                var image = MeasuredIntentUi.Child(card, "Opening geometry preview");
                MeasuredIntentUi.Row(image, 6, 94, 8, 8);
                image.gameObject.AddComponent<OpeningGeometryThumbnail>().Configure(choice);
            }
            if (advanced != null)
            {
                var precision = MeasuredIntentUi.Child(root, "Advanced opening dimensions");
                precision.anchorMin = Vector2.zero; precision.anchorMax = Vector2.right;
                precision.offsetMin = Vector2.zero; precision.offsetMax = new(0, 44);
                MeasuredIntentUi.Button(precision, "Advanced dimensions", font, () => advanced?.Invoke());
            }
            configuring = false; Resize();
        }
        void OnRectTransformDimensionsChange() { if (!configuring) Resize(); }
        void Resize()
        {
            if (!root || cards == null || !content) return;
            int columns = ColumnsFor(viewport.rect.width);
            for (int i = 0; i < cards.Length; i++)
            {
                var card = cards[i]; int column = i % columns;
                MeasuredIntentUi.Row(card, i / columns * (CardHeight + Gap), CardHeight,
                    column == 0 ? 0 : Gap / 2, column == columns - 1 ? 0 : Gap / 2);
                card.anchorMin = new(column / (float)columns, 1); card.anchorMax = new((column + 1) / (float)columns, 1);
            }
            content.sizeDelta = new(0, Mathf.Ceil(cards.Length / (float)columns) * (CardHeight + Gap) - (cards.Length == 0 ? 0 : Gap));
        }
        internal static int ColumnsFor(float width) => width < 350 ? 2 : 3;
    }
}
