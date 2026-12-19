using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed class LatencyInputTests : CataloguePreferenceFixture
    {
        RoomPreview preview;
        MeasuredProject project;
        Touchscreen touch;
        string folder;
        FloorPlan original;
        byte[] saved;
        string roomId, levelId;
        InputSettings.BackgroundBehavior previousBackground;
        InputSettings.EditorInputBehaviorInPlayMode previousEditor;
        InputSettings.UpdateMode previousUpdate;
        Button observedButton;
        UnityAction clickObserver;

        [SetUp]
        public void ScopeInput()
        {
            var settings = InputSystem.settings;
            (previousBackground, previousEditor, previousUpdate) =
                (settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode, settings.updateMode);
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            touch = InputSystem.AddDevice<Touchscreen>();
        }

        [UnitySetUp]
        public IEnumerator OpenRoom()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-latency-input-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(6, 6, 3))), 0);
            saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            preview = Object.FindAnyObjectByType<RoomPreview>();
            project = Object.FindAnyObjectByType<MeasuredProject>();
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings");
            yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
            yield return PhoneLayoutTests.Press("2D");
            preview.ResetView();
            yield return null;
            original = project.Floor;
            roomId = project.ActiveRoom.Id;
            levelId = project.ActiveLevel.Id;
        }

        [TearDown]
        public void RestoreInputAndFiles()
        {
            try
            {
                if (observedButton && clickObserver != null) observedButton.onClick.RemoveListener(clickObserver);
                var input = Object.FindAnyObjectByType<RoomInput>();
                if (input) input.enabled = false;
                if (preview && preview.Overlay)
                {
                    preview.Overlay.CancelPlacement();
                    preview.Overlay.enabled = false;
                }
                if (touch?.added == true) InputSystem.RemoveDevice(touch);
            }
            finally
            {
                var settings = InputSystem.settings;
                (settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode, settings.updateMode) =
                    (previousBackground, previousEditor, previousUpdate);
                if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator CompleteTouchGestureInOneInputUpdatePansScene()
        {
            Vector2 start = ScenePoint();
            Vector2 end = start + Vector2.right * 55 * preview.Overlay.SceneScale;
            Vector3 cameraBefore = preview.Camera.transform.position;
            Queue(41, TouchPhase.Began, start);
            Queue(41, TouchPhase.Moved, end);
            Queue(41, TouchPhase.Ended, end);
            InputSystem.Update();
            yield return null;
            Assert.That(Vector3.Distance(preview.Camera.transform.position, cameraBefore), Is.GreaterThan(.05f),
                "Began, Moved and Ended received together must preserve the complete scene gesture.");
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator PressAndMoveInOneInputUpdatePansBeforeLaterRelease()
        {
            Vector2 start = ScenePoint();
            Vector2 end = start + Vector2.right * 55 * preview.Overlay.SceneScale;
            Vector3 cameraBefore = preview.Camera.transform.position;
            Queue(42, TouchPhase.Began, start);
            Queue(42, TouchPhase.Moved, end);
            InputSystem.Update();
            yield return null;
            Assert.That(Vector3.Distance(preview.Camera.transform.position, cameraBefore), Is.GreaterThan(.05f),
                "Control: retaining an active touch already permits its begin and move in one update.");
            Vector3 afterMove = preview.Camera.transform.position;
            Queue(42, TouchPhase.Ended, end);
            InputSystem.Update();
            yield return null;
            Assert.That(Vector3.Distance(preview.Camera.transform.position, afterMove), Is.LessThan(.001f));
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator CompleteControllerDragInOneInputUpdateSuppressesWalkClick()
        {
            yield return PhoneLayoutTests.Press("3D");
            observedButton = GameObject.Find("Camera ball").GetComponent<Button>();
            var joystick = observedButton.GetComponent<RoomJoystick>();
            Assert.That(joystick, Is.Not.Null);
            var target = PhoneLayoutTests.BoundsInWindow(observedButton.transform);
            Vector2 start = target.center;
            Vector2 end = start + Vector2.right * 12 * preview.Overlay.SceneScale;
            Assert.That(target.Contains(end), Is.True,
                "Keep release inside the control so the UI module actually dispatches its click.");
            int clicks = 0;
            bool suppressedAtClick = false;
            clickObserver = () => { clicks++; suppressedAtClick = joystick.SuppressesClick; };
            observedButton.onClick.AddListener(clickObserver);
            Queue(43, TouchPhase.Began, start);
            Queue(43, TouchPhase.Moved, end);
            Queue(43, TouchPhase.Ended, end);
            InputSystem.Update();
            yield return null;
            Assert.That(clicks, Is.EqualTo(1), "Touch events must travel through InputSystemUIInputModule to the real button.");
            Assert.That(suppressedAtClick, Is.True,
                "A completed controller drag must retain its initiating finger's start, even after release.");
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit), "A controller drag must not toggle Walk on release.");
            Assert.That(joystick.Direction, Is.EqualTo(Vector2.zero));
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator CompletePinchInOneInputUpdateKeepsItsZoom()
        {
            Vector2 center = ScenePoint();
            float scale = preview.Overlay.SceneScale;
            Vector2 left = center - Vector2.right * 20 * scale;
            Vector2 right = center + Vector2.right * 20 * scale;
            Queue(51, TouchPhase.Began, left);
            Queue(52, TouchPhase.Began, right);
            Queue(51, TouchPhase.Moved, center - Vector2.right * 35 * scale);
            Queue(52, TouchPhase.Moved, center + Vector2.right * 35 * scale);
            Queue(52, TouchPhase.Ended, center + Vector2.right * 35 * scale);
            Queue(51, TouchPhase.Ended, center - Vector2.right * 35 * scale);
            InputSystem.Update();
            yield return null;
            Assert.That(preview.Zoom, Is.EqualTo(1.75f).Within(.01f));
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator TransientAdditionalFingersInOneInputUpdatePreservePendingPlacement([Values(false, true)] bool thirdFinger)
        {
            yield return OpenPendingSofa();
            var overlay = preview.Overlay;
            var pending = overlay.PendingFurniture;
            var inserted = project.Floor;
            Assert.That(project.SelectionBox(pending.Id, false, out var model, out _), Is.True);
            Vector3 originalPosition = model.position;
            int models = FurniturePayload.Shared.ModelCount;
            Assert.That(models, Is.EqualTo(1), "This must retain a real catalogue model lease.");
            Vector3 world = MeasuredGeometry.World(project.ActiveRoom.Center + pending.Center, pending.Asset.Height * .55);
            Vector2 start = preview.Camera.WorldToScreenPoint(world);
            Vector2 moved = preview.Camera.WorldToScreenPoint(world + new Vector3(.31f, 0, .17f));
            Queue(61, TouchPhase.Began, start);
            Queue(61, TouchPhase.Moved, moved);
            InputSystem.Update();
            yield return null;
            Assert.That(Vector3.Distance(model.position, originalPosition), Is.GreaterThan(.1f), "The first finger must own a real committed-model preview drag.");
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            var camera = (preview.Camera.transform.position, preview.Camera.transform.rotation, preview.Zoom);
            Vector2 second = overlay.FramingStage.center + Vector2.right * 55 * overlay.SceneScale;
            Vector2 third = overlay.FramingStage.center + Vector2.up * 55 * overlay.SceneScale;
            Assert.That(overlay.IsInStage(second) && overlay.IsInStage(third), Is.True);
            Queue(62, TouchPhase.Began, second);
            if (thirdFinger) Queue(63, TouchPhase.Began, third);
            Queue(62, TouchPhase.Ended, second);
            if (thirdFinger) Queue(63, TouchPhase.Ended, third);
            Queue(61, TouchPhase.Moved, moved + Vector2.left * 50 * overlay.SceneScale);
            InputSystem.Update();
            yield return null;
            Assert.That(model.position, Is.EqualTo(originalPosition),
                "Camera handoff cancels the uncommitted drag; a residual finger cannot resume it.");
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            Assert.That((preview.Camera.transform.position, preview.Camera.transform.rotation, preview.Zoom), Is.EqualTo(camera));
            Assert.That(project.SelectionBox(pending.Id, false, out var after, out _), Is.True);
            Assert.That(after, Is.SameAs(model), "A transient multi-touch handoff must retain its model lease.");
            Assert.That(FurniturePayload.Shared.ModelCount, Is.EqualTo(models));
            Queue(61, TouchPhase.Ended, moved);
            InputSystem.Update();
            yield return null;
            Assert.That(model.position, Is.EqualTo(originalPosition));
            AssertCommittedPlacementUnchanged(inserted, pending.Id);
        }

        [UnityTest]
        public IEnumerator CanceledPendingDragInOneInputUpdateRestoresItsPose()
        {
            yield return OpenPendingSofa();
            var pending = preview.Overlay.PendingFurniture;
            var inserted = project.Floor;
            Vector3 originalPosition = project.FurnitureTransform(pending.Id).position;
            Vector3 world = MeasuredGeometry.World(project.ActiveRoom.Center + pending.Center, pending.Asset.Height * .55);
            Vector2 start = preview.Camera.WorldToScreenPoint(world);
            Vector2 end = preview.Camera.WorldToScreenPoint(world + new Vector3(.31f, 0, .17f));
            Queue(71, TouchPhase.Began, start);
            Queue(71, TouchPhase.Moved, end);
            Queue(71, TouchPhase.Canceled, end);
            InputSystem.Update();
            yield return null;
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            Assert.That(project.FurnitureTransform(pending.Id).position, Is.EqualTo(originalPosition));
            AssertCommittedPlacementUnchanged(inserted, pending.Id);
        }

        [UnityTest]
        public IEnumerator FocusLossDiscardsResetOrResidualFingerBeforeAcceptingFreshTouch([Values(false, true)] bool resetDevice)
        {
            Vector2 start = ScenePoint();
            float scale = preview.Overlay.SceneScale;
            Queue(91, TouchPhase.Began, start);
            InputSystem.Update();
            yield return null;
            var input = Object.FindAnyObjectByType<RoomInput>();
            input.SendMessage("OnApplicationFocus", false, SendMessageOptions.RequireReceiver);
            Vector3 before = preview.Camera.transform.position;
            if (resetDevice) InputSystem.ResetDevice(touch);
            else
            {
                Queue(91, TouchPhase.Moved, start + Vector2.right * 35 * scale);
                InputSystem.Update();
                yield return null;
                Assert.That(preview.Camera.transform.position, Is.EqualTo(before),
                    "A held finger moving after focus loss has no new scene-start ownership.");
                Queue(91, TouchPhase.Ended, start);
                InputSystem.Update();
                yield return null;
            }
            Queue(92, TouchPhase.Began, start);
            Queue(92, TouchPhase.Moved, start + Vector2.right * 55 * scale);
            Queue(92, TouchPhase.Ended, start + Vector2.right * 55 * scale);
            InputSystem.Update();
            yield return null;
            Assert.That(Vector3.Distance(preview.Camera.transform.position, before), Is.GreaterThan(.05f),
                "Native phase-None resets must not leave an old active finger blocking a fresh touch.");
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator DeviceResetOrDisableDiscardsOldTouchOwnership([Values("soft", "hard", "disable")] string reset)
        {
            Vector2 start = ScenePoint();
            float scale = preview.Overlay.SceneScale;
            Queue(101, TouchPhase.Began, start);
            InputSystem.Update();
            yield return null;
            Vector3 before = preview.Camera.transform.position;
            if (reset == "disable")
            {
                InputSystem.DisableDevice(touch);
                InputSystem.EnableDevice(touch);
            }
            else InputSystem.ResetDevice(touch, alsoResetDontResetControls: reset == "hard");
            Queue(102, TouchPhase.Began, start);
            Queue(102, TouchPhase.Moved, start + Vector2.right * 55 * scale);
            Queue(102, TouchPhase.Ended, start + Vector2.right * 55 * scale);
            InputSystem.Update();
            yield return null;
            Assert.That(Vector3.Distance(preview.Camera.transform.position, before), Is.GreaterThan(.05f));
            AssertProjectUnchanged();
        }

        IEnumerator OpenPendingSofa()
        {
            yield return PhoneLayoutTests.Press("Furnish");
            GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "chaise return sofa";
            yield return PhoneLayoutTests.Press("Preview Chaise return sofa");
            string id = preview.Overlay.PendingFurniture.Id;
            yield return CatalogueImportTests.Until(() => project.FurnitureReady(id));
            Assert.That(project.Furniture(id), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator BoundedSyntheticInputDeliveryTelemetry()
        {
            string destination = Environment.GetEnvironmentVariable("OIS_INPUT_LATENCY_RESULTS");
            if (string.IsNullOrWhiteSpace(destination)) Assert.Ignore("Set OIS_INPUT_LATENCY_RESULTS to opt into after-only input telemetry.");
            Assert.That(Path.IsPathRooted(destination), Is.True, "The telemetry destination must be absolute.");
            var milliseconds = new List<double>(60);
            var frames = new List<double>(60);
            var report = new InputDeliveryReport
            {
                sourceSha = Environment.GetEnvironmentVariable("OIS_LATENCY_SOURCE_SHA") ?? "unset",
                scope = "After-only synthetic Windows application delivery: event queue/InputSystem.Update to first coroutine-observed camera change. " +
                    "Observation is frame-granular; excludes physical finger, USB/Remote transport and display latency. No prior timing distribution is inferred.",
                unity = Application.unityVersion, platform = Application.platform.ToString(),
                screen = Screen.width + "x" + Screen.height, focusedAtStart = Application.isFocused,
                updateMode = InputSystem.settings.updateMode.ToString(), attempted = 60
            };
            Vector2 point = ScenePoint();
            Queue(81, TouchPhase.Began, point);
            InputSystem.Update();
            yield return null;
            for (int sample = 0; sample < report.attempted; ++sample)
            {
                Vector3 before = preview.Camera.transform.position;
                int frame = Time.frameCount;
                point += Vector2.right * (sample % 2 == 0 ? 3 : -3) * preview.Overlay.SceneScale;
                var timer = Stopwatch.StartNew();
                Queue(81, TouchPhase.Moved, point);
                InputSystem.Update();
                while (Vector3.Distance(preview.Camera.transform.position, before) <= .0001f && Time.frameCount - frame < 8)
                    yield return null;
                timer.Stop();
                if (Vector3.Distance(preview.Camera.transform.position, before) > .0001f)
                {
                    report.accepted++;
                    milliseconds.Add(timer.Elapsed.TotalMilliseconds);
                    frames.Add(Time.frameCount - frame);
                }
                else report.lost++;
            }
            Queue(81, TouchPhase.Ended, point);
            InputSystem.Update();
            yield return null;
            report.milliseconds = DeliveryStats.Of(milliseconds);
            report.frames = DeliveryStats.Of(frames);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.WriteAllText(destination, JsonUtility.ToJson(report, true));
            Assert.That(report.accepted, Is.EqualTo(report.attempted));
            Assert.That(report.lost, Is.Zero);
            AssertProjectUnchanged();
        }

        [Serializable]
        sealed class InputDeliveryReport
        {
            public string sourceSha, scope, unity, platform, screen, updateMode;
            public bool focusedAtStart;
            public int attempted, accepted, lost;
            public DeliveryStats milliseconds, frames;
        }

        [Serializable]
        sealed class DeliveryStats
        {
            public int samples;
            public double p50, p95, p99, maximum;
            internal static DeliveryStats Of(List<double> values)
            {
                if (values.Count == 0) return new DeliveryStats { p50 = -1, p95 = -1, p99 = -1, maximum = -1 };
                var ordered = values.OrderBy(value => value).ToArray();
                return new DeliveryStats { samples = ordered.Length, p50 = At(.50), p95 = At(.95), p99 = At(.99), maximum = ordered[^1] };
                double At(double fraction) => ordered[Math.Max(0, (int)Math.Ceiling(ordered.Length * fraction) - 1)];
            }
        }

        Vector2 ScenePoint()
        {
            Canvas.ForceUpdateCanvases();
            Vector2 point = preview.Overlay.FramingStage.center + new Vector2(21, -17) * preview.Overlay.SceneScale;
            Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
            Assert.That(preview.Overlay.IsInStage(point), Is.True);
            Assert.That(preview.TryFloorPoint(point, out _), Is.True);
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits, Is.Empty, "The regression gesture must begin on the scene, away from UI.");
            return point;
        }

        void Queue(int id, TouchPhase phase, Vector2 point) => InputSystem.QueueStateEvent(touch,
            new TouchState { touchId = id, phase = phase, position = point });

        void AssertCommittedPlacementUnchanged(FloorPlan inserted, string id)
        {
            Assert.That(project.Floor, Is.SameAs(inserted));
            Assert.That(project.Furniture(id), Is.Not.Null);
            Assert.That(project.Dirty && project.CanUndo, Is.True);
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(roomId));
            Assert.That(project.ActiveLevel.Id, Is.EqualTo(levelId));
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(original)); Assert.That(project.CanUndo, Is.False);
            Assert.That(project.Furniture(id), Is.Null, "Catalogue selection owns the single insertion history entry.");
            project.Undo(true); Assert.That(project.Floor, Is.SameAs(inserted));
        }

        void AssertProjectUnchanged()
        {
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(roomId));
            Assert.That(project.ActiveLevel.Id, Is.EqualTo(levelId));
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));
        }
    }
}
