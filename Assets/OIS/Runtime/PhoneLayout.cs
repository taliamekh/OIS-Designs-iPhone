using System;
using UnityEngine;
using UnityEngine.UI;
using Screen = UnityEngine.Device.Screen;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ois.RoomPreview.PlayModeTests")]

namespace Ois.RoomPreview
{
    // Layout is expressed in phone points. Screen, safe area and camera input remain in pixels.
    internal static class PhoneLayout
    {
        internal const float Target = 44;
        internal const float SheetHeader = 56, SheetBottomPadding = 6;

        internal readonly struct Profile
        {
            internal readonly int Width, Height, Top, Bottom, Left, Right;

            internal Profile(int width, int height, int top, int bottom, int left = 0, int right = 0)
            {
                Width = width;
                Height = height;
                Top = top;
                Bottom = bottom;
                Left = left;
                Right = right;
            }

            internal Rect Fit(Rect window)
            {
                float scale = Mathf.Min(window.width / Width, window.height / Height);
                var size = new Vector2(Width, Height) * scale;
                return new Rect(window.center - size * .5f, size);
            }
        }

        internal static Profile? DesktopProfile { get; } = ReadDesktopProfile();
        internal static bool DemoStorage { get; } =
            DesktopProfile.HasValue || Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "-ois-demo");

        static Profile? ReadDesktopProfile()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (arg == "-ois-phone-preview") return new Profile(390, 844, 47, 34);
                if (arg == "-ois-phone-preview=se") return new Profile(375, 667, 0, 0);
                if (arg == "-ois-phone-preview=mini") return new Profile(375, 812, 50, 34);
                if (arg == "-ois-phone-preview=island") return new Profile(393, 852, 59, 34);
                if (arg == "-ois-phone-preview=max") return new Profile(428, 926, 47, 34);
                if (arg == "-ois-phone-preview=landscape") return new Profile(844, 390, 0, 21, 47, 47);
                if (arg == "-ois-phone-preview=ipad") return new Profile(820, 1180, 24, 20);
                if (arg == "-ois-phone-preview=ipad-wide") return new Profile(1180, 820, 24, 20);
                if (arg == "-ois-phone-preview=tab") return new Profile(1280, 800, 24, 24);
                if (arg == "-ois-phone-preview=tab-portrait") return new Profile(800, 1280, 24, 24);
                if (arg == "-ois-phone-preview=split") return new Profile(507, 820, 24, 20);
                if (arg == "-ois-phone-preview=320") return new Profile(320, 568, 0, 0);
            }
#endif
            return null;
        }

        internal static (Rect window, Rect frame, Rect safe, float scale) Measure(Profile? desktopProfile) =>
            Measure(desktopProfile, out _, out _);

        internal static (Rect window, Rect frame, Rect safe, float scale) Measure(Profile? desktopProfile,
            out float keyboardBottom, out float controlHeight)
        {
            keyboardBottom = 0;
            controlHeight = Target;
            var window = new Rect(0, 0, Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            if (desktopProfile is Profile phone)
            {
                var frame = phone.Fit(window);
                float scale = frame.width / phone.Width;
                var safe = Rect.MinMaxRect(frame.xMin + phone.Left * scale, frame.yMin + phone.Bottom * scale,
                    frame.xMax - phone.Right * scale, frame.yMax - phone.Top * scale);
                return (window, frame, safe, scale);
            }

            var area = ClipOrFull(Screen.safeArea, window);
            var platform = UnityEngine.Device.Application.platform;
            if (platform == RuntimePlatform.IPhonePlayer)
            {
                if (MobileNative.TryViewport(out Vector2 points, out Vector4 insets, out float keyboard, out float target) &&
                    TryAppleFrame(window, points, insets, out var nativeSafe, out float nativeScale))
                {
                    keyboardBottom = keyboard * nativeScale;
                    controlHeight = Mathf.Clamp(target, Target, 64);
                    return (window, window, nativeSafe, nativeScale);
                }

                // Device Simulator has no UIKit. Determine its documented point scale in either orientation.
                float shorter = Mathf.Min(window.width, window.height);
                float longer = Mathf.Max(window.width, window.height);
                float scale = shorter == 1080 && longer >= 2338 && longer <= 2340 ? 1080f / 375
                    : Screen.dpi >= 400 ? 3 : Screen.dpi >= 195 ? 2 : Screen.dpi > 0 ? 1 : shorter >= 1000 ? 3 : 2;
                return (window, window, area, scale);
            }
            if (platform == RuntimePlatform.Android)
            {
                var (density, fontScale) = AndroidLayout();
                controlHeight = Mathf.Clamp(Target * fontScale, Target, 62);
                return (window, window, area, density);
            }

            // Free Windows windows and Game View can be wider or shorter than a phone.
            float desktopScale = Mathf.Max(.5f, Mathf.Min(window.width / 390, window.height / 568));
            return (window, window, area, desktopScale);
        }

        // A layout pass can observe the previous UIKit frame while the drawable is rotating.
        // Until the aspect ratios agree, use Unity's safe rectangle for this frame.
        internal static bool TryAppleFrame(Rect window, Vector2 points, Vector4 insets, out Rect safe, out float scale)
        {
            safe = window;
            scale = 1;
            if (points.x <= 0 || points.y <= 0) return false;
            float sx = window.width / points.x, sy = window.height / points.y;
            if (Mathf.Abs(sx - sy) / Mathf.Max(sx, sy) > .015f) return false;
            scale = Mathf.Min(sx, sy);
            safe = ClipOrFull(Rect.MinMaxRect(insets.x * sx, insets.y * sy,
                window.width - insets.z * sx, window.height - insets.w * sy), window);
            return true;
        }

        static Rect ClipOrFull(Rect area, Rect window)
        {
            var clipped = Rect.MinMaxRect(Mathf.Max(window.xMin, area.xMin), Mathf.Max(window.yMin, area.yMin),
                Mathf.Min(window.xMax, area.xMax), Mathf.Min(window.yMax, area.yMax));
            return clipped.width > 0 && clipped.height > 0 ? clipped : window;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        static float refreshDeviceConfig;
        static (float density, float fontScale) androidConfig;
#endif
        static (float density, float fontScale) AndroidLayout()
        {
            var fallback = (Screen.dpi > 0 ? Mathf.Clamp(Screen.dpi / 160, .75f, 4) : 1, 1f);
#if UNITY_ANDROID && !UNITY_EDITOR
            float now = Time.realtimeSinceStartup;
            if (refreshDeviceConfig > now) return androidConfig;
            refreshDeviceConfig = now + 1.0f;
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var resources = activity.Call<AndroidJavaObject>("getResources");
                using var metrics = resources.Call<AndroidJavaObject>("getDisplayMetrics");
                using var config = resources.Call<AndroidJavaObject>("getConfiguration");
                var density = metrics.Get<float>("density");
                androidConfig = density > 0 ? (density, config.Get<float>("fontScale")) : fallback;
            }
            catch (AndroidJavaException) { androidConfig = fallback; }
            return androidConfig;
#else
            return fallback;
#endif
        }

        internal static Rect AboveKeyboard(Rect safe, float keyboardTop)
        {
            safe.yMin = Mathf.Clamp(keyboardTop, safe.yMin, safe.yMax - 1);
            return safe;
        }

        internal static float SheetHeight(float preferred, float available, bool typing)
        {
            float minimum = SheetHeader + SheetBottomPadding + Target;
            float preview = Mathf.Clamp(available - minimum, 0, typing ? 72 : 160);
            return Mathf.Min(preferred, Mathf.Max(0, available - preview));
        }

        internal static void Anchor(RectTransform rect, Rect pixels, Rect window)
        {
            rect.anchorMin = new(pixels.xMin / window.width, pixels.yMin / window.height);
            rect.anchorMax = new(pixels.xMax / window.width, pixels.yMax / window.height);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        internal static ScrollRect Scroll(RectTransform viewport, float contentHeight)
        {
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = RoomOverlay.Child("Content", viewport);
            content.pivot = new(.5f, 1);
            RoomOverlay.Place(content, Vector2.up, Vector2.one, new(0, -contentHeight), Vector2.zero);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            return scroll;
        }

        internal static void Reveal(ScrollRect scroll, RectTransform field)
        {
            if (!scroll || !field.IsChildOf(scroll.content)) return;
            var view = scroll.viewport;
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(view, field);
            scroll.StopMovement();
            float vertical = scroll.content.rect.height - view.rect.height;
            if (scroll.vertical && vertical > 0)
            {
                float shift = bounds.min.y < view.rect.yMin + 4 ? view.rect.yMin + 4 - bounds.min.y :
                    Mathf.Min(0, view.rect.yMax - 4 - bounds.max.y);
                float position = float.IsFinite(scroll.verticalNormalizedPosition) ? scroll.verticalNormalizedPosition : 1;
                scroll.verticalNormalizedPosition = Mathf.Clamp01(position - shift / vertical);
            }
            float horizontal = scroll.content.rect.width - view.rect.width;
            if (scroll.horizontal && horizontal > 0)
            {
                float shift = bounds.min.x < view.rect.xMin + 4 ? view.rect.xMin + 4 - bounds.min.x :
                    Mathf.Min(0, view.rect.xMax - 4 - bounds.max.x);
                float position = float.IsFinite(scroll.horizontalNormalizedPosition) ? scroll.horizontalNormalizedPosition : 0;
                scroll.horizontalNormalizedPosition = Mathf.Clamp01(position - shift / horizontal);
            }
        }
    }
}
