using System.Collections.Generic;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace Ois.RoomPreview
{
    // The measured room still owns layout and actions. The iOS player can render those same
    // button slots with UIKit. The phone simulator, Android and desktop use their Unity views.
    internal static class MobileNative
    {
        internal readonly struct ButtonSpec
        {
            internal readonly int Id;
            internal readonly string Title;
            internal readonly string Symbol;
            internal readonly bool Enabled;
            internal readonly bool Selected;
            internal readonly bool Primary;
            internal readonly bool IconOnly;
            internal readonly Rect Rect;
            internal readonly bool Joystick;
            internal readonly MenuCommand[] Menu;

            // Top-left Unity pixels, relative to the usable safe rectangle.
            internal ButtonSpec(int id, string title, string symbol, bool enabled, bool selected, bool primary,
                Rect rect, bool iconOnly = false, bool joystick = false, MenuCommand[] menu = null)
            {
                Id = id;
                Title = title;
                Symbol = symbol;
                Enabled = enabled;
                Selected = selected;
                Primary = primary;
                IconOnly = iconOnly;
                Rect = rect;
                Joystick = joystick;
                Menu = menu;
            }
        }

        [System.Serializable]
        internal struct MenuCommand
        {
            public int id;
            public string title, symbol;
            public bool enabled, selected;
        }

        internal static bool JoystickHeld()
        {
#if UNITY_IOS && !UNITY_EDITOR
            // 0 absent, 1 idle, 2 captured (including the movement dead zone).
            return OisGetJoystick(out _, out _) == 2;
#else
            return false;
#endif
        }

        internal static Vector2 JoystickDirection()
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (OisGetJoystick(out float x, out float y) != 0) return new Vector2(x, y);
#endif
            return Vector2.zero;
        }

        internal static bool ShareImage(string path)
        {
#if UNITY_IOS && !UNITY_EDITOR
            return OisShareRoomImage(path) != 0;
#else
            return false;
#endif
        }

        // Native dimensions are UIKit points; safe inset order is left, bottom, right, top.
        // keyboardBottom is the distance to the docked keyboard's top from the view bottom, or zero when hidden.
        internal static bool TryViewport(out Vector2 size, out Vector4 safeInsets, out float keyboardBottom, out float controlHeight)
        {
            size = default;
            safeInsets = default;
            keyboardBottom = 0;
            controlHeight = 0;
#if UNITY_IOS && !UNITY_EDITOR
            if (OisGetMobileViewport(out var metrics) != 0)
            {
                size = new Vector2(metrics.Width, metrics.Height);
                safeInsets = new Vector4(metrics.Left, metrics.Bottom, metrics.Right, metrics.Top);
                keyboardBottom = metrics.KeyboardBottom;
                controlHeight = metrics.ControlHeight;
                return true;
            }
#endif
            return false;
        }

        // safePixels is in screen coordinates with a top-left origin, and window is the whole
        // Unity render window in pixels. True means native buttons own the submitted slots.
        internal static bool Present(IReadOnlyList<ButtonSpec> specs, Rect safePixels, Vector2 window)
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (specs == null || specs.Count == 0 || window.x <= 0 || window.y <= 0)
            {
                Clear();
                return false;
            }

            if (SameLayout(specs, safePixels, window) && OisNativeOverlayReady() != 0)
                return true;

            var snapshot = new ButtonPacket { buttons = new ButtonData[specs.Count] };
            for (var i = 0; i < specs.Count; i++)
            {
                var item = specs[i];
                snapshot.buttons[i] = new ButtonData
                {
                    id = item.Id,
                    title = item.Title ?? "",
                    symbol = item.Symbol ?? "",
                    enabled = item.Enabled,
                    selected = item.Selected,
                    primary = item.Primary,
                    iconOnly = item.IconOnly,
                    joystick = item.Joystick,
                    menu = item.Menu,
                    x = item.Rect.x,
                    y = item.Rect.y,
                    width = item.Rect.width,
                    height = item.Rect.height
                };
            }

            var json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(snapshot));
            if (OisPresentMobileButtons(json, json.Length, safePixels.x, safePixels.y, window.x, window.y) != 0)
            {
                previous.Clear();
                for (var i = 0; i < specs.Count; i++) previous.Add(specs[i]);
                previousSafe = safePixels;
                previousWindow = window;
                return true;
            }

            Clear();
#endif
            return false;
        }

        internal static void Clear()
        {
#if UNITY_IOS && !UNITY_EDITOR
            previous.Clear();
            OisClearMobileButtons();
#endif
        }

        internal static bool TryDequeuePress(out int id)
        {
            id = 0;
#if UNITY_IOS && !UNITY_EDITOR
            return OisDequeueMobilePress(out id) != 0;
#else
            return false;
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        static readonly List<ButtonSpec> previous = new();
        static Rect previousSafe;
        static Vector2 previousWindow;

        static bool SameLayout(IReadOnlyList<ButtonSpec> specs, Rect safePixels, Vector2 window)
        {
            if (previous.Count != specs.Count || !previousSafe.Equals(safePixels) || !previousWindow.Equals(window))
                return false;
            for (var i = 0; i < specs.Count; i++)
            {
                var a = previous[i];
                var b = specs[i];
                if (a.Id != b.Id || a.Title != b.Title || a.Symbol != b.Symbol || a.Enabled != b.Enabled ||
                    a.Selected != b.Selected || a.Primary != b.Primary || a.IconOnly != b.IconOnly ||
                    a.Joystick != b.Joystick || a.Menu != b.Menu || !a.Rect.Equals(b.Rect))
                    return false;
            }

            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeMetrics
        {
            public float Width, Height, Left, Bottom, Right, Top, KeyboardBottom, ControlHeight;
        }

        [Serializable]
        sealed class ButtonPacket
        {
            public ButtonData[] buttons;
        }

        [Serializable]
        struct ButtonData
        {
            public int id;
            public string title, symbol;
            public bool enabled, selected, primary, iconOnly, joystick;
            public MenuCommand[] menu;
            public float x, y, width, height;
        }

        [DllImport("__Internal")]
        static extern int OisGetMobileViewport(out NativeMetrics metrics);

        [DllImport("__Internal")]
        static extern int OisPresentMobileButtons([In] byte[] json, int length, float safeX, float safeY,
            float windowWidth, float windowHeight);

        [DllImport("__Internal")]
        static extern int OisNativeOverlayReady();

        [DllImport("__Internal")]
        static extern void OisClearMobileButtons();

        [DllImport("__Internal")]
        static extern int OisDequeueMobilePress(out int id);

        [DllImport("__Internal")]
        static extern int OisGetJoystick(out float x, out float y);

        [DllImport("__Internal")]
        static extern int OisShareRoomImage([MarshalAs(UnmanagedType.LPUTF8Str)] string imagePath);
#endif
    }
}
