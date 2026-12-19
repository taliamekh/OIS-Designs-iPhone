using UnityEngine;

namespace Ois.RoomPreview
{
    // Lives on the full-safe-area modal scrim so parent size changes reach it.
    // Fixed-centre child sheets do not themselves receive a size-change callback.
    internal sealed class GlassSheetLayout : MonoBehaviour
    {
        RectTransform sheet;
        float maximumWidth, maximumHeight;
        internal void Configure(RectTransform panel, float width, float height)
        {
            sheet = panel; maximumWidth = width; maximumHeight = height;
            Resize();
        }
        void OnRectTransformDimensionsChange() => Resize();
        void Resize()
        {
            if (!sheet) return;
            Rect safe = ((RectTransform)transform).rect;
            float half = Mathf.Max(1, Mathf.Min(maximumWidth, safe.width - 20)) / 2;
            float height = Mathf.Max(1, Mathf.Min(maximumHeight, safe.height - 16));
            sheet.anchorMin = sheet.anchorMax = new Vector2(.5f, 0);
            sheet.offsetMin = new Vector2(-half, 8);
            sheet.offsetMax = new Vector2(half, 8 + height);
        }
    }
}
