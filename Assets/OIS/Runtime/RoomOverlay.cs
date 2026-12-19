using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Screen = UnityEngine.Device.Screen;

namespace Ois.RoomPreview
{
    public sealed class RoomOverlay : MonoBehaviour
    {
        [SerializeField] RoomPreview preview;
        [SerializeField] TMP_FontAsset font;

        static readonly Color Ink = new Color32(34, 46, 55, 255);
        static readonly Color Muted = new Color32(86, 100, 104, 255);
        static readonly Color Paper = new Color32(251, 250, 246, 255);
        static readonly Color Soft = new Color32(232, 234, 227, 255);
        static readonly Color Accent = new Color32(39, 75, 65, 255);
        readonly Button[] views = new Button[3];
        RectTransform safe;
        TextMeshProUGUI selection;
        Button rotate, forward, back;
        Rect lastSafe;
        Vector2Int lastScreen;
        RoomView lastView;
        bool lastSelection;

        public void Configure(RoomPreview room, TMP_FontAsset typeface)
        {
            preview = room;
            font = typeface;
        }

        void Awake()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(390, 844);
            scaler.matchWidthOrHeight = .25f;
            gameObject.AddComponent<GraphicRaycaster>();
            safe = Child("Safe area", canvas.transform);

            var header = Panel("Header", safe, new(0, 1), new(1, 1), new(12, -122), new(-12, -10));
            Label("Brand", header, "ois designs", 23, Ink, TextAlignmentOptions.MidlineLeft,
                new(0, 1), new(1, 1), new(14, -34), new(-14, -5)).fontStyle = FontStyles.Bold;
            Label("Room title", header, "Room preview", 14, Muted, TextAlignmentOptions.MidlineLeft,
                new(0, 1), new(1, 1), new(14, -53), new(-14, -33));
            views[0] = ActionButton("2D", header, 0f, 1f / 3f, () => preview.SetView(RoomView.Plan));
            views[1] = ActionButton("3D", header, 1f / 3f, 2f / 3f, () => preview.SetView(RoomView.Orbit));
            views[2] = ActionButton("Walk", header, 2f / 3f, 1f, () => preview.SetView(RoomView.Walk));

            var footer = Panel("Room controls", safe, Vector2.zero, Vector2.right, new(12, 10), new(-12, 125));
            Label("Room dimensions", footer, "4.00 × 3.00 m  ·  2.60 m high", 17, Ink, TextAlignmentOptions.MidlineLeft,
                new(0, 1), new(1, 1), new(14, -33), new(-14, -6)).fontStyle = FontStyles.Bold;
            selection = Label("Selection", footer, "", 14, Muted, TextAlignmentOptions.MidlineLeft,
                new(0, 1), new(1, 1), new(14, -55), new(-14, -33));
            ActionButton("Fit", footer, 0f, 1f / 3f, preview.ResetView);
            rotate = ActionButton("Rotate", footer, 1f / 3f, 1f, preview.RotateBench);
            back = ActionButton("Back", footer, 1f / 3f, 2f / 3f, () => preview.Step(-1));
            forward = ActionButton("Forward", footer, 2f / 3f, 1f, () => preview.Step(1));
            UpdateSafeArea();
            UpdateControls();
        }

        void LateUpdate()
        {
            UpdateSafeArea();
            if (preview.View != lastView || preview.BenchSelected != lastSelection)
                UpdateControls();
        }

        void UpdateSafeArea()
        {
            var screen = new Vector2Int(Screen.width, Screen.height);
            var area = Screen.safeArea;
            if (screen.x <= 0 || screen.y <= 0 || (screen == lastScreen && area == lastSafe)) return;
            safe.anchorMin = new Vector2(area.xMin / screen.x, area.yMin / screen.y);
            safe.anchorMax = new Vector2(area.xMax / screen.x, area.yMax / screen.y);
            safe.offsetMin = safe.offsetMax = Vector2.zero;
            lastScreen = screen;
            lastSafe = area;
        }

        void UpdateControls()
        {
            lastView = preview.View;
            lastSelection = preview.BenchSelected;
            for (int i = 0; i < views.Length; i++)
            {
                bool current = i == (int)lastView;
                views[i].image.color = current ? Accent : Soft;
                views[i].GetComponentInChildren<TextMeshProUGUI>().color = current ? Color.white : Ink;
            }
            bool walking = lastView == RoomView.Walk;
            forward.gameObject.SetActive(walking);
            back.gameObject.SetActive(walking);
            rotate.gameObject.SetActive(!walking);
            rotate.interactable = lastSelection;
            selection.text = walking ? "Drag to look around" :
                lastSelection ? "Bench selected · drag to move" :
                lastView == RoomView.Plan ? "Drag to pan · tap the bench to select" :
                "Drag to orbit · tap the bench to select";
        }

        Button ActionButton(string title, RectTransform parent, float left, float right, Action press)
        {
            var area = Child(title, parent);
            Place(area, new(left, 0), new(right, 0), new(left == 0 ? 12 : 4, 8), new(right == 1 ? -12 : -4, 52));
            var image = area.gameObject.AddComponent<Image>();
            image.color = Soft;
            var button = area.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => press());
            Label(title + " label", area, title, 16, Ink, TextAlignmentOptions.Center,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).fontStyle = FontStyles.Bold;
            return button;
        }

        static RectTransform Panel(string name, RectTransform parent, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper)
        {
            var rect = Child(name, parent);
            Place(rect, min, max, lower, upper);
            rect.gameObject.AddComponent<Image>().color = Paper;
            return rect;
        }

        TextMeshProUGUI Label(string name, RectTransform parent, string value, float size, Color color,
            TextAlignmentOptions alignment, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper)
        {
            var rect = Child(name, parent);
            Place(rect, min, max, lower, upper);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.text = value;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            return label;
        }

        internal static RectTransform Child(string name, Transform parent)
        {
            var child = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            child.SetParent(parent, false);
            return child;
        }

        internal static void Place(RectTransform rect, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper)
        {
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = lower;
            rect.offsetMax = upper;
        }
    }
}
