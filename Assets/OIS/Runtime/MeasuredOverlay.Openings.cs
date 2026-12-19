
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
        readonly struct OpeningSize
        {
            public readonly double Width, Height, Sill;
            public OpeningSize(double width, double height, double sill) => (Width, Height, Sill) = (width, height, sill);
        }

        static readonly OpeningKind[] DoorKinds = { OpeningKind.SingleSwing, OpeningKind.DoubleSwing,
            OpeningKind.SurfaceSliding, OpeningKind.PocketSliding, OpeningKind.Doorway };
        readonly Dictionary<OpeningKind, (OpeningSize size, bool atStart, bool intoRoom)> lastOpening = new();
        OpeningKind openingKind;
        OpeningSize openingSize;
        bool windowsOnly, repeatOpening, editOpening, atStart, intoRoom;
        PlanWall openingWall;
        WallFace openingFace;
        WallOpening originalOpening;
        PlanOpening openingProposal;
        TextMeshProUGUI openingFeedback;
        Button placeOpening;
        TMP_InputField[] openingFields, cornerFields;
        TextMeshProUGUI[] openingReadings;
        double openingOffset, initialGestureOffset;
        Vector2 openingPress;
        PlanPoint openingPressWorld;
        bool openingDragged, invalidOpeningSize;
        int invalidOpeningCorners;
        PlanWall gestureWall;
        Vector2 lastOpeningPress;
        string openingError, openingNotice;
        string openingId;
        RoomView openingReturn;
        OpeningCasingStyle openingCasing = OpeningCasingStyle.Flat;
        string openingVisualStyleId;
        bool openingReanchor, openingPointerActive, openingPointerReanchored, openingPointerPlan;
        double openingPressElevation, openingPressOffset, initialGestureSill;
        PlanOpening openingPointerBefore;
        PlanWall openingPointerWallBefore;
        WallFace openingPointerFaceBefore;
        MeasuredProject.OpeningPreview openingPreview;

        internal bool OpeningEditorActive => page == Page.OpeningPlacement && project.Editable && preview.View != RoomView.House;
        internal PlanOpening OpeningProposal => openingProposal;

        internal static string OpeningName(OpeningKind kind) => kind switch
        {
            OpeningKind.SingleSwing => "Single swing",
            OpeningKind.DoubleSwing => "Double swing",
            OpeningKind.SurfaceSliding => "Surface sliding",
            OpeningKind.PocketSliding => "Pocket sliding",
            OpeningKind.Doorway => "Open doorway",
            _ => "Window"
        };

        void OpenOpeningChoices(bool windows, bool anchored = false)
        {
            if (!anchored) { paletteAnchorFloor = null; paletteAnchorWall = null; }
            windowsOnly = windows;
            openingReturn = preview.View;
            ChooseOpening(windows ? OpeningKind.Window : OpeningKind.SingleSwing, false);
            Show(Page.OpeningChoices);
        }

        void ChooseOpening(OpeningKind kind, bool refresh)
        {
            openingKind = kind;
            if (!lastOpening.TryGetValue(kind, out var saved))
            {
                saved = (kind switch
                {
                    OpeningKind.Window => new OpeningSize(1.20, 1.05, .90),
                    OpeningKind.DoubleSwing => new OpeningSize(1.60, 2.10, 0),
                    _ => new OpeningSize(.90, 2.10, 0)
                }, true, true);
            }
            (openingSize, atStart, intoRoom) = saved;
            openingCasing = OpeningCasingStyle.Flat;
            openingVisualStyleId = null;
            if (refresh) Show(Page.OpeningChoices);
        }

        void OpeningChoices()
        {
            openingFields = cornerFields = null;
            openingReadings = null;
            var choices = windowsOnly ? OpeningPalettePresets.AllWindows : OpeningPalettePresets.AllDoors;
            var content = FullPage(windowsOnly ? "Windows" : "Doors", OpeningVisualPalette.PreferredHeight + 66,
                () => Show(Page.Build), "Build");
            var host = Top(content, "Opening choices", 8, OpeningVisualPalette.PreferredHeight, 14);
            OpeningVisualPalette.Attach(host, font, choices, ChooseOpeningPalettePreset);
            ActionAt(content, windowsOnly ? "Edit existing window" : "Edit existing door",
                OpeningVisualPalette.PreferredHeight + 16, () => BeginOpeningPlacement(true), inset: 14,
                id: "Edit existing opening").interactable = project.Walls.Any(wall =>
                    wall.Cuts.Any(cut => (cut.Opening.Kind == OpeningKind.Window) == windowsOnly));
        }

        string RepeatLabel() => repeatOpening ? "Keep placing: on" : "Keep placing: off";

        TMP_InputField[] OpeningSizeFields(RectTransform body, float top)
        {
            var width = Field(body, "Width", top, openingSize.Width, 0, windowsOnly ? .3333f : .5f);
            var height = Field(body, "Height", top, openingSize.Height, windowsOnly ? .3333f : .5f, windowsOnly ? .6667f : 1);
            return windowsOnly ? new[] { width, height, Field(body, "Sill height", top, openingSize.Sill, .6667f, 1) }
                : new[] { width, height };
        }

        bool ReadOpeningSize(out OpeningSize size)
        {
            size = openingSize;
            double sill = 0;
            if (!Measurement.Read(openingFields[0].text, size.Width, unit, out double width) ||
                !Measurement.Read(openingFields[1].text, size.Height, unit, out double height) ||
                (windowsOnly && !Measurement.Read(openingFields[2].text, size.Sill, unit, out sill)))
                return project.Report("Enter valid opening dimensions.");
            if (!(width >= .30 && width <= RoomState.MaximumSpan && height >= .30 &&
                height <= RoomState.MaximumHeight && sill >= 0 && sill <= RoomState.MaximumHeight))
                return project.Report("Check the opening width, height and sill.");
            size = new OpeningSize(width, height, sill);
            return true;
        }

        void OpeningDiagram(RectTransform tile, OpeningKind kind)
        {
            var icon = Top(tile, "Opening illustration", 8, 45);
            Stroke(-35, -9, -14, -9, Ink, 4);
            Stroke(14, -9, 35, -9, Ink, 4);
            switch (kind)
            {
                case OpeningKind.SingleSwing:
                    DrawSwing(-14, 28, 1);
                    break;
                case OpeningKind.DoubleSwing:
                    DrawSwing(-14, 14, 1);
                    DrawSwing(14, 14, -1);
                    break;
                case OpeningKind.SurfaceSliding:
                    Stroke(-14, -1, 32, -1, Accent);
                    Stroke(19, 6, 32, 6, Accent);
                    Stroke(28, 10, 32, 6, Accent);
                    Stroke(28, 2, 32, 6, Accent);
                    break;
                case OpeningKind.PocketSliding:
                    Stroke(0, -9, 29, -9, Accent);
                    Stroke(17, -3, 33, -3, Accent);
                    Stroke(17, -15, 33, -15, Accent);
                    Stroke(33, -3, 33, -15, Accent);
                    break;
                case OpeningKind.Window:
                    Stroke(-14, -6, 14, -6, Accent);
                    Stroke(-14, -12, 14, -12, Accent);
                    Stroke(0, -6, 0, -12, Accent);
                    goto default;
                default:
                    Stroke(-14, -15, -14, -3, Accent);
                    Stroke(14, -15, 14, -3, Accent);
                    break;
            }

            void DrawSwing(float hinge, float radius, float direction)
            {
                Stroke(hinge, -9, hinge, -9 + radius, Accent);
                var previous = new Vector2(hinge + direction * radius, -9);
                for (int i = 1; i <= 10; i++)
                {
                    float angle = i * Mathf.PI / 20;
                    var point = new Vector2(hinge + direction * radius * Mathf.Cos(angle), -9 + radius * Mathf.Sin(angle));
                    Stroke(previous.x, previous.y, point.x, point.y, Accent);
                    previous = point;
                }
            }

            void Stroke(float x, float y, float endX, float endY, Color tint, float weight = 1.6f)
            {
                var first = new Vector2(x, y);
                var last = new Vector2(endX, endY);
                var center = (first + last) / 2;
                var delta = last - first;
                var size = new Vector2(delta.magnitude, weight) / 2;
                var line = Place(icon, "Diagram stroke", Vector2.one / 2, Vector2.one / 2, center - size, center + size);
                line.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
                Fill(line, tint);
            }
        }

        void BeginOpeningPlacement(bool editing)
        {
            editOpening = editing;
            ClearOpeningTarget();
            openingNotice = "";
            project.ClearStatus();
            Show(Page.OpeningPlacement);
        }

        void CloseOpenings()
        {
            ClearOpeningTarget();
            project.ClearStatus();
            Show(Page.Editor);
        }

        void ClearOpeningTarget()
        {
            openingAdvanced = false;
            project.CancelOpeningPreview(openingPreview);
            openingPreview = null;
            openingPointerActive = openingReanchor = openingPointerReanchored = false;
            openingWall = null;
            openingProposal = null;
            originalOpening = null;
            openingId = Guid.NewGuid().ToString("N");
            openingError = null;
            invalidOpeningCorners = 0;
            invalidOpeningSize = false;
        }

        void OpeningPlacement()
        {
            Header(windowsOnly ? "Window" : "Door", CloseOpenings, "Build", backName: "Cancel");
            var done = Right(layout, "Done", FloatMargin + 12, FloatMargin + 11, 64, 44);
            Control(done, CloseOpenings);
            Label(done, "Done", 0, 44, 14, Ink, center: true);
            topInset = HeaderHeight;
            if (preview.View == RoomView.Plan) MakePlanInk();
            MakeOpeningGuides();
            float toolbarY = topInset + FloatMargin + 5;
            undo = Tool(Left(layout, "Undo", FloatMargin, toolbarY, 44, 44), Kind.Undo, () => UndoOpening(false));
            redo = Tool(Left(layout, "Redo", FloatMargin + 49, toolbarY, 44, 44), Kind.Redo, () => UndoOpening(true));

            bool advanced = OpeningAdvancedDimensionsOpen;
            bool saved = editOpening && originalOpening != null;
            float contentHeight = advanced ? (openingWall == null ? 53 : 96 * openingWall.Faces.Count + 440) : 1;
            var sheet = PlanToolSheet("Opening controls", contentHeight, 154);
            sheetPreferred = (advanced ? 342 : 155) + PhoneLayout.SheetBottomPadding;
            var art = Left(lower, "Selected opening preview", 12, 7, editOpening ? 136 : 80, 70);
            // The stage already shows the posed wall cut. This matching-style
            // preview is a geometry sample, without a competing input target.
            var sample = new OpeningPaletteChoice(openingKind, openingVisualStyleId, OpeningName(openingKind),
                Math.Max(.30, openingSize.Width), Math.Max(.35, openingSize.Height));
            art.gameObject.AddComponent<OpeningGeometryThumbnail>().Configure(sample);
            var commit = Right(lower, "Commit opening", 12, 9, 107, 44);
            placeOpening = Control(commit, CommitOpening, primary: true);
            Label(commit, editOpening ? "Apply" : "Add", 0, 44, 14, OnSolid, center: true);
            if (!editOpening)
                OpeningCancelAction(Right(lower, "Opening cancel slot", 126, 9, 88, 44), 0, CloseOpenings, inset: 0);
            ActionAt(lower, "Advanced dimensions", 80, ToggleOpeningAdvancedDimensions, 0, saved ? .56f : .60f,
                inset: 12, id: "Advanced opening dimensions").GetComponentInChildren<TMP_Text>().fontSize = 12;
            ActionAt(lower, "Reanchor", 80, () =>
            {
                openingReanchor = true;
                openingNotice = "Choose a wall.";
                UpdateOpeningFeedback();
            }, saved ? .56f : .60f, saved ? .80f : 1, inset: 12, id: "Reanchor opening").interactable = openingWall != null;
            if (saved)
                ActionAt(lower, "Delete", 80, DeleteSelectedOpening, .80f, 1, inset: 12,
                    id: "Delete opening").GetComponentInChildren<TMP_Text>().fontSize = 12;
            openingFeedback = Label(lower, "", 126, 27, 12, Ink, inset: 12);
            cornerFields = null;
            openingReadings = null;
            openingFields = null;

            if (openingWall != null)
            {
                if (advanced)
                {
                    cornerFields = new TMP_InputField[openingWall.Faces.Count];
                    openingReadings = new TextMeshProUGUI[openingWall.Faces.Count];
                    for (int i = 0; i < cornerFields.Length; i++)
                    {
                        int index = i;
                        var face = DisplayFace(i);
                        float y = i * 96;
                        string corner = i == 0 ? "A" : "B";
                        cornerFields[i] = Field(sheet, "From " + face.Room.Name + " corner " + corner, y, 0);
                        openingReadings[i] = Label(sheet, "", y + 68, 23, 12, Muted, inset: 16);
                        cornerFields[i].onValueChanged.AddListener(value => ReadCorner(index, value));
                    }
                    float settingsTop = 96 * cornerFields.Length;
                    openingFields = OpeningSizeFields(sheet, settingsTop);
                    foreach (var field in openingFields) field.onValueChanged.AddListener(_ => ReadPlacementSize());
                    var cut = CurrentCut();
                    float actionY = settingsTop + 75;
                    if (!windowsOnly)
                    {
                        ActionAt(sheet, "Type: " + OpeningName(openingKind), actionY, () =>
                        {
                            openingKind = DoorKinds[(Array.IndexOf(DoorKinds, openingKind) + 1) % DoorKinds.Length];
                            if (openingKind == OpeningKind.Doorway) openingVisualStyleId = null;
                            Show(Page.OpeningPlacement);
                        }, inset: 14, id: "Opening motion type");
                        actionY += 49;
                    }
                    if (openingKind == OpeningKind.SingleSwing || cut.Slides)
                    {
                        ActionAt(sheet, (cut.Slides ? "Slide " : "Hinge ") + (atStart ? "toward corner A" : "away from corner A"),
                            actionY, () => ChangeHanding(false), inset: 14, id: "Opening direction");
                        actionY += 49;
                    }
                    if (cut.Swing || openingKind == OpeningKind.SurfaceSliding)
                    {
                        ActionAt(sheet, (cut.Swing ? "Swing into " : "Panel on ") + MotionSideName(),
                            actionY, () => ChangeHanding(true), inset: 14, id: "Opening side");
                        actionY += 49;
                    }
                    var styles = OpeningStyleVisuals.StylesFor(openingKind);
                    if (styles.Count > 0)
                    {
                        string name = styles.FirstOrDefault(style => style.Id == openingVisualStyleId)?.Name ?? "Original";
                        ActionAt(sheet, "Style: " + name, actionY, () =>
                        {
                            int index = -1;
                            for (int i = 0; i < styles.Count; i++) if (styles[i].Id == openingVisualStyleId) index = i;
                            openingVisualStyleId = index + 1 < styles.Count ? styles[index + 1].Id : null;
                            Show(Page.OpeningPlacement);
                        }, inset: 14, id: "Opening visual style");
                        actionY += 49;
                    }
                    ActionAt(sheet, (windowsOnly ? "Frame trim: " : "Door trim: ") + openingCasing, actionY, () =>
                    {
                        openingCasing = NextEnum(openingCasing);
                        Show(Page.OpeningPlacement);
                    }, inset: 14, id: "Door trim style");
                    actionY += 49;
                    if (!saved)
                        ActionAt(sheet, RepeatLabel(), actionY, () =>
                        {
                            repeatOpening = !repeatOpening;
                            Show(Page.OpeningPlacement);
                        }, inset: 14, id: "Repeat openings");
                }
                ShowOpeningPreview();
            }
            else
            {
                UpdateOpeningFeedback();
                if (advanced && !editOpening)
                    ActionAt(sheet, RepeatLabel(), 4, () =>
                    {
                        repeatOpening = !repeatOpening;
                        Show(Page.OpeningPlacement);
                    }, inset: 14, id: "Repeat openings");
            }
        }

        void UndoOpening(bool redoStep)
        {
            project.Undo(redoStep);
            ClearOpeningTarget();
            openingNotice = "";
            Show(Page.OpeningPlacement);
        }

        WallFace DisplayFace(int index) => index == 0 ? openingFace :
            openingWall.Faces.First(face => face.Room.Id != openingFace.Room.Id);

        string MotionSideName() => intoRoom ? openingFace.Room.Name :
            openingWall.Faces.FirstOrDefault(face => face.Room.Id != openingFace.Room.Id).Room?.Name ?? "exterior";

        PlanOpening MakeOpening() => PlanOpening.OnWall(openingId, openingWall, openingFace, openingKind,
            openingOffset, openingSize.Width, openingSize.Height, openingSize.Sill, atStart, intoRoom, openingCasing, openingVisualStyleId);

        WallOpening CurrentCut() => new(MakeOpening(), openingWall, openingFace);

        void ShowOpeningPreview(int changedCorner = -1)
        {
            openingProposal = MakeOpening();
            if (openingPreview != null && (openingPreview.Closed || openingPreview.Before != project.Floor))
            {
                openingError = "The opening edit changed. Select the saved opening again.";
                UpdateOpeningFeedback();
                return;
            }
            var cut = CurrentCut();
            openingError = openingProposal.CheckData() ?? cut.CheckFit();
            if (openingError == null) openingError = project.Floor.WithOpening(openingProposal).Validate();
            if (openingPreview == null) openingPreview = project.BeginOpeningPreview();
            string previewError = project.PreviewOpening(openingPreview, openingProposal, openingWall, openingFace);
            if (openingError == null) openingError = previewError;
            if (!openingReanchor) openingNotice = "";
            if (cornerFields != null)
            {
                for (int i = 0; i < cornerFields.Length; i++)
                {
                    var (before, after) = cut.Offsets(DisplayFace(i));
                    if (i != changedCorner && (invalidOpeningCorners & (1 << i)) == 0)
                        cornerFields[i].SetTextWithoutNotify(Measurement.FormatOffset(before, unit));
                    openingReadings[i].text = $"{MeasureSigned(before)}  /  {Measure(cut.Opening.Width)}  /  {MeasureSigned(after)}";
                }
            }
            UpdateOpeningFeedback();
        }

        string MeasureSigned(double value) => value < -PlanGeometry.Epsilon ? "−" + Measure(-value) : Measure(Math.Max(0, value));

        void UpdateOpeningFeedback()
        {
            if (!openingFeedback) return;
            string error = invalidOpeningSize ? "Enter valid opening dimensions." :
                invalidOpeningCorners != 0 ? "Enter a valid distance from the inside corner." : openingError;
            openingFeedback.text = error ?? (openingWall == null ? "Select a wall." : "");
            openingFeedback.color = error == null ? Ink : Rgb(0x9d3739);
            placeOpening.interactable = openingProposal != null && error == null && project.Editable;
        }

        void ReadCorner(int index, string text)
        {
            var cut = CurrentCut();
            var face = DisplayFace(index);
            double before = cut.Offsets(face).before;
            if (!Measurement.ReadOffset(text, before, unit, out double entered))
            {
                invalidOpeningCorners |= 1 << index;
                UpdateOpeningFeedback();
                return;
            }
            invalidOpeningCorners &= ~(1 << index);
            if (index == 0) openingOffset = entered;
            else if (entered != before) openingOffset += before - entered;
            ShowOpeningPreview(index);
        }

        void ReadPlacementSize()
        {
            if (!ReadOpeningSize(out var size))
            {
                invalidOpeningSize = true;
                UpdateOpeningFeedback();
                return;
            }
            invalidOpeningSize = false;
            openingSize = size;
            ShowOpeningPreview();
        }

        void ChangeHanding(bool side)
        {
            if (invalidOpeningSize || invalidOpeningCorners != 0) return;
            if (side) intoRoom = !intoRoom;
            else atStart = !atStart;
            float position = scroll.verticalNormalizedPosition;
            Show(Page.OpeningPlacement);
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = position;
        }

        void CommitOpening()
        {
            if (!placeOpening.IsInteractable()) return;
            if (!project.CommitOpeningPreview(openingPreview))
            {
                openingError = string.IsNullOrEmpty(project.Status) ? "The opening edit is no longer current. Select it again." : project.Status;
                UpdateOpeningFeedback();
                return;
            }
            if (!editOpening) lastOpening[openingKind] = (openingSize, atStart, intoRoom);
            if (editOpening || !repeatOpening)
            {
                ClearOpeningTarget();
                project.ClearStatus();
                Show(Page.Editor);
                return;
            }
            ClearOpeningTarget();
            openingNotice = "Opening added. Tap the next wall.";
            Show(Page.OpeningPlacement);
        }

        void DeleteSelectedOpening()
        {
            if (originalOpening == null || !project.RemoveOpening(originalOpening.Opening.Id)) return;
            ClearOpeningTarget();
            openingNotice = "Opening deleted. Undo restores it.";
            Show(Page.OpeningPlacement);
        }

        bool TryOpeningPoint(Vector2 screen, out PlanPoint point)
        {
            bool hit = preview.TryFloorPoint(screen, out var world);
            point = new PlanPoint(world.x, world.z);
            return hit;
        }

        bool BeginOpeningGesture(Vector2 screen) => BeginOpeningPointer(screen);
        void DragOpening(Vector2 screen) => UpdateOpeningPointer(screen);
        void EndOpeningGesture(bool canceled) => EndOpeningPointer(canceled);

        internal bool BeginOpeningPointer(Vector2 screen)
        {
            if (!OpeningEditorActive) return false;
            openingPointerPlan = preview.View == RoomView.Plan;
            if (openingPointerPlan) return openingPointerActive = BeginPlanOpeningGesture(screen);
            openingPointerBefore = openingWall == null ? null : MakeOpening();
            openingPointerWallBefore = openingWall;
            openingPointerFaceBefore = openingFace;
            openingPointerReanchored = false;

            if (editOpening && openingWall == null)
            {
                if (!TrySelectOpening(screen)) return false;
                openingPointerBefore = MakeOpening();
                openingPointerWallBefore = openingWall;
                openingPointerFaceBefore = openingFace;
            }
            else if (openingWall == null || openingReanchor)
            {
                if (!WallFacePicking.TryPick(project, preview, screen, out var picked, includeOpenings: true)) return false;
                openingPointerReanchored = openingReanchor;
                openingReanchor = false;
                openingWall = picked.Wall;
                openingFace = picked.Face;
                openingOffset = Math.Round((picked.Offset - openingSize.Width / 2) * 100) / 100;
                if (windowsOnly) openingSize = new OpeningSize(openingSize.Width, openingSize.Height,
                    Math.Round((picked.Elevation - openingSize.Height / 2) * 100) / 100);
                invalidOpeningSize = false;
                invalidOpeningCorners = 0;
                Show(Page.OpeningPlacement);
            }
            if (!WallFacePicking.TryProjectToFace(project, preview, screen, openingFace.Room.Id, openingFace.Edge, out var hit)) return false;
            var current = CurrentCut();
            double along = PlanGeometry.Along(new PlanPoint(hit.Point.x, hit.Point.z), openingWall.A, openingWall.Axis);
            if (!openingPointerReanchored && openingPointerBefore != null &&
                (along < current.Start-.08 || along > current.End+.08 || hit.Elevation < current.Bottom-.08 || hit.Elevation > current.Top+.08))
            {
                if (!editOpening || !TrySelectOpening(screen) ||
                    !WallFacePicking.TryProjectToFace(project, preview, screen, openingFace.Room.Id, openingFace.Edge, out hit)) return false;
                openingPointerBefore = MakeOpening();
                openingPointerWallBefore = openingWall;
                openingPointerFaceBefore = openingFace;
            }
            openingPress = screen;
            openingPressOffset = hit.Offset;
            openingPressElevation = hit.Elevation;
            initialGestureOffset = openingOffset;
            initialGestureSill = openingSize.Sill;
            openingDragged = false;
            openingPointerActive = true;
            return true;
        }

        internal void UpdateOpeningPointer(Vector2 screen)
        {
            if (!openingPointerActive || !OpeningEditorActive) return;
            if (openingPointerPlan) { DragPlanOpening(screen); return; }
            openingDragged |= (screen-openingPress).sqrMagnitude > 25 * scale * scale;
            if (!openingDragged || openingWall == null ||
                !WallFacePicking.TryProjectToFace(project, preview, screen, openingFace.Room.Id, openingFace.Edge, out var hit)) return;
            MoveOpeningLocally(initialGestureOffset + Math.Round((hit.Offset-openingPressOffset)*100)/100,
                windowsOnly ? initialGestureSill + Math.Round((hit.Elevation-openingPressElevation)*100)/100 : 0);
            // Project to the captured room-side plane only. Crossing a corner or
            // another wall does not silently replace its wall/room identity.
            ShowOpeningPreview();
            if (windowsOnly && openingFields?.Length == 3)
                openingFields[2].SetTextWithoutNotify(Measurement.FormatOffset(openingSize.Sill, unit));
        }

        internal void EndOpeningPointer(bool canceled)
        {
            if (!openingPointerActive) return;
            openingPointerActive = false;
            if (openingPointerPlan) { EndPlanOpeningGesture(canceled); return; }
            if (canceled)
            {
                if (openingPointerBefore == null) ClearOpeningTarget();
                else RestoreOpeningDraft(openingPointerBefore, openingPointerWallBefore, openingPointerFaceBefore);
                Show(Page.OpeningPlacement);
                return;
            }
            if (!editOpening || !(openingDragged || openingPointerReanchored) || openingError != null ||
                invalidOpeningSize || invalidOpeningCorners != 0) return;
            if (!project.CommitOpeningPreview(openingPreview))
            {
                openingError = string.IsNullOrEmpty(project.Status) ? "The opening edit is no longer current. Select it again." : project.Status;
                UpdateOpeningFeedback();
                return;
            }
            var saved = project.Walls.SelectMany(wall => wall.Cuts).FirstOrDefault(cut => cut.Opening.Id == openingId);
            if (saved != null) SelectOpening(saved);
        }

        internal bool TrySelectOpening(Vector2 screen)
        {
            if (page is not (Page.Editor or Page.OpeningPlacement)) return false;
            if (!project.Editable || project.Draft != null || preview.View == RoomView.House) return false;
            WallOpening cut;
            if (preview.View == RoomView.Plan)
            {
                if (!TryOpeningPoint(screen, out var point)) return false;
                var wall = NearestOpeningWall(point);
                if (wall == null) return false;
                double along = PlanGeometry.Along(point, wall.A, wall.Axis);
                cut = wall.Cuts.FirstOrDefault(opening => along >= opening.Start-.08 && along <= opening.End+.08);
            }
            else
            {
                if (!OpeningScreenPicking.TryPick(project, preview, screen, out cut)) return false;
            }
            if (cut == null) return false;
            SelectOpening(cut);
            return true;
        }

        void SelectOpening(WallOpening cut)
        {
            if (originalOpening?.Opening.Id != cut.Opening.Id) openingAdvanced=false;
            openingReturn = preview.View;
            ClearOpeningTarget();
            editOpening = true;
            windowsOnly = cut.Opening.Kind == OpeningKind.Window;
            originalOpening = cut;
            RestoreOpeningDraft(cut.Opening, cut.Wall, cut.Anchor);
            openingNotice = "";
            Show(Page.OpeningPlacement);
        }

        void RestoreOpeningDraft(PlanOpening opening, PlanWall wall, WallFace face)
        {
            openingWall = wall;
            openingFace = face;
            openingId = opening.Id;
            openingKind = opening.Kind;
            openingCasing = opening.Casing;
            openingVisualStyleId = opening.VisualStyleId;
            openingSize = new OpeningSize(opening.Width, opening.Height, opening.Sill);
            (openingOffset, atStart, intoRoom) = (opening.Offset, opening.AtStart, opening.IntoAnchorRoom);
            invalidOpeningSize = false;
            invalidOpeningCorners = 0;
        }

        bool BeginPlanOpeningGesture(Vector2 screen)
        {
            if (!TryOpeningPoint(screen, out openingPressWorld)) return false;
            openingPress = lastOpeningPress = screen;
            initialGestureOffset = openingOffset;
            openingDragged = false;
            gestureWall = NearestOpeningWall(openingPressWorld);
            return gestureWall != null;
        }

        void DragPlanOpening(Vector2 screen)
        {
            openingDragged |= (screen - openingPress).sqrMagnitude > 25;
            if (!openingDragged) return;
            if (openingWall == null || openingWall != gestureWall)
            {
                preview.PanScene(lastOpeningPress, screen);
                lastOpeningPress = screen;
                return;
            }
            if (!TryOpeningPoint(screen, out var point)) return;
            double distance = PlanPoint.Dot(point - openingPressWorld, openingWall.Axis);
            openingOffset = initialGestureOffset + Math.Round((openingFace.Forward ? distance : -distance) * 100) / 100;
            ShowOpeningPreview();
        }

        void EndPlanOpeningGesture(bool canceled)
        {
            if (!openingDragged && !canceled) PickOpeningWall(openingPressWorld);
            if (openingDragged && canceled && openingWall == gestureWall && openingWall != null)
            {
                openingOffset = initialGestureOffset;
                ShowOpeningPreview();
            }
        }

        PlanWall NearestOpeningWall(PlanPoint point)
        {
            double tolerance = preview.Camera.orthographicSize * 2 / Mathf.Max(1, preview.Camera.pixelHeight) * 22;
            return project.Walls.Where(wall => !wall.Removed).Select(wall => (wall, distance: PlanGeometry.DistanceToSegment(point, wall.A, wall.B)))
                .Where(item => item.distance <= tolerance).OrderBy(item => item.distance).FirstOrDefault().wall;
        }

        internal void PickOpeningWall(PlanPoint point)
        {
            var wall = NearestOpeningWall(point);
            if (wall == null) return;
            invalidOpeningSize = false;
            invalidOpeningCorners = 0;
            double along = PlanGeometry.Along(point, wall.A, wall.Axis);
            if (openingReanchor)
            {
                openingWall = wall;
                openingFace = wall.Faces.FirstOrDefault(face => face.Room.Id == project.ActiveRoom.Id);
                if (openingFace.Room == null) openingFace = wall.Faces[0];
                openingReanchor = false;
                var span = WallOpening.Span(wall, openingFace);
                openingOffset = Math.Round(((openingFace.Forward ? along-span.low : span.high-along)-openingSize.Width/2)*100)/100;
                Show(Page.OpeningPlacement);
                return;
            }
            if (editOpening)
            {
                var cut = wall.Cuts.FirstOrDefault(item => along >= item.Start - .08 && along <= item.End + .08 &&
                    (item.Opening.Kind == OpeningKind.Window) == windowsOnly);
                if (cut != null)
                {
                    SelectOpening(cut);
                    return;
                }
                if (openingWall != wall || originalOpening == null) return;
            }
            else
            {
                openingWall = wall;
                openingFace = wall.Faces.FirstOrDefault(face => face.Room.Id == project.ActiveRoom.Id);
                if (openingFace.Room == null) openingFace = wall.Faces[0];
            }
            var (low, high) = WallOpening.Span(wall, openingFace);
            double fromCorner = openingFace.Forward ? along - low : high - along;
            openingOffset = Math.Round((fromCorner - openingSize.Width / 2) * 100) / 100;
            Show(Page.OpeningPlacement);
        }

        void AddOpeningInk(List<MeasuredPlanInk.Outline> shapes)
        {
            foreach (var cut in project.Walls.SelectMany(wall => wall.Cuts))
            {
                if (page == Page.OpeningPlacement && cut.Opening.Id == originalOpening?.Opening.Id) continue;
                AddMotion(cut, Muted, .05f);
            }
            if (page != Page.OpeningPlacement || openingWall == null || openingProposal == null) return;
            var pending = new WallOpening(openingProposal, openingWall, openingFace);
            Color tint = openingError == null ? Accent : Rgb(0x9d3739);
            var target = tint;
            target.a = .16f;
            shapes.Add(new(pending.Band(0, openingWall.Length, -.10, .10), tint, target));
            if (openingProposal.CheckData() != null) return;
            shapes.Add(new(pending.Band(pending.Start, pending.End, -.078, .078), tint, Surface));
            AddMotion(pending, tint, .18f);
            for (int i = 0; i < openingWall.Faces.Count; i++)
            {
                var face = DisplayFace(i);
                var (low, high) = WallOpening.Span(openingWall, face);
                double normal = (face.Forward ? 1 : -1) * .24;
                var first = pending.Point(face.Forward ? low : high, normal);
                var last = pending.Point(face.Forward ? high : low, normal);
                var near = pending.Point(face.Forward ? pending.Start : pending.End, normal);
                var far = pending.Point(face.Forward ? pending.End : pending.Start, normal);
                shapes.Add(new(new[] { first, near }, tint, dashed: true));
                shapes.Add(new(new[] { far, last }, tint, dashed: true));
                shapes.Add(new(new[] { first }, tint, label: Measure((near-first).Length), labelAt: (first+near)*.5));
            }
            // Exterior openings still have a second corner for hinge and travel direction.
            if (!openingWall.Shared)
            {
                var (low, high) = WallOpening.Span(openingWall, openingFace);
                var end = pending.Point(openingFace.Forward ? high : low, (openingFace.Forward ? 1 : -1) * .24);
                var far = pending.Point(openingFace.Forward ? pending.End : pending.Start, (openingFace.Forward ? 1 : -1) * .24);
                shapes.Add(new(new[] { end }, tint, label: Measure((end-far).Length), labelAt: (end+far)*.5));
            }

            void AddMotion(WallOpening opening, Color color, float alpha)
            {
                var wash = color;
                wash.a = alpha;
                foreach (var motion in opening.Motion())
                    shapes.Add(new(motion, color, wash, dashed: opening.Slides));
                if (opening.Opening.Kind == OpeningKind.Window && page == Page.OpeningPlacement)
                    shapes.Add(new(opening.Band(opening.Start, opening.End, -.05, .05), color, wash));
            }
        }
    }
}
