using System;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        MeasuredProject.FurnitureResize furnitureResize;
        TMP_InputField[] furnitureSizeInputs;
        readonly double[] furnitureSizeValues = new double[3];
        bool keepFurnitureProportions, updatingFurnitureSize;
        string furnitureSizeProportionError;
        Button applyFurnitureSize, proportionButton;
        TextMeshProUGUI furnitureSizeFeedback;
        RectTransform furnitureSizeHandles;
        RectTransform[] furnitureScaleHandles, furnitureDimensionChips;
        TextMeshProUGUI[] furnitureLiveDimensions;
        Vector2 scalePress, scaleAxisX, scaleAxisZ, scaleAxisHeight;
        readonly double[] scaleStart = new double[3];
        readonly Vector3[] furnitureHandleLocal = new Vector3[9];
        FurnitureItem furnitureDisplayedSize;
        bool scalingWithHandle;

        void OpenFurnitureSize(FurnitureItem item)
        {
            furnitureResize = project.BeginFurnitureResize(item.Id);
            if (furnitureResize == null) return;
            furnitureSizeValues[0] = item.Width;
            furnitureSizeValues[1] = item.Depth;
            furnitureSizeValues[2] = item.Height;
            keepFurnitureProportions = item.Asset != FurnitureAsset.Partition;
            furnitureSizeProportionError = null;
            Show(Page.FurnitureSize);
        }

        void FurnitureSizeControls()
        {
            if (furnitureResize == null)
            {
                Show(Page.Editor);
                return;
            }
            PanelSurface(lower);
            var title = Span(lower, "Object size heading", 13, 60);
            bool partition = furnitureResize.Item.Asset == FurnitureAsset.Partition;
            Label(title, partition ? "Partition size" : "Object size", 5, 24, 15, Ink, true);
            Label(title, furnitureResize.Item.Asset.Name, 29, 20, 11, Muted).overflowMode = TextOverflowModes.Truncate;
            Tool(Right(lower, "Close object size", 10, 5, 44, 44), MeasuredIcon.Kind.Close, CancelFurnitureSize);
            var body = SheetBody(320, 54);
            string[] axes = { "Width", partition ? "Thickness" : "Depth", "Height" };
            furnitureSizeInputs = new[]
            {
                Field(body, axes[0], 3, furnitureSizeValues[0], 0, .5f),
                Field(body, axes[1], 3, furnitureSizeValues[1], .5f, 1),
                Field(body, axes[2], 78, furnitureSizeValues[2], 0, .5f)
            };
            for (int i = 0; i < furnitureSizeInputs.Length; i++)
            {
                int axis = i;
                BindMeasurementKeypad(furnitureSizeInputs[i], axes[i], furnitureSizeValues[i],
                    FurnitureSize.MinimumDimension, FurnitureSize.MaximumDimension);
                furnitureSizeInputs[i].onValueChanged.AddListener(value => ChangeFurnitureSize(axis, value));
            }
            Label(Top(body, "Proportions label", 78, 23, 0, .5f, 1), "Keep proportions", 0, 23, 12, Muted, inset: 3);
            proportionButton = ActionAt(body, keepFurnitureProportions ? "On" : "Off", 101, ToggleFurnitureProportions, .5f, 1,
                inset: 16, id: "Keep proportions");
            ActionAt(body, partition ? "Reset size" : "Reset to catalogue size", 153, ResetFurnitureSize, inset: 16);
            furnitureSizeFeedback = Label(body, "", 251, 65, 12, Muted, inset: 16);
            furnitureSizeFeedback.alignment = TextAlignmentOptions.TopLeft;
            ActionAt(body, "Cancel", 204, CancelFurnitureSize, 0, .5f, inset: 16);
            applyFurnitureSize = ActionAt(body, "Apply", 204, ApplyFurnitureSize, .5f, 1,
                primary: true, inset: 16);
            MakeFurnitureSizeHandles();
            RefreshFurnitureSize();
        }

        void ChangeFurnitureSize(int axis, string text)
        {
            if (updatingFurnitureSize || furnitureResize == null) return;
            furnitureSizeProportionError = null;
            double previous = furnitureSizeValues[axis];
            if (Measurement.Read(text, previous, unit, out double value) && ValidFurnitureDimension(value))
            {
                if (keepFurnitureProportions)
                {
                    double factor = value / previous;
                    var scaled = new double[3];
                    for (int i = 0; i < scaled.Length; i++)
                        scaled[i] = i == axis ? value : furnitureSizeValues[i] * factor;
                    if (!double.IsFinite(factor) || Array.Exists(scaled, dimension => !ValidFurnitureDimension(dimension)))
                    {
                        furnitureSizeProportionError = "This proportional size is outside the allowed range. Enter a smaller change or turn off Keep proportions.";
                        RefreshFurnitureSize();
                        return;
                    }
                    updatingFurnitureSize = true;
                    for (int i = 0; i < furnitureSizeValues.Length; i++)
                    {
                        if (i == axis) continue;
                        furnitureSizeValues[i] = scaled[i];
                        furnitureSizeInputs[i].SetTextWithoutNotify(Measurement.Format(furnitureSizeValues[i], unit));
                    }
                    updatingFurnitureSize = false;
                }
                furnitureSizeValues[axis] = value;
            }
            RefreshFurnitureSize();
        }

        void ToggleFurnitureProportions()
        {
            keepFurnitureProportions = !keepFurnitureProportions;
            furnitureSizeProportionError = null;
            proportionButton.GetComponentInChildren<TextMeshProUGUI>().text =
                keepFurnitureProportions ? "On" : "Off";
            RefreshFurnitureSize();
        }

        void ResetFurnitureSize()
        {
            furnitureSizeProportionError = null;
            var asset = furnitureResize.Item.Asset;
            furnitureSizeValues[0] = asset.Width;
            furnitureSizeValues[1] = asset.Depth;
            furnitureSizeValues[2] = asset.Height;
            for (int i = 0; i < furnitureSizeInputs.Length; i++)
                furnitureSizeInputs[i].SetTextWithoutNotify(Measurement.Format(furnitureSizeValues[i], unit));
            RefreshFurnitureSize();
        }

        string ReadFurnitureSize(out FurnitureSize size)
        {
            size = null;
            if (furnitureResize == null || furnitureSizeInputs == null) return "Open Size again to edit this object.";
            var values = new double[3];
            var axes = new[] { "width", "depth", "height" };
            for (int i = 0; i < values.Length; i++)
            {
                if (!Measurement.Read(furnitureSizeInputs[i].text, furnitureSizeValues[i], unit, out values[i]))
                    return "Enter a valid " + axes[i] + (unit == MeasurementUnit.Metres ? " in metres." : " in feet and inches.");
                if (!ValidFurnitureDimension(values[i]))
                    return "Enter " + axes[i] + " between " + Measure(FurnitureSize.MinimumDimension) + " and " + Measure(FurnitureSize.MaximumDimension) + ".";
            }
            if (keepFurnitureProportions && furnitureSizeProportionError != null) return furnitureSizeProportionError;
            var asset = furnitureResize.Item.Asset;
            // Null restores the catalogue definition; unchanged displayed values
            // retain their exact dimensions through Measurement.Read.
            if (values[0] != asset.Width || values[1] != asset.Depth || values[2] != asset.Height)
                size = new FurnitureSize(values[0], values[1], values[2]);
            return project.PreviewFurnitureResize(furnitureResize, size);
        }

        static bool ValidFurnitureDimension(double value) => double.IsFinite(value) &&
            value >= FurnitureSize.MinimumDimension && value <= FurnitureSize.MaximumDimension;

        void RefreshFurnitureSize()
        {
            if (page != Page.FurnitureSize || !furnitureSizeFeedback || !applyFurnitureSize) return;
            string error = ReadFurnitureSize(out var size);
            if (error == null) error = project.ShowFurnitureResizePreview(furnitureResize, size);
            if (error == null && project.FurnitureResizePreview is FurnitureItem fitted)
            {
                double[] dimensions = { fitted.Width, fitted.Depth, fitted.Height };
                for (int i=0;i<3;i++)
                    if (System.Math.Abs(furnitureSizeValues[i]-dimensions[i]) > 1e-6)
                    {
                        furnitureSizeValues[i] = dimensions[i];
                        furnitureSizeInputs[i].SetTextWithoutNotify(Measurement.Format(dimensions[i],unit));
                    }
            }
            furnitureSizeFeedback.text = error ?? "";
            furnitureSizeFeedback.color = error == null ? Muted : Rgb(0x9d3739);
            applyFurnitureSize.interactable = error == null;
            UpdateFurnitureSizeHandles();
        }

        void ApplyFurnitureSize()
        {
            if (ReadFurnitureSize(out var size) is string error)
            {
                furnitureSizeFeedback.text = error;
                RefreshFurnitureSize();
                return;
            }
            if (project.ResizeFurniture(furnitureResize, size)) Show(Page.Editor);
            else RefreshFurnitureSize();
        }

        void CancelFurnitureSize() => Show(Page.Editor);

        void ClearFurnitureSize(bool restore = true)
        {
            project.CancelFurnitureResize(furnitureResize, restore);
            furnitureResize = null;
            furnitureSizeInputs = null;
            furnitureSizeFeedback = null;
            applyFurnitureSize = proportionButton = null;
            Clear(furnitureSizeHandles); furnitureSizeHandles = null;
            furnitureScaleHandles = furnitureDimensionChips = null;
            furnitureLiveDimensions = null; scalingWithHandle = false;
            furnitureDisplayedSize = null;
        }

        void MakeFurnitureSizeHandles()
        {
            furnitureSizeHandles = Place(layout, "Object scale handles", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            furnitureSizeHandles.gameObject.AddComponent<RectMask2D>();
            furnitureScaleHandles = new RectTransform[9];
            for (int i = 0; i < furnitureScaleHandles.Length; i++)
            {
                int index = i;
                var handle = Place(furnitureSizeHandles, "Scale handle " + i, new(.5f, .5f), new(.5f, .5f), new(-22, -22), new(22, 22));
                Fill(handle, Color.clear, raycast: true);
                var mark = Place(handle, "Scale grip", new(.5f, .5f), new(.5f, .5f), new(-7, -7), new(7, 7));
                MeasuredDisc.Add(mark, Surface).Keyline = Accent;
                if (i == 8) Icon(handle, MeasuredIcon.Kind.Height, Accent, 20);
                var drag = handle.gameObject.AddComponent<FurnitureHandleDrag>();
                drag.Begin = data => BeginFurnitureScaleHandle(data);
                drag.Dragged = data => DragFurnitureScaleHandle(index, data);
                drag.End = _ => scalingWithHandle = false;
                furnitureScaleHandles[i] = handle;
            }
            furnitureDimensionChips = new RectTransform[3]; furnitureLiveDimensions = new TextMeshProUGUI[3];
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                var chip = Place(furnitureSizeHandles, "Live " + new[] { "width", "depth", "height" }[i],
                    new(.5f, .5f), new(.5f, .5f), new(-57, -22), new(57, 22));
                PanelSurface(chip);
                Control(Place(chip, "Edit dimension", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero),
                    () => ExecuteEvents.Execute(furnitureSizeInputs[axis].gameObject,
                        new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler), bare: true);
                furnitureLiveDimensions[i] = Label(chip, "", 0, 44, 12, Accent, center: true);
                furnitureDimensionChips[i] = chip;
            }
            // Sibling readings share the same preceding scene/UI snapshot.
        }

        void UpdateFurnitureSizeHandles()
        {
            if (!furnitureSizeHandles || furnitureResize == null) return;
            PlaceOnStage(furnitureSizeHandles);
            bool visible = project.SelectionBox(furnitureResize.Item.Id, false, out var root, out var bounds);
            furnitureSizeHandles.gameObject.SetActive(visible && !NumericKeypadOpen);
            if (!visible) return;
            Vector3 center = bounds.center;
            var local = furnitureHandleLocal;
            local[0] = new(bounds.min.x, bounds.min.y, bounds.min.z); local[1] = new(bounds.max.x, bounds.min.y, bounds.min.z);
            local[2] = new(bounds.max.x, bounds.min.y, bounds.max.z); local[3] = new(bounds.min.x, bounds.min.y, bounds.max.z);
            local[4] = new(center.x, bounds.min.y, bounds.min.z); local[5] = new(bounds.max.x, bounds.min.y, center.z);
            local[6] = new(center.x, bounds.min.y, bounds.max.z); local[7] = new(bounds.min.x, bounds.min.y, center.z);
            local[8] = new(center.x, bounds.max.y, center.z);
            for (int i = 0; i < local.Length; i++) PositionScaleWidget(furnitureScaleHandles[i], root.TransformPoint(local[i]));
            if (preview.View == RoomView.Plan) furnitureScaleHandles[8].gameObject.SetActive(false);
            var item = project.FurnitureResizePreview ?? furnitureResize.Item;
            if (!ReferenceEquals(furnitureDisplayedSize, item))
            {
                furnitureLiveDimensions[0].text = Measure(item.Width); furnitureLiveDimensions[1].text = Measure(item.Depth);
                furnitureLiveDimensions[2].text = Measure(item.Height); furnitureDisplayedSize = item;
            }
            for (int i = 0; i < 3; i++)
            {
                Vector3 anchor = i == 0 ? local[4] : i == 1 ? local[5] : local[8];
                PositionScaleWidget(furnitureDimensionChips[i], root.TransformPoint(anchor), new(0, i == 2 ? 35 : -36));
            }
        }

        void PositionScaleWidget(RectTransform widget, Vector3 world, Vector2 offset = default)
        {
            Vector3 screen = preview.Camera.WorldToScreenPoint(world);
            bool on = screen.z >= preview.Camera.nearClipPlane && stage.Contains(screen);
            widget.gameObject.SetActive(on);
            if (on) widget.anchoredPosition = ((Vector2)screen - stage.center) / scale + offset;
        }

        void BeginFurnitureScaleHandle(PointerEventData data)
        {
            if (ReadFurnitureSize(out _) != null || !project.SelectionBox(furnitureResize.Item.Id, false, out var root, out var bounds)) return;
            scalePress = data.position;
            Array.Copy(furnitureSizeValues, scaleStart, 3);
            Vector3 c = new(bounds.center.x, bounds.min.y, bounds.center.z);
            Vector2 origin = preview.Camera.WorldToScreenPoint(root.TransformPoint(c));
            scaleAxisX = (Vector2)preview.Camera.WorldToScreenPoint(root.TransformPoint(c + Vector3.right * bounds.size.x)) - origin;
            scaleAxisZ = (Vector2)preview.Camera.WorldToScreenPoint(root.TransformPoint(c + Vector3.forward * bounds.size.z)) - origin;
            scaleAxisHeight = (Vector2)preview.Camera.WorldToScreenPoint(root.TransformPoint(c + Vector3.up * bounds.size.y)) - origin;
            scalingWithHandle = true;
        }

        void DragFurnitureScaleHandle(int index, PointerEventData data)
        {
            if (!scalingWithHandle || furnitureResize == null) return;
            Vector2 delta = data.position - scalePress;
            double sx = index is 0 or 3 or 7 ? -1 : index is 1 or 2 or 5 ? 1 : 0;
            double sz = index is 0 or 1 or 4 ? -1 : index is 2 or 3 or 6 ? 1 : 0;
            double width = scaleStart[0], depth = scaleStart[1], height = scaleStart[2];
            double factor;
            if (index == 8)
                factor = scaleAxisHeight.sqrMagnitude < 4 ? 1 : 1 + Vector2.Dot(delta, scaleAxisHeight) / scaleAxisHeight.sqrMagnitude;
            else if (keepFurnitureProportions)
            {
                Vector2 axis = (scaleAxisX * (float)sx + scaleAxisZ * (float)sz) * .5f;
                factor = axis.sqrMagnitude < 4 ? 1 : 1 + Vector2.Dot(delta, axis) / axis.sqrMagnitude;
            }
            else
            {
                double determinant = scaleAxisX.x * scaleAxisZ.y - scaleAxisX.y * scaleAxisZ.x;
                if (Math.Abs(determinant) < 1) return;
                double x = (delta.x * scaleAxisZ.y - delta.y * scaleAxisZ.x) / determinant;
                double z = (scaleAxisX.x * delta.y - scaleAxisX.y * delta.x) / determinant;
                width *= 1 + 2 * sx * x; depth *= 1 + 2 * sz * z;
                factor = 1;
            }
            if (keepFurnitureProportions) { width *= factor; depth *= factor; height *= factor; }
            else if (index == 8) height *= factor;
            var values = new[] { width, depth, height };
            if (Array.Exists(values, value => !ValidFurnitureDimension(value))) return;
            updatingFurnitureSize = true; furnitureSizeProportionError = null;
            for (int i = 0; i < 3; i++)
            {
                furnitureSizeValues[i] = values[i];
                furnitureSizeInputs[i].SetTextWithoutNotify(Measurement.Format(values[i], unit));
            }
            updatingFurnitureSize = false;
            RefreshFurnitureSize();
        }
    }
}
