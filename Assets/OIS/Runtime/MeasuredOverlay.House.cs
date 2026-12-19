using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        RoomView houseReturn = RoomView.Orbit;
        LevelPlacement levelPlacement;
        bool choosingFloor;
        bool? duplicateOutline;

        void OpenDemoHouse()
        {
            var demo = project.HomeStore.ForProject("phase11-demo");
            if (demo.HasDraft) { OpenDraft(demo); return; }
            try
            {
                if (demo.HasSave ? project.OpenSaved(demo) : project.CreateHouse(demo, HouseFixture.Load()))
                    Show(Page.Editor);
            }
            catch (System.IO.InvalidDataException error)
            {
                project.Report(error.Message);
            }
        }

        bool CanTogglePlanReference => project.HasPlanReference && preview.View == RoomView.Plan;

        // Keep the reference row in place across changes to view and active level.
        bool HasReferenceRow => project.Levels.Any(level => System.Guid.TryParseExact(level.SourceTag, "N", out _));

        float LevelListHeight
        {
            get
            {
                float height = (preview.View == RoomView.Walk ? 160 : 258) + (HasReferenceRow ? 49 : 0);
                foreach (var level in project.Levels) height += (1 + level.Plan.Rooms.Count) * 50;
                return height;
            }
        }

        void LevelList(RectTransform body)
        {
            bool walk = preview.View == RoomView.Walk;
            bool house = preview.View == RoomView.House;
            float y = 3;
            foreach (var level in project.Levels)
            {
                bool active = !house && level.Id == project.ActiveLevel.Id;
                string elevation = Measurement.FormatOffset(level.Elevation, unit) +
                    (unit == MeasurementUnit.Metres ? " m" : "");
                ActionAt(body, level.Name + " · " + elevation, y, () =>
                {
                    if (house) preview.SetView(houseReturn);
                    if (project.SelectLevel(level.Id))
                    {
                        if (!walk) preview.ResetEditingCamera();
                        Show(Page.Levels);
                    }
                }, primary: active, id: "Choose level " + level.Id);
                y += 50;
                foreach (var room in level.Plan.Rooms)
                {
                    ActionAt(body, room.Name, y, () =>
                    {
                        if (preview.View == RoomView.House) preview.SetView(houseReturn);
                        if (project.SelectLevel(level.Id) && project.SelectRoom(room.Id))
                        {
                            if (!walk) preview.ResetEditingCamera();
                            Show(Page.Levels);
                        }
                    }, primary: active && room.Id == project.ActiveRoom.Id, inset: 26, id: $"Choose room {level.Id}/{room.Id}");
                    y += 50;
                }
            }
            Label(body, "More options", y + 10, 36, 18, Ink, true, 16, center: true);
            y += 56;
            bool details = !walk && !house && project.Editable;
            ActionAt(body, "Other designs", y, CloseRoom, 0, details ? .5f : 1, id: "Projects");
            if (details) ActionAt(body, "Room details", y, () => Show(Page.Context), .5f, 1, id: "Room");
            y += 49;
            if (!walk)
            {
                ActionAt(body, "House overview", y, () =>
                {
                    if (!house) houseReturn = preview.View;
                    SetView(house ? houseReturn : RoomView.House);
                }, 0, .55f, primary: house, id: house ? "Exit overview" : "House overview");
                ActionAt(body, "Cutaway", y, () =>
                {
                    project.SetCutaway(!project.Cutaway);
                    Show(Page.Levels);
                }, .55f, 1, primary: project.Cutaway);
                y += 49;
                ActionAt(body, house ? "Reset house view" : "Reset floor view", y, () =>
                {
                    scroll.StopMovement();
                    preview.Fit(house ? RoomFit.House : RoomFit.Floor);
                });
                y += 49;
            }

            if (project.Editable)
            {
                ActionAt(body, "Add level", y, () => LevelForm(true), 0, .5f);
                ActionAt(body, "Edit alignment", y, () => LevelForm(false), .5f, 1);
            }
            else if (project.Recovered)
                Label(body, "Recovered project", y, 44, 13, Muted, inset: 12, center: true);
            y += 50;

            if (HasReferenceRow)
                ActionAt(body, "Plan reference", y, () =>
                {
                    referenceHidden = !referenceHidden;
                    Show(Page.Levels);
                }, primary: CanTogglePlanReference && !referenceHidden,
                    id: referenceHidden ? "Show plan reference" : "Hide plan reference").interactable = CanTogglePlanReference;
        }

        void LevelForm(bool add)
        {
            if (!project.Editable || project.Draft != null) return;
            var levels = project.Levels;
            levelPlacement = add ? new LevelPlacement($"Level {levels.Count + 1}",
                levels.Max(level => level.Elevation + level.Plan.Rooms.Max(room => room.Interior.Height)) + .15,
                project.ActiveLevel.Alignment) : null;
            ShowLevelMethods();
        }

        void ShowLevelMethods()
        {
            choosingFloor = false;
            project.ClearStatus();
            Show(Page.LevelDetails);
        }

        void LevelDetails()
        {
            if (choosingFloor)
            {
                var levels = project.Levels;
                void CopyFloor(string sourceId, bool outline)
                {
                    if (!project.DuplicateLevel(sourceId, levelPlacement, outline)) return;
                    if (project.DesigningLevel)
                    {
                        creatingName = project.Draft.Name;
                        OpenDraftPage();
                    }
                    else Show(Page.Editor);
                }
                void ChooseCopy(bool? outline)
                {
                    if (outline.HasValue && levels.Count == 1)
                    {
                        CopyFloor(levels[0].Id, outline.Value);
                        return;
                    }
                    duplicateOutline = outline;
                    project.ClearStatus();
                    Show(Page.LevelDetails);
                }
                if (!duplicateOutline.HasValue)
                {
                    var choices = FullPage("Duplicate floor", levels.Count == 1 ? 160 : 116, ShowLevelMethods);
                    ActionAt(choices, "Duplicate all rooms", 8, () => ChooseCopy(false), inset: 16);
                    ActionAt(choices, "Duplicate house outline", 60, () => ChooseCopy(true), inset: 16);
                    if (levels.Count == 1) Status(choices, 108, 48);
                    return;
                }
                bool outlineOnly = duplicateOutline.Value;
                var list = FullPage("Duplicate floor", 70 + levels.Count * 52, () => ChooseCopy(null));
                for (int i = 0; i < levels.Count; i++)
                {
                    var source = levels[i];
                    var button = ActionAt(list, $"Floor {i + 1} · {source.Name}", 12 + i * 52, () =>
                        CopyFloor(source.Id, outlineOnly), inset: 16, id: $"Duplicate floor {i + 1}");
                    button.GetComponentInChildren<TMP_Text>().richText = false;
                }
                Status(list, 16 + levels.Count * 52, 48);
                return;
            }

            var active = project.ActiveLevel;
            bool add = levelPlacement != null;
            double elevation = levelPlacement?.Elevation ?? active.Elevation;
            var alignment = levelPlacement?.Alignment ?? active.Alignment;
            var body = FullPage(add ? "Add level" : "Edit level", add ? 552 : 342, () => Show(Page.Levels));
            Label(body, "Level name", 8, 22, 12, Muted, inset: 16, center: true);
            var nameField = Input(Top(body, "Level name input", 31, 44, 16), levelPlacement?.Name ?? active.Name);
            nameField.characterLimit = 32;
            nameField.richText = nameField.textComponent.richText = false;
            var y = SignedField(body, "Elevation", 82, elevation);
            var x = SignedField(body, "X alignment", 156, alignment.X, 0, .5f);
            var z = SignedField(body, "Z alignment", 156, alignment.Z, .5f, 1);
            if (add)
            {
                Method("Create room", 238, () => Show(Page.RoomType));
                Method("Draw a floor plan", 290, () =>
                {
                    creatingName = "Room";
                    if (project.StartDraft(creatingName, RoomShape.Drawn, levelPlacement)) OpenDraftPage();
                });
                Method("Upload floor plan", 342, ChoosePlanSource);
                Method("Scan Room", 394, StartScan);
                Method("Duplicate floor", 446, () =>
                {
                    choosingFloor = true;
                    duplicateOutline = null;
                    Show(Page.LevelDetails);
                });
            }
            else ActionAt(body, "Apply level", 238, () => Choose(null), primary: true, inset: 16);
            Status(body, add ? 494 : 286, 50);

            void Method(string title, float row, System.Action start) =>
                ActionAt(body, title, row, () => Choose(start), inset: 16);

            void Choose(System.Action start)
            {
                if (!Measurement.ReadOffset(y.text, elevation, unit, out double newY) ||
                    !Measurement.ReadOffset(x.text, alignment.X, unit, out double newX) ||
                    !Measurement.ReadOffset(z.text, alignment.Z, unit, out double newZ))
                {
                    project.Report("Enter valid elevation and X/Z measurements.");
                    return;
                }
                var offset = new PlanPoint(newX, newZ);
                string newName = nameField.text.Trim();
                if (!add)
                {
                    if (project.EditLevel(newName, newY, offset)) Show(Page.Editor);
                    return;
                }
                var target = new LevelPlacement(newName, newY, offset);
                if (target.Validate() is string error) { project.Report(error); return; }
                if (project.HasDraft) { project.Report("Resume the existing room draft first."); return; }
                if (project.Levels.Count >= MeasuredLevel.MaxLevels)
                { project.Report("This house has the maximum number of levels."); return; }
                levelPlacement = target;
                project.ClearStatus();
                start();
            }
        }

        TMPro.TMP_InputField SignedField(RectTransform body, string name, float row, double start, float left = 0, float right = 1)
        {
            var field = Field(body, name, row, start, left, right);
            field.SetTextWithoutNotify(Measurement.FormatOffset(start, unit));
            double limit = name == "Elevation" ? MeasuredLevel.MaxElevation : 10000;
            BindMeasurementKeypad(field, name, start, -limit, limit, signed: true);
            return field;
        }
    }
}
