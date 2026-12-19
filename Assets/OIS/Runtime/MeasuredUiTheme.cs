using UnityEngine;

namespace Ois.RoomPreview
{
    // Neutral presentation adapted from the employer's OIS Figma reference. These are app colours,
    // never defaults for a user's wall, ceiling or flooring material.
    internal static class MeasuredUiTheme
    {
        internal static readonly Color Ink = Rgb(0x191919), Muted = Rgb(0x656565);
        internal static readonly Color Paper = Color.white, Scene = Color.white;
        internal static readonly Color Surface = Rgb(0xf5f5f5), Line = Rgb(0xdedede);
        internal static readonly Color Accent = Ink, Warm = Rgb(0xe6e6e6);
        internal static readonly Color Header = Rgb(0xf6f6f6), Caption = Surface;
        internal static readonly Color EditorFill = Color.white, EditorChosen = Warm;
        internal static readonly Color EditorPrimary = Ink, EditorEdge = Line, EditorFocus = Warm;
        internal static readonly Color FloatingFill = Surface, SheetFill = Surface;
        internal static readonly Color KeyboardFill = Color.white, KeyboardActive = Ink;
        internal static readonly Color KeyboardHover = Rgb(0xe8e8e8), KeyboardPressed = Rgb(0xc4c4c4);
        static Color32 Rgb(int value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value, 255);
    }

    // Standalone intent panels may be used without an overlay. Share one pill
    // per host canvas/root and release it with that host, rather than per chip.
    internal sealed class IntentPillResources : MonoBehaviour
    {
        Sprite pill;
        internal static Sprite For(RectTransform control)
        {
            var overlay = control.GetComponentInParent<MeasuredOverlay>();
            if (overlay && overlay.PresentationPill) return overlay.PresentationPill;
            var canvas = control.GetComponentInParent<Canvas>();
            var owner = canvas ? canvas.gameObject : control.root.gameObject;
            var resources = owner.GetComponent<IntentPillResources>();
            if (!resources) resources = owner.AddComponent<IntentPillResources>();
            return resources.pill ? resources.pill : resources.pill = Create();
        }
        static Sprite Create()
        {
            const int radius = 22, size = radius * 2 + 2;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Intent pill" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, Mathf.Abs(x + .5f - size / 2f) - (size / 2f - radius));
                float dy = Mathf.Max(0, Mathf.Abs(y + .5f - size / 2f) - (size / 2f - radius));
                byte alpha = (byte)(255 * Mathf.Clamp01(radius + .5f - Mathf.Sqrt(dx * dx + dy * dy)));
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
            texture.SetPixels32(pixels); texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), new(.5f, .5f), 100, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }
        void OnDestroy()
        {
            if (!pill) return;
            Destroy(pill.texture); Destroy(pill); pill = null;
        }
    }
}
