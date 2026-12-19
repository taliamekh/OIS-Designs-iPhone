using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    internal readonly struct GlassMaterialChoice
    {
        internal readonly string Id, Title, Category;
        internal readonly Texture Preview;
        internal GlassMaterialChoice(string id, string title, string category, Texture preview = null) =>
            (Id, Title, Category, Preview) = (id, title, category, preview);
    }

    public sealed partial class MeasuredOverlay
    {
        sealed class WallFinishSheetControls
        {
            internal Action<RectTransform> BuildTargets;
            internal Func<string> SheenCaption;
            internal Action NextSheen;
        }
        RectTransform materialPicker;
        RectTransform replacedMaterialContext;
        Action cancelMaterialPreview;
        internal bool MaterialPickerOpen => materialPicker && materialPicker.gameObject.activeInHierarchy;

        // A local draft, committed once by Done. The caller owns preview/undo/save semantics.
        void OpenMaterialColourSheet(string title, Color current, GlassMaterialChoice[] choices,
            string selected, Action<Color, string> apply, bool allowColour = true,
            Action<Color,string> previewChoice = null, Action cancelPreview = null, WallFinishSheetControls wallFinish = null,
            bool compactSurface = false)
        {
            if (MaterialPickerOpen || NumericKeypadOpen) return;
            // The picker replaces this covered context. Its inactive controls
            // must not become a second blurred menu beneath the current one.
            replacedMaterialContext = lower && lower.gameObject.activeSelf ? lower : null;
            if (replacedMaterialContext) replacedMaterialContext.gameObject.SetActive(false);
            joystick?.Cancel(); EndFurnitureGesture(canceled: true);
            EndPlanGesture(canceled: true);
            if (nativeShown) MobileNative.Clear();
            nativeShown = false;
            materialPicker = Place(layout, "Material colour picker", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            cancelMaterialPreview = cancelPreview;
            float half = Mathf.Min(480, safePixels.width / scale - 20) / 2;
            float height = wallFinish == null && !compactSurface ? Mathf.Min(495, Mathf.Max(1, safePixels.height / scale - 16))
                : WallFinishSheetLayout.SheetHeight(safePixels.height / scale);
            var panel = Place(materialPicker, "Material sheet", new(.5f, 0), new(.5f, 0), new(-half, 8), new(half, height + 8));
            if (wallFinish == null && !compactSurface) materialPicker.gameObject.AddComponent<GlassSheetLayout>().Configure(panel, 480, 495);
            else materialPicker.gameObject.AddComponent<WallFinishSheetLayout>().Configure(panel);
            PanelSurface(panel);
            if (wallFinish == null)
            {
                var header = Top(panel, "Material sheet header", 0, 53);
                Label(header, title, 0, 53, 15, Ink, bold: true, inset: 74, center: true).overflowMode = TextOverflowModes.Truncate;
                ActionAt(header, "Cancel", 5, CloseMaterialColourSheet, 0, .20f, inset: 8);
                ActionAt(header, "Done", 5, () => { CloseMaterialColourSheet(false); apply?.Invoke(current, selected); },
                    .80f, 1, primary: true, inset: 8);
            }
            else wallFinish.BuildTargets?.Invoke(Top(panel, "Wall finish target panel", 8, FinishTargetPanel.PreferredHeight, 10));
            float viewportTop = wallFinish == null ? 56 : FinishTargetPanel.PreferredHeight + 12;
            var viewport = Place(panel, "Material sheet viewport", Vector2.zero, Vector2.one, new(10, wallFinish == null ? 10 : 4), new(-10, -viewportTop));
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Place(viewport, "Material sheet content", Vector2.up, Vector2.one, new(0, -430), Vector2.zero);
            content.pivot = Vector2.up;
            var scrolling = viewport.gameObject.AddComponent<ScrollRect>();
            scrolling.viewport = viewport; scrolling.content = content; scrolling.horizontal = false;
            scrolling.movementType = ScrollRect.MovementType.Clamped;
            var categories = (allowColour ? new[] { "Colours" } : Array.Empty<string>())
                .Concat((choices ?? Array.Empty<GlassMaterialChoice>()).Select(choice => choice.Category).Distinct()).ToArray();
            string category = allowColour ? "Colours" : categories.FirstOrDefault();
            bool customColour = false;
            RectTransform categoryBody = null;
            Build();

            void Build()
            {
                Clear(categoryBody);
                // Category tabs use all available width; the content below scrolls.
                categoryBody = Place(content, "Material categories", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                for (int i = 0; i < categories.Length; i++)
                {
                    string value = categories[i]; float left = i % 3 / 3f;
                    var tab = ActionAt(categoryBody, value, i / 3 * (wallFinish == null ? 47 : 44), () => { category = value; Build(); },
                        left, left + 1f / 3, primary: category == value, inset: 4, id: "Category " + value);
                    tab.GetComponentInChildren<TextMeshProUGUI>().fontSize = 12;
                }
                float top = Mathf.Ceil(categories.Length / 3f) * (wallFinish == null ? 47 : 44) + (wallFinish == null ? 8 : 4);
                MeasuredDisc currentSwatch = null;
                TMP_Text currentHex = null;
                if (wallFinish != null)
                {
                    float wallRowTop = category == "Colours" ? top + 48 : top;
                    ActionAt(categoryBody, (wallFinish.SheenCaption?.Invoke() ?? "Sheen").Replace("Sheen: ", ""), wallRowTop, () =>
                    { wallFinish.NextSheen?.Invoke(); Build(); }, 0, .55f, inset: 4, id: "Wall finish sheen");
                    var colour = Top(categoryBody, "Custom colour", wallRowTop, 44, 4, .55f, 1);
                    Control(colour, () => { category = "Colours"; customColour = !customColour; Build(); });
                    currentSwatch = MeasuredDisc.Add(Place(colour, "Current colour", new(0, .5f), new(0, .5f), new(9, -11), new(31, 11)), current);
                    currentHex = Label(colour, "#" + ColorUtility.ToHtmlStringRGB(current), 0, 44, 11, Ink, inset: 35, center: true);
                    if (category != "Colours") top += 48;
                }
                if (category == "Colours" && wallFinish != null)
                {
                    string[] colours = { "F2EBDD", "AEB9A0", "C68E78", "EBC968", "7395A1", "484B51" };
                    for (int i = 0; i < colours.Length; i++)
                    {
                        string value = colours[i]; float left = i / 6f;
                        var tile = Top(categoryBody, "Colour " + value, top, 44, 2, left, left + 1f / 6);
                        Control(tile, () =>
                        {
                            ColorUtility.TryParseHtmlString("#" + value, out current);
                            previewChoice?.Invoke(current, selected); Build();
                        }, bare: true);
                        ColorUtility.TryParseHtmlString("#" + value, out var colour);
                        MeasuredDisc.Add(Place(tile, "Colour swatch", new(.5f, .5f), new(.5f, .5f), new(-14, -14), new(14, 14)), colour);
                    }
                    if (customColour)
                    {
                        float wheelSide = Mathf.Clamp(viewport.rect.height - 8, 64, 144);
                        var wheel = Left(categoryBody, "Colour wheel", 10, top + 100, wheelSide, wheelSide).gameObject.AddComponent<WallColourWheel>();
                        wheel.SetColour(current);
                        var preview = MeasuredDisc.Add(Right(categoryBody, "Custom colour preview", 15, top + 112, 44, 44), current);
                        var hex = Label(categoryBody, "#" + ColorUtility.ToHtmlStringRGB(current), top + 210, 28, 13, Ink, inset: 155, center: true);
                        wheel.Changed = colour =>
                        {
                            current = colour; preview.Fill = colour; preview.SetVerticesDirty();
                            hex.text = "#" + ColorUtility.ToHtmlStringRGB(current); previewChoice?.Invoke(current, selected);
                        };
                    }
                    content.sizeDelta = new(0, top + (customColour ? 248 : 92));
                }
                else if (category == "Colours")
                {
                    var wheel = Left(categoryBody, "Colour wheel", 10, top, 180, 180).gameObject.AddComponent<WallColourWheel>();
                    wheel.SetColour(current);
                    var swatch = Right(categoryBody, "Current colour", 12, top + 8, 52, 52);
                    var disc = MeasuredDisc.Add(swatch, current);
                    var hex = Label(categoryBody, ColorUtility.ToHtmlStringRGB(current), top + 197, 27, 14, Ink, center: true);
                    wheel.Changed = colour => { current = colour; disc.Fill = colour; disc.SetVerticesDirty(); hex.text = ColorUtility.ToHtmlStringRGB(colour); previewChoice?.Invoke(current, selected); };
                    string[] colours = { "F2EBDD", "AEB9A0", "C68E78", "EBC968", "7395A1", "484B51" };
                    for (int i = 0; i < colours.Length; i++)
                    {
                        string value = colours[i]; float left = i / 6f;
                        var tile = Top(categoryBody, "Colour " + value, top + 233, 44, 3, left, left + 1f / 6);
                        Control(tile, () =>
                        {
                            ColorUtility.TryParseHtmlString("#" + value, out current);
                            wheel.SetColour(current); disc.Fill = current; disc.SetVerticesDirty(); hex.text = value;
                            previewChoice?.Invoke(current, selected);
                        }, bare: true);
                        ColorUtility.TryParseHtmlString("#" + value, out var colour);
                        MeasuredDisc.Add(Place(tile, "Colour swatch", new(.5f, .5f), new(.5f, .5f), new(-15, -15), new(15, 15)), colour);
                    }
                    content.sizeDelta = new(0, Mathf.Max(430, top + 277));
                }
                else
                {
                    var visible = (choices ?? Array.Empty<GlassMaterialChoice>()).Where(choice => choice.Category == category).ToArray();
                    for (int i = 0; i < visible.Length; i++)
                    {
                        var choice = visible[i]; float left = i % 3 / 3f;
                        var tile = Top(categoryBody, choice.Title, top + i / 3 * 82, 77, 4, left, left + 1f / 3);
                        Control(tile, () => { selected = choice.Id; previewChoice?.Invoke(current, selected); Build(); }, chosen: selected == choice.Id);
                        if (choice.Preview) AddPhoto(Top(tile, "Material preview", 5, 43, 7), choice.Preview);
                        else MeasuredDisc.Add(Place(tile, "Material tint", new(.5f, 1), new(.5f, 1), new(-17, -40), new(17, -6)), current);
                        Label(tile, choice.Title, 49, 25, 11, Ink, center: true).overflowMode = TextOverflowModes.Truncate;
                    }
                    content.sizeDelta = new(0, wallFinish == null ? Mathf.Max(430, top + Mathf.Ceil(visible.Length / 3f) * 82) : top + Mathf.Ceil(visible.Length / 3f) * 82);
                }
            }
        }

        void CloseMaterialColourSheet() => CloseMaterialColourSheet(true);
        void CloseMaterialColourSheet(bool cancel)
        {
            var rollback = cancelMaterialPreview;
            cancelMaterialPreview = null;
            Clear(materialPicker);
            materialPicker = null;
            var previous = replacedMaterialContext;
            replacedMaterialContext = null;
            if (previous) previous.gameObject.SetActive(true);
            if (cancel) rollback?.Invoke();
        }
    }

    // The wall editor leaves a usable stage above its real sheet. Its contents
    // scroll on short displays; the full-safe-area root never owns a hit Image.
    internal sealed class WallFinishSheetLayout : MonoBehaviour
    {
        RectTransform sheet;
        internal void Configure(RectTransform sheet) { this.sheet = sheet; Resize(); }
        void OnRectTransformDimensionsChange() => Resize();
        internal static float SheetHeight(float safeHeight) => CompactSurfaceSheetLayout.Height(safeHeight);
        internal static Rect SheetBounds(Vector2 safeSize)
        {
            bool landscape = safeSize.x > safeSize.y * 1.2f;
            float width = Mathf.Max(1, landscape ? Mathf.Min(400, safeSize.x * .46f) : Mathf.Min(480, safeSize.x - 20));
            float height = landscape ? Mathf.Max(1, safeSize.y - 16) : SheetHeight(safeSize.y);
            return new Rect(landscape ? safeSize.x - width - 8 : (safeSize.x - width) / 2, 8, width, height);
        }
        void Resize()
        {
            if (!sheet) return;
            Rect safe = ((RectTransform)transform).rect;
            Rect bounds = SheetBounds(safe.size);
            sheet.anchorMin = sheet.anchorMax = Vector2.zero;
            sheet.offsetMin = bounds.min; sheet.offsetMax = bounds.max;
        }
    }
}
