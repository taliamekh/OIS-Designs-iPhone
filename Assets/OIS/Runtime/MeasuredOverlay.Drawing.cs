using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        enum DrawingTool { Draw, Anchor, Length, Placement }
        DrawingTool drawingTool;
        string drawingId;
        int drawingStart = -1, drawingAnchor = -1, drawingEdge = -1;
        readonly Stack<RoomDraft> drawingUndo = new();
        RoomDraft drawingBefore, drawingPreview, dragOrigin;
        int drawingEndpoint = -1;
        IReadOnlyList<PlanWall> DrawingWalls => project.IsOpen && !DrawingNewLevel ? project.Walls : null;

        void PrepareDrawing()
        {
            if (drawingId == project.Draft.Id) return;
            drawingId = project.Draft.Id;
            drawingUndo.Clear();
            drawingStart = drawingAnchor = drawingEdge = -1;
            drawingBefore = drawingPreview = dragOrigin = null;
            drawingTool = DrawingTool.Draw;
        }

        void SetDrawingTool(DrawingTool tool)
        {
            drawingTool = tool;
            drawingStart = -1;
            drawingEdge = Math.Clamp(drawingEdge, -1, project.Draft.Edges.Count - 1);
            if (drawingEdge < 0) drawingEdge = project.Draft.Edges.Count - 1;
            if (drawingAnchor < 0) drawingAnchor = project.Draft.Anchors.Count - 1;
            project.ClearStatus();
            Show(Page.Draw);
        }

        bool CorrectDrawing(RoomDraft next)
        {
            var before = project.Draft;
            if (ReferenceEquals(before, next)) return true;
            if (!project.CorrectDraft(before, next)) return false;
            drawingUndo.Push(before);
            return true;
        }

        void UndoDrawing()
        {
            if (drawingUndo.Count > 0)
            {
                if (!project.CorrectDraft(project.Draft, drawingUndo.Peek())) return;
                drawingUndo.Pop();
            }
            else if (!project.RemoveCorner()) return;
            drawingStart = -1;
            drawingEdge = project.Draft.Edges.Count - 1;
            drawingAnchor = project.Draft.Anchors.Count - 1;
            Show(Page.Draw);
        }

        void FinishDrawing()
        {
            if (!project.FinishOutline()) return;
            drawingStart = -1;
            preview.SetToolBounds(null);
            Show(project.Draft == null ? Page.Editor : Page.Dimensions);
        }

        void BeginDrawingGesture(Vector2 point)
        {
            drawingBefore = project.Draft;
            drawingPreview = dragOrigin = null;
            drawingEndpoint = -1;
            if (drawingTool == DrawingTool.Placement)
                drawingEndpoint = HitEndpoint(point, drawingBefore.Corners);
            else if (drawingTool == DrawingTool.Anchor)
            {
                int hit = HitEndpoint(point, drawingBefore.Anchors.Select(pin => drawingBefore.Corners[pin.Node]).ToArray());
                if (hit >= 0) drawingEndpoint = drawingBefore.Anchors[hit].Node;
            }
            else if (drawingTool == DrawingTool.Draw)
            {
                // Empty-space drags pan. Any existing endpoint or wall can
                // supply the start of a drag without modifying the saved draft.
                var snapped = SnapDrawing(drawingBefore, startPoint);
                bool onWall = drawingBefore.Edges.Any(edge => PlanGeometry.DistanceToSegment(snapped,
                    drawingBefore.Corners[edge.A], drawingBefore.Corners[edge.B]) < PlanGeometry.Epsilon) ||
                    DrawingWalls?.Any(w => !w.Removed &&
                        PlanGeometry.DistanceToSegment(snapped, w.A, w.B) < PlanGeometry.Epsilon) == true;
                if (onWall || drawingBefore.Corners.Contains(snapped))
                    WallDrawing.TryPoint(drawingBefore, snapped, DrawingWalls, out dragOrigin, out drawingEndpoint, out _);
            }
        }

        PlanPoint SnapDrawing(RoomDraft draft, PlanPoint raw, int start = -1, int moving = -1) =>
            WallDrawing.SnapDraft(draft, raw, DrawingWalls, WallSnapRadius(), start, moving);

        bool DragDrawingEndpoint(Vector2 point)
        {
            if (drawingEndpoint < 0 || drawingBefore == null) return false;
            drawingPreview = null;
            if (!stage.Contains(point) || !preview.TryFloorPoint(point, out var world)) return true;
            var at = new PlanPoint(world.x, world.z);
            string error;
            if (drawingTool == DrawingTool.Draw)
            {
                if (dragOrigin == null) return true;
                var end = SnapDrawing(dragOrigin, at, drawingEndpoint);
                WallDrawing.TryConnect(dragOrigin, drawingEndpoint, end, DrawingWalls, out drawingPreview, out error);
            }
            else
            {
                if (!drawingBefore.Anchors.Any(pin => pin.Node == drawingEndpoint))
                    at = SnapDrawing(drawingBefore, at, moving: drawingEndpoint);
                WallDrawing.TryMoveCorner(drawingBefore, drawingEndpoint, at, out drawingPreview, out error, DrawingWalls);
            }
            if (project.Status != (error ?? "")) project.Report(error ?? "");
            return true;
        }

        void EndDrawingGesture(bool canceled)
        {
            var before = drawingBefore;
            var edited = drawingPreview;
            int endpoint = drawingEndpoint;
            drawingBefore = drawingPreview = dragOrigin = null;
            drawingEndpoint = -1;
            if (canceled || before == null || !ReferenceEquals(before, project.Draft)) return;
            if (planDragged)
            {
                if (edited == null || !CorrectDrawing(edited)) return;
                drawingStart = -1;
                drawingEdge = edited.Edges.Count - 1;
                drawingAnchor = Array.FindIndex(edited.Anchors.ToArray(), pin => pin.Node == endpoint);
            }
            else if (drawingTool == DrawingTool.Draw)
            {
                var point = SnapDrawing(before, startPoint, drawingStart);
                if (drawingStart < 0)
                {
                    if (!WallDrawing.TryPoint(before, point, DrawingWalls, out var placed, out int node, out var error))
                    { project.Report(error); return; }
                    if (!CorrectDrawing(placed)) return;
                    drawingStart = node;
                }
                else if (point.Equals(before.Corners[drawingStart])) drawingStart = -1;
                else
                {
                    if (!WallDrawing.TryConnect(before, drawingStart, point, DrawingWalls, out var connected, out var error))
                    { project.Report(error); return; }
                    if (!CorrectDrawing(connected)) return;
                    drawingEdge = connected.Edges.Count - 1;
                    drawingStart = -1;
                }
            }
            else if (drawingTool == DrawingTool.Anchor)
            {
                if (endpoint < 0)
                {
                    var point = SnapDrawing(before, startPoint);
                    if (!WallDrawing.TryPoint(before, point, DrawingWalls, out var placed, out endpoint, out var error))
                    { project.Report(error); return; }
                    if (placed.Anchors.Count == before.Anchors.Count)
                    { project.Report("Tap between the ends of a wall."); return; }
                    if (!CorrectDrawing(placed)) return;
                }
                drawingAnchor = Array.FindIndex(project.Draft.Anchors.ToArray(), pin => pin.Node == endpoint);
            }
            else if (drawingTool == DrawingTool.Length)
            {
                int edge = HitDraftEdge(pressPoint);
                if (edge < 0) return;
                drawingEdge = edge;
            }
            else return;
            project.ClearStatus();
            Show(Page.Draw);
        }

        int HitDraftEdge(Vector2 point)
        {
            int best = -1;
            float closest = 25 * scale;
            for (int edge = 0; edge < project.Draft.Edges.Count; edge++)
            {
                var (start, end) = project.Draft.Span(edge);
                var a = ScreenPlan(start); var b = ScreenPlan(end);
                float distance = Mathf.Min(ScreenDistance(point, start, end),
                    Vector2.Distance(point, (a + b) / 2 + new Vector2(-(b - a).normalized.y, (b - a).normalized.x) * 23 * scale));
                if (distance > closest) continue;
                closest = distance; best = edge;
            }
            return best;
        }

        void ShowDrawingAnnotations(List<MeasuredPlanInk.Outline> shapes, Color grid)
        {
            var draft = drawingPreview ?? project.Draft;
            var corners = draft.Corners;
            var segments = new List<MeasuredWallAnnotations.Segment>();
            int active = drawingTool == DrawingTool.Anchor ? drawingAnchor : -1;
            if (drawingPreview != null && drawingTool == DrawingTool.Anchor)
                active = Array.FindIndex(draft.Anchors.ToArray(), pin => pin.Node == drawingEndpoint);
            int host = -1;
            if (active >= 0 && active < draft.Anchors.Count)
            {
                var pin = draft.Anchors[active];
                host = pin.Wall;
                var (a, b) = pin.Span(draft);
                var p = corners[pin.Node];
                segments.Add(new(a, p, "A  " + Measure((p - a).Length), true));
                segments.Add(new(p, b, Measure((b - p).Length) + "  B", true));
            }
            for (int i = 0; i < draft.Edges.Count; i++)
            {
                var (a, b) = draft.Span(i);
                shapes.Add(new(new[] { a, b }, Accent));
                if (i != host) segments.Add(new(a, b, Measure((b - a).Length),
                    drawingTool == DrawingTool.Length && i == drawingEdge));
            }
            planInk.Show(preview.Camera, shapes, corners, Accent, grid, Ink, project.LevelOffset, connectCorners: false);
            var handles = drawingTool == DrawingTool.Placement ? corners :
                draft.Anchors.Select(pin => corners[pin.Node]).ToArray();
            if (drawingStart >= 0 && drawingStart < corners.Count)
                handles = handles.Append(corners[drawingStart]).ToArray();
            wallAnnotations.Show(preview.Camera, segments, handles, unit, Accent, Ink, project.LevelOffset);
        }
    }
}
