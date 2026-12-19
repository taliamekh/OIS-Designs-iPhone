using System;
using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Kind = Ois.RoomPreview.MeasuredIcon.Kind;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay : MonoBehaviour
    {
        const float HeaderHeight = 66;
        internal static string UnitKey => PhoneLayout.DemoStorage ? "Ois.Demo.MeasurementUnit" : "Ois.MeasurementUnit";
        [SerializeField] MeasuredProject project;
        [SerializeField] RoomPreview preview;
        [SerializeField] TMP_FontAsset font;

        enum Page { Projects, NewProject, RoomType, Shape, Preset, EditDimension, Draw, PlaceRoom, MoveRoom, Editor, Dimensions, Settings, Context,
            Add, Build, WallEdit, OpeningChoices, OpeningPlacement, Furnish, FurniturePlacement, FurnitureSize, FurniturePosition, Surfaces, Flooring, WallSurface, TrimSurface, Close, Levels, LevelDetails, PlanImport, CeilingSurface, Scan }
        Page page, settingsFrom, walkReturnPage = Page.Editor;
        float projectsOffsetBeforeSettings;
        MeasurementUnit unit;
        bool expanded;
        RoomView walkReturn = RoomView.Orbit;

        Canvas canvas;
        RectTransform safe, layout, lower, editorModal, editorScrim;
        ScrollRect scroll;
        Image safeTop, safeBottom, leftGutter, rightGutter;
        TMP_InputField focused;
        Rect frame, safePixels, stage;
        Rect window;
        float scale, keyboardTop, sheetPreferred, editorModalHeight;
        MeasuredPlanGuides planGuides;
        TMP_InputField[] inputs;
        Button undo, redo, save;
        TextMeshProUGUI status;
        RoomState startingDimensions;
        TMP_InputField roomNameInput;
        bool resizeConnectedLayout;
        float topInset;
        Sprite rounded, roundHandle, floatingPill;

        Color Ink => MeasuredUiTheme.Ink;
        Color Paper => MeasuredUiTheme.Paper;
        Color Surface => MeasuredUiTheme.Surface;
        Color Line => MeasuredUiTheme.Line;
        Color Muted => MeasuredUiTheme.Muted;
        Color Solid => MeasuredUiTheme.Accent;
        Color OnSolid => Rgb(0xffffff);
        Color Warm => MeasuredUiTheme.Warm;
        Color Scene => MeasuredUiTheme.Scene;
        Color Accent => MeasuredUiTheme.Accent;

        internal PhoneLayout.Profile? PreviewProfile { get; set; } = PhoneLayout.DesktopProfile;

        public void Configure(MeasuredProject room, RoomPreview camera, TMP_FontAsset typeface)
        {
            project = room;
            preview = camera;
            font = typeface;
        }

        void Awake()
        {
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            gameObject.AddComponent<GraphicRaycaster>();
            safeTop = Fill(RoomOverlay.Child("Top inset", canvas.transform), Color.white, true);
            safeBottom = Fill(RoomOverlay.Child("Bottom inset", canvas.transform), Color.white, true);
            leftGutter = Fill(RoomOverlay.Child("Left gutter", canvas.transform), Color.white, true);
            rightGutter = Fill(RoomOverlay.Child("Right gutter", canvas.transform), Color.white, true);
            safe = RoomOverlay.Child("Safe area", canvas.transform);
            unit = PlayerPrefs.GetInt(UnitKey) == 1 ? MeasurementUnit.FeetAndInches : MeasurementUnit.Metres;
            ReadFurniturePreferences();
            rounded = CreateRounded(18);
            roundHandle = CreateRounded(12);
            floatingPill = CreateRounded(22);
            // Dimensions still sample the unblurred scene for contrast, without any glass layers.
            GlassBackdrop.ConfigureGuides(canvas, preview.Camera);
            preview.Overlay = this;
            UpdateSafeArea();
            Show(Page.Projects);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            RunPackagedSampleReplay();
            RunScanStartup();
#endif
        }

        void OnEnable()
        {
            project.Changed += Refresh;
            if (page == Page.PlanImport && planImport == null) Show(levelPlacement == null ? Page.Projects : Page.LevelDetails);
        }
        void OnDisable()
        {
            CancelSurfaceEdit(restore:false);
            CloseNumericKeypad();
            CloseMaterialColourSheet();
            CloseFurnitureMore();
            ClearSurfaceContext();
            ClearFurniturePresentation();
            ClearFurniturePosition(restore: false);
            project.Changed -= Refresh;
            if (nativeShown) MobileNative.Clear();
            nativeShown = false;
            ReleaseCatalogueRows();
            ClearFurnitureSize(restore: false); // Scene teardown must not touch already destroyed geometry.
            EndPlanImport(showProjects: false);
            StopScan();
        }

        void OnDestroy()
        {
            DestroySprite(rounded);
            DestroySprite(roundHandle);
            DestroySprite(floatingPill);
            ReleaseTrimPhoto();
            ReleasePlanReference();

            static void DestroySprite(Sprite sprite)
            {
                if (!sprite) return;
                Destroy(sprite.texture);
                Destroy(sprite);
            }
        }

        void LateUpdate()
        {
            var selected = EventSystem.current?.currentSelectedGameObject;
            var field = selected ? selected.GetComponent<TMP_InputField>() : null;
            if (field && !field.isFocused) field = null;
            bool resized = UpdateSafeArea();
            if (resized && joystick) joystick.Cancel();
            if (page == Page.Editor && dragStart == null && SelectionChanged) Refresh();
            UpdateViewport();
            UpdateMotion();
            UpdateCatalogueRows();
            RefreshPlacement();
            RefreshFurnitureSize();
            RefreshFurniturePosition();
            UpdateSurfaceContext();
            if ((resized || field != focused) && field)
            {
                Canvas.ForceUpdateCanvases();
                PhoneLayout.Reveal(scroll, field.GetComponent<RectTransform>());
            }
            focused = field;
            SyncNativeChrome();
            RefreshPlanImportProgress();
            RefreshScan();
        }

        bool UpdateSafeArea()
        {
            var next = PhoneLayout.Measure(PreviewProfile, out float nativeKeyboard, out float targetHeight);
            float keyboard = Mathf.Max(nativeKeyboard, TouchScreenKeyboard.visible ? TouchScreenKeyboard.area.height : 0);
            var available = PhoneLayout.AboveKeyboard(next.safe, keyboard);
            chromeHeight = targetHeight;
            if (next.window == window && next.frame == frame && available == safePixels && next.scale == scale &&
                keyboard == keyboardTop) return false;
            (window, frame, safePixels, scale) = (next.window, next.frame, available, next.scale);
            keyboardTop = keyboard;
            canvas.scaleFactor = scale;
            PhoneLayout.Anchor(safe, safePixels, window);
            PhoneLayout.Anchor(safeTop.rectTransform,
                Rect.MinMaxRect(0, safePixels.yMax, window.width, window.height), window);
            PhoneLayout.Anchor(safeBottom.rectTransform,
                Rect.MinMaxRect(0, 0, window.width, safePixels.yMin), window);
            PhoneLayout.Anchor(leftGutter.rectTransform,
                Rect.MinMaxRect(0, safePixels.yMin, safePixels.xMin, safePixels.yMax), window);
            PhoneLayout.Anchor(rightGutter.rectTransform,
                Rect.MinMaxRect(safePixels.xMax, safePixels.yMin, window.width, safePixels.yMax), window);
            return true;
        }

        void UpdateViewport()
        {
            if (floatChrome) UpdateFloatingViewport();
            else
            {
                float safeWidth = safePixels.width / scale, safeHeight = safePixels.height / scale;
                float bottomInset = 0;
                float top = topInset + (HasPlanTool ? FloatMargin : 0);
                if (page == Page.Draw && guideCard && safeHeight > 620) top += guideCard.rect.height + 8;
                if (lower)
                {
                    float width = Mathf.Max(1, Mathf.Min(480, safeWidth - 2 * FloatMargin));
                    float height = PhoneLayout.SheetHeight(sheetPreferred, safeHeight - top - FloatMargin, keyboardTop > 0);
                    var bottom = new Vector2(.5f, 0);
                    RoomOverlay.Place(lower, bottom, bottom, new(-width * .5f, FloatMargin),
                        new(width * .5f, FloatMargin + height));
                    bottomInset = height + FloatMargin + 4;
                }
                if (editorModal)
                {
                    RoomOverlay.Place(editorScrim, Vector2.zero, Vector2.one,
                        (window.min - safePixels.min) / scale, (window.max - safePixels.max) / scale);
                    float width = Mathf.Max(1, Mathf.Min(490, safeWidth - 2 * FloatMargin));
                    float height = Mathf.Max(1, Mathf.Min(editorModalHeight, safeHeight - 2 * FloatMargin));
                    Vector2 size = new(width * .5f, height * .5f);
                    RoomOverlay.Place(editorModal, Vector2.one * .5f, Vector2.one * .5f, -size, size);
                }
                float stageTop = Mathf.Clamp(safePixels.yMax - top * scale, safePixels.yMin + 1, safePixels.yMax);
                float stageBottom = Mathf.Min(safePixels.yMin + bottomInset * scale, stageTop - 1);
                stage = Rect.MinMaxRect(safePixels.xMin, stageBottom, safePixels.xMax, stageTop);
            }
            preview.SetMeasuredViewport(window, frame, SurfaceCameraStage, scale);
            if (rotationRing) return;
            if (planGuides && project.State != null)
            {
                PlaceOnStage((RectTransform)planGuides.transform.parent);
                planGuides.Show(preview.Camera, project.ActiveRoom, unit, Ink, Line, project.LevelOffset);
            }
            UpdatePlanReference();
            UpdatePlanInk();
            UpdatePlanDimensions();
            UpdateFurnitureInk();
            UpdateSurfaceInk();
            UpdateOpeningGuides();
        }
        void PlaceOnStage(RectTransform rect) => RoomOverlay.Place(rect, Vector2.zero, Vector2.one,
            (stage.min - safePixels.min) / scale, (stage.max - safePixels.max) / scale);

        internal bool IsInStage(Vector2 point)
        {
            if (!Floating(page)) return HasPlanTool && stage.Contains(point);
            // Unity supplies framebuffer coordinates for rendering, UI raycasts and scene picks.
            // The fitted stage is for camera framing; only actual controls block touch.
            if (!frame.Contains(point) || (keyboardTop > 0 && point.y < keyboardTop)) return false;
            var cutouts = UnityEngine.Device.Screen.cutouts;
            if (cutouts != null)
                foreach (var cutout in cutouts)
                    if (cutout.Contains(point)) return false;
            return true;
        }

        FurnitureItem Selection => project.Editable ? preview.SelectedFurniture : null;
        bool SelectionChanged => sheetSelection == null ? Selection != null : !sheetSelection.SameAs(Selection);
        string StatusText => project.Status ?? "";
        float StatusHeight => StatusText.Length > 55 ? 46 : StatusText.Length > 0 ? 30 : 0;
        float SelectionHeight => sheetSelection == null ? 0 : sheetSelection.Locked ? 48 : SelectedToolbarHeight;
        float EditorBottomHeight => SelectionHeight + StatusHeight;

        void Refresh()
        {
            RefreshWallEdit();
            if (project.IsOpen)
            {
                if (undo) undo.interactable = project.Editable && !IsPendingPlacement && project.CanUndo;
                if (redo) redo.interactable = project.Editable && !IsPendingPlacement && project.CanRedo;
                if (save) save.interactable = project.Dirty && project.CanSave && !IsPendingPlacement;
                if (page == Page.Editor && dragStart == null)
                {
                    bool selectionChanged = SelectionChanged;
                    sheetSelection = Selection;
                    if (selectionChanged || sheetPreferred != (showFurnitureFinishes && sheetSelection != null ? 248 : EditorBottomHeight)) DrawBottom();
                }
                RefreshPlacement();
                RefreshFurnitureSize();
            }
            if (status) status.text = StatusText;
        }

        void Clear(RectTransform target)
        {
            if (!target) return;
            target.gameObject.SetActive(false);
            Destroy(target.gameObject);
        }

        float ScrollOffset => scroll ? scroll.content.anchoredPosition.y : 0;

        void ShowAtOffset(Page next, float offset)
        {
            Show(next);
            if (!scroll || offset <= 0) return;
            Canvas.ForceUpdateCanvases();
            scroll.StopMovement();
            float end = Mathf.Max(0, scroll.content.rect.height - scroll.viewport.rect.height);
            scroll.content.anchoredPosition = Vector2.up * Mathf.Min(offset, end);
        }

        void Show(Page next)
        {
            float levelsOffset = page == Page.Levels && next == Page.Levels && scroll
                ? scroll.content.anchoredPosition.y : 0;
            if (next is Page.Projects or Page.Editor or Page.Levels) levelPlacement = null;
            CloseProjectDeletionConfirmation();
            if (page == Page.Scan && next != Page.Scan) StopScan();
            if (SurfaceEditingPage(next) && !SurfaceEditingPage(page))
            { surfaceCameraStage = stage; surfaceCameraFrame = frame; }
            else if (!SurfaceEditingPage(next)) surfaceCameraStage = null;
            CloseProjectNameKeyboard(deactivateField: true);
            CloseNumericKeypad();
            CloseMaterialColourSheet();
            if (page != next) CancelSurfaceEdit();
            if (next is Page.Flooring or Page.WallSurface or Page.CeilingSurface) EnsureSurfacePreview();
            CloseFurnitureMore();
            ClearSurfaceContext();
            ClearFurniturePresentation();
            if (page == Page.FurniturePosition && next != Page.FurniturePosition) ClearFurniturePosition();
            if (page == Page.WallEdit && next is not (Page.WallEdit or Page.EditDimension)) ClearWallEdit();
            EndFurnitureGesture(canceled: true);
            if (page == Page.FurnitureSize && next != Page.FurnitureSize) ClearFurnitureSize();
            if (page == Page.TrimSurface && next != Page.TrimSurface) ReleaseTrimPhoto();
            if (next == Page.Projects)
            {
                ViewOnly = false;
                showFilters = false;
                cataloguePicker = null;
            }
            else if (catalogueViewport && !resetCatalogueScroll)
                catalogueScroll = catalogueViewport.verticalNormalizedPosition;
            ReleaseCatalogueRows();
            resetCatalogueScroll = false;
            if (page != next) showFurnitureFinishes = false;
            if (page == Page.FurniturePlacement && next != Page.FurniturePlacement) ClearPlacement();
            if (page == Page.OpeningPlacement && next != Page.OpeningPlacement) ClearOpeningTarget();
            ClearNativeChrome();
            Clear(layout);
            bool entering = page != next;
            page = next;
            inputs = null;
            status = null;
            undo = redo = save = null;
            planGuides = null;
            planDimensions = null;
            openingDistances = null;
            surfaceInk = null;
            planInk = null;
            referenceClip = null;
            planReferenceImage = null;
            lower = editorModal = editorScrim = null;
            scroll = null;
            sheetPreferred = topInset = 0;
            safeTop.color = page == Page.Projects ? Paper : MeasuredUiTheme.Header;
            safeBottom.color = Paper;
            leftGutter.color = rightGutter.color = Paper;
            bool pageBackground = !InEditor;
            safeTop.enabled = safeBottom.enabled = leftGutter.enabled = rightGutter.enabled = pageBackground;
            sheetSelection = Selection;
            furnitureInk = null;
            rotationHandle = null;
            placementFeedback = null;
            placeFurniture = null;
            layout = Place(safe, page.ToString(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            preview.Camera.backgroundColor = Scene;
            switch (page)
            {
                case Page.Projects: Projects(); break;
                case Page.NewProject: NewProject(); break;
                case Page.PlanImport: DrawPlanImport(); break;
                case Page.Scan: DrawScan(); break;
                case Page.RoomType: RoomTypes(); break;
                case Page.Shape: Shape(); break;
                case Page.Preset: PresetPlan(); break;
                case Page.EditDimension: DimensionPlan(); break;
                case Page.Draw: DrawOutline(); break;
                case Page.PlaceRoom: Placement(); break;
                case Page.MoveRoom: MoveRoom(); break;
                case Page.WallEdit: WallEditControls(); break;
                case Page.OpeningChoices: OpeningChoices(); break;
                case Page.OpeningPlacement: OpeningPlacement(); break;
                case Page.Dimensions: Dimensions(); break;
                case Page.Settings: Settings(); break;
                case Page.Close: ClosePanel(); break;
                case Page.LevelDetails: LevelDetails(); break;
                default: Editor(); break;
            }
            SetUpGuide(entering);
            UpdateViewport();
            if (levelsOffset > 0 && scroll)
            {
                scroll.StopMovement();
                scroll.content.anchoredPosition = new Vector2(0, levelsOffset);
            }
            Refresh();
        }

        void Projects()
        {
            DrawProjectsHome();
        }

        void Shape()
        {
            var body = FullPage("Choose a starting shape", 345, () => Show(Page.RoomType), creatingName);
            ShapeTile(body, "Rectangle", RoomShape.Rectangle, 16, 0);
            ShapeTile(body, "L-shape", RoomShape.LShape, 16, .5f);
            ShapeTile(body, "T-shape", RoomShape.TShape, 116, 0);
            ShapeTile(body, "U-shape", RoomShape.UShape, 116, .5f);
            ShapeTile(body, "Trapezoid", RoomShape.Trapezoid, 216, 0);
            ShapeTile(body, "Draw from scratch", RoomShape.Drawn, 216, .5f);
            Status(body, 312, 30);
        }

        void Dimensions()
        {
            bool creating = project.Draft != null;
            bool square = project.Draft?.Shape == RoomShape.Square;
            resizeConnectedLayout = false;
            var joined = !creating ? project.Floor.Connected(project.ActiveRoom.Id) : null;
            bool connectedOption = joined?.Count > 1;
            float editAction = connectedOption ? 304 + joined.Count * 23 : 253;
            startingDimensions = creating ? project.Draft.Proposed.Interior : project.State;
            if (creating)
            {
                preview.SetView(RoomView.Plan);
                MakePlanInk();
                FitTool();
            }
            else MakeEditorPlan();
            float contentHeight = creating ? 311 : editAction + 127;
            var sheet = PlanToolSheet("Room dimensions sheet", contentHeight + HeaderHeight);
            sheetPreferred = Mathf.Min(sheetPreferred, 485);
            Header("Room dimensions", BackFromDimensions, parent: sheet);
            var body = Top(sheet, "Page body", HeaderHeight, contentHeight);
            roomNameInput = null;
            float shift = creating ? 0 : 88;
            if (!creating)
            {
                Label(body, "Room name", 13, 23, 12, Muted, inset: 16, center: true);
                roomNameInput = Input(Top(body, "Room name input", 36, 44, 16), project.ActiveRoom.Name);
                roomNameInput.textComponent.alignment = TextAlignmentOptions.Center;
                roomNameInput.characterLimit = 32;
            }
            inputs = new[]
            {
                Field(body, "Width", 13 + shift, startingDimensions.Width, 0, .5f),
                Field(body, "Depth", 13 + shift, startingDimensions.Depth, .5f, 1),
                Field(body, "Ceiling height", 88 + shift, startingDimensions.Height, 0, .5f)
            };
            if (square)
            {
                inputs[1].interactable = false;
                inputs[0].onValueChanged.AddListener(value => inputs[1].SetTextWithoutNotify(value));
            }
            if (connectedOption) ConnectedResizeOption(body, joined);
            ActionAt(body, creating ? (project.IsOpen && !project.DesigningLevel ? "Place room" : "Create room") : "Apply", creating ? 163 : editAction,
                ApplyDimensions, primary: true, inset: 16);
            if (creating) ActionAt(body, "Save draft", 213, SaveDimensionsDraft, inset: 16);
            Status(body, creating ? 261 : editAction + 48, creating ? 42 : 72);
            status.alignment = TextAlignmentOptions.Center;
        }

        void ApplyDimensions()
        {
            if (!ReadDimensions(out double width, out double depth, out double height)) return;
            if (project.Draft != null)
            {
                var room = project.SizeDraft(width, depth, height);
                if (room == null) return;
                if (project.IsOpen && !project.DesigningLevel)
                {
                    if (!project.PreviewDraft(room)) return;
                    preview.SetView(RoomView.Plan);
                    Show(Page.PlaceRoom);
                    FitTool();
                    return;
                }
                if (!project.AddDraftRoom(room)) return;
                preview.SetToolBounds(null);
                preview.SetView(RoomView.Plan);
                preview.ResetView();
            }
            else if (!(resizeConnectedLayout
                ? project.ResizeConnectedLayout(width, depth, height, roomNameInput.text)
                : project.EditRoom(roomNameInput.text, width, depth, height))) return;
            Show(Page.Editor);
        }

        void Settings()
        {
            bool history = project.IsOpen && !ViewOnly;
            var body = FullPage("Settings", history ? 470 : 374, CloseSettings);
            Label(body, "Furniture movement", 14, 28, 14, Ink, true, 16);
            ActionAt(body, "Grid Snap", 48, () => SetMovement(true, QuickMove), 0, .5f, FurnitureGrid, inset: 16);
            ActionAt(body, "Free Move", 48, () => SetMovement(false, QuickMove), .5f, 1, !FurnitureGrid, inset: 16);
            Label(body, FurnitureGrid ? "10 cm grid" : "Free movement", 95, 25, 12, Muted, inset: 16);
            var quick = Top(body, "Quick move", 128, 44, 16);
            Control(quick, () => SetMovement(FurnitureGrid, !QuickMove), chosen: QuickMove);
            Label(quick, "Quick move unlocked furniture", 0, 44, 14, Ink, inset: 12);
            Label(Right(quick, "Movement state", 12, 0, 28, 44), QuickMove ? "On" : "Off", 0, 44, 12, Muted, center: true);
            Label(body, "Measurements", 195, 28, 14, Ink, true, 16);
            ActionAt(body, "Metres", 229, () => SetUnit(MeasurementUnit.Metres), 0, .42f,
                unit == MeasurementUnit.Metres, inset: 16);
            ActionAt(body, "Feet and inches", 229, () => SetUnit(MeasurementUnit.FeetAndInches), .42f, 1,
                unit == MeasurementUnit.FeetAndInches, inset: 16);
            if (history)
            {
                Label(body, "Editing history", 288, 28, 14, Ink, true, 16);
                undo = ActionAt(body, "Undo", 321, () => project.Undo(false), 0, .5f, inset: 16);
                redo = ActionAt(body, "Redo", 321, () => project.Undo(true), .5f, 1, inset: 16);
            }
            ActionAt(body, "Done", history ? 393 : 300, CloseSettings, inset: 16);
        }

        void OpenSettings()
        {
            projectsOffsetBeforeSettings = page == Page.Projects ? ScrollOffset : 0;
            settingsFrom = page == Page.FurniturePlacement ? Page.Furnish : page == Page.FurnitureSize ? Page.Editor : page;
            Show(Page.Settings);
        }

        void CloseSettings() => ShowAtOffset(settingsFrom, projectsOffsetBeforeSettings);

        void SetUnit(MeasurementUnit next)
        {
            unit = next;
            PlayerPrefs.SetInt(UnitKey, (int)unit);
            PlayerPrefs.Save();
            ShowAtOffset(Page.Settings, ScrollOffset);
        }

        void Editor()
        {
            MakeEditorPlan();
            if (page is Page.Editor or Page.FurniturePlacement or Page.FurnitureSize or Page.FurniturePosition) MakeFurnitureInk();
            DrawFloatingChrome();
            DrawBottom();
        }

        void MakeEditorPlan()
        {
            if (preview.View == RoomView.Plan && project.Floor.Rooms.Count == 1)
            {
                var clip = Place(layout, "Measurement stage", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                clip.gameObject.AddComponent<RectMask2D>();
                var guide = Place(clip, "Plan measurements", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                planGuides = guide.gameObject.AddComponent<MeasuredPlanGuides>();
                planGuides.Configure(font);
            }
            if (preview.View == RoomView.Plan && (project.Floor.Rooms.Count > 1 || project.Floor.Openings.Count > 0)) MakePlanInk();
            MakePlanReference();
            if (preview.View == RoomView.Plan) MakePlanDimensions();
        }

        void DrawBottom()
        {
            Clear(lower);
            status = null;
            sheetPreferred = page switch
            {
                Page.Levels => 450, Page.Add => 326, Page.Context => project.Floor.Rooms.Count == 1 ? 132 : 231, Page.Build => 412,
                Page.Furnish => expanded ? 540 : 480, Page.FurniturePlacement => showFurnitureFinishes ? 248 : MountingPreview ? 184 : 131, Page.Surfaces => 181, Page.Flooring => 310,
                Page.WallSurface or Page.TrimSurface or Page.CeilingSurface => 400,
                Page.FurnitureSize => 380,
                Page.FurniturePosition => 390,
                Page.Editor => showFurnitureFinishes && sheetSelection != null ? 248 : EditorBottomHeight, _ => 0
            };
            lower = sheetPreferred > 0 ? Bottom(layout, "Context", 0, sheetPreferred) : null;
            scroll = null;
            if (!lower)
            {
                UpdateViewport();
                return;
            }
            if (showFurnitureFinishes && (PendingFurniture ?? sheetSelection) is FurnitureItem finished)
            {
                FurnitureFinishes(finished);
                UpdateViewport();
                return;
            }
            if (page == Page.Editor)
            {
                if (sheetSelection is FurnitureItem item)
                {
                    if (item.Locked)
                    {
                        PanelSurface(lower);
                        ActionAt(lower, "Object options", 2, () => OpenFurnitureMore(item), 0, .78f, inset: 6, id:"Furniture More");
                        Tool(Right(lower, "Unlock furniture", 4, 2, 44, 44), Kind.Lock, () => project.ToggleFurnitureLock(item.Id));
                    }
                    if (!item.Locked)
                    {
                        Color current = CurrentFurnitureColour(item);
                        BuildSelectionToolbar(Top(lower, "Selected furniture toolbar", 0, SelectedToolbarHeight), current,
                            () => OpenFurnitureFinishes(item), () => OpenFurnitureSize(item),
                            () => { if (project.DuplicateFurniture(item.Id, out var id)) preview.SelectFurniture(id); },
                            () => { if (project.RemoveFurniture(item.Id)) preview.ClearSelection(); },
                            () => OpenFurniturePosition(item), () => OpenFurnitureMore(item));
                    }
                }
                if (StatusHeight > 0) Status(lower, SelectionHeight, StatusHeight);
                UpdateViewport();
                return;
            }
            if (page == Page.FurniturePlacement)
            {
                PlacementSheet();
                UpdateViewport();
                return;
            }
            if (page == Page.FurnitureSize)
            {
                FurnitureSizeControls();
                UpdateViewport();
                return;
            }
            if (page == Page.FurniturePosition)
            {
                FurniturePositionControls();
                UpdateViewport();
                return;
            }
            PanelSurface(lower);
            Fill(Top(lower, "Sheet handle", 7, 3, 0, .455f, .545f), Line, round: true);
            string title = page switch { Page.Furnish => "Furniture", Page.Context => "Room and floor",
                Page.Levels => "All rooms", Page.Flooring => "Flooring", Page.WallSurface => "Walls", Page.CeilingSurface => "Ceiling",
                Page.TrimSurface => "Trim", _ => page.ToString() };
            bool showAdd = page is Page.Furnish or Page.Build or Page.Surfaces or Page.Flooring or Page.WallSurface or Page.TrimSurface;
            if (showAdd) Tool(Left(lower, "Back to editor", 8, 11, 44, 44), Kind.Back, () => Show(Page.Editor));
            Label(Span(lower, "Sheet title", showAdd || page == Page.Levels ? 59 : 13, page == Page.Furnish ? 112 : 60),
                title, 12, 42, 15, Ink, true, center: page == Page.Levels);
            Tool(Right(lower, "Close " + title, 12, 11, 44, 44), Kind.Close, () => Show(Page.Editor));
            if (page == Page.Furnish)
            {
                var expand = Right(lower, expanded ? "Collapse furniture" : "Expand furniture", 62, 11, 44, 44);
                Tool(expand, Kind.Expand, () =>
                {
                    expanded = !expanded;
                    expand.name = expanded ? "Collapse furniture" : "Expand furniture";
                    sheetPreferred = expanded ? 380 : 246;
                    UpdateViewport();
                });
            }
            if (page == Page.Furnish)
            {
                Furnish();
                return;
            }

            float contentHeight = page == Page.Context && project.Floor.Rooms.Count > 1
                ? 32 + project.Floor.Rooms.Count * 47
                                : page switch
                {
                    Page.Levels => LevelListHeight,
                    Page.Flooring => 402,
                    Page.WallSurface => 390,
                    Page.TrimSurface => 540,
                    _ => sheetPreferred - PhoneLayout.SheetHeader - PhoneLayout.SheetBottomPadding
                };
            var body = SheetBody(contentHeight, PhoneLayout.SheetHeader);
            switch (page)
            {
                case Page.Add:
                    DrawAddOptions(body);
                    break;
                case Page.Levels:
                    LevelList(body);
                    break;
                case Page.Context:
                    RoomContext(body);
                    break;
                case Page.Build:
                    DrawBuildOptions(body);
                    break;
                case Page.Surfaces:
                    ActionAt(body, "Flooring", 7, () => Show(Page.Flooring), 0, .5f, inset: 12);
                    ActionAt(body, "Walls", 7, StartWallFinish, .5f, 1, inset: 12);
                    ActionAt(body, "Ceiling", 56, StartCeilingFinish, 0, .5f, inset: 12);
                    ActionAt(body, "Trim", 56, StartTrim, .5f, 1, inset: 12);
                    break;
                case Page.Flooring: FlooringControls(body); break;
                case Page.WallSurface: WallFinishControls(body); break;
                case Page.CeilingSurface: CeilingFinishControls(body); break;
                case Page.TrimSurface: TrimControls(body); break;
            }
        }

        RectTransform SheetBody(float contentHeight, float headerHeight)
        {
            var viewport = Place(lower, "Sheet body", Vector2.zero, Vector2.one,
                new(0, PhoneLayout.SheetBottomPadding), new(0, -headerHeight));
            Fill(viewport, Color.clear, true);
            scroll = PhoneLayout.Scroll(viewport, contentHeight);
            return scroll.content;
        }

        void ClosePanel()
        {
            var body = FullPage("Close room", 225, () => Show(Page.Editor));
            Label(body, "Save your changes before closing?", 17, 37, 16, Ink, inset: 16, center: true);
            ActionAt(body, "Save and close", 64, () =>
            {
                if (project.Save() && project.Close()) Show(Page.Projects);
            }, primary: true, inset: 16);
            ActionAt(body, "Cancel", 117, () => Show(Page.Editor), 0, .43f, inset: 16);
            ActionAt(body, "Discard changes", 117, () =>
            {
                if (project.Close(true)) Show(Page.Projects);
            }, .43f, 1, inset: 16);
            Status(body, 168, 42);
            status.alignment = TextAlignmentOptions.Center;
        }

        void CloseRoom()
        {
            if (project.Draft != null)
            {
                project.SuspendDraft();
                Show(Page.Projects);
                return;
            }
            if (preview.View == RoomView.Walk) preview.SetView(walkReturn);
            if (preview.View == RoomView.House) preview.SetView(houseReturn);
            if (project.Dirty) Show(Page.Close);
            else if (project.Close()) Show(Page.Projects);
        }

        void SetView(RoomView next)
        {
            if (next == preview.View) return;
            if (page == Page.FurnitureSize) Show(Page.Editor);
            EndFurnitureGesture(canceled: true);
            if (next == RoomView.Walk)
            {
                walkReturn = preview.View;
                walkReturnPage = page == Page.FurniturePlacement ? Page.Furnish : page;
                preview.SetView(next);
                Show(Page.Editor);
            }
            else
            {
                var destination = preview.View == RoomView.Walk
                    ? walkReturnPage : page == Page.Flooring ? Page.Editor : page;
                preview.SetView(next);
                Show(destination);
            }
        }

        string Measure(double value) => Measurement.Label(value, unit);
        string RoomSize() => $"{Measure(project.State.Width)} × {Measure(project.State.Depth)} · {Measure(project.State.Height)} high";

        RectTransform FullPage(string title, float height, Action back = null, string subtitle = "", bool settings = false)
        {
            if (InEditor)
            {
                editorScrim = Place(layout, "Dialog backdrop", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                Fill(editorScrim, new Color(.07f, .07f, .07f, .18f), true);
                editorModal = Place(layout, title + " sheet", Vector2.one * .5f, Vector2.one * .5f, Vector2.zero, Vector2.zero);
                editorModalHeight = height + HeaderHeight + FloatMargin;
                PanelSurface(editorModal);
                var body = Place(editorModal, "Page body", Vector2.zero, Vector2.one,
                    new(0, PhoneLayout.SheetBottomPadding), new(0, -HeaderHeight));
                Fill(body, Color.clear, true);
                scroll = PhoneLayout.Scroll(body, height);
                Header(title, back, subtitle, parent: editorModal);
                return scroll.content;
            }
            Fill(layout, Paper, true);
            var viewport = Place(layout, "Page body", Vector2.zero, Vector2.one, Vector2.zero, new(0, -HeaderHeight));
            Fill(viewport, Paper, true);
            scroll = PhoneLayout.Scroll(viewport, height);
            Header(title, back, subtitle, settings: settings);
            return scroll.content;
        }

        void Header(string title, Action back = null, string subtitle = "", string backName = "Back",
            bool settings = false, RectTransform parent = null)
        {
            bool floatingHeader = HasPlanTool && !parent;
            float margin = floatingHeader ? FloatMargin : 0;
            var header = Top(parent ? parent : layout, "App header", margin, HeaderHeight, margin);
            if (floatingHeader) PanelSurface(header);
            else if (!parent)
            {
                Fill(header, MeasuredUiTheme.Header, true);
            }
            if (back != null)
                Tool(Left(header, backName, 13, 11, 44, 44), Kind.Back, back, bare: true);
            bool centered = page is Page.NewProject or Page.RoomType or Page.Shape or Page.Draw or Page.Scan
                or Page.Close or Page.Preset or Page.Dimensions or Page.PlanImport or Page.LevelDetails;
            var labels = Span(header, "Page title", back == null ? 15 : 66,
                settings ? (project.IsOpen ? 104 : 58) : centered && back != null ? 66 : 15);
            if (subtitle.Length > 0)
            {
                Label(labels, subtitle, 8, 20, 11, Muted, center: centered);
                Title(labels, title, 25, 31);
            }
            else
            {
                Title(labels, title, 0, HeaderHeight);
                var heading = labels.GetComponentInChildren<TextMeshProUGUI>();
                heading.alignment = TextAlignmentOptions.Center;
                heading.fontSize = heading.fontSizeMax = 18;
            }
            if (!settings) return;
            Tool(Right(header, "Settings", 12, 11, 44, 44), Kind.Settings, OpenSettings, bare: true);
            if (project.IsOpen)
                save = Tool(Right(header, "Save", 57, 11, 44, 44), Kind.Save, () => project.Save(), bare: true);
        }

        void Title(Transform parent, string value, float y, float h)
        {
            var label = Label(parent, value, y, h, 21, Ink, true, center: page is Page.Draw or Page.Shape or Page.Dimensions or Page.PlanImport);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = 16;
            label.fontSizeMax = 21;
            label.overflowMode = TextOverflowModes.Truncate;
        }

        void Entry(RectTransform parent, string title, float y, float h, Kind shape,
            Action open = null, string id = null)
        {
            var row = Top(parent, id ?? title, y, h, 16);
            if (open != null) Control(row, open);
            else Border(row, Surface, false);
            var art = Left(row, "Project icon", 12, (h - 36) / 2, 36, 36);
            Fill(art, Warm, round: true);
            Icon(art, shape, Accent);
            var centered = Span(row, "Project information", 52, 52);
            Label(centered, title, 0, h, 16, Ink, true, center: true);
            if (open != null) Icon(Right(row, "Open", 9, 0, 17, h), Kind.Chevron, Ink, 13);
            else
            {
                var badge = Right(row, "Coming soon", 11, (h - 28) / 2, 76, 28);
                Fill(badge, Warm, round: true);
                Label(badge, "Coming soon", 0, 28, 11, Ink, center: true);
            }
        }

        TMP_InputField Field(RectTransform parent, string title, float y, double value, float a = 0, float b = 1)
        {
            var area = Place(parent, title + " field", new(a, 1), new(b, 1),
                new(a == 0 ? 16 : 5, -y - 67), new(b == 1 ? -16 : -5, -y));
            Label(area, title + (unit == MeasurementUnit.Metres ? " [m]" : " [ft/in]"), 0, 23, 12, Muted,
                center: page == Page.Dimensions);
            var field = Input(Top(area, title + " input", 23, 44), Measurement.Format(value, unit));
            if (page == Page.Dimensions) field.textComponent.alignment = TextAlignmentOptions.Center;
            BindMeasurementKeypad(field, title, value, .01, 100);
            return field;
        }

        TMP_InputField Input(RectTransform area, string value, string hint = "")
            => Input<TMP_InputField>(area, value, hint);

        T Input<T>(RectTransform area, string value, string hint = "") where T : TMP_InputField
        {
            var image = Border(area, Surface, true);
            var viewport = Span(area, "Text viewport", 9, 8);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Label(viewport, "", 0, 44, 16, Ink);
            // TMP initializes its caret, viewport mask and text callbacks in
            // OnEnable. Assign these references before the field is enabled.
            bool wasActive = area.gameObject.activeSelf;
            area.gameObject.SetActive(false);
            var entry = area.gameObject.AddComponent<T>();
            entry.textViewport = viewport;
            entry.textComponent = content;
            entry.targetGraphic = image;
            if (hint.Length > 0) entry.placeholder = Label(viewport, hint, 0, 44, 15, Muted);
            entry.text = value;
            entry.lineType = TMP_InputField.LineType.SingleLine;
            entry.shouldHideMobileInput = true;
            entry.customCaretColor = true;
            entry.caretColor = Ink;
            entry.caretWidth = 2;
            // Focus must be visible even when the current platform supplies no
            // software keyboard (for example a desktop Editor Remote session).
            var fill = area.Find("Fill").GetComponent<Image>();
            entry.onSelect.AddListener(_ => FocusFeedback(true));
            entry.onDeselect.AddListener(_ => FocusFeedback(false));
            entry.characterLimit = 40;
            area.gameObject.SetActive(wasActive);
            var caret = viewport.GetComponentInChildren<TMP_SelectionCaret>(true);
            if (caret) caret.raycastTarget = false; // Decorative geometry must not become the input hit target.
            return entry;

            void FocusFeedback(bool active)
            {
                if (!image || !fill) return;
                image.color = active ? Accent : Line;
                fill.color = InEditor ? active ? MeasuredUiTheme.EditorFocus : MeasuredUiTheme.EditorFill : active ? Warm : Surface;
                float inset = active ? 2 : 1;
                fill.rectTransform.offsetMin = Vector2.one * inset;
                fill.rectTransform.offsetMax = -Vector2.one * inset;
            }
        }

        void Status(RectTransform parent, float y, float h)
        {
            status = Label(parent, StatusText, y, h, 12, Muted, inset: 12);
        }

        Button ActionAt(RectTransform parent, string title, float y, Action action, float a = 0, float b = 1,
            bool primary = false, int inset = 9, Kind? icon = null, string id = null)
        {
            var rect = Place(parent, id ?? title, new(a, 1), new(b, 1),
                new(a == 0 ? inset : 3, -y - 44), new(b == 1 ? -inset : -3, -y));
            var button = Control(rect, action, primary);
            var outline = (Image)button.targetGraphic;
            outline.sprite = floatingPill;
            rect.Find("Fill").GetComponent<Image>().sprite = floatingPill;
            Color color = primary ? OnSolid : Ink;
            if (icon.HasValue)
            {
                Icon(Left(rect, "Icon", 9, 0, 20, 44), icon.Value, color, 16);
                Label(Span(rect, "Text with icon", 31, 2), title, 0, 44, 14, color);
            }
            else Label(rect, title, 0, 44, 14, color, bold: primary, center: true);
            return button;
        }

        Button Tool(RectTransform area, Kind shape, Action press, bool bare = false)
        {
            var button = Control(area, press, bare: bare);
            if (InEditor && bare)
            {
                var background = (Image)button.targetGraphic;
                background.sprite = floatingPill;
                background.type = Image.Type.Sliced;
            }
            Icon(area, shape, Ink);
            return button;
        }

        Button Control(RectTransform rect, Action press, bool primary = false, bool chosen = false, bool bare = false)
        {
            var group = rect.gameObject.AddComponent<CanvasGroup>();
            Color body = primary ? Solid : chosen ? Warm : Surface;
            Color edge = chosen ? Accent : primary ? Solid : Line;
            if (InEditor)
            {
                body = primary ? MeasuredUiTheme.EditorPrimary : chosen ? MeasuredUiTheme.EditorChosen : MeasuredUiTheme.EditorFill;
                edge = chosen || primary ? Accent : MeasuredUiTheme.EditorEdge;
            }
            var image = bare ? Fill(rect, Color.clear, true) :
                Border(rect, body, true, edge);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = MeasuredUiTheme.KeyboardHover;
            colors.selectedColor = colors.highlightedColor;
            button.colors = colors;
            button.onClick.AddListener(() => press());
            rect.gameObject.AddComponent<MeasuredButtonOpacity>().Configure(button, group);
            return button;
        }

        TextMeshProUGUI Label(Transform parent, string value, float y, float h, float size, Color color,
            bool bold = false, int inset = 0, bool center = false)
        {
            var area = Top(parent, "Text", y, h, inset);
            var label = area.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            float textScale = Mathf.Lerp(1, 1.28f, Mathf.InverseLerp(44, 62, chromeHeight));
            label.fontSize = size * textScale;
            if (textScale > 1)
            {
                label.enableAutoSizing = true;
                label.fontSizeMin = size;
                label.fontSizeMax = label.fontSize;
            }
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.color = color;
            label.alignment = center || page is Page.LevelDetails or Page.PlanImport or Page.Scan or Page.FurniturePosition or Page.Draw or Page.Preset or Page.Dimensions or Page.EditDimension
                ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
            label.text = value;
            label.raycastTarget = false;
            return label;
        }

        Image Border(RectTransform rect, Color body, bool raycast, Color? edge = null)
        {
            var image = Fill(rect, edge ?? Line, raycast, true);
            var fill = Fill(Place(rect, "Fill", Vector2.zero, Vector2.one, Vector2.one, -Vector2.one), body, round: true);
            if (InEditor) image.sprite = fill.sprite = floatingPill;
            return image;
        }

        Image Fill(RectTransform rect, Color color, bool raycast = false, bool round = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            if (round)
            {
                image.sprite = rounded;
                image.type = Image.Type.Sliced;
            }
            return image;
        }

        static void Icon(Transform parent, Kind kind, Color color, float size = 20)
        {
            var rect = Place(parent, kind.ToString(), new(.5f, .5f), new(.5f, .5f),
                Vector2.one * (-size / 2), Vector2.one * (size / 2));
            var icon = rect.gameObject.AddComponent<MeasuredIcon>();
            icon.Shape = kind;
            icon.color = color;
            icon.raycastTarget = false;
            icon.SetVerticesDirty();
        }

        static RectTransform Top(Transform p, string n, float y, float h, float inset = 0, float a = 0, float b = 1) =>
            Place(p, n, new(a, 1), new(b, 1), new(inset, -y - h), new(-inset, -y));

        static RectTransform Bottom(Transform p, string n, float y, float h, float inset = 0) =>
            Place(p, n, Vector2.zero, Vector2.right, new(inset, y), new(-inset, y + h));

        static RectTransform Left(Transform p, string n, float x, float y, float w, float h) =>
            Place(p, n, Vector2.up, Vector2.up, new(x, -y - h), new(x + w, -y));

        static RectTransform Right(Transform p, string n, float x, float y, float w, float h) =>
            Place(p, n, Vector2.one, Vector2.one, new(-x - w, -y - h), new(-x, -y));

        static RectTransform Span(Transform p, string n, float left, float right) =>
            Place(p, n, Vector2.zero, Vector2.one, new(left, 0), new(-right, 0));

        static RectTransform Place(Transform parent, string name, Vector2 min, Vector2 max, Vector2 low, Vector2 high)
        {
            var rect = RoomOverlay.Child(name, parent);
            RoomOverlay.Place(rect, min, max, low, high);
            return rect;
        }

        static Color32 Rgb(int value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value, 255);

        static Sprite CreateRounded(int radius)
        {
            int size = Mathf.Max(24, radius * 2 + 2);
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, Mathf.Abs(x + .5f - size / 2f) - (size / 2f - radius));
                float dy = Mathf.Max(0, Mathf.Abs(y + .5f - size / 2f) - (size / 2f - radius));
                byte alpha = (byte)(255 * Mathf.Clamp01(radius + .5f - Mathf.Sqrt(dx * dx + dy * dy)));
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), new(.5f, .5f), 100, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }
    }

    sealed class MeasuredButtonOpacity : MonoBehaviour
    {
        Button button;
        CanvasGroup group;

        internal void Configure(Button control, CanvasGroup opacity)
        {
            button = control;
            group = opacity;
        }

        void LateUpdate() => group.alpha = button.IsInteractable() ? 1 : .45f;
    }
}
