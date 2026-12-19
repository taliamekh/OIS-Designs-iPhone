using Ois.Rooms;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        FurniturePlacementGuides furnitureDistances;
        FurnitureRotationRing rotationRing;

        void OpenRotationGuide(RectTransform keypadSheet)
        {
            // Leave the underlying edit transaction intact. The keypad and dial
            // occupy the safe area without the previous sheet or edit handles.
            layout.gameObject.SetActive(false);
            var dial = RoomOverlay.Child("Numeric rotation ring", numericKeypad);
            rotationRing = dial.gameObject.AddComponent<FurnitureRotationRing>();
            rotationRing.Configure(font, keypadSheet);
        }

        internal bool FrameRotationGuide(Camera camera)
        {
            if (!rotationRing || furniturePosition == null ||
                !project.SelectionBox(furniturePosition.Item.Id, false, out var root, out var bounds)) return false;
            rotationRing.Frame(camera, root, bounds);
            return true;
        }

        void MakeFurniturePresentation()
        {
            ClearFurniturePresentation();
            var clip = Place(layout, "Furniture placement guides", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            clip.gameObject.AddComponent<RectMask2D>();
            var ink = Place(clip, "Placement guide ink", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            furnitureDistances = ink.gameObject.AddComponent<FurniturePlacementGuides>();
            furnitureDistances.Configure(font);
        }
        void UpdateFurniturePresentation(FurnitureItem item)
        {
            if (!furnitureDistances) return;
            var host = (RectTransform)furnitureDistances.transform.parent;
            bool visible = item != null && project.Editable && project.ActiveRoom != null && !NumericKeypadOpen && !MaterialPickerOpen;
            host.gameObject.SetActive(visible);
            if (!visible) return;
            PlaceOnStage(host);
            Vector2? avoid = null;
            if (RotationHandlePoint is Vector2 handle && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                furnitureDistances.rectTransform, handle, canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, out var local))
                avoid = local;
            furnitureDistances.Show(preview.Camera, project.ActiveRoom, item, project.LevelOffset, unit, Accent, project.Walls, avoidPoint: avoid);
        }
        void ClearFurniturePresentation()
        {
            if (furnitureDistances) Clear((RectTransform)furnitureDistances.transform.parent);
            furnitureDistances = null;
        }
    }
}
