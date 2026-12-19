using System;
using System.Globalization;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        RectTransform numericKeypad;
        RectTransform previousPlanSheet;
        ScrollRect previousPlanScroll;
        float previousPlanHeight;
        internal bool NumericKeypadOpen => numericKeypad && numericKeypad.gameObject.activeInHierarchy;

        void BindMeasurementKeypad(TMP_InputField field, string title, double original, double minimum,
            double maximum, bool signed = false, int decimalPlaces = 2)
        {
            NumericKeypadBinding.Bind(field, () =>
            {
                double value = original;
                bool parsed = signed ? Measurement.ReadOffset(field.text, original, unit, out value)
                    : Measurement.Read(field.text, original, unit, out value, decimalPlaces);
                if (!parsed || !double.IsFinite(value)) value = original;
                var state = new NumericEntryState(value, minimum, maximum, true, unit, signed, decimalPlaces);
                OpenNumericKeypad(field, title, state, result => signed
                    ? Measurement.FormatOffset(result, unit) : Measurement.Format(result, unit, decimalPlaces));
            });
        }

        void BindNumberKeypad(TMP_InputField field, string title, double original, double minimum,
            double maximum, int decimalPlaces = 0, string suffix = "")
        {
            NumericKeypadBinding.Bind(field, () =>
            {
                if (!double.TryParse(field.text.Trim().TrimEnd('°'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value)) value = original;
                string initialDisplay = original.ToString(decimalPlaces == 0 ? "0" : "0." + new string('#', decimalPlaces), CultureInfo.InvariantCulture);
                if (field.text.Trim().TrimEnd('°') == initialDisplay) value = original;
                var state = new NumericEntryState(value, minimum, maximum, false,
                    allowNegative: minimum < 0, decimalPlaces: decimalPlaces);
                OpenNumericKeypad(field, title + suffix, state, result => result.ToString(
                    decimalPlaces == 0 ? "0" : "0." + new string('#', decimalPlaces), CultureInfo.InvariantCulture));
            });
        }

        void OpenNumericKeypad(TMP_InputField field, string title, NumericEntryState state, Func<double, string> format)
        {
            if (NumericKeypadOpen || !field) return;
            joystick?.Cancel();
            EndFurnitureGesture(canceled: true);
            EndPlanGesture(canceled: true);
            if (nativeShown) MobileNative.Clear();
            nativeShown = false;
            field.DeactivateInputField();
            EventSystem.current?.SetSelectedGameObject(null);
            if (lower && page is Page.Draw or Page.WallEdit or Page.Dimensions or Page.PlaceRoom or Page.MoveRoom)
            {
                // Swap the controls in the bottom dock. No backdrop or modal
                // raycast layer covers the plan while entering measurements.
                previousPlanSheet = lower;
                previousPlanScroll = scroll;
                previousPlanHeight = sheetPreferred;
                previousPlanSheet.gameObject.SetActive(false);
                sheetPreferred = DimensionKeysHeight + PhoneLayout.SheetBottomPadding;
                numericKeypad = lower = Bottom(layout, "Numeric keypad", 0, sheetPreferred);
                PanelSurface(lower);
                DimensionKeys(SheetBody(DimensionKeysHeight, 0), state, title, CloseNumericKeypad, result =>
                {
                    CloseNumericKeypad();
                    if (field) field.text = format(result);
                    return null;
                }, fieldEntry: true);
                UpdateViewport();
                return;
            }
            bool rotation = page == Page.FurniturePosition && furniturePositionFields != null &&
                field == furniturePositionFields[3];
            numericKeypad = Place(rotation ? safe : layout, "Numeric keypad", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Fill(numericKeypad, new Color(.08f, .11f, .13f, .13f), true);
            // Scroll instead of shrinking touch targets on short/landscape displays.
            float height = Mathf.Min(382, Mathf.Max(1, safePixels.height / scale - 16));
            var panel = Place(numericKeypad, "Keypad sheet", new(.5f, 0), new(.5f, 0),
                new(-Mathf.Min(464, safePixels.width / scale - 20) / 2, 8),
                new(Mathf.Min(464, safePixels.width / scale - 20) / 2, 8 + height));
            if (rotation) OpenRotationGuide(panel);
            else numericKeypad.gameObject.AddComponent<GlassSheetLayout>().Configure(panel, 464, 382);
            PanelSurface(panel);
            var viewport = Place(panel, "Keypad viewport", Vector2.zero, Vector2.one, new(8, 8), new(-8, -8));
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Place(viewport, "Keypad content", Vector2.up, Vector2.one, new(0, rotation ? -337 : -366), Vector2.zero);
            content.pivot = Vector2.up;
            var scrolling = panel.gameObject.AddComponent<ScrollRect>();
            scrolling.viewport = viewport; scrolling.content = content;
            scrolling.horizontal = false; scrolling.movementType = ScrollRect.MovementType.Clamped;
            Label(content, title, 0, 30, 16, Ink, bold: true, inset: 10).overflowMode = TextOverflowModes.Truncate;
            TextMeshProUGUI major = null, minor = null, feedback = null;
            Button done = null;
            Button majorButton = ActionAt(content, "", 34, () => { state.SelectInches(false); RefreshKeys(); },
                0, state.Imperial ? .5f : 1, inset: 8, id: "Keypad value");
            major = majorButton.GetComponentInChildren<TextMeshProUGUI>();
            if (state.Imperial)
                minor = ActionAt(content, "", 34, () => { state.SelectInches(true); RefreshKeys(); },
                    .5f, 1, inset: 8, id: "Keypad inches").GetComponentInChildren<TextMeshProUGUI>();
            feedback = Label(content, "", rotation ? 78 : 81, rotation ? 20 : 32, 12, Muted, inset: 10);
            var keys = new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "⌫" };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i]; float left = i % 3 / 3f;
                ActionAt(content, key == "⌫" ? "Back" : key, (rotation ? 99 : 116) + i / 3 * 47, () => { state.Key(key); RefreshKeys(); },
                    left, left + 1f / 3, inset: 8, id: "Key " + key);
            }
            float cancelRight = state.Signed ? .34f : .5f;
            int bottomRow = rotation ? 292 : 310;
            ActionAt(content, "Cancel", bottomRow, CloseNumericKeypad, 0, cancelRight, inset: 8, id: "Keypad Cancel");
            if (state.Signed) ActionAt(content, "±", 310, () => { state.Key("±"); RefreshKeys(); },
                .34f, .55f, inset: 8, id: "Keypad sign");
            done = ActionAt(content, "Done", bottomRow, () =>
            {
                if (!state.TryRead(out double result, out _)) return;
                CloseNumericKeypad();
                if (field) field.text = format(result);
            }, state.Signed ? .55f : .5f, 1, primary: true, inset: 8, id: "Keypad Done");
            RefreshKeys();

            void RefreshKeys()
            {
                major.text = (state.Negative ? "−" : "") + (state.First.Length == 0 ? "_" : state.First)
                    + (state.Imperial ? " ft" : "");
                major.color = state.InchesSelected ? Muted : Accent;
                if (minor) { minor.text = (state.Second.Length == 0 ? "_" : state.Second) + " in";
                    minor.color = state.InchesSelected ? Accent : Muted; }
                bool valid = state.TryRead(out double value, out string error);
                if (rotationRing && valid) rotationRing.SetYaw(value);
                feedback.text = error ?? (state.Imperial ? "Feet and inches · " : "") + state.RangeLabel;
                feedback.color = valid ? Muted : Rgb(0x9d3739);
                done.interactable = valid;
            }
        }

        void CloseNumericKeypad()
        {
            if (rotationRing)
            {
                rotationRing = null;
                if (layout) layout.gameObject.SetActive(true);
            }
            Clear(numericKeypad);
            numericKeypad = null;
            if (!previousPlanSheet) return;
            lower = previousPlanSheet;
            lower.gameObject.SetActive(true);
            scroll = previousPlanScroll;
            sheetPreferred = previousPlanHeight;
            previousPlanScroll = null;
            previousPlanSheet = null;
        }
    }
}
