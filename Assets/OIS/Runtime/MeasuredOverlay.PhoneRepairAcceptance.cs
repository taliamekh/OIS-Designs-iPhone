#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // Called exclusively by the explicitly gated isolated player acceptance.
        async Task VerifyPhoneRepairFlow(string output, JObject report)
        {
            var settings = InputSystem.settings;
            var background = settings.backgroundBehavior;
            var update = settings.updateMode;
            bool runInBackground = Application.runInBackground;
            bool hadPreference = PlayerPrefs.HasKey(CataloguePreferenceKey);
            string preference = PlayerPrefs.GetString(CataloguePreferenceKey);
            var diagnostics = new JObject {
                ["initialApplicationFocused"] = Application.isFocused, ["initialFrame"] = Time.frameCount,
                ["originalBackgroundBehavior"] = background.ToString(), ["originalUpdateMode"] = update.ToString(),
                ["frameTransitions"] = new JArray()
            };
            report["phoneRepairInputDiagnostics"] = diagnostics;
            try
            {
                // This opt-in replay may run in a hidden/background window. Let
                // its synthetic devices reach the ordinary dynamic UI update.
                Application.runInBackground = true;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                await VerifyPhoneRepairFlowWithInput(output, report, diagnostics);
            }
            finally
            {
                settings.backgroundBehavior = background;
                settings.updateMode = update;
                Application.runInBackground = runInBackground;
                if (hadPreference) PlayerPrefs.SetString(CataloguePreferenceKey, preference);
                else PlayerPrefs.DeleteKey(CataloguePreferenceKey);
                PlayerPrefs.Save();
                diagnostics["inputSettingsRestored"] = settings.backgroundBehavior == background && settings.updateMode == update;
                diagnostics["finalApplicationFocused"] = Application.isFocused;
                diagnostics["finalFrame"] = Time.frameCount;
            }
        }

        async Task VerifyPhoneRepairFlowWithInput(string output, JObject report, JObject diagnostics)
        {
            SetView(RoomView.Plan); Show(Page.Editor);
            var floor = project.Floor;
            PressResizeControl("Add"); PressResizeControl("Furnish");
            var search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
            var searchTouch = InputSystem.AddDevice<Touchscreen>();
            int delivered = 0;
            void RecordSearchInput(InputEventPtr inputEvent, InputDevice device)
            {
                if (device == searchTouch) delivered++;
            }
            InputSystem.onEvent += RecordSearchInput;
            try
            {
                await WaitForRepairInputFrames(diagnostics, "search field and device warmup", 3);
                Canvas.ForceUpdateCanvases();
                var rect = search.GetComponent<RectTransform>();
                var point = RectTransformUtility.WorldToScreenPoint(null,
                    rect.TransformPoint(new Vector3(rect.rect.xMax - 18, rect.rect.center.y)));
                diagnostics["searchTouchDevice"] = searchTouch.deviceId;
                diagnostics["searchTouchPoint"] = new JArray(point.x, point.y);
                diagnostics["inputModule"] = EventSystem.current?.currentInputModule?.GetType().Name;
                InputSystem.QueueStateEvent(searchTouch, new TouchState { touchId = 17, phase = TouchPhase.Began, position = point });
                await WaitForRepairInputFrames(diagnostics, "search touch began");
                diagnostics["searchDownDeliveredEvents"] = delivered;
                diagnostics["searchDownPhase"] = searchTouch.primaryTouch.phase.ReadValue().ToString();
                InputSystem.QueueStateEvent(searchTouch, new TouchState { touchId = 17, phase = TouchPhase.Ended, position = point });
                await WaitForRepairInputFrames(diagnostics, "search touch ended");
                ResizeRequire(search.isFocused && EventSystem.current.currentSelectedGameObject == search.gameObject,
                    "Touchscreen events through the UI module did not focus the catalogue field.");
                foreach (char character in "Oak stool") search.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
                search.ForceLabelUpdate();
                ResizeRequire(catalogueFilter.Query == "Oak stool" && matches.Any(item => item == Ois.Rooms.FurnitureAsset.Stool),
                    "TMP key input did not reach catalogue results.");
                report["touchModuleSearchFocus"] = true;
                report["softwareKeyboardSupportedOnWindows"] = TouchScreenKeyboard.isSupported;
                await RenderResizeEvidence(Path.Combine(output, "07-search-input-results.png"));
            }
            finally
            {
                diagnostics["searchDeliveredEvents"] = delivered;
                diagnostics["searchFieldFocused"] = search.isFocused;
                diagnostics["searchSelectedObject"] = EventSystem.current?.currentSelectedGameObject?.name;
                diagnostics["searchFinalPhase"] = searchTouch.primaryTouch.phase.ReadValue().ToString();
                InputSystem.onEvent -= RecordSearchInput;
                InputSystem.RemoveDevice(searchTouch);
            }
            PressResizeControl("Preview Oak stool");
            var pending = PendingFurniture.Pose(new(0, 0), 31);
            SetPlacement(pending);
            await WaitForPendingRepairModel();
            ResizeRequire(project.SelectionBox(pending.Id, true, out var model, out _), "Missing pending model.");
            var touch = InputSystem.AddDevice<Touchscreen>();
            try
            {
                await WaitForRepairInputFrames(diagnostics, "pending touch device warmup", 3);
                Vector2 first = preview.Camera.WorldToScreenPoint(MeasuredGeometry.World(project.ActiveRoom.Center + pending.Center, .2));
                Vector2 second = first + Vector2.right * 65 * scale;
                float zoomBefore = preview.Zoom;
                await Finger(1, TouchPhase.Began, first);
                await Finger(2, TouchPhase.Began, second);
                await Finger(1, TouchPhase.Moved, first - Vector2.right * 20 * scale);
                await Finger(2, TouchPhase.Moved, second + Vector2.right * 30 * scale);
                ResizeRequire(Math.Abs(preview.Zoom - zoomBefore) > .01f, "The production pinch did not move the camera.");
                ResizeRequire(PendingFurniture.SameAs(pending) && project.SelectionBox(pending.Id, true, out var same, out _) && same == model,
                    "Camera handoff discarded, moved or reloaded pending furniture.");
                await Finger(2, TouchPhase.Ended, second);
                await Finger(1, TouchPhase.Moved, first + Vector2.up * 40 * scale);
                ResizeRequire(PendingFurniture.SameAs(pending), "Residual pinch finger manipulated furniture.");
                await Finger(1, TouchPhase.Ended, first);
                ResizeRequire(project.Floor == floor && !project.CanUndo, "Camera movement committed pending furniture.");
                await RenderResizeEvidence(Path.Combine(output, "08-pending-after-camera.png"));
                async Task Finger(int id, TouchPhase phase, Vector2 position)
                {
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = phase, position = position });
                    await WaitForRepairInputFrames(diagnostics, "pending touch " + id + " " + phase);
                }
            }
            finally { InputSystem.RemoveDevice(touch); }
            PressResizeControl("Place item");
            ResizeRequire(PendingFurniture == null && project.Furniture(pending.Id)?.SameAs(pending) == true, "Place failed.");
            project.Undo(false); ResizeRequire(project.Furniture(pending.Id) == null, "One Undo did not remove placement.");
            project.Undo(true); ResizeRequire(project.Furniture(pending.Id)?.SameAs(pending) == true, "Redo did not restore placement.");
            SetView(RoomView.Orbit);
            await WaitForResizeModels();
            var background = preview.Camera.backgroundColor;
            foreach (var state in new[] { ("bright", Color.white), ("dark", new Color(.025f, .025f, .025f)) })
            {
                preview.Camera.backgroundColor = state.Item2;
                await RenderResizeEvidence(Path.Combine(output, "09-controls-" + state.Item1 + ".png"));
            }
            preview.Camera.backgroundColor = background;
            SetView(RoomView.Walk);
            await RenderResizeEvidence(Path.Combine(output, "10-controls-wood-walk.png"));
            SetView(RoomView.Orbit);
            Screen.SetResolution(1170, 2532, FullScreenMode.Windowed);
            for (int i = 0; i < 30 && (Screen.width != 1170 || Screen.height != 2532); i++) await Task.Delay(30);
            report["physical13RenderSupported"] = Screen.width == 1170 && Screen.height == 2532;
            if ((bool)report["physical13RenderSupported"])
                await RenderResizeEvidence(Path.Combine(output, "12-controls-iphone13-physical.png"), 1170, 2532);
            foreach (var profile in new[] { new PhoneLayout.Profile(320, 568, 0, 0), new PhoneLayout.Profile(428, 926, 47, 34) })
            {
                PreviewProfile = profile; await Task.Delay(80);
                Screen.SetResolution(profile.Width, profile.Height, FullScreenMode.Windowed);
                for (int i = 0; i < 30 && (Screen.width != profile.Width || Screen.height != profile.Height); i++) await Task.Delay(30);
                await RenderResizeEvidence(Path.Combine(output, "11-controls-" + profile.Width + ".png"), profile.Width, profile.Height);
            }
            Screen.SetResolution(390, 844, FullScreenMode.Windowed);
            for (int i = 0; i < 30 && (Screen.width != 390 || Screen.height != 844); i++) await Task.Delay(30);
            PreviewProfile = new PhoneLayout.Profile(390, 844, 47, 34); await Task.Delay(80);
            report["phoneRepairs"] = new JObject { ["tmpPointerAndKeyInput"] = true, ["pendingModelRetainedThroughPinch"] = true,
                ["noResidualFingerCommit"] = true, ["singlePlaceUndoRedo"] = true, ["contrastEvidence"] = true,
                ["nativeKeyboardTested"] = false, ["actualRemoteTypingTested"] = false };
        }

        async Task WaitForRepairInputFrames(JObject diagnostics, string transition, int count = 2)
        {
            int first = Time.frameCount;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (Time.frameCount - first < count && timer.Elapsed.TotalSeconds < 5) await Task.Delay(10);
            ((JArray)diagnostics["frameTransitions"]).Add(new JObject {
                ["transition"] = transition, ["firstFrame"] = first, ["lastFrame"] = Time.frameCount,
                ["elapsedMilliseconds"] = timer.ElapsedMilliseconds, ["applicationFocused"] = Application.isFocused
            });
            ResizeRequire(Time.frameCount - first >= count, "The player did not advance warm input frames for " + transition + ".");
        }

        async Task WaitForPendingRepairModel()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!project.GhostReady && timer.Elapsed.TotalSeconds < 30) await Task.Delay(30);
            ResizeRequire(project.GhostReady, "The pending furniture model did not attach.");
        }
    }
}
#endif
