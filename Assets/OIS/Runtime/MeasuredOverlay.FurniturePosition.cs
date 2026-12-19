using System;
using System.Globalization;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        MeasuredProject.FurniturePoseEdit furniturePosition;
        TMP_InputField[] furniturePositionFields;
        TextMeshProUGUI furniturePositionFeedback;
        Button applyFurniturePosition;
        PlanPoint furniturePositionCenter;
        double furniturePositionYaw, furniturePositionElevation;
        bool updatingFurniturePosition;

        void OpenFurniturePosition(FurnitureItem item)
        {
            furniturePosition = project.BeginFurniturePose(item.Id);
            if (furniturePosition == null) return;
            furniturePositionCenter = item.Center;
            furniturePositionYaw = item.Yaw;
            furniturePositionElevation = item.Elevation;
            Show(Page.FurniturePosition);
        }

        void FurniturePositionControls()
        {
            if (furniturePosition == null) { Show(Page.Editor); return; }
            PanelSurface(lower);
            Label(lower, "Position & Rotation", 5, 30, 16, Ink, bold: true, inset: 56);
            Label(lower, furniturePosition.Item.Asset.Name, 33, 20, 11, Muted, inset: 56).overflowMode = TextOverflowModes.Truncate;
            Tool(Right(lower, "Close position", 8, 5, 44, 44), MeasuredIcon.Kind.Close, () => Show(Page.Editor));
            var body = SheetBody(334, 56);
            furniturePositionFields = new TMP_InputField[4];
            furniturePositionFields[0] = PositionField(body, "X position", "Position X", 0, 0,
                Measurement.FormatOffset(furniturePositionCenter.X, unit));
            furniturePositionFields[1] = PositionField(body, "Z position", "Position Z", 0, .5f,
                Measurement.FormatOffset(furniturePositionCenter.Z, unit));
            furniturePositionFields[2] = PositionField(body, "Height above floor", "Bottom height", 74, 0,
                Measurement.Format(furniturePositionElevation, unit));
            furniturePositionFields[3] = PositionField(body, "Rotation [°]", "Rotation degrees", 74, .5f,
                furniturePositionYaw.ToString("0.#", CultureInfo.InvariantCulture));
            BindMeasurementKeypad(furniturePositionFields[0], "X position", furniturePositionCenter.X, -100, 100, signed: true);
            BindMeasurementKeypad(furniturePositionFields[1], "Z position", furniturePositionCenter.Z, -100, 100, signed: true);
            BindMeasurementKeypad(furniturePositionFields[2], "Height above floor", furniturePositionElevation, 0, project.State.Height);
            BindNumberKeypad(furniturePositionFields[3], "Rotation", furniturePositionYaw, 0, 360, 1, " [°]");
            foreach (var field in furniturePositionFields) field.onValueChanged.AddListener(_ => ChangeFurniturePosition());
            ActionAt(body, "Rotate −15°", 151, () => RotatePosition(-15), 0, .5f, inset: 16);
            ActionAt(body, "Rotate +15°", 151, () => RotatePosition(15), .5f, 1, inset: 16);
            ActionAt(body, "Reset position & rotation", 199, ResetFurniturePosition, inset: 16);
            furniturePositionFeedback = Label(body, "", 295, 37, 12, Muted, inset: 16);
            ActionAt(body, "Cancel", 247, () => Show(Page.Editor), 0, .5f, inset: 16);
            applyFurniturePosition = ActionAt(body, "Apply", 247, ApplyFurniturePosition, .5f, 1, primary: true, inset: 16);
            RefreshFurniturePosition();
        }

        TMP_InputField PositionField(RectTransform body, string title, string id, float top, float left, string value)
        {
            Label(Top(body, title + " caption", top, 22, 16, left, left + .5f), title, 0, 22, 12, Muted);
            return Input(Top(body, id, top + 23, 44, 16, left, left + .5f), value);
        }

        string ReadFurniturePosition()
        {
            if (furniturePosition == null || furniturePositionFields == null) return "Open Position & Rotation again.";
            if (!Measurement.ReadOffset(furniturePositionFields[0].text, furniturePositionCenter.X, unit, out double x) ||
                !Measurement.ReadOffset(furniturePositionFields[1].text, furniturePositionCenter.Z, unit, out double z))
                return "Enter a valid X and Z position.";
            if (!Measurement.Read(furniturePositionFields[2].text, furniturePositionElevation, unit, out double height) ||
                !double.IsFinite(height) || height < 0 || height > project.State.Height)
                return "Enter a height between the floor and ceiling.";
            string displayedYaw = furniturePositionFields[3].text;
            double yaw = furniturePositionYaw;
            if (displayedYaw != yaw.ToString("0.#", CultureInfo.InvariantCulture) &&
                !double.TryParse(displayedYaw, NumberStyles.Float, CultureInfo.InvariantCulture, out yaw))
                return "Enter a rotation from 0° to 360°.";
            if (!double.IsFinite(yaw) || yaw < 0 || yaw > 360) return "Enter a rotation from 0° to 360°.";
            furniturePositionCenter = new PlanPoint(x, z);
            furniturePositionYaw = yaw == 360 ? 0 : yaw;
            furniturePositionElevation = height;
            return null;
        }

        void ChangeFurniturePosition() { if (!updatingFurniturePosition) RefreshFurniturePosition(); }
        void RotatePosition(double step)
        {
            if (ReadFurniturePosition() != null) return;
            furniturePositionYaw = (furniturePositionYaw + step + 360) % 360;
            furniturePositionFields[3].SetTextWithoutNotify(furniturePositionYaw.ToString("0.#", CultureInfo.InvariantCulture));
            RefreshFurniturePosition();
        }

        void ResetFurniturePosition()
        {
            var item = furniturePosition.Item;
            furniturePositionCenter = item.Center; furniturePositionYaw = item.Yaw; furniturePositionElevation = item.Elevation;
            updatingFurniturePosition = true;
            furniturePositionFields[0].SetTextWithoutNotify(Measurement.FormatOffset(item.Center.X, unit));
            furniturePositionFields[1].SetTextWithoutNotify(Measurement.FormatOffset(item.Center.Z, unit));
            furniturePositionFields[2].SetTextWithoutNotify(Measurement.Format(item.Elevation, unit));
            furniturePositionFields[3].SetTextWithoutNotify(item.Yaw.ToString("0.#", CultureInfo.InvariantCulture));
            updatingFurniturePosition = false;
            RefreshFurniturePosition();
        }

        void RefreshFurniturePosition()
        {
            if (page != Page.FurniturePosition || !furniturePositionFeedback || !applyFurniturePosition) return;
            string error = ReadFurniturePosition();
            if (error == null) error = project.ShowFurniturePosePreview(furniturePosition, furniturePositionCenter,
                rotationRing ? rotationRing.Yaw : furniturePositionYaw, furniturePositionElevation);
            furniturePositionFeedback.text = error ?? "";
            furniturePositionFeedback.color = error == null ? Muted : Rgb(0x9d3739);
            applyFurniturePosition.interactable = error == null;
        }

        void ApplyFurniturePosition()
        {
            if (ReadFurniturePosition() != null) { RefreshFurniturePosition(); return; }
            if (project.ApplyFurniturePose(furniturePosition, furniturePositionCenter, furniturePositionYaw, furniturePositionElevation))
                Show(Page.Editor);
            else RefreshFurniturePosition();
        }

        void ClearFurniturePosition(bool restore = true)
        {
            project.CancelFurniturePose(furniturePosition, restore);
            furniturePosition = null; furniturePositionFields = null;
            furniturePositionFeedback = null; applyFurniturePosition = null;
        }
    }
}
