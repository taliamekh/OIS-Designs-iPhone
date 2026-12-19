using System;
using Ois.Rooms;
using TMPro;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        bool ReviewingDrawing => page == Page.Dimensions && project.Draft?.Shape == RoomShape.Drawn &&
            project.Draft.Corners.Count > 0;
        bool DrawingNewLevel => (page == Page.Draw || ReviewingDrawing) && project.DesigningLevel;

        void DrawingControls()
        {
            var draft = project.Draft;
            bool showAnchor = drawingTool == DrawingTool.Anchor && drawingAnchor >= 0 && drawingAnchor < draft.Anchors.Count;
            bool showLength = drawingTool == DrawingTool.Length && drawingEdge >= 0 && drawingEdge < draft.Edges.Count;
            float actions = showAnchor || showLength ? 106 : 57;
            var sheet = PlanToolSheet("Drawing controls", actions + 132);
            void ToolButton(string title, string id, DrawingTool tool, int column) =>
                ActionAt(sheet, title, 8, () => SetDrawingTool(tool), column / 4f, (column + 1) / 4f,
                    drawingTool == tool, inset: 9, id: id);
            ToolButton("Draw", "Draw wall", DrawingTool.Draw, 0);
            ToolButton("Anchor", "Anchor", DrawingTool.Anchor, 1);
            ToolButton("Resize", "Resize", DrawingTool.Length, 2);
            ToolButton("Move", "Edit wall placement", DrawingTool.Placement, 3);

            if (showAnchor)
            {
                var anchor = draft.Anchors[drawingAnchor];
                var (a, b) = anchor.Span(draft);
                var point = draft.Corners[anchor.Node];
                double maximum = Math.Max(WallDrawing.MinimumLength, (b - a).Length - WallDrawing.MinimumLength);
                double left = (point - a).Length, right = (b - point).Length;
                ActionAt(sheet, "From A · " + Measure(left), 57, () => EditDrawingValue(sheet, left, maximum, false),
                    0, .5f, id: "From A");
                ActionAt(sheet, "From B · " + Measure(right), 57, () => EditDrawingValue(sheet, right, maximum, true),
                    .5f, 1, id: "From B");
            }
            else if (showLength)
            {
                var (a, b) = draft.Span(drawingEdge);
                double length = (b - a).Length;
                ActionAt(sheet, "Wall length · " + Measure(length), 57,
                    () => EditDrawingValue(sheet, length, RoomState.MaximumSpan * 2, false), id: "Wall length");
            }
            var undoPoint = ActionAt(sheet, "Undo", actions, UndoDrawing, 0, .36f, id: "Undo corner");
            var finish = ActionAt(sheet, "Finish outline", actions, FinishDrawing, .36f, 1, primary: true);
            ActionAt(sheet, "Save draft", actions + 49, SuspendDraft);
            status = Label(sheet, StatusText, actions + 94, 38, 12, Muted, inset: 10, center: true);

            void UpdateActions()
            {
                if (!sheet || project.Draft == null || page != Page.Draw) return;
                undoPoint.interactable = project.Draft.Corners.Count > 0;
                finish.interactable = project.Draft.Edges.Count >= 2;
            }
            sheet.gameObject.AddComponent<MeasuredOverlayRefresh>().Configure(project, UpdateActions);
            UpdateActions();
        }

        // The number keys replace only the bottom controls. There is no modal
        // backdrop, TMP field focus, native keyboard or stage resize.
        void EditDrawingValue(RectTransform sheet, double original, double maximum, bool fromEnd)
        {
            string title = drawingTool == DrawingTool.Length ? "Wall length" : fromEnd ? "From B" : "From A";
            DrawingKeys(sheet, title, new NumericEntryState(original, WallDrawing.MinimumLength, maximum, true, unit), value =>
            {
                RoomDraft next;
                string error;
                bool valid = drawingTool == DrawingTool.Length
                    ? WallDrawing.TrySetLength(project.Draft, drawingEdge, value, out next, out error)
                    : WallDrawing.TryDistance(project.Draft, drawingAnchor, fromEnd, value, out next, out error);
                return valid ? CorrectDrawing(next) : project.Report(error);
            });
        }

        void DrawingKeys(RectTransform sheet, string title, NumericEntryState state, Func<double, bool> apply)
        {
            var draft = project.Draft;
            foreach (Transform child in sheet) child.gameObject.SetActive(false);
            TextMeshProUGUI first = null, second = null;
            var feedback = Label(sheet, "", 200, 38, 12, Muted, center: true, inset: 10);
            UnityEngine.UI.Button done = null;
            ActionAt(sheet, "Cancel", 7, CloseKeys, 0, .23f, id: "Keypad Cancel");
            first = ActionAt(sheet, "", 7, () => { state.SelectInches(false); RefreshValue(); },
                .23f, state.Imperial ? .5f : .77f, id: "Keypad value").GetComponentInChildren<TextMeshProUGUI>();
            if (state.Imperial)
                second = ActionAt(sheet, "", 7, () => { state.SelectInches(true); RefreshValue(); },
                    .5f, .77f, id: "Keypad inches").GetComponentInChildren<TextMeshProUGUI>();
            done = ActionAt(sheet, "Done", 7, () =>
            {
                if (project.Draft != draft || !state.TryRead(out double value, out _)) return;
                if (apply(value)) CloseKeys();
                else feedback.text = project.Status;
            }, .77f, 1, primary: true, id: "Keypad Done");
            var keys = new[] { "1", "2", "3", "⌫", "4", "5", "6", ".", "7", "8", "9", "0" };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                float left = i % 4 / 4f;
                ActionAt(sheet, key == "⌫" ? "Back" : key, 56 + i / 4 * 49,
                    () => { state.Key(key); RefreshValue(); }, left, left + .25f, id: "Key " + key);
            }
            RefreshValue();

            void RefreshValue()
            {
                first.text = (state.First.Length == 0 ? "_" : state.First) + (state.Imperial ? " ft" : " m");
                first.color = state.InchesSelected ? Muted : Accent;
                if (second)
                {
                    second.text = (state.Second.Length == 0 ? "_" : state.Second) + " in";
                    second.color = state.InchesSelected ? Accent : Muted;
                }
                done.interactable = state.TryRead(out _, out string problem);
                feedback.text = problem ?? title;
            }

            void CloseKeys()
            {
                project.ClearStatus();
                Show(page);
            }
        }
    }
}
