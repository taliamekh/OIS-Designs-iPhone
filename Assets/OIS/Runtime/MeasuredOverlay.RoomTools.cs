using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Kind = Ois.RoomPreview.MeasuredIcon.Kind;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        static readonly string[] RoomNames =
            { "Living room", "Kitchen", "Dining room", "Bedroom", "Bathroom", "Office", "Children’s room", "Entry", "Utility" };
        string creatingName = "Room";
        MeasuredPlanInk planInk;
        MeasuredProject.RoomMove move;
        RoomView toolReturn;
        PlanPoint offset, startOffset, startPoint;
        Vector2 pressPoint, lastPoint;
        bool planDragged;
        PlanRoom placing;
        FloorPlan proposedFloor;
        Button applyOffset;
        TMP_InputField[] offsetFields;
        string placementError;

        internal bool HasPlanTool => page is Page.Draw or Page.PlaceRoom or Page.MoveRoom or Page.OpeningPlacement or Page.WallEdit
            or Page.Preset or Page.EditDimension or Page.Dimensions;

        void RoomTypes()
        {
            bool addRoom = project.IsOpen && levelPlacement == null;
            var body = FullPage(addRoom ? "Add room" : "Room type", addRoom ? 715 : 590,
                () => Show(levelPlacement != null ? Page.LevelDetails : addRoom ? Page.Build : Page.NewProject));
            if (addRoom)
            {
                Entry(body, "Whole floor plan", 15, 67, Kind.Layout,
                    () => PickRoomType("Room"));
                Label(body, "Room type", 95, 32, 15, Ink, true, 16, center: true);
            }
            for (int i = 0; i < RoomNames.Length; i++)
            {
                var name = RoomNames[i];
                float left = (i % 2) * .5f;
                var tile = Top(body, name, (addRoom ? 127 : 15) + (i / 2) * 114, 102, 13, left, left + .5f);
                Control(tile, () => PickRoomType(name));
                Icon(Top(tile, "Room type icon", 14, 26), name switch
                {
                    "Living room" or "Bedroom" => Kind.Bench,
                    "Dining room" or "Kitchen" => Kind.Table,
                    "Entry" => Kind.Door,
                    _ => Kind.Room
                }, Accent, 25);
                Label(tile, name, 56, 35, 14, Ink, inset: 8, center: true);
            }
        }

        void PickRoomType(string name)
        {
            creatingName = name;
            Show(Page.Shape);
        }

        void ShapeTile(RectTransform body, string title, RoomShape shape, float y, float left)
        {
            var tile = Top(body, title, y, 91, 13, left, left + .5f);
            Control(tile, () =>
            {
                if (!project.StartDraft(creatingName, shape, levelPlacement)) return;
                OpenDraftPage();
            });
            var diagram = Top(tile, "Shape diagram", 12, 35);
            if (shape is RoomShape.Rectangle or RoomShape.Square)
            {
                float width = shape == RoomShape.Square ? 34 : 60;
                Fill(Place(diagram, "Room outline", new(.5f, 0), new(.5f, 1),
                    new(-width / 2, 0), new(width / 2, 0)), Accent);
                Fill(Place(diagram, "Clear interior", new(.5f, 0), new(.5f, 1),
                    new(2 - width / 2, 2), new(width / 2 - 2, -2)), Surface);
            }
            else
            {
                Vector2[] points = shape is RoomShape.TShape or RoomShape.UShape or RoomShape.Trapezoid
                    ? RoomShapeProfiles.Points(shape, 56, 34).Select(p => new Vector2((float)p.X, (float)p.Z)).Concat(new[] { new Vector2((float)RoomShapeProfiles.Points(shape, 56, 34)[0].X, (float)RoomShapeProfiles.Points(shape, 56, 34)[0].Z) }).ToArray()
                    : shape == RoomShape.LShape
                    ? new[] { new Vector2(-26, -16), new(26, -16), new(26, 1), new(0, 1), new(0, 16), new(-26, 16), new(-26, -16) }
                    : new[] { new Vector2(-29, -10), new(-15, 15), new(20, 10), new(30, -13) };
                for (int i = 1; i < points.Length; i++)
                {
                    var a = points[i - 1];
                    var b = points[i];
                    var center = (a + b) / 2;
                    var delta = b - a;
                    var stroke = Place(diagram, "Wall stroke", Vector2.one / 2, Vector2.one / 2,
                        center - new Vector2(delta.magnitude / 2, 1), center + new Vector2(delta.magnitude / 2, 1));
                    stroke.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
                    Fill(stroke, Accent);
                }
            }
            Label(tile, title, 52, 29, 14, Ink, center: true);
        }

        void OpenDraft() => OpenDraft(null);

        void OpenDraft(RoomSaveStore source)
        {
            if (!(source == null ? project.ResumeDraft() : project.ResumeDraft(source))) return;
            creatingName = project.Draft.Name;
            OpenDraftPage();
        }

        void OpenDraftPage()
        {
            levelPlacement = project.DraftLevel;
            choosingFloor = false;
            if (project.Draft.Proposed == null)
            {
                preview.SetView(RoomView.Plan);
                Show(Page.Draw);
                FitTool();
            }
            else if (project.Draft.Corners.Count == 0)
            {
                preview.SetView(RoomView.Plan);
                Show(Page.Preset);
                FitTool();
            }
            else Show(Page.Dimensions);
        }

        void BackFromDimensions()
        {
            preview.SetToolBounds(null);
            if (project.Draft == null) Show(Page.Build);
            else if (project.Draft.Shape == RoomShape.Drawn)
            {
                preview.SetView(RoomView.Plan);
                Show(Page.Draw);
                FitTool();
            }
            else if (project.DiscardDraft()) Show(Page.Shape);
        }

        bool ReadDimensions(out double width, out double depth, out double height)
        {
            var room = startingDimensions;
            bool validWidth = Measurement.Read(inputs[0].text, room.Width, unit, out width);
            bool validDepth = Measurement.Read(inputs[1].text, room.Depth, unit, out depth);
            bool validHeight = Measurement.Read(inputs[2].text, room.Height, unit, out height);
            return validWidth && validDepth && validHeight || project.Report("Enter three valid measurements.");
        }

        void ConnectedResizeOption(RectTransform body, ISet<string> joined)
        {
            var option = Top(body, "Resize connected layout", 253, 44, 16);
            var state = Label(Right(option, "Connected resize state", 10, 0, 30, 44), "Off", 0, 44, 12, Muted, center: true);
            Control(option, () =>
            {
                resizeConnectedLayout = !resizeConnectedLayout;
                state.text = resizeConnectedLayout ? "On" : "Off";
            });
            Label(Span(option, "Connected resize label", 48, 48), "Resize connected layout", 0, 44, 13, Ink, center: true);
            var affected = Label(body, "", 301, joined.Count * 23, 12, Muted, inset: 24, center: true);
            void RefreshAffected()
            {
                if (!Measurement.Read(inputs[0].text, startingDimensions.Width, unit, out double width) ||
                    !Measurement.Read(inputs[1].text, startingDimensions.Depth, unit, out double depth))
                {
                    affected.text = "Enter valid spans to see the affected rooms.";
                    return;
                }
                affected.text = string.Join("\n", project.AffectedConnectedRoomNames(width, depth));
            }
            inputs[0].onValueChanged.AddListener(_ => RefreshAffected());
            inputs[1].onValueChanged.AddListener(_ => RefreshAffected());
            RefreshAffected();
        }

        void SaveDimensionsDraft()
        {
            if (!ReadDimensions(out double width, out double depth, out double height)) return;
            var room = project.SizeDraft(width, depth, height);
            if (room != null && project.PreviewDraft(room)) SuspendDraft();
        }

        void SuspendDraft()
        {
            drawingStart = -1;
            drawingTool = DrawingTool.Draw;
            preview.SetToolBounds(null);
            project.SuspendDraft();
            Show(Page.Projects);
        }

        void DrawOutline()
        {
            PrepareDrawing();
            Header("Draw floor plan", () =>
            {
                if (!project.DiscardDraft()) return;
                preview.SetToolBounds(null);
                Show(levelPlacement == null ? Page.Shape : Page.LevelDetails);
            }, creatingName);
            MakePlanInk();
            topInset = HeaderHeight;
            DrawingControls();
        }

        void RoomContext(RectTransform body)
        {
            if (project.Floor.Rooms.Count == 1)
            {
                Label(body, project.ActiveRoom.Name + " · " + project.ActiveLevel.Name, 1, 26, 14, Ink, true, 14);
                Label(body, RoomSize(), 30, 26, 13, Muted, inset: 14);
                return;
            }
            Label(body, RoomSize(), 1, 24, 13, Muted, inset: 14);
            for (int i = 0; i < project.Floor.Rooms.Count; i++)
            {
                var room = project.Floor.Rooms[i];
                ActionAt(body, room.Name, 32 + i * 47, () =>
                {
                    if (project.SelectRoom(room.Id)) Show(Page.Editor);
                }, primary: room == project.ActiveRoom, inset: 13, id: "Select " + room.Name).interactable =
                    project.Editable;
            }
        }

        void StartMove()
        {
            move = project.BeginMove();
            if (move == null) return;
            toolReturn = preview.View;
            preview.SetView(RoomView.Plan);
            project.ShowMoveReference(false);
            ResetOffset();
            Show(Page.MoveRoom);
            FitTool();
        }

        void MoveRoom()
        {
            string title = move.Rooms.Count == 1 ? "Move room" : "Move connected rooms";
            Header(title, CloseMove);
            DrawOffsetTool("Apply move", CloseMove, () =>
            {
                if (project.Move(move, offset)) CloseMove();
            });
        }

        void CloseMove()
        {
            move = null;
            preview.SetToolBounds(null);
            project.ShowMoveReference(true);
            project.ClearStatus();
            preview.SetView(toolReturn);
            Show(Page.Editor);
        }

        void Placement()
        {
            placing = project.Draft.Proposed;
            ResetOffset();
            Header("Place room", ReturnToDraftDimensions, placing.Name);
            DrawOffsetTool("Add room", ReturnToDraftDimensions, () =>
            {
                var room = placing.Translate(offset);
                if (!project.AddDraftRoom(room)) return;
                preview.SetToolBounds(null);
                placing = null;
                preview.ResetView();
                Show(Page.Editor);
            });
        }

        void ReturnToDraftDimensions()
        {
            placing = null;
            preview.SetToolBounds(null);
            project.ClearStatus();
            OpenDraftPage();
        }

        void ResetOffset()
        {
            offset = default;
            proposedFloor = null;
            placementError = null;
        }

        void DrawOffsetTool(string action, Action cancel, Action commit)
        {
            MakePlanInk();
            topInset = HeaderHeight;
            var sheet = PlanToolSheet("Offset controls", 174);
            offsetFields = new[] { Field(sheet, "X offset", 9, 0, 0, .5f), Field(sheet, "Z offset", 9, 0, .5f, 1) };
            BindMeasurementKeypad(offsetFields[0], "X offset", offset.X, -10000, 10000, signed: true);
            BindMeasurementKeypad(offsetFields[1], "Z offset", offset.Z, -10000, 10000, signed: true);
            foreach (var field in offsetFields) field.onValueChanged.AddListener(_ => ReadOffsets());
            ActionAt(sheet, "Cancel", 86, cancel, 0, .5f, inset: 13);
            applyOffset = ActionAt(sheet, action, 86, commit, .5f, 1, primary: true, inset: 13);
            Status(sheet, 135, 39);
            ShowOffset();
        }

        RectTransform PlanToolSheet(string name, float contentHeight, float header = 1)
        {
            Tool(Right(layout, "Fit", FloatMargin, topInset + FloatMargin + 5, 44, 44), Kind.Fit, FitTool);
            sheetPreferred = contentHeight + PhoneLayout.SheetBottomPadding + header;
            lower = Bottom(layout, name, 0, sheetPreferred);
            PanelSurface(lower);
            return SheetBody(contentHeight, header);
        }

        void ReadOffsets()
        {
            if (!Measurement.ReadOffset(offsetFields[0].text, offset.X, unit, out double x) ||
                !Measurement.ReadOffset(offsetFields[1].text, offset.Z, unit, out double z) ||
                !new PlanPoint(x, z).IsValid)
            {
                applyOffset.interactable = false;
                project.Report("Enter a valid X and Z offset.");
                return;
            }
            offset = new PlanPoint(x, z);
            ShowOffset();
        }

        void ShowOffset()
        {
            proposedFloor = move != null ? move.Preview(offset) : project.Floor.Add(placing.Translate(offset));
            placementError = proposedFloor.Validate();
            applyOffset.interactable = placementError == null;
            project.Report(placementError ?? "");
        }

        void MakePlanInk()
        {
            var area = Place(layout, "Plan markings", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            area.SetAsFirstSibling();
            area.gameObject.AddComponent<RectMask2D>();
            var graphic = Place(area, "Plan ink", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            planInk = graphic.gameObject.AddComponent<MeasuredPlanInk>();
            planInk.Configure(font);
            MakeWallAnnotations(area);
        }

        void FitTool()
        {
            if (project.Draft == null && page is Page.EditDimension or Page.Dimensions)
            {
                preview.SetToolBounds(null);
                preview.ResetView();
                return;
            }
            var points = new List<PlanPoint>();
            if (project.Floor != null && !project.DesigningLevel)
                points.AddRange(project.Floor.Rooms.SelectMany(room => room.Reference()));
            if (EditingPreset)
                points.AddRange(project.Draft.Proposed.Reference());
            else if (proposedFloor != null && page is Page.PlaceRoom or Page.MoveRoom)
                points.AddRange(proposedFloor.Rooms.SelectMany(room => room.Reference()));
            if (page == Page.Draw) points.AddRange(project.Draft.Corners);
            if (ReviewingDrawing) points.AddRange(project.Draft.Proposed.Reference());
            if (DrawingNewLevel && points.Count < 2)
                points.AddRange(new PlanPoint[] { new(-2, -1.5), new(2, 1.5) });
            PlanBounds? bounds = points.Count >= 2 ? new PlanBounds(points) : null;
            preview.SetToolBounds(bounds);
            preview.ResetView();
        }

        void UpdatePlanInk()
        {
            if (!planInk || (page == Page.Draw && project.Draft == null)) return;
            PlaceOnStage((RectTransform)planInk.transform.parent);
            var shapes = new List<MeasuredPlanInk.Outline>();
            if (page == Page.WallEdit) { UpdateWallEditInk(shapes); return; }
            var error = Rgb(0x9d3739);
            Color candidate = placementError == null ? Accent : error;
            if (page == Page.MoveRoom)
            {
                foreach (var room in move.Before.Rooms)
                {
                    if (move.Rooms.Contains(room.Id)) shapes.Add(new(room.Reference(), Muted, dashed: true));
                    else shapes.Add(new(room.Reference(), Ink, Warm, room.Name));
                }
                if (proposedFloor != null)
                    foreach (var room in proposedFloor.Rooms.Where(room => move.Rooms.Contains(room.Id)))
                        AddPreviewRoom(room, candidate, shapes);
            }
            else
            {
                if (project.Floor != null && !project.DesigningLevel)
                    foreach (var room in project.Floor.Rooms)
                    {
                        string name = page == Page.OpeningPlacement || project.Floor.Rooms.Count > 1 ? room.Name : "";
                        shapes.Add(new(room.Reference(), page == Page.PlaceRoom ? Ink : Color.clear, label: name));
                    }
                if ((page == Page.Draw || ReviewingDrawing) && DrawingWalls != null)
                    foreach (var wall in DrawingWalls)
                        if (!wall.Removed) shapes.Add(new(new[] { wall.A, wall.B }, Ink));
                if (page == Page.PlaceRoom) AddPreviewRoom(placing.Translate(offset), candidate, shapes);
                if (EditingPreset && project.Draft?.Proposed != null)
                    shapes.Add(new(project.Draft.Proposed.Reference(), Ink, Warm));
            }
            if (ReviewingDrawing) AddPreviewRoom(project.Draft.Proposed, Accent, shapes);
            else if (project.IsOpen && !project.DesigningLevel && page is not (Page.Draw or Page.MoveRoom or Page.PlaceRoom)) AddOpeningInk(shapes);
            var grid = Line;
            // Single-room opening ink shares the existing measurement grid.
            grid.a = planGuides ? 0 : .55f;
            if (page == Page.Draw) ShowDrawingAnnotations(shapes, grid);
            else planInk.Show(preview.Camera, shapes, Array.Empty<PlanPoint>(), Accent, grid, Ink, project.LevelOffset);
        }

        void AddPreviewRoom(PlanRoom room, Color tint, List<MeasuredPlanInk.Outline> shapes)
        {
            var wash = tint;
            wash.a = .15f;
            shapes.Add(new(room.Reference(), tint, wash, room.Name));
            var state = room.Interior;
            if (!state.HasBench) return;
            var at = room.Center + new PlanPoint(state.BenchX, state.BenchZ);
            double yaw = state.BenchYaw * Math.PI / 180;
            var right = new PlanPoint(Math.Cos(yaw), -Math.Sin(yaw)) * (RoomState.BenchWidth / 2);
            var forward = new PlanPoint(Math.Sin(yaw), Math.Cos(yaw)) * (RoomState.BenchDepth / 2);
            shapes.Add(new(new[] { at - right - forward, at + right - forward, at + right + forward, at - right + forward },
                tint, Warm));
        }

        internal bool BeginPlanGesture(Vector2 pt)
        {
            if (previousPlanSheet || page is Page.Preset or Page.EditDimension or Page.Dimensions) return false;
            if (page == Page.OpeningPlacement) return BeginOpeningGesture(pt);
            if (page == Page.WallEdit) return BeginWallEditGesture(pt);
            if (!HasPlanTool || !preview.TryFloorPoint(pt, out var world)) return false;
            var point = new PlanPoint(world.x, world.z);
            if (page != Page.Draw)
            {
                var rooms = page == Page.PlaceRoom ? new[] { placing.Translate(offset) } :
                    proposedFloor.Rooms.Where(room => move.Rooms.Contains(room.Id));
                if (!rooms.Any(room => PlanGeometry.Contains(room.Reference(), point))) return false;
            }
            pressPoint = lastPoint = pt;
            startPoint = point;
            startOffset = offset;
            planDragged = false;
            if (page == Page.Draw) BeginDrawingGesture(pt);
            return true;
        }

        internal void UpdatePlanGesture(Vector2 pt)
        {
            if (!HasPlanTool) return;
            if (page == Page.OpeningPlacement) { DragOpening(pt); return; }
            if (page == Page.WallEdit) { UpdateWallEditGesture(pt); return; }
            planDragged |= (pt - pressPoint).sqrMagnitude >= 25 * scale * scale;
            if (!planDragged) return;
            if (page == Page.Draw)
            {
                if (DragDrawingEndpoint(pt)) return;
                preview.PanScene(lastPoint, pt);
                lastPoint = pt;
                return;
            }
            if (!preview.TryFloorPoint(pt, out var position)) return;
            var change = new PlanPoint(position.x, position.z) - startPoint;
            var next = startOffset + new PlanPoint(Math.Round(change.X, 2), Math.Round(change.Z, 2));
            if (!next.IsValid || (next - offset).Length < PlanGeometry.Epsilon) return;
            offset = page == Page.PlaceRoom ? SnapPlacement(next) : next;
            UpdateOffsetFields();
        }

        internal void EndPlanGesture(bool canceled)
        {
            if (page == Page.OpeningPlacement) { EndOpeningGesture(canceled); return; }
            if (page == Page.WallEdit) { EndWallEditGesture(canceled); return; }
            if (!HasPlanTool) return;
            if (page == Page.Draw)
            {
                EndDrawingGesture(canceled);
                return;
            }
            if (!canceled || !planDragged) return;
            offset = startOffset;
            UpdateOffsetFields();
        }

        void UpdateOffsetFields()
        {
            offsetFields[0].SetTextWithoutNotify(Measurement.FormatOffset(offset.X, unit));
            offsetFields[1].SetTextWithoutNotify(Measurement.FormatOffset(offset.Z, unit));
            ShowOffset();
        }

        PlanPoint SnapPlacement(PlanPoint translation)
        {
            var existing = project.Floor.Rooms.SelectMany(room => room.Reference()).ToArray();
            var outline = placing.Translate(translation).Reference();
            double dx = .12, dz = .12;
            bool snapX = false, snapZ = false;
            foreach (var a in outline)
            foreach (var b in existing)
            {
                if (Math.Abs(a.Z - b.Z) < 8 && Math.Abs(a.X - b.X) < Math.Abs(dx)) { dx = b.X - a.X; snapX = true; }
                if (Math.Abs(a.X - b.X) < 8 && Math.Abs(a.Z - b.Z) < Math.Abs(dz)) { dz = b.Z - a.Z; snapZ = true; }
            }
            return translation + new PlanPoint(snapX ? dx : 0, snapZ ? dz : 0);
        }
    }

    internal sealed class MeasuredOverlayRefresh : MonoBehaviour
    {
        MeasuredProject project;
        Action refresh;

        internal void Configure(MeasuredProject source, Action update)
        {
            project = source;
            refresh = update;
            project.Changed += refresh;
        }

        void OnDisable()
        {
            if (project) project.Changed -= refresh;
        }
    }
}
