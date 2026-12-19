using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSizingWorkflowTests
    {
        static readonly string[] Layouts = { "320 metric", "13 imperial", "iPad metric", "Galaxy metric" };
        string folder;
        int? previousUnit;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-object-size-" + Guid.NewGuid().ToString("N"));
            previousUnit = PlayerPrefs.HasKey(MeasuredOverlay.UnitKey) ? PlayerPrefs.GetInt(MeasuredOverlay.UnitKey) : (int?)null;
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
        }

        [TearDown]
        public void TearDown()
        {
            if (previousUnit.HasValue) PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, previousUnit.Value);
            else PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator ResizeTransactionIsAtomicRejectsInvalidLockedStaleAndCancelledEdits()
        {
            yield return Open();
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var before = project.Floor;
            var level = project.ActiveLevel;
            var selected = project.Furniture("edited");
            var other = project.Furniture("other");
            preview.SelectFurniture(selected.Id);
            var edit = project.BeginFurnitureResize(selected.Id);
            var proposed = new FurnitureSize(1.4, .6, .75);
            Assert.That(project.PreviewFurnitureResize(edit, proposed), Is.Null);
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            project.CancelFurnitureResize(edit);
            Assert.That(project.ResizeFurniture(edit, proposed), Is.False);
            Assert.That(project.Dirty || project.CanUndo, Is.False);

            var noop = project.BeginFurnitureResize(selected.Id);
            Assert.That(project.ResizeFurniture(noop, null), Is.True);
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            edit = project.BeginFurnitureResize(selected.Id);
            foreach (var invalid in new[] { new FurnitureSize(0, .4, .5), new FurnitureSize(double.NaN, .4, .5),
                new FurnitureSize(101, .4, .5) })
            {
                Assert.That(project.PreviewFurnitureResize(edit, invalid), Is.Not.Null);
                Assert.That(project.ResizeFurniture(edit, invalid), Is.False);
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.Dirty || project.CanUndo, Is.False);
            }
            foreach (var oversize in new[] { new FurnitureSize(8,.4,.5), new FurnitureSize(1,.4,3.2) })
            {
                Assert.That(project.ShowFurnitureResizePreview(edit, oversize), Is.Null);
                Assert.That(project.Floor.WithFurniture(project.ActiveRoom.Id,project.FurnitureResizePreview).Validate(), Is.Null);
                Assert.That(project.Floor,Is.SameAs(before), "Bounds constrain the preview without committing history.");
            }
            Assert.That(project.ResizeFurniture(edit, proposed), Is.True);
            var resized = project.Floor;
            Assert.That(project.Furniture(selected.Id).Width, Is.EqualTo(1.4));
            Assert.That(project.Furniture(selected.Id).Center, Is.EqualTo(selected.Center));
            Assert.That(project.Furniture(selected.Id).Yaw, Is.EqualTo(selected.Yaw));
            Assert.That(project.Furniture(other.Id), Is.SameAs(other));
            Assert.That(preview.FurnitureId, Is.EqualTo(selected.Id));
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(before.Rooms[0].Id));
            Assert.That(project.ActiveLevel.Id, Is.EqualTo(level.Id));
            Assert.That(project.ActiveLevel.SourceTag, Is.EqualTo(level.SourceTag));
            Assert.That(project.ActiveLevel.Alignment, Is.EqualTo(level.Alignment));
            Assert.That(project.ActiveLevel.Elevation, Is.EqualTo(level.Elevation));
            Assert.That(project.ActiveRoom.Interior, Is.SameAs(before.Rooms[0].Interior));
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.CanUndo, Is.False, "One Apply creates exactly one undo entry.");
            Assert.That(preview.FurnitureId, Is.EqualTo(selected.Id));
            project.Undo(true);
            Assert.That(project.Floor, Is.SameAs(resized));
            var resizedScale = project.FurnitureTransform(selected.Id).localScale;
            Assert.That(project.AddLevel("Other floor", 6.2, default), Is.True);
            string otherLevelId = project.ActiveLevel.Id;
            Assert.That(project.SelectLevel(level.Id), Is.True);
            Assert.That(project.Save(), Is.True);
            var savedBytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            bool canUndo = project.CanUndo;
            edit = project.BeginFurnitureResize(selected.Id);
            Assert.That(project.ShowFurnitureResizePreview(edit, new FurnitureSize(.8, .4, .5)), Is.Null);
            Assert.That(project.SelectLevel(otherLevelId), Is.True);
            Assert.That(project.FurnitureResizePreview, Is.Null, "Changing level clears the source floor preview.");
            Assert.That(project.Dirty, Is.False);
            Assert.That(project.SelectLevel(level.Id), Is.True);
            Assert.That(project.Floor, Is.SameAs(resized));
            Assert.That(project.Furniture(selected.Id).Width, Is.EqualTo(proposed.Width));
            Assert.That(project.FurnitureTransform(selected.Id).localScale, Is.EqualTo(resizedScale));
            Assert.That(project.CanUndo, Is.EqualTo(canUndo));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(savedBytes));
            edit = project.BeginFurnitureResize(selected.Id);
            var committedScale = project.FurnitureTransform(selected.Id).localScale;
            Assert.That(project.ShowFurnitureResizePreview(edit, new FurnitureSize(.8, .4, .5)), Is.Null);
            Assert.That(project.FurnitureResizePreview, Is.Not.Null);
            Assert.That(project.ToggleFurnitureLock(selected.Id), Is.True);
            Assert.That(project.FurnitureResizePreview, Is.Null, "An external lock change clears a stale preview.");
            Assert.That(project.FurnitureTransform(selected.Id).localScale, Is.EqualTo(committedScale));
            Assert.That(project.BeginFurnitureResize(selected.Id), Is.Null);
            Assert.That(project.ResizeFurniture(edit, proposed), Is.False, "A sheet cannot overwrite a later lock change.");
            Assert.That(project.Furniture(selected.Id).Locked, Is.True);
        }

        [UnityTest]
        public IEnumerator MountedResizeKeepsSupportOffsetAndBottomThroughUndoRedo()
        {
            yield return Open();
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var asset = FurnitureAsset.Browse.Single(candidate => candidate.Name == "Wall-fold breakfast table");
            var mounted = FurnitureMount.OnFace(new FurnitureItem("mounted", asset.Revision, default, 0),
                project.ActiveRoom, 0, 4.7, .85);
            Assert.That(mounted, Is.Not.Null);
            Assert.That(project.SetFurniture(project.Floor, mounted), Is.True);
            Assert.That(project.Save(), Is.True);
            preview.SelectFurniture(mounted.Id);
            var before = project.Floor;
            bool hadUndo = project.CanUndo, hadRedo = project.CanRedo;
            byte[] savedBytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            var edit = project.BeginFurnitureResize(mounted.Id);
            var size = new FurnitureSize(mounted.Width * 1.2, mounted.Depth * 1.1, mounted.Height * 1.2);
            foreach (var oversized in new[] { new FurnitureSize(20, mounted.Depth, mounted.Height),
                new FurnitureSize(mounted.Width, mounted.Depth, 3) })
            {
                Assert.That(project.ShowFurnitureResizePreview(edit, oversized), Is.Null);
                var constrained = project.FurnitureResizePreview;
                Assert.That(constrained, Is.Not.Null);
                Assert.That(constrained.Id, Is.EqualTo(mounted.Id));
                Assert.That(constrained.Revision, Is.EqualTo(mounted.Revision));
                Assert.That(constrained.Mount.Edge, Is.EqualTo(mounted.Mount.Edge));
                Assert.That(constrained.Mount.Offset, Is.EqualTo(mounted.Mount.Offset));
                Assert.That(constrained.Elevation, Is.EqualTo(mounted.Elevation));
                Assert.That(constrained.Width, Is.LessThanOrEqualTo(oversized.Width));
                Assert.That(constrained.Height, Is.LessThanOrEqualTo(oversized.Height));
                Assert.That(constrained.Depth, Is.EqualTo(mounted.Depth));
                Assert.That(constrained.Width > mounted.Width || constrained.Height > mounted.Height, Is.True,
                    "A feasible resize must reach a valid boundary instead of silently retaining the original size.");
                Assert.That(constrained.Top, Is.LessThanOrEqualTo(project.ActiveRoom.Interior.Height + PlanGeometry.Epsilon));
                Assert.That(PlanGeometry.ContainsLoop(project.ActiveRoom.Inside(), constrained.Footprint(project.ActiveRoom.Center)), Is.True);
                Assert.That(project.Floor.WithFurniture(project.ActiveRoom.Id, constrained).Validate(), Is.Null);
                if (oversized.Width == 20)
                {
                    Assert.That(constrained.Width, Is.LessThan(20));
                    Assert.That(constrained.Height, Is.EqualTo(mounted.Height));
                }
                else
                {
                    Assert.That(constrained.Width, Is.EqualTo(mounted.Width));
                    Assert.That(constrained.Top, Is.EqualTo(project.ActiveRoom.Interior.Height).Within(2e-6));
                }
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.Furniture(mounted.Id).SameAs(mounted), Is.True);
                Assert.That((project.CanUndo, project.CanRedo), Is.EqualTo((hadUndo, hadRedo)));
                Assert.That(project.Dirty, Is.False);
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(savedBytes));
            }
            var expected = FurnitureMount.OnFace(mounted.WithSize(size), project.ActiveRoom,
                mounted.Mount.Edge, mounted.Mount.Offset, mounted.Elevation);
            Assert.That(project.ResizeFurniture(edit, size), Is.True);
            var actual = project.Furniture(mounted.Id);
            Assert.That(actual.SameAs(expected), Is.True);
            Assert.That(actual.Mount.Edge, Is.EqualTo(mounted.Mount.Edge));
            Assert.That(actual.Mount.Offset, Is.EqualTo(mounted.Mount.Offset));
            Assert.That(actual.Elevation, Is.EqualTo(mounted.Elevation));
            Assert.That(actual.MountHeightReference, Is.EqualTo(mounted.MountHeightReference * 1.2).Within(1e-12));
            Assert.That(preview.FurnitureId, Is.EqualTo(mounted.Id));
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(before));
            project.Undo(true);
            Assert.That(project.Furniture(mounted.Id).SameAs(expected), Is.True);
        }

        [UnityTest]
        public IEnumerator SizeSheetUsesCurrentUnitsProportionsResetAndReachableKeyboardControls(
            [ValueSource(nameof(Layouts))] string layout)
        {
            var unit = layout.Contains("imperial") ? MeasurementUnit.FeetAndInches : MeasurementUnit.Metres;
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, unit == MeasurementUnit.FeetAndInches ? 1 : 0);
            var profile = layout.StartsWith("iPad") ? new PhoneLayout.Profile(820, 1180, 24, 20)
                : layout.StartsWith("Galaxy") ? new PhoneLayout.Profile(1280, 800, 24, 24)
                : PhoneLayoutTests.ProfileFor(layout.StartsWith("13") ? "13" : "320 stress");
            yield return Open();
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var overlay = preview.Overlay;
            overlay.PreviewProfile = profile;
            var original = project.Floor;
            var item = project.Furniture("edited");
            var placedRoot = project.FurnitureTransform(item.Id);
            var originalScale = placedRoot.localScale;
            var originalColliderSize = placedRoot.GetComponent<BoxCollider>().size;
            var originalRenderSize = RendererBounds(placedRoot).size;
            var otherRoot = project.FurnitureTransform("other");
            var otherScale = otherRoot.localScale;
            byte[] savedBytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            preview.SelectFurniture(item.Id);
            yield return null;
            yield return PhoneLayoutTests.Press("Size");
            Assert.That(Input("Width input").text, Is.EqualTo(Measurement.Format(item.Width, unit)));
            Assert.That(Input("Depth input").text, Is.EqualTo(Measurement.Format(item.Depth, unit)));
            Assert.That(Input("Height input").text, Is.EqualTo(Measurement.Format(item.Height, unit)));
            Assert.That(Button("Keep proportions").GetComponentInChildren<TextMeshProUGUI>().text, Does.EndWith("On"));
            foreach (var input in Object.FindObjectsByType<TMP_InputField>()) PhoneLayoutTests.CheckTarget(input);
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Floor, Is.SameAs(original), "Rounded display values preserve exact canonical sizes on no-op.");
            Assert.That(project.Dirty || project.CanUndo, Is.False);

            yield return PhoneLayoutTests.Press("Size");
            string width = unit == MeasurementUnit.Metres ? "1.20" : "4' 0\"";
            Measurement.Read(width, item.Width, unit, out double targetWidth);
            foreach (string invalid in new[] { "0", "NaN", "Infinity", new string('9', 39),
                unit == MeasurementUnit.Metres ? "0.01" : "0' 0.4\"" })
            {
                Input("Width input").text = invalid;
                Assert.That(Button("Apply").interactable, Is.False, invalid);
                Assert.That(Input("Depth input").text, Is.EqualTo(Measurement.Format(item.Depth, unit)), invalid);
                Assert.That(Input("Height input").text, Is.EqualTo(Measurement.Format(item.Height, unit)), invalid);
            }
            Input("Width input").text = width;
            double factor = targetWidth / item.Width;
            Assert.That(Input("Depth input").text, Is.EqualTo(Measurement.Format(item.Depth * factor, unit)));
            Assert.That(Input("Height input").text, Is.EqualTo(Measurement.Format(item.Height * factor, unit)));
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.FurnitureResizePreview.Width, Is.EqualTo(targetWidth).Within(1e-12));
            Assert.That(placedRoot.localScale, Is.Not.EqualTo(originalScale));
            Assert.That(RendererBounds(placedRoot).size.y, Is.EqualTo(originalRenderSize.y * factor).Within(.002f));
            Assert.That(otherRoot.localScale, Is.EqualTo(otherScale));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(savedBytes));
            var validPreviewScale = placedRoot.localScale;
            Input("Width input").text = "invalid";
            Assert.That(Button("Apply").interactable, Is.False);
            Assert.That(placedRoot.localScale, Is.EqualTo(validPreviewScale), "Invalid text keeps the last valid mesh preview.");
            yield return PhoneLayoutTests.Press("Cancel");
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            Assert.That(preview.FurnitureId, Is.EqualTo(item.Id));
            Assert.That(project.FurnitureResizePreview, Is.Null);
            Assert.That(placedRoot.localScale, Is.EqualTo(originalScale));
            Assert.That(placedRoot.GetComponent<BoxCollider>().size, Is.EqualTo(originalColliderSize));
            Assert.That(RendererBounds(placedRoot).size.y, Is.EqualTo(originalRenderSize.y).Within(.002f));

            yield return PhoneLayoutTests.Press("Size");
            Input("Width input").text = width;
            Assert.That(project.FurnitureResizePreview, Is.Not.Null);
            yield return PhoneLayoutTests.Press(preview.View == RoomView.Plan ? "3D" : "2D");
            Assert.That(project.FurnitureResizePreview, Is.Null, "Changing the view cancels the transient size draft.");
            Assert.That(placedRoot.localScale, Is.EqualTo(originalScale));
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            Assert.That(preview.FurnitureId, Is.EqualTo(item.Id));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(savedBytes));
            Assert.That(Button("Scale"), Is.Not.Null);
            Assert.That(Button("Apply"), Is.Null);
            Assert.That(GameObject.Find("Object size heading"), Is.Null);

            yield return PhoneLayoutTests.Press("Size");
            Input("Width input").text = width;
            Assert.That(project.FurnitureResizePreview.Width, Is.EqualTo(targetWidth).Within(1e-12));
            Assert.That(project.Floor, Is.SameAs(original), "The same live preview is available in 2D.");
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Furniture(item.Id).Width, Is.EqualTo(targetWidth).Within(1e-12));
            Assert.That(project.Furniture(item.Id).Height, Is.EqualTo(item.Height * factor).Within(1e-12));
            Assert.That(project.Furniture("other").Size, Is.Null);
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.CanUndo, Is.False);
            project.Undo(true);
            project.Save();
            yield return null;

            yield return PhoneLayoutTests.Press("Size");
            yield return PhoneLayoutTests.Press("Reset to catalogue size");
            Assert.That(Input("Width input").text, Is.EqualTo(Measurement.Format(item.Asset.Width, unit)));
            Assert.That(project.Furniture(item.Id).Size, Is.Not.Null, "Reset remains a draft until Apply.");
            yield return PhoneLayoutTests.Press("Keep proportions");
            Assert.That(Button("Keep proportions").GetComponentInChildren<TextMeshProUGUI>().text, Does.EndWith("Off"));
            Input("Depth input").text = unit == MeasurementUnit.Metres ? "0.30" : "1' 0\"";
            Measurement.Read(Input("Depth input").text, item.Depth, unit, out double independentDepth);
            Assert.That(Input("Width input").text, Is.EqualTo(Measurement.Format(item.Width, unit)));
            Assert.That(Input("Height input").text, Is.EqualTo(Measurement.Format(item.Height, unit)));
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Furniture(item.Id).Width, Is.EqualTo(item.Width));
            Assert.That(project.Furniture(item.Id).Depth, Is.EqualTo(independentDepth).Within(1e-12));
            Assert.That(project.Furniture(item.Id).Height, Is.EqualTo(item.Height));
            yield return PhoneLayoutTests.Press("Size");
            Input("Height input").text = "-";
            Assert.That(Button("Apply").interactable, Is.False);
            Assert.That(Object.FindObjectsByType<TextMeshProUGUI>().Any(label => label.text.Contains("valid height")), Is.True);

            // Match the available space above a docked keyboard. The real input
            // method still needs the usual device check; no screenshot is taken.
            overlay.PreviewProfile = new PhoneLayout.Profile(profile.Width, profile.Height, profile.Top,
                profile.Height - profile.Top - 235, profile.Left, profile.Right);
            yield return null;
            foreach (var name in new[] { "Width input", "Depth input", "Height input" })
                PhoneLayoutTests.CheckTarget(Input(name));
            yield return PhoneLayoutTests.Press("Apply", requireEnabled: false);
            yield return PhoneLayoutTests.Press("Reset to catalogue size");
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Furniture(item.Id).Size, Is.Null);
            Assert.That(preview.FurnitureId, Is.EqualTo(item.Id));
            overlay.PreviewProfile = profile;
            yield return null;
            project.ToggleFurnitureLock(item.Id);
            yield return null;
            Assert.That(Button("Size"), Is.Null);
            Assert.That(Button("Unlock furniture"), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator BuildPartitionMovesResizesCollidesAndReopens()
        {
            yield return Open();
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return PhoneLayoutTests.Press("3D");
            yield return PhoneLayoutTests.Press("Build");
            yield return PhoneLayoutTests.Press("Add partition");
            Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
            var panel = preview.SelectedFurniture;
            Assert.That(panel?.Asset, Is.SameAs(FurnitureAsset.Partition));
            Assert.That(preview.Overlay.PendingFurniture, Is.Null);
            string id = panel.Id;
            yield return PhoneLayoutTests.Press("Position");
            Input("Position Z").text = "1.4";
            Input("Position X").text = "0";
            yield return PhoneLayoutTests.Press("Apply");
            var moved = project.Furniture(id);
            Assert.That(moved.Center.X, Is.EqualTo(0).Within(.001));
            Assert.That(moved.Center.Z, Is.EqualTo(1.4).Within(.001));
            yield return PhoneLayoutTests.Press("Scale");
            Assert.That(Button("Keep proportions").GetComponentInChildren<TextMeshProUGUI>().text, Does.EndWith("Off"));
            Input("Width input").text = "2.1";
            Assert.That(project.FurnitureResizePreview.Height, Is.EqualTo(moved.Height));
            Assert.That(project.FurnitureResizePreview.Depth, Is.EqualTo(moved.Depth));
            Input("Height input").text = "2.3";
            Input("Thickness input").text = "0.15";
            yield return PhoneLayoutTests.Press("Apply");
            var resized = project.Furniture(id);
            Assert.That(resized.Width, Is.EqualTo(2.1).Within(.001));
            Assert.That(resized.Height, Is.EqualTo(2.3).Within(.001));
            Assert.That(resized.Depth, Is.EqualTo(.15).Within(.001));
            var root = project.FurnitureTransform(id);
            Assert.That((RendererBounds(root).size - new Vector3(2.1f, 2.3f, .15f)).magnitude, Is.LessThan(.002f));
            Assert.That(root.GetComponent<BoxCollider>().enabled, Is.True);
            var crossing = new FurnitureItem("crossing", FurnitureAsset.Partition.Revision, moved.Center, 90);
            Assert.That(project.PreviewFurniture(crossing), Is.Not.Null);
            Assert.That(project.PreviewFurniture(crossing.Pose(new PlanPoint(2, 1.4), 90)), Is.Null);
            project.Undo(false);
            Assert.That(project.Furniture(id).SameAs(moved), Is.True);
            project.Undo(true);
            Assert.That(project.Furniture(id).SameAs(resized), Is.True);
            Assert.That(project.Save(), Is.True);
            Assert.That(project.Close(), Is.True);
            Assert.That(project.OpenSaved(), Is.True, project.Status);
            Assert.That(project.Furniture(id).SameAs(resized), Is.True);
        }

        IEnumerator Open()
        {
            var room = PlanRoom.FromMeasured(new RoomState(6, 5, 3));
            var floor = new FloorPlan(new[] { room })
                .WithFurniture(room.Id, new FurnitureItem("edited", FurnitureAsset.Bench.Revision, new(-1, 0), 20))
                .WithFurniture(room.Id, new FurnitureItem("other", FurnitureAsset.Bench.Revision, new(1.5, 0), 0));
            var level = new MeasuredLevel("source-floor", "Source floor", 3.1, new(2, 1), floor, "import:fixed-calibration");
            var store = new RoomSaveStore(folder);
            store.SaveHouse(new[] { new LevelHistory(level) }, level.Id, 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            Object.FindAnyObjectByType<MeasuredProject>().UseStore(store);
            yield return PhoneLayoutTests.Press("Settings");
            yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
        }

        static TMP_InputField Input(string name) => Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == name);
        static Button Button(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(button => button.name == name);

        static Bounds RendererBounds(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>();
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }
    }
}
