using System;
using TMPro;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        internal const float SelectedToolbarHeight = 48;
        internal const float SelectedToolbarMinimumWidth = 288;

        // Commands are supplied by the selection owner. This component never changes saved state.
        void BuildSelectionToolbar(RectTransform host, Color current, Action material, Action scaleObject,
            Action duplicate, Action delete, Action position, Action more)
        {
            PanelSurface(host);
            var swatch = CompactSelectionSlot(host, "Material & colour", material, 0);
            MeasuredDisc.Add(Place(swatch, "Current material swatch", Vector2.one * .5f,
                Vector2.one * .5f, new(-14, -14), new(14, 14)), current);
            CompactSelectionTool(host, "Scale", MeasuredIcon.Kind.ScaleTriangle, scaleObject, 1);
            CompactSelectionTool(host, "Duplicate", MeasuredIcon.Kind.Duplicate, duplicate, 2);
            CompactSelectionTool(host, "Delete", MeasuredIcon.Kind.Trash, delete, 3);
            CompactSelectionTool(host, "Position", MeasuredIcon.Kind.Position, position, 4);
            CompactSelectionTool(host, "Furniture More", MeasuredIcon.Kind.More, more, 5);
        }

        RectTransform CompactSelectionSlot(RectTransform host, string title, Action press, int column)
        {
            // A 288 x 48 host leaves six 46 x 44 hit regions. Captions and
            // dimensions belong in More; commands keep their stable names.
            var slot = Place(host, title, new(column / 6f, 0), new((column + 1) / 6f, 1),
                new(1, 2), new(-1, -2));
            Control(slot, press, bare: true);
            return slot;
        }

        void CompactSelectionTool(RectTransform host, string title, MeasuredIcon.Kind icon, Action press, int column)
        {
            Icon(CompactSelectionSlot(host, title, press, column), icon, Ink, 24);
        }

        void BuildSurfaceToolbar(RectTransform host, Color current, Action material, Action edit, Action more, Action opening = null)
        {
            int count = opening == null ? 3 : 4;
            PanelSurface(host);
            SwatchTool(host, current, material, 0, 1f / count);
            SelectionTool(host, "Edit", MeasuredIcon.Kind.ScaleTriangle, edit, 1, count);
            if (opening != null) SelectionTool(host, "Opening", MeasuredIcon.Kind.Door, opening, 2, count);
            SelectionTool(host, "More", MeasuredIcon.Kind.More, more, count - 1, count, "Surface More");
        }

        void SwatchTool(RectTransform host, Color current, Action press, float left, float right)
        {
            var slot = Place(host, "Material & colour", new(left, 0), new(right, 1), new(2, 2), new(-2, -2));
            Control(slot, press, bare: true);
            var swatch = Place(slot, "Current material swatch", new(.5f, 1), new(.5f, 1), new(-13, -31), new(13, -5));
            MeasuredDisc.Add(swatch, current);
            Label(slot, "Material", 32, 19, 9, Ink, center: true).overflowMode = TextOverflowModes.Truncate;
        }

        void SelectionTool(RectTransform host, string title, MeasuredIcon.Kind icon, Action press, int column, int count = 6, string id = null)
        {
            var slot = Place(host, id ?? title, new((float)column / count, 0), new((float)(column + 1) / count, 1), new(1, 2), new(-1, -2));
            Control(slot, press, bare: true);
            Icon(Top(slot, title + " symbol", 3, 28), icon, Ink, 22);
            Label(slot, title, 32, 19, 9, Ink, center: true).overflowMode = TextOverflowModes.Truncate;
        }
    }
}
