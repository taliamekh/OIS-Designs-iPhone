using Ois.Rooms;
using System.Linq;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        RectTransform furnitureMore;
        internal bool FurnitureMoreOpen => furnitureMore && furnitureMore.gameObject.activeInHierarchy;
        internal bool EditorModalOpen => NumericKeypadOpen || MaterialPickerOpen || FurnitureMoreOpen;
        internal void CancelEditorModal() { CloseNumericKeypad(); CloseMaterialColourSheet(); CloseFurnitureMore(); }

        Color CurrentFurnitureColour(FurnitureItem item)
        {
            string slot = item.Asset.Slots.Contains(furnitureSlot) ? furnitureSlot : item.Asset.Slots.FirstOrDefault();
            if (slot != null && item.SlotColours.TryGetValue(slot, out string hex) &&
                ColorUtility.TryParseHtmlString("#" + hex, out var colour)) return colour;
            var root = project.FurnitureTransform(item.Id);
            if (root)
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                foreach (var material in renderer.sharedMaterials)
                {
                    if (!material || item.Asset.Entry != null && material.name != slot) continue;
                    if (material.HasProperty("baseColorFactor")) return material.GetColor("baseColorFactor");
                    if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
                    if (material.HasProperty("_Color")) return material.GetColor("_Color");
                }
            return Surface;
        }
        void OpenFurnitureMore(FurnitureItem item)
        {
            CloseFurnitureMore();
            joystick?.Cancel();
            if (nativeShown) MobileNative.Clear();
            nativeShown = false;
            furnitureMore = Place(layout, "Furniture options", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var scrim = Place(furnitureMore, "Close object options", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Control(scrim, CloseFurnitureMore, bare: true);
            float half = Mathf.Min(300, safePixels.width / scale - 28) / 2;
            var panel = Place(furnitureMore, "Object options sheet", new(.5f,.5f), new(.5f,.5f), new(-half,-104), new(half,104));
            PanelSurface(panel);
            Label(panel, "Object options", 5, 35, 15, Ink, bold:true, inset:14);
            ActionAt(panel, "Object details", 44, () => OpenObjectDetails(item), inset:12);
            ActionAt(panel, item.Locked ? "Unlock furniture" : "Lock furniture", 96, () =>
            { CloseFurnitureMore(); project.ToggleFurnitureLock(item.Id); }, inset:12);
            ActionAt(panel, "Cancel", 150, CloseFurnitureMore, inset:12);
        }
        void OpenObjectDetails(FurnitureItem item)
        {
            CloseFurnitureMore();
            furnitureMore = Place(layout, "Object details", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Control(Place(furnitureMore, "Close details backdrop", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), CloseFurnitureMore, bare:true);
            float half = Mathf.Min(340, safePixels.width / scale - 28) / 2;
            var panel = Place(furnitureMore, "Object details sheet", new(.5f,.5f), new(.5f,.5f), new(-half,-119), new(half,119));
            PanelSurface(panel);
            Label(panel, item.Asset.Name, 10, 52, 16, Ink, true, 16);
            Label(panel, $"Width  {Measure(item.Width)}\nDepth  {Measure(item.Depth)}\nHeight  {Measure(item.Height)}", 69, 96, 14, Ink, inset:16);
            ActionAt(panel, "Done", 180, CloseFurnitureMore, inset:12);
        }
        void RunHistory(bool redoStep)
        {
            if (IsPendingPlacement || project.Draft != null || EditorModalOpen) return;
            EndFurnitureGesture(canceled:true);
            project.Undo(redoStep);
            if (preview.FurnitureId != null && project.Furniture(preview.FurnitureId) == null) preview.ClearSelection();
            Refresh();
        }
        void CloseFurnitureMore() { Clear(furnitureMore); furnitureMore = null; }
    }
}
