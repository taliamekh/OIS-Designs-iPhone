using System;
using System.Linq;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.UI;
using Kind = Ois.RoomPreview.MeasuredIcon.Kind;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        internal static string FurnitureGridKey => PhoneLayout.DemoStorage ? "Ois.Demo.FurnitureGrid" : "Ois.FurnitureGrid";
        internal static string QuickMoveKey => PhoneLayout.DemoStorage ? "Ois.Demo.QuickMove" : "Ois.QuickMove";

        internal bool FurnitureGrid { get; private set; }
        internal bool QuickMove { get; private set; }
        internal FurnitureItem PendingFurniture { get; private set; }
        // The placement sheet may retain an already inserted identity for its
        // Back/Delete affordances. Only an absent identity is an uncommitted pose.
        internal bool IsPendingPlacement => PendingFurniture != null && project.Furniture(PendingFurniture.Id) == null;
        internal Vector2? RotationHandlePoint { get; private set; }

        FloorPlan furnitureBasis, placementBasis;
        string placementLevel, placementRoom;
        bool PlacementContextValid => PendingFurniture != null && project.IsOpen && project.Floor == placementBasis &&
            project.ActiveLevel.Id == placementLevel && project.ActiveRoom.Id == placementRoom;
        FurnitureItem dragStart, dragPose, sheetSelection;
        Vector2 dragScreen;
        bool rotating, dragMoved;
        string furniturePlacementError, dragError;
        RectTransform rotationHandle;
        FurnitureSelectionGraphic furnitureInk;
        TMPro.TextMeshProUGUI placementFeedback;
        Button placeFurniture;
        bool showFurnitureFinishes;
        string furnitureSlot;
        string mountingHeight;
        bool mountHeightValid;
        bool committingPlacement;
        bool MountingPreview => PendingFurniture?.Asset.Entry?.WallMounted == true;

        void ReadFurniturePreferences()
        {
            FurnitureGrid = PlayerPrefs.GetInt(FurnitureGridKey, 1) != 0;
            QuickMove = PlayerPrefs.GetInt(QuickMoveKey, 1) != 0;
            ReadCataloguePreferences();
        }

        void SetMovement(bool grid, bool quick)
        {
            FurnitureGrid = grid;
            QuickMove = quick;
            PlayerPrefs.SetInt(FurnitureGridKey, grid ? 1 : 0);
            PlayerPrefs.SetInt(QuickMoveKey, quick ? 1 : 0);
            PlayerPrefs.Save();
            ShowAtOffset(Page.Settings, ScrollOffset);
        }

        void BeginPlacement(FurnitureAsset asset)
        {
            if (!project.Editable || project.Draft != null) return;
            var room = project.ActiveRoom;
            string id = Guid.NewGuid().ToString("N");
            var item = new FurnitureItem(id, asset.Revision, Snap(new PlanPoint(-.45, .55)), 0);
            if (asset.Entry?.WallMounted == true)
            {
                var entry = asset.Entry;
                mountHeightValid = true;
                mountingHeight = Measurement.Format(entry.MountElevation + item.MountHeightReference, unit);
                var candidates = FurnitureMount.Near(item, room, room.Center + item.Center, mountHeightValid ? entry.MountElevation : .5)
                    .OrderBy(candidate => (candidate.Center - item.Center).Length).ToArray();
                item = candidates.FirstOrDefault(candidate => project.PreviewFurniture(candidate) == null) ??
                    candidates.FirstOrDefault() ?? item;
                if (item.Mount == null)
                {
                    var inside = room.Inside();
                    int edge = Enumerable.Range(0,inside.Length).OrderByDescending(i => (inside[(i+1)%inside.Length]-inside[i]).Length).First();
                    double offset = (inside[(edge+1)%inside.Length]-inside[edge]).Length/2;
                    item = new FurnitureItem(id,asset.Revision,item.Center,item.Yaw,
                        mount:new FurnitureMount(edge,offset,mountHeightValid ? entry.MountElevation : .5));
                }
            }
            else if (project.PreviewFurniture(item) != null)
            {
                var inside = room.Inside();
                var triangles = PlanGeometry.Triangulate(inside);
                var centers = new[] { default(PlanPoint), new(.5, .5), new(-.5, -.5), new(.5, -.5) }
                    .Concat(Enumerable.Range(0, triangles.Length / 3).Select(i =>
                        (inside[triangles[i * 3]] + inside[triangles[i * 3 + 1]] + inside[triangles[i * 3 + 2]]) *
                        (1.0 / 3) - room.Center));
                item = centers.Select(center => item.Pose(Snap(center), 0))
                    .FirstOrDefault(candidate => project.PreviewFurniture(candidate) == null) ?? item;
            }
            if (FurnitureConstraints.TryAutoFitNew(project.Floor, room.Id, item, out var fitted, out _)) item = fitted;
            else
            {
                project.Report("There is no clear placement space available.");
                return;
            }
            if (asset.Entry?.WallMounted == true && mountHeightValid)
                mountingHeight = Measurement.Format(item.Elevation + item.MountHeightReference, unit);
            // Build tools go straight to the selection toolbar for sizing and movement.
            if (asset == FurnitureAsset.Partition)
            {
                if (!project.SetFurniture(project.Floor, item)) return;
                preview.SetView(RoomView.Plan);
                preview.SelectFurniture(id);
                Show(Page.Editor);
                return;
            }
            RememberRecent(asset);
            preview.ClearSelection();
            PendingFurniture = item;
            placementBasis = project.Floor;
            placementLevel = project.ActiveLevel.Id;
            placementRoom = project.ActiveRoom.Id;
            SetPlacement(item);
            if (furniturePlacementError != null) { project.Report(furniturePlacementError); ClearPlacement(); return; }
            committingPlacement = true;
            bool inserted;
            try { inserted = project.SetFurniture(placementBasis, PendingFurniture); }
            finally { committingPlacement = false; }
            if (!inserted) { ClearPlacement(); return; }
            PendingFurniture = project.Furniture(item.Id);
            placementBasis = project.Floor;
            project.HideGhost();
            Show(Page.FurniturePlacement);
        }

        void SetPlacement(FurnitureItem item)
        {
            if (item.Mount == null) item = project.ResolveFurnitureSupport(item) ?? item;
            string error = project.PreviewFurniture(item);
            if (error != null && PendingFurniture != null && project.PreviewFurniture(PendingFurniture) == null)
            {
                return;
            }
            PendingFurniture = item;
            furniturePlacementError = error;
            if (!IsPendingPlacement && dragStart == null)
            {
                committingPlacement = true;
                try { if (!project.SetFurniture(project.Floor, item)) return; }
                finally { committingPlacement = false; }
                PendingFurniture = project.Furniture(item.Id);
                placementBasis = project.Floor;
            }
            else if (IsPendingPlacement) project.ShowGhost(item);
            RefreshPlacement();
        }

        void RefreshPlacement()
        {
            if (!committingPlacement && PendingFurniture != null && project.IsOpen &&
                project.ActiveLevel.Id == placementLevel && project.ActiveRoom.Id == placementRoom &&
                project.Furniture(PendingFurniture.Id) is FurnitureItem placed)
            {
                if (dragStart == null) PendingFurniture = placed;
                placementBasis = project.Floor;
            }
            if (!committingPlacement && PendingFurniture != null && !PlacementContextValid)
            {
                ClearPlacement();
                if (page == Page.FurniturePlacement) Show(Page.Editor);
                project.Report("The room changed. Choose the object again to place it.");
                return;
            }
            if (!placementFeedback || PendingFurniture == null) return;
            bool ready = IsPendingPlacement ? project.GhostReady : project.FurnitureReady(PendingFurniture.Id);
            bool failed = IsPendingPlacement ? project.GhostFailed : project.FurnitureFailed(PendingFurniture.Id);
            placementFeedback.text = furniturePlacementError ?? (failed ? "Added, but its model could not load. Delete it or reopen to retry." :
                ready ? "" : "Added to the room · Loading model...");
            placementFeedback.color = furniturePlacementError == null ? Muted : Rgb(0x9d3739);
            if (placeFurniture) placeFurniture.interactable = project.Editable && project.GhostReady && furniturePlacementError == null &&
                (!MountingPreview || mountHeightValid) && PlacementContextValid;
        }

        void PlacementSheet()
        {
            PanelSurface(lower);
            var inner = lower;
            var asset = PendingFurniture.Asset;
            float titleInset = asset.Entry == null ? 108 : 61;
            var title = Label(Span(inner, "Placement name", 13, titleInset), asset.Name, 8, 24, 15, Ink, true);
            title.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            title.overflowMode = TMPro.TextOverflowModes.Truncate;
            title.enableAutoSizing = true;
            title.fontSizeMin = 12;
            title.fontSizeMax = title.fontSize;
            if (asset.Entry?.Slots.Length > 0)
            {
                var finish = Right(inner, "Furniture finishes", 9, 3, 44, 44);
                Tool(finish, Kind.Roller, () => OpenFurnitureFinishes(PendingFurniture));
            }
            else if (asset.Entry == null)
                Label(Right(inner, "Placement movement", 12, 8, 94, 24),
                    FurnitureGrid ? "Grid · 10 cm" : "Free move", 0, 24, 12, Muted, center: true);
            if (asset.Entry != null)
            {
                string dimensions = unit == MeasurementUnit.Metres
                    ? $"{Measurement.Format(PendingFurniture.Width, unit)} × {Measurement.Format(PendingFurniture.Depth, unit)} × {Measure(PendingFurniture.Height)}"
                    : $"{Measure(PendingFurniture.Width)} × {Measure(PendingFurniture.Depth)} × {Measure(PendingFurniture.Height)}";
                Label(inner, dimensions, 30, 17, 12, Muted, inset: 13);
            }
            placementFeedback = Label(inner, "", asset.Entry == null ? 32 : 48,
                asset.Entry == null ? 39 : 24, 12, Muted, inset: 13);
            float actions = MountingPreview ? 130 : 75;
            if (MountingPreview)
            {
                string measure = asset.Entry.MountHeightReference > 0 ? "Tabletop height" : "Bottom height";
                Label(Left(inner, "Mounting label", 13, 75, 128, 44),
                    measure + (unit == MeasurementUnit.Metres ? " (m)" : " (ft/in)"), 0, 44, 12, Ink);
                var height = Input(Top(Span(inner, "Mount height", 144, 13), "Mounting height", 75, 44),
                    mountingHeight, measure);
                BindMeasurementKeypad(height, measure, PendingFurniture.Elevation + PendingFurniture.MountHeightReference,
                    PendingFurniture.MountHeightReference, project.State.Height);
                height.onValueChanged.AddListener(value => SetMountHeight(asset, value));
            }
            ActionAt(inner, "Back to furniture", actions, () => Show(Page.Furnish), 0, .54f, inset: 11);
            ActionAt(inner, "Delete", actions, () =>
            {
                string id = PendingFurniture?.Id;
                ClearPlacement();
                if (id != null) project.RemoveFurniture(id);
                Show(Page.Furnish);
            }, .54f, 1, inset: 11);
            RefreshPlacement();
        }

        void SetMountHeight(FurnitureAsset asset, string value)
        {
            mountingHeight = value;
            double reference = PendingFurniture.MountHeightReference;
            mountHeightValid = Measurement.Read(value, 0, unit, out double height) && height >= reference &&
                (!asset.Entry.MountHeightRequired || height > reference);
            var item = PendingFurniture;
            if (mountHeightValid && item.Mount != null)
                SetPlacement(FurnitureMount.OnFace(item, project.ActiveRoom, item.Mount.Edge, item.Mount.Offset, height - reference) ?? item);
            else
                RefreshPlacement();
        }

        void OpenFurnitureFinishes(FurnitureItem item)
        {
            if (item.Asset.Slots.Length == 0) { project.Report("This model keeps its authored finish."); return; }
            showFurnitureFinishes = true;
            furnitureSlot = item.Asset.Slots[0];
            Show(page);
        }

        void FurnitureFinishes(FurnitureItem item)
        {
            PanelSurface(lower);
            Label(lower, "Furniture finishes", 5, 45, 15, Ink, true, 13);
            Tool(Right(lower, "Done with finishes", 10, 5, 44, 44), Kind.Close, () =>
            {
                showFurnitureFinishes = false;
                Show(page);
            });
            var slots = item.Asset.Slots;
            float paletteTop = Mathf.Ceil(slots.Length / 3f) * 47 + 3;
            var body = SheetBody(paletteTop + 100, 51);
            for (int i = 0; i < slots.Length; ++i)
            {
                var slot = slots[i];
                float column = (i % 3) / 3f;
                ActionAt(body, DisplayValue(slot), i / 3 * 47, () =>
                {
                    furnitureSlot = slot;
                    ShowAtOffset(page, ScrollOffset);
                }, column, column + 1f / 3, primary: furnitureSlot == slot, id: "Slot " + slot);
            }
            Swatch("Ivory", "E6D9BB", paletteTop, 0);
            Swatch("Sage", "80947B", paletteTop, 1);
            Swatch("Clay", "B47660", paletteTop, 2);
            Swatch("Charcoal", "41464B", paletteTop, 3);
            ActionAt(body, "Choose colour", paletteTop + 49, () =>
            {
                item.SlotColours.TryGetValue(furnitureSlot, out string hex);
                if (!ColorUtility.TryParseHtmlString("#" + (hex ?? "E6D9BB"), out var current)) current = Surface;
                OpenMaterialColourSheet("Furniture material & colour", current, Array.Empty<GlassMaterialChoice>(), null,
                    (colour, _) => Tint(ColorUtility.ToHtmlStringRGB(colour)));
            }, 0, .55f, inset: 12);
            ActionAt(body, "Restore original", paletteTop + 49, () => Tint(null), .55f, 1, inset: 12);

            void Swatch(string label, string hex, float y, int i)
            {
                var area = Top(body, label, y, 44, 5, i / 4f, (i + 1) / 4f);
                item.SlotColours.TryGetValue(furnitureSlot, out var current);
                Control(area, () => Tint(hex), chosen: current == hex);
                ColorUtility.TryParseHtmlString("#" + hex, out var colour);
                Fill(Left(area, "Swatch", 5, 15, 12, 12), colour, round: true);
                Label(Span(area, "Swatch name", 20, 2), label, 0, 44, 11, Ink).overflowMode = TMPro.TextOverflowModes.Truncate;
            }

            void Tint(string colour)
            {
                var current = PendingFurniture ?? preview.SelectedFurniture;
                if (current == null || current.Id != item.Id || current.Locked) return;
                var tinted = current.WithColour(furnitureSlot, colour);
                // Committing can redraw the selection toolbar synchronously.
                float offset = ScrollOffset;
                if (PendingFurniture != null) SetPlacement(tinted);
                else project.SetFurniture(project.Floor, tinted);
                ShowAtOffset(page, offset);
            }
        }

        void CommitPlacement()
        {
            var item = PendingFurniture;
            if (item != null && !IsPendingPlacement)
            {
                ClearPlacement();
                preview.ClearSelection();
                Show(Page.Editor);
                return;
            }
            if (committingPlacement || item == null || !project.GhostReady || furniturePlacementError != null || dragStart != null ||
                MountingPreview && !mountHeightValid || !PlacementContextValid) return;
            committingPlacement = true;
            bool applied;
            try { applied = project.SetFurniture(placementBasis, item); }
            finally { committingPlacement = false; }
            if (!applied) return;
            ClearPlacement();
            preview.ClearSelection();
            Show(Page.Editor);
        }

        void ClearPlacement()
        {
            PendingFurniture = null;
            placementBasis = null;
            placementLevel = placementRoom = null;
            furniturePlacementError = null;
            project.HideGhost();
        }

        internal void CancelPlacement()
        {
            if (page == Page.FurniturePlacement) Show(Page.Editor);
        }

        internal void FurnitureTapAway(Vector2 point)
        {
            if (MaterialPickerOpen) return;
            if (PendingFurniture != null) CommitPlacement();
            else { preview.ClearSelection(); TryOpenSurfaceContext(point); }
        }

        // Camera ownership ends only the manipulation transaction. Pending pose,
        // validation, placement context and the model lease remain intact.
        internal void SuspendFurnitureForCamera()
        {
            if (PendingFurniture == null) { EndFurnitureGesture(canceled: true); return; }
            dragStart = dragPose = null;
            dragError = null;
            ReleaseFurniturePointer();
        }

        PlanPoint Snap(PlanPoint point) => FurnitureGrid
            ? new(Math.Round(point.X * 10, MidpointRounding.AwayFromZero) / 10,
                Math.Round(point.Z * 10, MidpointRounding.AwayFromZero) / 10)
            : point;

        internal bool BeginFurnitureGesture(Vector2 point, out bool selected)
        {
            selected = false;
            if (!project.Editable || project.Draft != null || page is not (Page.Editor or Page.FurniturePlacement))
                return false;
            var previous = preview.SelectedFurniture;
            bool rotate = RotationHandlePoint is Vector2 handle && (handle - point).sqrMagnitude <= 24 * scale * 24 * scale;
            var item = IsPendingPlacement
                ? (rotate || project.HitGhost(preview.Camera.ScreenPointToRay(point)) ? PendingFurniture : null)
                : rotate ? previous : preview.HitFurniture(point);
            // The just-inserted item is already selected by its placement sheet.
            bool placingThisItem = item != null && PendingFurniture?.Id == item.Id;
            if (!IsPendingPlacement && item != null)
            {
                if (PendingFurniture != null) { ClearPlacement(); Show(Page.Editor); }
                preview.SelectFurniture(item.Id);
            }
            if (item != null) ClearSurfaceContext();
            selected = item != null;
            if (!selected || item.Locked || !(placingThisItem || rotate || QuickMove || previous?.Id == item.Id) ||
                !CaptureFurniturePointer(item,point,rotate)) return false;

            dragStart = dragPose = item;
            dragError = null;
            furnitureBasis = project.Floor;
            dragScreen = point;
            rotating = rotate;
            dragMoved = false;
            return true;
        }

        internal void UpdateFurnitureGesture(Vector2 point)
        {
            if (dragStart == null || project.Floor != furnitureBasis) return;
            if (!dragMoved && (point - dragScreen).sqrMagnitude < 16 * scale * scale) return;
            dragMoved = true;
            var room = project.ActiveRoom;
            var candidate = FurniturePointerPose(point,out var requestedSurface,out var grab);
            if (candidate == null) { dragError = string.Empty; return; }
            if (candidate.SameAs(dragPose)) { dragError = null; return; }
            // Support acquisition/overhang must validate the actual pointed contact. A failed
            // shelf target is not translated to another patch or converted to a floating pose.
            if (!rotating && candidate.Support != null && project.PreviewFurniture(candidate) is string supportError)
            { dragError = supportError; return; }
            candidate = FurnitureConstraints.Constrain(project.Floor, room.Id, dragPose, candidate) ?? dragPose;
            var error = project.PreviewFurniture(candidate);
            if (error != null)
            {
                dragError = error;
                return; // The model, identity and lease retain their last valid pose.
            }
            dragError = null;
            dragPose = candidate;
            AcceptMountedPointer(candidate);
            if (!rotating && candidate.Mount == null && requestedSurface != null && requestedSurface.Matches(candidate.Support))
            { dragSurface = requestedSurface; dragPlaneGrab = grab; }
            if (IsPendingPlacement)
            {
                SetPlacement(dragPose);
            }
            else
            {
                var nextRoom = project.Floor.WithFurniture(room.Id, dragPose).Rooms.First(next => next.Id == room.Id);
                foreach (var next in nextRoom.Furnishings)
                    MeasuredGeometry.PositionFurniture(project.FurnitureTransform(next.Id), room, next);
            }
        }

        internal void EndFurnitureGesture(bool canceled)
        {
            if (dragStart == null) { ReleaseFurniturePointer(); return; }
            var start = dragStart;
            var next = dragPose;
            string error = dragError;
            dragStart = dragPose = null;
            dragError = null;
            ReleaseFurniturePointer();
            if (IsPendingPlacement)
            {
                if (canceled && project.Floor == furnitureBasis) SetPlacement(start);
                else if (!string.IsNullOrEmpty(error)) project.Report(error);
                return;
            }

            var actual = project.Furniture(start.Id);
            if (actual != null)
                foreach (var item in project.ActiveRoom.Furnishings)
                    MeasuredGeometry.PositionFurniture(project.FurnitureTransform(item.Id), project.ActiveRoom, item);
            if (canceled || !dragMoved || next.SameAs(start) || project.Floor != furnitureBasis) return;
            project.SetFurniture(furnitureBasis, next);
            if (!string.IsNullOrEmpty(error)) project.Report(error);
        }

        internal void RotateFurniture()
        {
            if (!project.Editable || project.Draft != null || dragStart != null) return;
            if (page == Page.FurniturePlacement && PendingFurniture != null)
            {
                if (!MountingPreview) SetPlacement(PendingFurniture.Pose(PendingFurniture.Center, PendingFurniture.Yaw + 15));
                return;
            }
            var item = preview.SelectedFurniture;
            if (page == Page.Editor && item != null && !item.Locked && item.Mount == null)
                project.SetFurniture(project.Floor, item.Pose(item.Center, item.Yaw + 15));
        }

        void MakeFurnitureInk()
        {
            MakeFurniturePresentation();
            var clip = Place(layout, "Furniture selection stage", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            clip.gameObject.AddComponent<RectMask2D>();
            var graphic = Place(clip, "Furniture outline", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            furnitureInk = graphic.gameObject.AddComponent<FurnitureSelectionGraphic>();
            furnitureInk.raycastTarget = false;
            rotationHandle = Place(clip, "Furniture rotation handle", new(.5f, .5f), new(.5f, .5f),
                new(-22, -22), new(22, 22));
            MeasuredDisc.Add(rotationHandle, Solid);
            Icon(rotationHandle, Kind.Rotate, OnSolid, 24);
        }

        void UpdateFurnitureInk()
        {
            RotationHandlePoint = null;
            if (!furnitureInk) return;
            var item = dragPose ?? PendingFurniture ?? project.FurniturePosePreview ?? project.FurnitureResizePreview ?? preview.SelectedFurniture;
            bool visible = project.Editable && item != null;
            furnitureInk.transform.parent.gameObject.SetActive(visible);
            if (!visible) { UpdateFurniturePresentation(item); return; }

            PlaceOnStage((RectTransform)furnitureInk.transform.parent);
            if (!project.SelectionBox(item.Id, IsPendingPlacement, out var root, out var bounds))
            { rotationHandle.gameObject.SetActive(false); UpdateFurniturePresentation(item); return; }
            bool invalid = dragError != null || furniturePlacementError != null;
            Color ink = invalid ? Rgb(0x9d3739) : item.Locked ? Muted : Accent;
            furnitureInk.Show(preview.Camera, root, bounds, ink, scale);
            bool handleVisible = furnitureInk.TryHandle(stage, out var handle);
            rotationHandle.gameObject.SetActive(page is not (Page.FurnitureSize or Page.FurniturePosition) && !item.Locked &&
                item.Asset.Entry?.WallMounted != true && handleVisible);
            if (rotationHandle.gameObject.activeSelf)
            {
                rotationHandle.anchoredPosition = (handle - stage.center) / scale;
                RotationHandlePoint = handle;
            }
            // Guide placement needs the current frame's real handle position.
            UpdateFurniturePresentation(item);
        }
    }
}
