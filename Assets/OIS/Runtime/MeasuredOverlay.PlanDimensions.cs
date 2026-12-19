using System;
using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        PlanWallDimensions planDimensions;
        FloorPlan dimensionBefore;
        WallEdgeKey? dimensionEdge;
        Page dimensionSource;

        bool EditingPreset => page == Page.Preset || page == Page.EditDimension && project.Draft != null;
        bool CanEditPlanDimension => !ViewOnly && preview.View == RoomView.Plan && !EditorModalOpen &&
            (page is Page.Editor or Page.Preset or Page.EditDimension or Page.WallEdit) &&
            (EditingPreset ? project.Draft?.Proposed != null : project.Editable && project.Draft == null);

        void PresetPlan()
        {
            Header(project.Draft.Name, () =>
            {
                if (!project.DiscardDraft()) return;
                preview.SetToolBounds(null);
                Show(Page.Shape);
            });
            topInset = HeaderHeight;
            dimensionBefore = new FloorPlan(new[] { project.Draft.Proposed });
            MakePlanInk();
            MakePlanDimensions();
            var body = PlanToolSheet("Room controls", 138);
            ActionAt(body, "Edit dimension", 7, EditPlanDimension, 0, .5f);
            ActionAt(body, "Ceiling height\n" + Measure(project.Draft.Proposed.Interior.Height), 7,
                () => OpenDimensionEntry(null), .5f, 1, id: "Ceiling height");
            ActionAt(body, "Save draft", 57, SuspendDraft, 0, .5f);
            bool placingRoom = project.IsOpen && !project.DesigningLevel;
            ActionAt(body, placingRoom ? "Place room" : "Create room", 57, () =>
            {
                if (placingRoom)
                {
                    Show(Page.PlaceRoom);
                    FitTool();
                    return;
                }
                if (!project.AddDraftRoom(project.Draft.Proposed)) return;
                preview.SetToolBounds(null);
                preview.SetView(RoomView.Plan);
                preview.ResetView();
                Show(Page.Editor);
            }, .5f, 1, primary: true);
            Status(body, 103, 35);
        }

        void MakePlanDimensions()
        {
            var clip = Place(layout, "Wall measurements", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            clip.gameObject.AddComponent<RectMask2D>();
            var ink = Place(clip, "Wall dimensions", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            planDimensions = ink.gameObject.AddComponent<PlanWallDimensions>();
            planDimensions.Configure(font);
        }

        void UpdatePlanDimensions()
        {
            if (!planDimensions) return;
            var floor = EditingPreset ? dimensionBefore : page == Page.WallEdit ? wallCandidate ?? wallBefore : project.Floor;
            if (floor == null) return;
            PlaceOnStage((RectTransform)planDimensions.transform.parent);
            planDimensions.Show(preview.Camera, floor, unit, project.LevelOffset, Ink,
                page == Page.EditDimension ? dimensionEdge :
                page == Page.WallEdit && selectedWalls.Count == 1 ? selectedWalls[0] : null);
        }

        internal bool TryPlanDimension(Vector2 point, out WallEdgeKey key)
        {
            key = default;
            return CanEditPlanDimension && planDimensions && planDimensions.TryHit(point, out key);
        }

        void EditPlanDimension()
        {
            if (!CanEditPlanDimension) return;
            var room = EditingPreset ? project.Draft.Proposed : project.ActiveRoom;
            var points = room.Inside();
            var edge = Enumerable.Range(0, points.Length)
                .Where(i => EditingPreset || project.Walls.Any(w => !w.Removed &&
                    w.Faces.Any(f => f.Room.Id == room.Id && f.Edge == i)))
                .OrderByDescending(i => WallEditing.Length(points, i))
                .ThenByDescending(i => points[i].Z + points[(i + 1) % points.Length].Z)
                .DefaultIfEmpty(-1).First();
            if (edge < 0) { project.Report("Select a room with walls."); return; }
            OpenPlanDimension(new WallEdgeKey(room.Id, edge));
        }

        internal void OpenPlanDimension(WallEdgeKey key) => OpenDimensionEntry(key);

        void OpenDimensionEntry(WallEdgeKey? key)
        {
            if (!CanEditPlanDimension) return;
            var floor = EditingPreset ? dimensionBefore : project.Floor;
            if (key.HasValue ? !key.Value.IsValid(floor) : !EditingPreset) return;
            if (page != Page.EditDimension) dimensionSource = page;
            dimensionBefore = floor;
            dimensionEdge = key;
            Show(Page.EditDimension);
        }

        void CyclePlanDimension(int step)
        {
            if (dimensionEdge is WallEdgeKey current && planDimensions &&
                planDimensions.TryAdjacent(current, step, out var next)) OpenPlanDimension(next);
        }

        void DimensionPlan()
        {
            if (EditingPreset)
            {
                MakePlanInk();
                MakePlanDimensions();
            }
            else MakeEditorPlan();

            var room = dimensionEdge is WallEdgeKey key
                ? dimensionBefore.Rooms.Single(r => r.Id == key.RoomId) : project.Draft.Proposed;
            var state = dimensionEdge is WallEdgeKey selected
                ? new NumericEntryState(WallEditing.Length(room.Inside(), selected.Edge), .03, RoomState.MaximumSpan * 2, true, unit)
                : new NumericEntryState(room.Interior.Height, RoomState.MinimumHeight, RoomState.MaximumHeight, true, unit);
            var body = PlanToolSheet("Dimension controls", DimensionKeysHeight);
            DimensionKeys(body, state, dimensionEdge.HasValue ? "" : "Ceiling height",
                () => CloseDimensionEntry(false), length =>
                {
                    if (!CanEditPlanDimension) return "Select the dimension again.";
                    if (!ApplyPlanDimension(length, out string error)) return error;
                    CloseDimensionEntry(true);
                    return null;
                });
        }

        const int DimensionKeysHeight = 291;

        void DimensionKeys(RectTransform body, NumericEntryState state, string title, Action cancel,
            Func<double, string> apply, bool fieldEntry = false)
        {
            string Id(string name) => (fieldEntry ? "Keypad " : "Dimension ") + name;
            TextMeshProUGUI value = null, inches = null, feedback = null;
            Button done = null;
            var display = body;
            if (!fieldEntry && dimensionEdge.HasValue)
            {
                Tool(Left(body, "Previous dimension", 9, 7, 44, 44), MeasuredIcon.Kind.BackChevron, () => CyclePlanDimension(-1));
                Tool(Right(body, "Next dimension", 9, 7, 44, 44), MeasuredIcon.Kind.Chevron, () => CyclePlanDimension(1));
                display = Span(body, "Wall value", 51, 51);
            }
            value = ActionAt(display, "", 7, () => SelectUnit(false), 0, state.Imperial ? .5f : 1, id: Id("value"))
                .GetComponentInChildren<TextMeshProUGUI>();
            inches = state.Imperial ? ActionAt(display, "", 7, () => SelectUnit(true), .5f, 1, id: Id("inches"))
                .GetComponentInChildren<TextMeshProUGUI>() : null;
            string[] keys = { "1", "2", "3", "⌫", "4", "5", "6", ".", "7", "8", "9", "0" };
            for (int i = 0; i < keys.Length; i++)
            {
                string digit = keys[i];
                float left = i % 4 / 4f;
                ActionAt(body, digit == "⌫" ? "Back" : digit, 57 + 49 * (i / 4), () =>
                {
                    state.Key(digit);
                    RefreshValue();
                }, left, left + .25f, id: (fieldEntry ? "Key " : "Dimension key ") + digit);
            }
            feedback = Label(body, "", 200, 38, 12, Muted, inset: 10, center: true);
            ActionAt(body, "Cancel", 240, cancel, 0, state.Signed ? .4f : .5f, id: Id("Cancel"));
            if (state.Signed)
                ActionAt(body, "±", 240, () => { state.Key("±"); RefreshValue(); }, .4f, .6f, id: Id("sign"));
            done = ActionAt(body, "Done", 240, () =>
            {
                if (!state.TryRead(out double length, out _)) return;
                if (apply(length) is not string error) return;
                feedback.text = error;
                feedback.color = Rgb(0x9d3739);
            }, state.Signed ? .6f : .5f, 1, primary: true, id: Id("Done"));
            RefreshValue();

            void SelectUnit(bool minor) { state.SelectInches(minor); RefreshValue(); }
            void RefreshValue()
            {
                value.text = (state.Negative ? "−" : "") + (state.First.Length == 0 ? "_" : state.First) + (state.Imperial ? " ft" : " m");
                value.color = state.InchesSelected ? Muted : Accent;
                if (inches)
                {
                    inches.text = (state.Second.Length == 0 ? "_" : state.Second) + " in";
                    inches.color = state.InchesSelected ? Accent : Muted;
                }
                done.interactable = state.TryRead(out _, out string error);
                feedback.text = error ?? title;
                feedback.color = error == null ? Muted : Rgb(0x9d3739);
            }
        }

        bool ApplyPlanDimension(double length, out string error)
        {
            error = "The plan changed. Select the dimension again.";
            FloorPlan candidate;
            if (dimensionEdge is WallEdgeKey key)
            {
                if (!WallEditing.TrySetInsideLength(dimensionBefore, key, length, out candidate, out error)) return false;
            }
            else
            {
                var room = dimensionBefore.Rooms[0];
                var state = room.Interior;
                candidate = dimensionBefore.Edit(room.Edit(state.Resize(state.Width, state.Depth, length)));
            }
            if (EditingPreset)
            {
                var draft = project.Draft;
                if (draft.Proposed != dimensionBefore.Rooms[0]) return false;
                if (project.PreviewPreset(draft, candidate.Rooms[0])) return true;
            }
            else if (dimensionBefore == project.Floor && project.ApplyWallEdit(dimensionBefore, candidate)) return true;
            error = project.Status;
            return false;
        }

        void CloseDimensionEntry(bool fit)
        {
            bool preset = EditingPreset;
            dimensionBefore = null;
            dimensionEdge = null;
            if (fit && dimensionSource == Page.WallEdit) ResetWallContext();
            Show(dimensionSource);
            if (!fit) return;
            if (preset || dimensionSource == Page.WallEdit) FitTool();
            else preview.ResetView();
        }
    }
}
