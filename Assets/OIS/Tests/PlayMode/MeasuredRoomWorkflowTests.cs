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
    public sealed class MeasuredRoomWorkflowTests : CataloguePreferenceFixture
    {
        static string UnitKey => MeasuredOverlay.UnitKey;

        [UnityTest]
        public IEnumerator CreateEditUndoSaveAndReopen()
        {
            bool hadUnit = PlayerPrefs.HasKey(UnitKey);
            int previousUnit = PlayerPrefs.GetInt(UnitKey);
            PlayerPrefs.SetInt(UnitKey, 0);
            string folder = Path.Combine(Path.GetTempPath(), "ois-workflow-" + Guid.NewGuid().ToString("N"));
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                yield return null;
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                project.UseStore(new RoomSaveStore(folder));
                Press("Create room or floor plan");
                Press("Living room");
                Press("Rectangle");
                Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
                Assert.That(project.Draft.Proposed.Interior.SameAs(new RoomState(4, 3, 2.6)), Is.True);
                Press("Edit dimension");
                Press("Dimension key 4");
                Press("Dimension Done");
                Press("Create room");
                Assert.That(project.State.SameAs(new RoomState(4, 3, 2.6)), Is.True);
                Assert.That(preview.Camera.orthographic, Is.True);
                Assert.That(GameObject.Find("Context"), Is.Null);
                var guides = GameObject.Find("Plan measurements").GetComponent<RectTransform>();
                Assert.That(PhoneLayoutTests.BoundsInWindow(guides.parent).yMin,
                    Is.EqualTo(preview.Overlay.FramingStage.yMin).Within(.1f));

                Press("Settings");
                Press("Feet and inches");
                Press("Done");
                Press("Build");
                Press("Room dimensions");
                Assert.That(Input("Width input").text, Is.EqualTo("13' 1.48\""));
                Press("Apply");
                Assert.That(project.CanUndo, Is.False);
                Assert.That(project.State.Width, Is.EqualTo(4d));
                Assert.That(HasLabel("No changes"), Is.True);

                Press("Settings");
                Press("Metres");
                Press("Done");
                Press("Build");
                Press("Doors / openings");
                Assert.That(GameObject.Find("Width input"), Is.Null, "Door choices start with visual presets, without a dimensions form.");
                Press("Opening choice Doorway legacy");
                Assert.That(preview.Overlay.OpeningProposal, Is.Not.Null);
                Assert.That(preview.Overlay.OpeningProposal.Kind, Is.EqualTo(OpeningKind.Doorway));
                Assert.That(preview.Overlay.OpeningProposal.VisualStyleId, Is.Null, "The doorway preset retains its legacy empty aperture.");
                Assert.That(GameObject.Find("From Living room corner A input"), Is.Null);
                preview.Overlay.PickOpeningWall(new PlanPoint(-1.15, -1.56));
                Press("Advanced opening dimensions");
                Input("From Living room corner A input").text = "0.40";
                Press("Commit opening");
                Assert.That(preview.Camera.orthographic, Is.True);
                var slot = project.Walls.SelectMany(wall => wall.Cuts).Single();
                Assert.That(slot.End - slot.Start, Is.EqualTo(.90).Within(1e-12));
                Assert.That(slot.Offsets(slot.Anchor).after, Is.EqualTo(2.7).Within(1e-12));
                var slab = GameObject.Find(project.ActiveRoom.Name + " floor").transform;
                var floorBounds = slab.GetComponent<MeshFilter>().sharedMesh.bounds;
                Assert.That(floorBounds.size.x, Is.EqualTo(4));
                Assert.That(floorBounds.size.z, Is.EqualTo(3));
                Canvas.ForceUpdateCanvases();
                var doorway = preview.Camera.WorldToScreenPoint(new Vector3(-1.15f, 0, -1.62f));
                float bottomControls = PhoneLayoutTests.BoundsInWindow(GameObject.Find("Add").transform).yMax;
                Assert.That(doorway.y, Is.GreaterThan(bottomControls), "Fit keeps the doorway visible above the controls.");
                Press("3D");
                Assert.That(GameObject.Find("Context"), Is.Null);
                Assert.That(GameObject.Find("Exterior wall").GetComponent<MeshFilter>().sharedMesh.bounds.max.y, Is.EqualTo(2.6f));
                Assert.That(slab, Is.SameAs(GameObject.Find(project.ActiveRoom.Name + " floor").transform));

                Press("Furnish");
                GameObject.Find("Search furniture").GetComponent<TMPro.TMP_InputField>().text = "Oak bench";
                yield return null;
                Press("Preview Oak bench");
                yield return PhoneLayoutTests.TapAwayToKeepFurniture(selectAfter: true);
                Assert.That(preview.Bench.gameObject.activeInHierarchy, Is.True);
                Assert.That(preview.Bench.GetComponent<BoxCollider>().size.x, Is.EqualTo(1));
                Press("Surfaces");
                Press("Flooring");
                Press("Choose floor material");
                Press("Walnut");
                Press("Done");
                Press("Apply floor layout");
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
                Press("Undo");
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.WhiteOak));
                Assert.That(project.ActiveRoom.Furnishings.Single().Asset == FurnitureAsset.Bench, Is.True);
                Press("Redo");
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
                RoomState expected = project.State;
                Press("Save");
                Assert.That(HasLabel("Saved"), Is.True);
                Press("Undo");
                Assert.That(GameObject.Find("Furniture More"), Is.Not.Null);
                Press("Redo");
                Press("Save");
                Press("Projects");
                Assert.That(project.IsOpen, Is.False);
                Press("Open saved room");
                Assert.That(project.State.SameAs(expected), Is.True);
                Assert.That(project.CanUndo, Is.True);
                Assert.That(GameObject.Find("Context"), Is.Null);
                Press("Room");
                Assert.That(HasLabel("4.00 m × 3.00 m · 2.60 m high"), Is.True);
                Press("Close Room and floor");
                Press("2D");
                yield return null;
                Physics.SyncTransforms();
                var benchCenter = preview.Bench.GetComponent<BoxCollider>().bounds.center;
                Assert.That(preview.SelectBench(preview.Camera.WorldToScreenPoint(benchCenter)), Is.True);
                yield return null;
                Assert.That(GameObject.Find("Furniture More"), Is.Not.Null);
                Press("Walk");
                Assert.That(HasLabel("Walk"), Is.True);
                var header = GameObject.Find("Doorway header").GetComponent<MeshFilter>().sharedMesh.bounds;
                Assert.That(header.min.y, Is.EqualTo(2.1f).Within(.001f));
                Assert.That(project.Apply(expected.WithFinish(FloorFinish.WhiteOak)), Is.True);
                project.Undo(false);
                Assert.That(project.State.SameAs(expected), Is.True);

                Press("Exit Walk");
                Assert.That(project.Save(),Is.True,"Saving the Walk edit/Undo sequence clears its dirty state before closing.");
                project.ClearStatus();
                Assert.That(GameObject.Find("Furniture More"), Is.Not.Null);
                preview.SelectBench(new Vector2(-1000, -1000));
                yield return null;
                Assert.That(GameObject.Find("Context"), Is.Null);
                Press("Projects");
                File.WriteAllText(Path.Combine(folder, "room.json"), "damaged test save");
                Press("Open saved room");
                Assert.That(project.Recovered, Is.True);
                Assert.That(HasLabel("Opened the previous save. Close to protect the original files."), Is.True);
            }
            finally
            {
                if (hadUnit) PlayerPrefs.SetInt(UnitKey, previousUnit);
                else PlayerPrefs.DeleteKey(UnitKey);
                PlayerPrefs.Save();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        static bool HasLabel(string value) => Object.FindObjectsByType<TextMeshProUGUI>().Any(label => label.text == value);

        static TMP_InputField Input(string name) => Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == name);

        static void Press(string name) => PhoneLayoutTests.PressImmediately(name);
    }
}
