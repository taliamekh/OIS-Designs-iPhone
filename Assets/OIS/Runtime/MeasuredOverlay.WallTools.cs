using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        MeasuredWallAnnotations wallAnnotations;

        readonly List<WallEdgeKey> selectedWalls = new();
        FloorPlan wallBefore, wallCandidate;
        RoomView wallReturn;
        bool multipleWalls, wallDragging, wallGestureActive;
        PlanPoint? wallEndpoint;
        PlanPoint wallPressWorld, wallOffset;
        Vector2 wallPressScreen, wallLastScreen;
        TMP_InputField[] wallOffsetFields;
        TMP_InputField wallLengthField;
        string wallError;


        void OpenWallEdit()
        {
            if (!project.IsOpen || !project.Editable || project.Draft != null) return;
            ClearWallEdit();
            wallBefore = project.Floor;
            wallReturn = preview.View;
            preview.SetView(RoomView.Plan);
            Show(Page.WallEdit);
            FitTool();
        }

        void WallEditControls()
        {
            wallBefore ??= project.Floor;
            Header("Edit wall placement", () =>
            {
                var view = wallReturn;
                ClearWallEdit();
                preview.SetToolBounds(null);
                preview.SetView(view);
                Show(Page.Editor);
            });
            MakePlanInk();
            MakePlanDimensions();
            topInset = HeaderHeight;
            var sheet = PlanToolSheet("Wall placement controls", 325);
            ActionAt(sheet, multipleWalls ? "Multiple: On" : "Select multiple", 8, () =>
            { multipleWalls = !multipleWalls; Show(Page.WallEdit); }, 0, .5f, primary: multipleWalls, inset: 13);
            ActionAt(sheet, "Clear selection", 8, () =>
            { selectedWalls.Clear(); ResetWallPreview(); Show(Page.WallEdit); }, .5f, 1, inset: 13);
            wallOffsetFields = new[] { Field(sheet, "Wall X offset", 60, wallOffset.X, 0, .5f),
                Field(sheet, "Wall Z offset", 60, wallOffset.Z, .5f, 1) };
            for (int i = 0; i < 2; i++)
                BindMeasurementKeypad(wallOffsetFields[i], i == 0 ? "Wall X offset" : "Wall Z offset",
                    i == 0 ? wallOffset.X : wallOffset.Z, -10000, 10000, signed: true);
            ActionAt(sheet, "Move walls", 135, MoveSelectedWalls, 0, .5f, primary: true, inset: 13).interactable = selectedWalls.Count > 0;
            ActionAt(sheet, "Delete walls", 135, DeleteSelectedWalls, .5f, 1, inset: 13).interactable = selectedWalls.Count > 0;
            double length = SelectedWallLength();
            wallLengthField = Field(sheet, "Selected wall length", 184, length, 0, .68f);
            wallLengthField.interactable = selectedWalls.Count == 1;
            BindMeasurementKeypad(wallLengthField, "Wall length", length, .03, RoomState.MaximumSpan * 2);
            ActionAt(sheet, "Set length", 207, ResizeSelectedWall, .68f, 1, inset: 13).interactable = selectedWalls.Count == 1;
            ActionAt(sheet, "Undo wall edit", 255, () =>
            { project.Undo(false); ResetWallContext(); Show(Page.WallEdit); }, 0, .5f, inset: 13).interactable = project.CanUndo;
            ActionAt(sheet, "Redo wall edit", 255, () =>
            { project.Undo(true); ResetWallContext(); Show(Page.WallEdit); }, .5f, 1, inset: 13).interactable = project.CanRedo;
            Status(sheet, 300, 23);
        }

        void ResetWallPreview()
        {
            wallCandidate = null;
            wallOffset = default;
            wallError = null;
        }

        void ResetWallContext()
        {
            wallBefore = project.Floor;
            selectedWalls.Clear();
            ResetWallPreview();
        }

        void ClearWallEdit()
        {
            selectedWalls.Clear();
            wallBefore = null;
            ResetWallPreview();
            wallGestureActive = wallDragging = false;
            wallEndpoint = null;
            wallOffsetFields = null;
            wallLengthField = null;
        }

        void RefreshWallEdit()
        {
            if (page != Page.WallEdit || ReferenceEquals(wallBefore, project.Floor)) return;
            ResetWallContext();
        }

        double SelectedWallLength()
        {
            if (selectedWalls.Count != 1 || !selectedWalls[0].IsValid(wallBefore)) return 0;
            var key = selectedWalls[0];
            var points = wallBefore.Rooms.Single(room => room.Id == key.RoomId).Inside();
            return WallEditing.Length(points, key.Edge);
        }

        void MoveSelectedWalls()
        {
            if (!Measurement.ReadOffset(wallOffsetFields[0].text, wallOffset.X, unit, out double x) ||
                !Measurement.ReadOffset(wallOffsetFields[1].text, wallOffset.Z, unit, out double z))
            { project.Report("Enter valid X and Z offsets."); return; }
            if (!WallEditing.TryTranslate(wallBefore, selectedWalls, new(x, z), out var next, out var error))
            { project.Report(error); return; }
            CommitWallEdit(next);
        }

        void ResizeSelectedWall()
        {
            if (selectedWalls.Count != 1) return;
            if (!Measurement.Read(wallLengthField.text, SelectedWallLength(), unit, out double length))
            { project.Report("Enter a valid wall length."); return; }
            if (!WallEditing.TrySetInsideLength(wallBefore, selectedWalls[0], length, out var next, out var error))
            { project.Report(error); return; }
            CommitWallEdit(next);
        }

        void DeleteSelectedWalls()
        {
            var walls = WallEditing.Selection(wallBefore, selectedWalls).Where(wall => !wall.Removed).ToArray();
            if (walls.Length == 0) return;
            var next = wallBefore.WithoutWalls(walls);
            CommitWallEdit(next);
        }

        void CommitWallEdit(FloorPlan next)
        {
            if (!project.ApplyWallEdit(wallBefore, next)) return;
            ResetWallContext();
            Show(Page.WallEdit);
        }

        bool BeginWallEditGesture(Vector2 point)
        {
            if (!preview.TryFloorPoint(point, out var world)) return false;
            if (!ReferenceEquals(wallBefore, project.Floor)) ResetWallContext();
            wallPressScreen = wallLastScreen = point;
            wallPressWorld = new(world.x, world.z);
            wallDragging = false;
            wallGestureActive = true;
            wallEndpoint = null;
            ResetWallPreview();
            var selection = WallEditing.Selection(wallBefore, selectedWalls);
            var endpoints = selection.SelectMany(wall => new[] { wall.A, wall.B }).ToArray();
            int endpoint = HitEndpoint(point, endpoints);
            if (endpoint >= 0) wallEndpoint = endpoints[endpoint];
            return true;
        }

        void UpdateWallEditGesture(Vector2 point)
        {
            if (!wallGestureActive) return;
            wallDragging |= (point - wallPressScreen).sqrMagnitude >= 25 * scale * scale;
            if (!wallDragging) return;
            var selection = WallEditing.Selection(wallBefore, selectedWalls);
            bool moveWall = selection.Any(wall => ScreenDistance(wallPressScreen, wall.A, wall.B) <= 22 * scale);
            if (!wallEndpoint.HasValue && !moveWall)
            {
                preview.PanScene(wallLastScreen, point);
                wallLastScreen = point;
                return;
            }
            if (!preview.TryFloorPoint(point, out var world)) return;
            var at = new PlanPoint(world.x, world.z);
            bool valid;
            if (wallEndpoint is PlanPoint endpoint)
            {
                var fixedPoints = wallBefore.Rooms.SelectMany(room => room.Reference())
                    .Where(p => (p - endpoint).Length > PlanGeometry.Epsilon).ToArray();
                var target = WallDrawing.Snap(at, fixedPoints, radius: WallSnapRadius());
                valid = WallEditing.TryMoveEndpoint(wallBefore, endpoint, target, out wallCandidate, out wallError);
            }
            else
            {
                var delta = at - wallPressWorld;
                wallOffset = new(Math.Round(delta.X, 2), Math.Round(delta.Z, 2));
                valid = WallEditing.TryTranslate(wallBefore, selectedWalls, wallOffset, out wallCandidate, out wallError);
                if (wallOffsetFields != null)
                {
                    wallOffsetFields[0].SetTextWithoutNotify(Measurement.FormatOffset(wallOffset.X, unit));
                    wallOffsetFields[1].SetTextWithoutNotify(Measurement.FormatOffset(wallOffset.Z, unit));
                }
            }
            if (!valid) wallCandidate = null;
            project.Report(wallError ?? "");
        }

        void EndWallEditGesture(bool canceled)
        {
            if (!wallGestureActive) return;
            wallGestureActive = false;
            if (!canceled && wallDragging && wallCandidate != null) CommitWallEdit(wallCandidate);
            else if (!canceled && !wallDragging)
            {
                var wall = HitSavedWall(wallPressScreen);
                if (wall != null)
                {
                    var key = WallEditing.Key(wall);
                    var covered = WallEditing.Selection(wallBefore, selectedWalls);
                    if (multipleWalls)
                    {
                        if (covered.Any(other => other.Faces.Any(face => key.Matches(face))))
                            selectedWalls.RemoveAll(selected => WallEditing.Selection(wallBefore, new[] { selected })
                                .Any(other => other.Faces.Any(face => key.Matches(face))));
                        else selectedWalls.Add(key);
                    }
                    else { selectedWalls.Clear(); selectedWalls.Add(key); }
                }
                else if (!multipleWalls) selectedWalls.Clear();
                ResetWallPreview();
                Show(Page.WallEdit);
            }
            else ResetWallPreview();
            wallEndpoint = null;
            wallDragging = false;
        }

        PlanWall HitSavedWall(Vector2 point) => wallBefore.Walls().Where(wall => !wall.Removed)
            .Select(wall => (wall, distance: ScreenDistance(point, wall.A, wall.B)))
            .Where(item => item.distance <= 22 * scale).OrderBy(item => item.distance).Select(item => item.wall).FirstOrDefault();


        int HitEndpoint(Vector2 point, IReadOnlyList<PlanPoint> points)
        {
            int best = -1;
            float closest = 23 * scale;
            for (int i = 0; i < points.Count; i++)
            {
                float distance = Vector2.Distance(point, ScreenPlan(points[i]));
                if (distance > closest) continue;
                closest = distance; best = i;
            }
            return best;
        }

        Vector2 ScreenPlan(PlanPoint point) => preview.Camera.WorldToScreenPoint(project.LevelOffset + MeasuredGeometry.World(point));
        float ScreenDistance(Vector2 point, PlanPoint a, PlanPoint b)
        {
            var start = ScreenPlan(a); var edge = ScreenPlan(b) - start;
            float t = edge.sqrMagnitude < .001f ? 0 : Mathf.Clamp01(Vector2.Dot(point - start, edge) / edge.sqrMagnitude);
            return Vector2.Distance(point, start + edge * t);
        }
        double WallSnapRadius()
        {
            float perMetre = Vector2.Distance(ScreenPlan(default), ScreenPlan(new(1, 0)));
            return Math.Clamp(18 * Math.Max(.001f, scale) / Math.Max(1, perMetre), .04, .30);
        }

        void MakeWallAnnotations(RectTransform area)
        {
            var rect = Place(area, "Wall dimensions and endpoints", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            wallAnnotations = rect.gameObject.AddComponent<MeasuredWallAnnotations>();
            wallAnnotations.Configure(font);
        }


        void UpdateWallEditInk(List<MeasuredPlanInk.Outline> shapes)
        {
            var floor = wallCandidate ?? wallBefore;
            if (floor == null) return;
            var selection = WallEditing.Selection(floor, selectedWalls).Where(wall => !wall.Removed).ToArray();
            var visible = floor.Walls().Where(wall => !wall.Removed).ToArray();
            foreach (var wall in visible)
                shapes.Add(new(new[] { wall.A, wall.B }, selection.Any(other => other.Faces.Any(face =>
                    wall.Faces.Any(current => current.Room.Id == face.Room.Id && current.Edge == face.Edge))) ? Accent : Muted));
            var grid = Line; grid.a = .55f;
            planInk.Show(preview.Camera, shapes, Array.Empty<PlanPoint>(), Accent, grid, Ink, project.LevelOffset);
            wallAnnotations.Show(preview.Camera, Array.Empty<MeasuredWallAnnotations.Segment>(),
                selection.SelectMany(wall => new[] { wall.A, wall.B }).ToArray(),
                unit, Accent, Ink, project.LevelOffset);
        }
    }
}
