using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed class PlanDimensionWorkflowTests : CataloguePreferenceFixture
    {
        string folder;
        int previousUnit;
        MeasuredProject project;
        MeasuredOverlay overlay;
        RoomPreview preview;

        [UnitySetUp]
        public IEnumerator PreparePlan()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-dimensions-" + Guid.NewGuid().ToString("N"));
            previousUnit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(new RoomSaveStore(folder));
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            preview = Object.FindAnyObjectByType<RoomPreview>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return null;
        }

        [TearDown]
        public void ResetPlan()
        {
            if (previousUnit < 0) PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
            else PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, previousUnit);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        static IEnumerator Press(string name) => PhoneLayoutTests.Press(name);

        void CheckLabels(PlanRoom room)
        {
            Canvas.ForceUpdateCanvases();
            Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
            Assert.That(preview.Camera.orthographic, Is.True);
            Assert.That(GameObject.Find("Dialog backdrop"), Is.Null);
            var loop = room.Inside();
            for (int i = 0; i < loop.Length; i++)
            {
                var label = GameObject.Find("Wall dimension " + room.Id + " " + i);
                Assert.That(label, Is.Not.Null, "Missing wall " + i);
                var text = label.GetComponent<TextMeshProUGUI>();
                Assert.That(text.text, Is.EqualTo(Measurement.Label(WallEditing.Length(loop, i), MeasurementUnit.Metres)));
                Assert.That(text.raycastTarget, Is.False);
                Assert.That(text.GetComponent<AdaptiveGuideForeground>(), Is.Not.Null);
                var at = PhoneLayoutTests.BoundsInWindow(label.transform).center;
                Assert.That(overlay.TryPlanDimension(at, out var key), Is.True);
                Assert.That(key, Is.EqualTo(new WallEdgeKey(room.Id, i)));
            }
        }

        [UnityTest]
        public IEnumerator TArmTouchDragDraftResumeUndoAndReopen()
        {
            yield return Press("Create room or floor plan");
            yield return Press("Kitchen");
            yield return Press("T-shape");
            var draft = project.Draft;
            CheckLabels(draft.Proposed);
            Vector2 Arm() => PhoneLayoutTests.BoundsInWindow(GameObject.Find("Wall dimension " + draft.Id + " 2").transform).center;
            var from = Arm();
            yield return Touch(from, from + Vector2.left * (25 * overlay.SceneScale));
            Assert.That(GameObject.Find("Dimension controls"), Is.Null, "Panning from a label must not edit.");
            yield return Press("Fit");
            yield return Touch(Arm(), Arm());
            Assert.That(overlay.EditorModalOpen, Is.False);
            Assert.That(GameObject.Find("Dimension controls"), Is.Not.Null);
            Assert.That(overlay.FramingStage.height / overlay.SceneScale, Is.GreaterThan(300));
            yield return Press("Dimension key 2");
            yield return Press("Dimension Done");
            Assert.That(WallEditing.Length(project.Draft.Proposed.Inside(), 2), Is.EqualTo(2).Within(1e-7));
            yield return Press("Ceiling height");
            yield return Press("Dimension key 3");
            yield return Press("Dimension Done");
            yield return Press("Save draft");
            yield return Press("Resume draft");
            CheckLabels(project.Draft.Proposed);
            Assert.That(project.Draft.Proposed.Interior.Height, Is.EqualTo(3));
            yield return Press("Create room");
            CheckLabels(project.ActiveRoom);
            var original = project.Floor;
            yield return Press("Edit dimension");
            yield return Press("Dimension key 6");
            yield return Press("Dimension Done");
            Assert.That(project.State.Width, Is.EqualTo(6).Within(1e-7));
            Assert.That(WallEditing.Length(project.ActiveRoom.Inside(), 0), Is.EqualTo(1.6).Within(1e-7));
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(original));
            project.Undo(true);
            Assert.That(project.Save() && project.Close() && project.OpenSaved(), Is.True);
            Assert.That(project.State.Width, Is.EqualTo(6).Within(1e-7));
            Assert.That(WallEditing.Length(project.ActiveRoom.Inside(), 0), Is.EqualTo(1.6).Within(1e-7));
        }

        [UnityTest]
        public IEnumerator AllJoinedFacesAreAddressableAndOverallWidthLeavesStemUnscaled()
        {
            var room = new PlanRoom("first", "Room", RoomShape.TShape, default, MeasuredProject.Sample);
            var other = new PlanRoom("second", "Hall", RoomShape.Rectangle, new(0, 3.12), MeasuredProject.Sample);
            var floor = new FloorPlan(new[] { room, other });
            Assert.That(floor.Walls().Any(w => w.Shared), Is.True);
            Assert.That(project.CreateHouse(new[] { new MeasuredLevel("ground", "Ground", 0, default, floor) }), Is.True);
            Assert.That(project.Save() && project.Close(), Is.True);
            yield return Press("Settings");
            yield return Press("Done");
            yield return Press("Open saved room");
            yield return Press("2D");
            CheckLabels(room);
            CheckLabels(other);
            Assert.That(project.ResizeConnectedLayout(4.5, 3, 2.6), Is.True, project.Status);
            Assert.That(WallEditing.Length(project.ActiveRoom.Inside(), 0), Is.EqualTo(1.6).Within(1e-7));
            Assert.That(project.Walls.Any(w => w.Shared), Is.True);
            Assert.That(project.Floor.Validate(), Is.Null);
        }

        static IEnumerator Touch(Vector2 from, Vector2 to)
        {
            var settings = InputSystem.settings;
            var original = (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode,
                Application.runInBackground);
            var touch = InputSystem.AddDevice<Touchscreen>();
            try
            {
                Application.runInBackground = true;
                settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                touch.MakeCurrent();
                yield return null;
                foreach (var phase in new[] { TouchPhase.Began, TouchPhase.Moved, TouchPhase.Ended })
                {
                    InputSystem.QueueStateEvent(touch, new TouchState
                        { touchId = 715, phase = phase, position = phase == TouchPhase.Began ? from : to });
                    yield return null;
                    yield return null;
                }
            }
            finally
            {
                InputSystem.RemoveDevice(touch);
                (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode,
                    Application.runInBackground) = original;
            }
        }
    }
}
