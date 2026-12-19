using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Kind = Ois.RoomPreview.MeasuredIcon.Kind;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        const float FloatMargin = 14, JoystickDiameter = 72, JoystickLabelHeight = 23;
        const float WideWidth = 640;
        static int nextCommand;
        RectTransform floatChrome;
        RectTransform overflow, motionLabel;
        RoomJoystick joystick;
        bool overflowOpen;
        float chromeHeight = PhoneLayout.Target;
        bool nativeShown;
        readonly List<ChromeControl> chromeControls = new();
#if UNITY_IOS && !UNITY_EDITOR
        readonly List<MobileNative.ButtonSpec> nativeSpecs = new();
        MobileNative.MenuCommand[] nativeMenu;
        bool nativeSaveEnabled;
#endif

        enum Corner { Back, More, View, Joystick, Build, Dimension, Add, Save, Share, Settings, ViewOnly, Surfaces, Undo, Redo }

        public bool ViewOnly { get; private set; }
        int OverflowRows => ViewOnly ? 4 : 5;

        void ToggleViewOnly()
        {
            preview.GetComponent<RoomInput>()?.CancelForModeChange();
            preview.ClearSelection();
            showFurnitureFinishes = false;
            walkReturnPage = Page.Editor;
            ViewOnly = !ViewOnly;
            Show(Page.Editor);
        }

        sealed class ChromeControl
        {
            internal int Id;
            internal Corner Position;
            internal string Title, Symbol;
            internal bool IconOnly;
            internal CanvasGroup Fallback;
            internal Button Button;
            internal Rect Frame;
        }

        internal float SceneScale => scale;
        internal Rect FramingStage => stage;
        internal Rect RenderFrame => frame;
        // UIKit owns the native stick touch, so Unity receives only the look finger.
        internal bool NativeWalkStickHeld => nativeShown && WalkCameraActive && MobileNative.JoystickHeld();
        internal bool WalkCameraActive => page == Page.Editor && preview.View == RoomView.Walk && joystick &&
            joystick.isActiveAndEnabled && !EditorModalOpen;

        static bool Floating(Page active) => active is Page.Editor or Page.Add or Page.Context or Page.Furnish
            or Page.Levels or Page.FurniturePlacement or Page.FurnitureSize or Page.FurniturePosition or Page.Surfaces or Page.Flooring or Page.WallSurface or Page.CeilingSurface or Page.TrimSurface or Page.Build;

        bool InEditor => Floating(page) || HasPlanTool || (project.IsOpen && page is not (Page.Projects or Page.NewProject or Page.PlanImport));

        bool CompactTyping => keyboardTop > 0 && safePixels.height / scale < 310;

        void DrawFloatingChrome()
        {
            floatChrome = Place(layout, "Floating editor controls", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            FloatingControl(Corner.Back, page == Page.Levels ? "All projects" : "All rooms", "chevron.left",
                () => { if (page == Page.Levels) CloseRoom(); else Show(Page.Levels); }, Kind.BackChevron, showTitle: true);
            FloatingControl(Corner.More, "More", "ellipsis", ToggleOverflow, Kind.More);
            overflow = Place(floatChrome, "More menu", Vector2.one, Vector2.one, Vector2.zero, Vector2.zero);
            PanelSurface(overflow);
            save = FloatingControl(Corner.Save, "Save", "square.and.arrow.down",
                () => { CloseOverflow(); project.Save(); }, Kind.Save, showTitle: true);
            FloatingControl(Corner.Share, "Share", "square.and.arrow.up",
                () => { CloseOverflow(); ShareRoomImage(); }, Kind.Share, showTitle: true);
            FloatingControl(Corner.Settings, "Settings", "gearshape",
                () => { CloseOverflow(); OpenSettings(); }, Kind.Settings, showTitle: true);
            var viewing = FloatingControl(Corner.ViewOnly, "View only", "eye",
                ToggleViewOnly, showTitle: true);
            var state = Label(viewing.transform, ViewOnly ? "On" : "Off", 0, chromeHeight, 13, Ink, center: true);
            RoomOverlay.Place(state.rectTransform, Vector2.right, Vector2.one, new(-46, 0), new(-8, 0));
            if (!ViewOnly)
                FloatingControl(Corner.Surfaces, "Surfaces", "paintbrush",
                    () => { CloseOverflow(); Show(Page.Surfaces); }, Kind.Roller, showTitle: true);

            var next = preview.View == RoomView.Plan ? RoomView.Orbit : RoomView.Plan;
            FloatingControl(Corner.View, next == RoomView.Plan ? "2D" : "3D", null,
                () => SwitchEditorView(next, closeView: page == Page.Editor));
            if (page == Page.Editor)
            {
                if (preview.View == RoomView.Plan)
                {
                    if (!ViewOnly)
                        FloatingControl(Corner.Build, "Build", null, () => Show(Page.Build), showTitle: true)
                            .interactable = project.Editable;
                    if (project.Editable && project.Draft == null)
                        FloatingControl(Corner.Dimension, "Edit dimension", null, EditPlanDimension, showTitle: true);
                }
                else if (preview.View != RoomView.House)
                {
                    var ball = FloatingControl(Corner.Joystick, "Camera ball", null,
                        () => { if (!joystick.SuppressesClick) SwitchMotion(); });
                    ball.interactable = project.Draft == null;
                    var surface = (RectTransform)ball.transform;
                    surface.Find("Caption").gameObject.SetActive(false);
                    var knob = Place(surface, "Joystick thumb", Vector2.one * .5f, Vector2.one * .5f,
                        new(-16, -16), new(16, 16));
                    var lens = Fill(knob, Ink, round: true);
                    lens.sprite = floatingPill;
                    joystick = ball.gameObject.AddComponent<RoomJoystick>();
                    joystick.Configure(surface, knob);
                    motionLabel = Place(floatChrome, "Movement mode", Vector2.up, Vector2.up, Vector2.zero, Vector2.zero);
                    string mode = preview.View == RoomView.Walk ? "Walk" : "Free";
                    Fill(motionLabel, Surface, round: true).sprite = floatingPill;
                    Label(motionLabel, mode, 0, JoystickLabelHeight, 13, Ink, center: true);
                }
            }
            if (page == Page.Editor && !ViewOnly)
            {
                FloatingControl(Corner.Add, "Add", "plus", () => Show(Page.Furnish), Kind.Add, showTitle: true)
                    .interactable = project.Editable;
                undo = FloatingControl(Corner.Undo, "Undo", "arrow.uturn.backward", () => RunHistory(false), Kind.Undo);
                redo = FloatingControl(Corner.Redo, "Redo", "arrow.uturn.forward", () => RunHistory(true), Kind.Redo);
                var disabledHistoryInk = new Color(Ink.r, Ink.g, Ink.b, .38f);
                CrispHistoryControl.Attach(undo, false, Ink, disabledHistoryInk);
                CrispHistoryControl.Attach(redo, true, Ink, disabledHistoryInk);
            }
            CloseOverflow();
        }

        Button FloatingControl(Corner position, string title, string symbol, Action action, Kind? icon = null,
            bool showTitle = false)
        {
            // The transparent wrapper lets the native renderer take over without losing the shared command.
            bool menuItem = IsOverflowPosition(position);
            var host = Place(menuItem ? overflow : floatChrome, title + " slot",
                Vector2.up, Vector2.up, Vector2.zero, Vector2.zero);
            if (menuItem && position != Corner.Save)
                Fill(Top(host, "Menu divider", 0, 1, 11), Line);
            var fallback = host.gameObject.AddComponent<CanvasGroup>();
            var elevation = Fill(Place(host, "Shadow", Vector2.zero, Vector2.one, new(0, -2), new(0, -2)),
                new Color(.13f, .16f, .18f, .12f), round: true);
            elevation.sprite = floatingPill;
            var hit = Place(host, title, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var button = Control(hit, action);
            var outline = (Image)button.targetGraphic;
            outline.sprite = floatingPill;
            outline.color = menuItem ? Color.clear : position == Corner.Add ? Solid : Line;
            var fill = hit.Find("Fill").GetComponent<Image>();
            fill.sprite = floatingPill;
            fill.color = menuItem ? Color.clear : position == Corner.Add ? Solid : MeasuredUiTheme.FloatingFill;
            elevation.enabled = !menuItem;
            if (icon.HasValue && !showTitle)
                Icon(hit, icon.Value, Ink, 19);
            else
            {
                var text = Span(hit, "Caption", 1, 1);
                if (position == Corner.ViewOnly)
                    RoomOverlay.Place(text, Vector2.zero, Vector2.one, new(42, 0), new(-42, 0));
                else if (icon.HasValue)
                {
                    var mark = Place(hit, "Symbol", Vector2.zero, Vector2.up, new(10, 0), new(30, 0));
                    Icon(mark, icon.Value, position == Corner.Add ? OnSolid : Ink, 16);
                    RoomOverlay.Place(text, Vector2.zero, Vector2.one, new(menuItem ? 42 : 29, 0), new(menuItem ? -42 : -8, 0));
                }
                var label = text.gameObject.AddComponent<TextMeshProUGUI>();
                label.font = font;
                label.text = title;
                label.fontSize = 14;
                label.color = position == Corner.Add ? OnSolid : Ink;
                label.alignment = TextAlignmentOptions.Center;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.raycastTarget = false;
                label.enableAutoSizing = true;
                label.fontSizeMin = 12;
                label.fontSizeMax = 16;
            }
            chromeControls.Add(new ChromeControl { Position = position, Id = ++nextCommand, Title = title,
                Symbol = symbol, IconOnly = icon.HasValue && !showTitle,
                Fallback = fallback, Button = button });
            return button;
        }

        void ToggleOverflow()
        {
            overflowOpen = !overflowOpen;
            if (overflowOpen)
            {
                ClearSurfaceContext();
                // Position and other sheets use the right side in landscape.
                floatChrome.SetAsLastSibling();
                overflow.SetAsLastSibling();
            }
            overflow.gameObject.SetActive(overflowOpen);
        }

        void CloseOverflow()
        {
            overflowOpen = false;
            if (overflow) overflow.gameObject.SetActive(false);
        }

        void SwitchEditorView(RoomView next, bool closeView = true)
        {
            SetView(next);
            if (closeView && preview.View == next) preview.ResetEditingCamera();
        }

        void SwitchMotion()
        {
            var next = preview.View == RoomView.Walk ? walkReturn : RoomView.Walk;
            SetView(next);
        }

        void UpdateMotion()
        {
            if (NumericKeypadOpen || MaterialPickerOpen || FurnitureMoreOpen || !joystick || !joystick.isActiveAndEnabled) return;
            Vector2 direction = nativeShown ? MobileNative.JoystickDirection() : joystick.Direction;
            if (direction == Vector2.zero) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            if (preview.View == RoomView.Walk) preview.MoveWalk(direction, dt * 1.65f);
            else preview.Navigate(direction * (dt * 210), preview.View == RoomView.Plan);
        }

        void PositionFloatingChrome(float width, float height, float sheetClearance)
        {
            if (!floatChrome) return;
            float m = FloatMargin, h = chromeHeight;
            float menuWidth = Mathf.Min(192, width - m * 2), menuY = m + h + 4;
            float bottom = height - m;
            float stickBottom = bottom - JoystickLabelHeight;
            float rowHeight = Mathf.Clamp((height - menuY - 8 - m) / OverflowRows, PhoneLayout.Target, h);
            Rect menuRect = new(width - m - menuWidth, menuY, menuWidth, OverflowRows * rowHeight + 8);
            ApplyFrame(overflow, menuRect);
            if (motionLabel)
            {
                motionLabel.gameObject.SetActive(!showFurnitureFinishes);
                ApplyFrame(motionLabel, new Rect((width - 58) * .5f, stickBottom + 3, 58, JoystickLabelHeight));
            }
            foreach (var entry in chromeControls)
            {
                Rect r = entry.Position switch
                {
                    Corner.Back => new Rect(m, m, Mathf.Max(115, 2.2f * h), h),
                    Corner.More => new Rect(width - m - h, m, h, h),
                    Corner.View => new Rect(m, Mathf.Min(bottom, height - sheetClearance - 4) - h, h, h),
                    Corner.Joystick => new Rect((width - JoystickDiameter) / 2, stickBottom - JoystickDiameter, JoystickDiameter, JoystickDiameter),
                    Corner.Build => new Rect((width - 84) / 2, bottom - h, 84, h),
                    Corner.Dimension => new Rect((width - 140) / 2, bottom - 2 * h - 6, 140, h),
                    Corner.Add => new Rect(width - m - 84, bottom - h, 84, h),
                    Corner.Undo => new Rect(m, m + h + 8, h, h),
                    Corner.Redo => new Rect(m + h + 6, m + h + 8, h, h),
                    Corner.Save => new Rect(4, 4, menuWidth - 8, rowHeight),
                    Corner.Share => new Rect(4, 4 + rowHeight, menuWidth - 8, rowHeight),
                    Corner.ViewOnly => new Rect(4, 4 + 3 * rowHeight, menuWidth - 8, rowHeight),
                    Corner.Surfaces => new Rect(4, 4 + 4 * rowHeight, menuWidth - 8, rowHeight),
                    _ => new Rect(4, 4 + 2 * rowHeight, menuWidth - 8, rowHeight)
                };
                var host = (RectTransform)entry.Fallback.transform;
                bool menuItem = IsOverflowItem(entry);
                entry.Frame = menuItem ? new Rect(menuRect.position + r.position, r.size) : r;
                if (entry.Position is Corner.Joystick or Corner.Add or Corner.View or Corner.Build or Corner.Dimension)
                    host.gameObject.SetActive(!showFurnitureFinishes);
                ApplyFrame(host, r);
            }
            floatChrome.gameObject.SetActive(!CompactTyping && height >= h + JoystickDiameter + JoystickLabelHeight + 2 * m);
        }

        static void ApplyFrame(RectTransform rect, Rect r) => RoomOverlay.Place(rect, Vector2.up, Vector2.up,
            new(r.xMin, -r.yMax), new(r.xMax, -r.yMin));

        void UpdateFloatingViewport()
        {
            float width = safePixels.width / scale, height = safePixels.height / scale;
            float top = !floatChrome.gameObject.activeSelf ? FloatMargin :
                FloatMargin + chromeHeight + 6;
            float bottomChrome = FloatMargin + JoystickDiameter + JoystickLabelHeight;
            if (preview.View == RoomView.Plan && project.Editable)
                bottomChrome = Mathf.Max(bottomChrome, FloatMargin + 2 * chromeHeight + 6);
            float right = width, bottom = page == Page.Editor && !showFurnitureFinishes ? bottomChrome : FloatMargin;
            float sheetClearance = 0;
            if (lower)
            {
                float m = FloatMargin;
                bool selectionBar = page == Page.Editor && !showFurnitureFinishes;
                bool side = !selectionBar && width >= WideWidth && keyboardTop <= 0;
                float hostWidth = side ? Mathf.Clamp(width * .42f, 285, 420) : Mathf.Min(width - 2 * m, 480);
                float available = Mathf.Max(1, height - top - m);
                float sheetHeight = Mathf.Min(sheetPreferred, available);
                if (page == Page.Flooring && !side)
                    sheetHeight = Mathf.Min(sheetHeight, CompactSurfaceSheetLayout.Height(height, m));
                float y = m;
                if (selectionBar)
                {
                    hostWidth = Mathf.Min(width - 2 * m, 360);
                    float reserve = bottomChrome;
                    y += reserve;
                    sheetHeight = Mathf.Min(sheetHeight, Mathf.Max(1, available - reserve));
                    // The selection bar is parked clear of Add.
                    bottom = Mathf.Max(bottom, y + sheetHeight);
                }
                else if (side)
                {
                    sheetHeight = Mathf.Min(available, page == Page.Furnish && expanded ? available : sheetPreferred);
                    right = width - hostWidth - 2 * m;
                }
                else
                {
                    float reserve = keyboardTop > 0 ? 0 : Mathf.Min(available * .24f, 122);
                    // Keep at least one catalogue result possible on short displays.
                    if (page == Page.Furnish && !expanded)
                        reserve = Mathf.Min(reserve, Mathf.Max(0, available - 214));
                    sheetHeight = Mathf.Min(sheetHeight, available - reserve);
                    bottom = y + sheetHeight + 4;
                    sheetClearance = bottom;
                }
                hostWidth = Mathf.Max(1, hostWidth);
                float x = side ? width - m - hostWidth : selectionBar ? m : (width - hostWidth) * .5f;
                RoomOverlay.Place(lower, Vector2.zero, Vector2.zero, new(x, y), new(x + hostWidth, y + sheetHeight));
            }
            PositionFloatingChrome(width, height, sheetClearance);
            float yMax = Mathf.Clamp(height - top, 1, height);
            bottom = Mathf.Min(bottom, yMax - 1);
            stage = Rect.MinMaxRect(safePixels.xMin, safePixels.yMin + bottom * scale,
                safePixels.xMin + Mathf.Max(1, right) * scale, safePixels.yMin + yMax * scale);
        }

        void ClearNativeChrome()
        {
            if (nativeShown) MobileNative.Clear();
            nativeShown = false;
            chromeControls.Clear();
#if UNITY_IOS && !UNITY_EDITOR
            nativeMenu = null;
#endif
            CloseOverflow();
            floatChrome = overflow = motionLabel = null;
            joystick = null;
        }

        void PanelSurface(RectTransform rect)
        {
            var surface = Fill(rect, MeasuredUiTheme.SheetFill, raycast: true, round: true);
            surface.sprite = floatingPill;
        }

        void SyncNativeChrome()
        {
            if (NumericKeypadOpen || MaterialPickerOpen || FurnitureMoreOpen || sharingImage || !floatChrome || !floatChrome.gameObject.activeSelf)
            {
                if (nativeShown) MobileNative.Clear();
                nativeShown = false;
                return;
            }
#if UNITY_IOS && !UNITY_EDITOR
            bool canSave = save && save.interactable;
            if (nativeMenu == null || nativeSaveEnabled != canSave)
            {
                nativeSaveEnabled = canSave;
                nativeMenu = chromeControls.FindAll(IsOverflowItem).ConvertAll(control => new MobileNative.MenuCommand
                {
                    id = control.Id, title = control.Title, symbol = control.Symbol,
                    selected = control.Position == Corner.ViewOnly && ViewOnly,
                    enabled = control.Position != Corner.Save || canSave
                }).ToArray();
            }
            nativeSpecs.Clear();
            foreach (var control in chromeControls)
            {
                if (IsOverflowItem(control) || !control.Button.gameObject.activeInHierarchy) continue;
                var r = control.Frame;
                nativeSpecs.Add(new MobileNative.ButtonSpec(control.Id, control.Title, control.Symbol ?? "",
                    control.Button.IsInteractable(), false, control.Position == Corner.Add,
                    new Rect(r.x * scale, r.y * scale, r.width * scale, r.height * scale), control.IconOnly,
                    control.Position == Corner.Joystick, control.Position == Corner.More ? nativeMenu : null));
            }
            var topLeftSafe = new Rect(safePixels.x, window.height - safePixels.yMax, safePixels.width, safePixels.height);
            nativeShown = MobileNative.Present(nativeSpecs, topLeftSafe, window.size);
            if (nativeShown && overflowOpen) CloseOverflow();
            foreach (var control in chromeControls)
            {
                control.Fallback.alpha = nativeShown ? 0 : 1;
                control.Fallback.blocksRaycasts = !nativeShown;
            }
            while (MobileNative.TryDequeuePress(out int id))
            {
                var control = chromeControls.Find(item => item.Id == id);
                if (control != null && (IsOverflowItem(control) || control.Button.IsActive()) && control.Button.IsInteractable())
                {
                    preview.GetComponent<RoomInput>()?.CancelForNativeControl();
                    control.Button.onClick.Invoke();
                }
            }
#endif
        }

        static bool IsOverflowPosition(Corner position) =>
            position is Corner.Save or Corner.Share or Corner.Settings or Corner.ViewOnly or Corner.Surfaces;
        static bool IsOverflowItem(ChromeControl control) => IsOverflowPosition(control.Position);

        void DrawAddOptions(RectTransform body)
        {
            Entry(body, "Furniture", 3, 76, Kind.Bench,
                () => Show(Page.Furnish), "Furnish");
            Entry(body, "Surfaces", 89, 76, Kind.Roller,
                () => Show(Page.Surfaces));
            Entry(body, "Build", 175, 76, Kind.Layout,
                () => Show(Page.Build));
        }
    }
}
