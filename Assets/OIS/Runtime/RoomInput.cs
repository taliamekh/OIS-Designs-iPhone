using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using Screen = UnityEngine.Device.Screen;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview
{
    public sealed class RoomInput : MonoBehaviour
    {
        [SerializeField] RoomPreview preview;
        enum Gesture { Idle, Scene, Furniture, LegacyBench, Selection, SurfaceSelection, PlanTool, Pinch, WaitForRelease, Opening, Dimension }
        Ois.Rooms.WallEdgeKey pressedDimension;

        readonly List<(int id, Vector2 point, Vector2 start)> active = new(4);
        readonly List<TouchSample> touchSamples = new(16);
        readonly Dictionary<int, bool> sceneStarts = new(4);
        readonly List<RaycastResult> uiHits = new(4);
        Gesture gesture;
        Vector2 previous, pinchCenter, surfacePoint, sceneStart;
        Vector3 benchStart, grabOffset;
        float pinchDistance;
        bool usingTouch, sawMultipleTouches, deselectOnTap, finishTargetTap;
        (string furniture, bool bench)? touchSelection;
        (int width, int height, ScreenOrientation orientation, Rect camera, float scale, RoomView view) touchViewport;
        int touchId, otherPinchId, walkStickId;
        bool walkLook;
        InputAction touchPress, mousePress;
        Touchscreen touchScreen;
        Vector2 mouseStart;
        bool mouseStarted, mousePan, mouseStartedOnScene;

        struct TouchSample
        {
            internal Touchscreen screen;
            internal int id;
            internal TouchPhase phase;
            internal Vector2 point, start;
            internal bool startsOnScene, startsOnStick, reset;
        }

        float PixelsPerPoint => preview.Overlay ? Mathf.Max(.001f, preview.Overlay.SceneScale) :
            Mathf.Max(1f, preview.Camera.pixelWidth) / 390f;

        public void Configure(RoomPreview room) => preview = room;
        void OnEnable()
        {
            touchPress = new InputAction(type: InputActionType.PassThrough);
            touchPress.AddBinding("<Touchscreen>/touch*/phase");
            touchPress.AddBinding("<Touchscreen>/touch*/position");
            touchPress.performed += RememberTouch;
            touchPress.Enable();
            mousePress = new InputAction(type: InputActionType.PassThrough);
            mousePress.AddBinding("<Mouse>/leftButton");
            mousePress.AddBinding("<Mouse>/rightButton");
            mousePress.AddBinding("<Mouse>/middleButton");
            mousePress.performed += RememberMousePress;
            mousePress.Enable();
            InputSystem.onDeviceChange += RememberDeviceChange;
        }

        void OnDisable()
        {
            Cancel();
            InputSystem.onDeviceChange -= RememberDeviceChange;
            touchPress.Dispose();
            mousePress.Dispose();
            sceneStarts.Clear();
            active.Clear();
            touchSamples.Clear();
            touchScreen = null;
            walkStickId = 0;
            sawMultipleTouches = mouseStarted = usingTouch = false;
        }

        void RememberTouch(InputAction.CallbackContext context)
        {
            if (!preview || context.control.parent is not TouchControl touch || touch.device != Touchscreen.current) return;
            int id = touch.touchId.ReadValue();
            var phase = touch.phase.ReadValue();
            if (id == 0 || phase is TouchPhase.None or TouchPhase.Stationary) return;
            var point = touch.position.ReadValue();
            if (touchSamples.Count > 0)
            {
                var last = touchSamples[^1];
                if (last.screen == touch.device && last.id == id && last.phase == phase && last.point == point) return;
            }
            var start = touch.startPosition.ReadValue();
            // Input actions see each applied event. Keep its values until Update,
            // including a complete gesture delivered within one input update.
            bool scene = phase == TouchPhase.Began && OverStage(start);
            bool stick = phase == TouchPhase.Began && !scene && preview.Overlay?.WalkCameraActive == true &&
                uiHits.Count > 0 && uiHits[0].gameObject.GetComponentInParent<RoomJoystick>();
            touchSamples.Add(new TouchSample { screen = (Touchscreen)touch.device, id = id, phase = phase,
                point = point, start = start, startsOnScene = scene, startsOnStick = stick });
        }

        void RememberMousePress(InputAction.CallbackContext context)
        {
            var button = (ButtonControl)context.control;
            if (!preview || !button.isPressed) return;
            var mouse = (Mouse)button.device;
            mouseStart = mouse.position.ReadValue();
            mousePan = button != mouse.leftButton;
            mouseStartedOnScene = OverStage(mouseStart);
            mouseStarted = true;
        }

        void RememberDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device is not Touchscreen screen || (screen != Touchscreen.current && screen != touchScreen)) return;
            if (change is InputDeviceChange.SoftReset or InputDeviceChange.HardReset or InputDeviceChange.Disabled or
                InputDeviceChange.Disconnected or InputDeviceChange.Removed)
                touchSamples.Add(new TouchSample { screen = screen, reset = true });
        }

        void Update()
        {
            if (!preview) return;
            var screen = Touchscreen.current;
            bool hadTouch = usingTouch;
            if (touchScreen != screen)
            {
                if (usingTouch) Cancel();
                active.Clear();
                ResetTouchStarts();
                usingTouch = false;
                walkStickId = 0;
                touchScreen = screen;
            }
            if (usingTouch)
            {
                var viewport = (Screen.width, Screen.height, Screen.orientation, preview.Camera.pixelRect, PixelsPerPoint, preview.View);
                if (viewport != touchViewport)
                {
                    // A system rotation can change both the finger coordinates and camera rays in one input frame.
                    Cancel();
                    gesture = Gesture.WaitForRelease;
                }
            }
            if (usingTouch && !walkLook && preview.Overlay?.NativeWalkStickHeld == true) HandOffToWalkLook();
            for (int i = 0; i < touchSamples.Count; ++i)
            {
                var sample = touchSamples[i];
                if (sample.screen != screen) continue;
                hadTouch = true;
                ReadTouchSample(sample);
            }
            touchSamples.Clear();
            if (hadTouch || walkStickId != 0) return;
            ResetTouchStarts();
            ReadMouse();
        }

        void ReadTouchSample(TouchSample sample)
        {
            if (sample.reset)
            {
                if (usingTouch) Cancel();
                active.Clear();
                ResetTouchStarts();
                usingTouch = false;
                walkStickId = 0;
                return;
            }
            // The movement stick has its own pointer capture. Keep it out of the
            // scene gesture count, even when it moves outside its original UI rect.
            if (sample.startsOnStick && walkStickId == 0)
            {
                walkStickId = sample.id;
                HandOffToWalkLook();
            }
            if (sample.id == walkStickId)
            {
                if (sample.phase is TouchPhase.Ended or TouchPhase.Canceled) walkStickId = 0;
                return;
            }
            int index = -1;
            for (int i = 0; i < active.Count; ++i)
                if (active[i].id == sample.id) { index = i; break; }
            if (sample.phase is TouchPhase.Began or TouchPhase.Moved)
            {
                if (sample.phase == TouchPhase.Began) sceneStarts[sample.id] = sample.startsOnScene;
                var finger = (sample.id, sample.point, sample.start);
                if (index < 0) active.Add(finger);
                else active[index] = finger;
                if (!usingTouch)
                {
                    if (gesture != Gesture.Idle) Cancel();
                    touchViewport = (Screen.width, Screen.height, Screen.orientation, preview.Camera.pixelRect, PixelsPerPoint, preview.View);
                }
                usingTouch = true;
                mouseStarted = false;
                sawMultipleTouches |= active.Count > 1;
                ReadTouch(false, null);
                return;
            }
            if (index >= 0) active.RemoveAt(index);
            sceneStarts.Remove(sample.id);
            if (!usingTouch) return;
            bool canceled = sample.id == touchId && sample.phase == TouchPhase.Canceled;
            Vector2? released = sample.id == touchId && sample.phase == TouchPhase.Ended ? sample.point : null;
            if (active.Count > 0)
            {
                ReadTouch(canceled, released);
                return;
            }
            if (!canceled && !sawMultipleTouches && released is Vector2 point)
            {
                Continue(point, false);
                Finish();
            }
            else Cancel();
            usingTouch = mouseStarted = false;
            ResetTouchStarts();
        }

        void HandOffToWalkLook()
        {
            if (active.Count != 1 || !StartedOnScene(active[0].id) || gesture == Gesture.WaitForRelease) return;
            // Look may have started on a selectable object before movement began.
            // Roll back that tentative pick and continue from its current pixel.
            Cancel();
            touchId = active[0].id;
            previous = sceneStart = active[0].point;
            gesture = Gesture.Scene;
            walkLook = true;
        }

        void ResetTouchStarts()
        {
            sceneStarts.Clear();
            sawMultipleTouches = false;
        }

        void ReadTouch(bool canceled, Vector2? released)
        {
            if (gesture == Gesture.WaitForRelease) return;
            var first = active[0];
            if (gesture == Gesture.Pinch)
            {
                if (active.Count != 2 || first.id != touchId || active[1].id != otherPinchId)
                {
                    gesture = Gesture.WaitForRelease;
                    return;
                }
                var (center, distance) = PinchPoints();
                preview.ZoomScene(preview.Zoom * (distance / pinchDistance), pinchCenter, center);
                (pinchCenter, pinchDistance) = (center, distance);
                return;
            }
            if (active.Count > 1 || sawMultipleTouches)
            {
                bool cameraOwns = active.Count == 2 && preview.View != RoomView.Walk &&
                    StartedOnScene(first.id) && StartedOnScene(active[1].id);
                Cancel(cameraOwns);
                if (!cameraOwns)
                {
                    gesture = Gesture.WaitForRelease;
                    return;
                }
                (touchId, otherPinchId) = (first.id, active[1].id);
                (pinchCenter, pinchDistance) = PinchPoints();
                gesture = Gesture.Pinch;
                return;
            }
            if (gesture == Gesture.Idle)
            {
                touchId = first.id;
                touchSelection = preview.SelectionState;
                if (StartedOnScene(first.id) && preview.View == RoomView.Walk &&
                    (walkStickId != 0 || preview.Overlay?.NativeWalkStickHeld == true))
                    HandOffToWalkLook();
                else Begin(first.start, false, StartedOnScene(first.id));
            }
            else if (first.id != touchId)
            {
                if (!canceled && released is Vector2 point)
                {
                    Continue(point, false);
                    Finish();
                }
                else Cancel();
                gesture = Gesture.WaitForRelease;
                return;
            }
            Continue(first.point, false);
        }

        bool StartedOnScene(int id) => sceneStarts.TryGetValue(id, out bool scene) && scene;

        (Vector2 center, float distance) PinchPoints()
        {
            Vector2 first = active[0].point;
            Vector2 second = active[1].point;
            return ((first + second) * .5f, Mathf.Max(PixelsPerPoint, Vector2.Distance(first, second)));
        }

        void ReadMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 point = mouse.position.ReadValue();
            bool pan = mouse.middleButton.isPressed || mouse.rightButton.isPressed;
            if (mouseStarted)
            {
                Begin(mouseStart, mousePan, mouseStartedOnScene);
                Continue(point, mousePan);
                mouseStarted = false;
            }
            else if (mouse.leftButton.isPressed || pan ||
                mouse.leftButton.wasReleasedThisFrame || mouse.rightButton.wasReleasedThisFrame || mouse.middleButton.wasReleasedThisFrame)
                Continue(point, mousePan);
            if (!mouse.leftButton.isPressed && !pan) Finish();
            float scroll = mouse.scroll.ReadValue().y;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange)
                scroll /= 120f;
#endif
            if ((gesture is Gesture.Idle or Gesture.Scene) && !Mathf.Approximately(scroll, 0) && OverStage(point))
                preview.ZoomScene(preview.Zoom * Mathf.Exp(scroll * .144f), point, point);
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (preview.Overlay?.EditorModalOpen == true)
            {
                if (keyboard.escapeKey.wasPressedThisFrame) preview.Overlay.CancelEditorModal();
                return;
            }
            var events = EventSystem.current;
            var selected = events ? events.currentSelectedGameObject : null;
            if (selected && selected.TryGetComponent<TMP_InputField>(out var field) && field.isFocused) return;
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                Cancel();
                preview.Overlay?.CancelPlacement();
                if (mouse.leftButton.isPressed || pan) gesture = Gesture.WaitForRelease;
            }
            if (keyboard.rKey.wasPressedThisFrame && gesture == Gesture.Idle && preview.Overlay?.ViewOnly != true)
                preview.RotateBench();
            if (keyboard.wKey.wasPressedThisFrame) preview.Step(1);
            if (keyboard.sKey.wasPressedThisFrame) preview.Step(-1);
        }

        void Begin(Vector2 point, bool pan, bool startsOnScene)
        {
            previous = point;
            sceneStart = point;
            if (!startsOnScene)
            {
                gesture = Gesture.WaitForRelease;
                return;
            }
            if (preview.Overlay?.ViewOnly == true)
            {
                gesture = Gesture.Scene;
                deselectOnTap = false;
                return;
            }
            if (!pan && preview.Overlay?.FinishEditorOpen == true)
            {
                surfacePoint = point;
                finishTargetTap = true;
                gesture = Gesture.SurfaceSelection;
                deselectOnTap = false;
                return;
            }
            if (preview.Overlay?.MaterialPickerOpen == true)
            {
                gesture = Gesture.Scene;
                deselectOnTap = false;
                return;
            }
            if (!pan && preview.Overlay && preview.Overlay.TryPlanDimension(point, out pressedDimension))
            {
                gesture = Gesture.Dimension;
                deselectOnTap = false;
                return;
            }
            if (!pan && preview.Overlay?.OpeningEditorActive == true && preview.Overlay.BeginOpeningPointer(point))
            {
                gesture = Gesture.Opening;
                deselectOnTap = false;
                return;
            }
            // Opening the editor removes the stick. In Walk wait for a tap to
            // finish so a second finger can still claim movement.
            if (!pan && !(usingTouch && preview.Overlay?.WalkCameraActive == true) &&
                preview.Overlay?.TrySelectOpening(point) == true)
            {
                gesture = Gesture.Selection;
                deselectOnTap = false;
                return;
            }
            if (!pan && preview.Overlay?.HasPlanTool == true && preview.Overlay.BeginPlanGesture(point))
            {
                gesture = Gesture.PlanTool;
                return;
            }
            if (!pan && preview.Overlay)
            {
                if (usingTouch && preview.Overlay.CanPickSurfaceWall(point))
                {
                    surfacePoint = point;
                    gesture = Gesture.SurfaceSelection;
                    return;
                }
                if (!usingTouch && preview.Overlay.PickSurfaceWall(point))
                {
                    gesture = Gesture.Selection;
                    return;
                }
            }
            if (!pan && preview.Overlay?.BeginPlanGesture(point) == true)
            {
                gesture = Gesture.PlanTool;
                return;
            }
            if (!pan && preview.Overlay)
            {
                bool drag = preview.Overlay.BeginFurnitureGesture(point, out bool selected);
                if (drag || selected)
                {
                    gesture = drag ? Gesture.Furniture : Gesture.Selection;
                    return;
                }
            }
            if (!pan && !preview.Overlay && preview.SelectBench(point) && preview.TryFloorPoint(point, out var floorPoint))
            {
                benchStart = preview.Bench.position;
                grabOffset = benchStart - floorPoint;
                gesture = Gesture.LegacyBench;
                return;
            }
            gesture = Gesture.Scene;
            deselectOnTap = !pan;
        }

        void Continue(Vector2 point, bool pan)
        {
            if ((gesture == Gesture.Dimension || gesture == Gesture.SurfaceSelection && finishTargetTap) &&
                (point - sceneStart).sqrMagnitude >= 36 * PixelsPerPoint * PixelsPerPoint)
            {
                gesture = Gesture.Scene;
                deselectOnTap = false;
                previous = sceneStart;
            }
            if (gesture == Gesture.Furniture) preview.Overlay.UpdateFurnitureGesture(point);
            else if (gesture == Gesture.Opening) preview.Overlay.UpdateOpeningPointer(point);
            else if (gesture == Gesture.LegacyBench && preview.TryFloorPoint(point, out var floorPoint))
                preview.MoveBench(floorPoint + grabOffset);
            else if (gesture == Gesture.PlanTool) preview.Overlay.UpdatePlanGesture(point);
            else if (gesture == Gesture.Scene && point != previous)
            {
                if (deselectOnTap && (point - sceneStart).sqrMagnitude < 36 * PixelsPerPoint * PixelsPerPoint) return;
                deselectOnTap = false;
                if (preview.View == RoomView.Plan || (pan && preview.View is RoomView.Orbit or RoomView.House)) preview.PanScene(previous, point);
                else preview.Navigate((point - previous) / PixelsPerPoint, false);
            }
            previous = point;
        }

        void Cancel(bool cameraHandoff = false)
        {
            if (gesture == Gesture.Furniture && preview)
            {
                if (cameraHandoff) preview.Overlay.SuspendFurnitureForCamera();
                else preview.Overlay.EndFurnitureGesture(canceled: true);
            }
            if (gesture == Gesture.LegacyBench && preview) preview.RestoreBenchPosition(benchStart);
            if (gesture == Gesture.PlanTool && preview) preview.Overlay.EndPlanGesture(canceled: true);
            if (gesture == Gesture.Opening && preview) preview.Overlay.EndOpeningPointer(canceled: true);
            if (touchSelection is { } restore && preview && preview.View == touchViewport.view)
                preview.SelectionState = restore;
            ClearGesture();
        }

        void OnApplicationFocus(bool focused)
        {
            if (focused) return;
            Cancel();
            touchSamples.Clear();
            active.Clear();
            ResetTouchStarts();
            usingTouch = false;
            walkStickId = 0;
            mouseStarted = false;
        }

        internal void CancelForModeChange()
        {
            Cancel();
            mouseStarted = false;
            if (usingTouch) gesture = Gesture.WaitForRelease;
        }

        internal void CancelForNativeControl()
        {
            if (!usingTouch) return;
            Cancel();
            gesture = Gesture.WaitForRelease;
        }

        void Finish()
        {
            if (gesture == Gesture.Dimension && preview.Overlay &&
                preview.Overlay.TryPlanDimension(previous, out var key) && key.Equals(pressedDimension))
                preview.Overlay.OpenPlanDimension(key);
            if (gesture == Gesture.Furniture) preview.Overlay.EndFurnitureGesture(canceled: false);
            if (gesture == Gesture.PlanTool) preview.Overlay.EndPlanGesture(canceled: false);
            if (gesture == Gesture.Opening) preview.Overlay.EndOpeningPointer(canceled: false);
            if (gesture == Gesture.SurfaceSelection)
            {
                if (finishTargetTap) preview.Overlay.TryPickFinishTarget(surfacePoint);
                else preview.Overlay.PickSurfaceWall(surfacePoint);
            }
            if (deselectOnTap && preview.Overlay && !preview.Overlay.ViewOnly &&
                !(usingTouch && preview.Overlay.WalkCameraActive && preview.Overlay.TrySelectOpening(sceneStart)))
                preview.Overlay.FurnitureTapAway(previous);
            ClearGesture();
        }

        void ClearGesture()
        {
            gesture = Gesture.Idle;
            walkLook = false;
            touchSelection = null;
            deselectOnTap = false;
            finishTargetTap = false;
        }

        bool OverStage(Vector2 point)
        {
            uiHits.Clear();
            if (preview.Overlay && !preview.Overlay.IsInStage(point)) return false;
            if (EventSystem.current == null) return true;
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, uiHits);
            return uiHits.Count == 0;
        }
    }
}
