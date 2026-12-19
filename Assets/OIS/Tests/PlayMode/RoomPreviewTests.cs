using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed class RoomPreviewTests
    {
        RoomPreview preview;
        Touchscreen screen;
        InputSettings.BackgroundBehavior previousBackgroundBehavior;
        InputSettings.EditorInputBehaviorInPlayMode previousEditorBehavior;
        InputSettings.UpdateMode previousUpdateMode;
        (int width, int height, FullScreenMode mode) initialWindow;
#if UNITY_EDITOR
        EditorPortraitViewport editorViewport;
#endif

        [UnitySetUp]
        public IEnumerator LoadRoom()
        {
            initialWindow = (Screen.width, Screen.height, Screen.fullScreenMode);
            previousBackgroundBehavior = InputSystem.settings.backgroundBehavior;
            previousEditorBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            previousUpdateMode = InputSystem.settings.updateMode;
            // The Phase 4 proof has a phone-only overlay. Do not inherit a preceding
            // benchmark's landscape window and test a gesture through that header.
#if UNITY_EDITOR
            editorViewport = EditorPortraitViewport.Open();
#else
            Screen.SetResolution(390, 844, FullScreenMode.Windowed);
#endif
            for (int frame = 0; frame < 30 && (Screen.width != 390 || Screen.height != 844); frame++)
                yield return null;
            Assert.That((Screen.width, Screen.height), Is.EqualTo((390, 844)),
                "Phase 4 gesture tests require the phone viewport before loading the scene.");
            yield return SceneManager.LoadSceneAsync("Phase4Room");
            yield return null;
            preview = Object.FindAnyObjectByType<RoomPreview>();
            Assert.That(preview, Is.Not.Null);
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            screen = InputSystem.AddDevice<Touchscreen>();
        }

        [UnityTearDown]
        public IEnumerator RemoveScreen()
        {
            if (screen != null && screen.added) InputSystem.RemoveDevice(screen);
            InputSystem.settings.backgroundBehavior = previousBackgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode = previousEditorBehavior;
            InputSystem.settings.updateMode = previousUpdateMode;
#if UNITY_EDITOR
            editorViewport?.Dispose();
            editorViewport = null;
#else
            Screen.SetResolution(initialWindow.width, initialWindow.height, initialWindow.mode);
#endif
            for (int frame = 0; frame < 30 && (Screen.width != initialWindow.width || Screen.height != initialWindow.height); frame++)
                yield return null;
        }

#if UNITY_EDITOR
        // Screen.SetResolution cannot select an Editor Game view preset. Reflect
        // Unity's fixed-resolution selection callback so Screen/Canvas/camera all
        // see the same phone pixels, then restore the prior selection and remove
        // only the temporary preset. Nothing is saved to Editor preferences.
        sealed class EditorPortraitViewport : System.IDisposable
        {
            UnityEditor.EditorWindow window, previousMainWindow;
            object group;
            System.Reflection.MethodInfo selectSize, removeSize;
            int previousIndex, temporaryIndex;
            bool added, createdWindow;

            internal static EditorPortraitViewport Open()
            {
                const System.Reflection.BindingFlags instanceFlags = System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var assembly = typeof(UnityEditor.Editor).Assembly;
                var gameViewType = assembly.GetType("UnityEditor.GameView", true);
                var sizesType = assembly.GetType("UnityEditor.GameViewSizes", true);
                var sizeType = assembly.GetType("UnityEditor.GameViewSize", true);
                var kindType = assembly.GetType("UnityEditor.GameViewSizeType", true);
                var singleton = typeof(UnityEditor.ScriptableSingleton<>).MakeGenericType(sizesType);
                object sizes = singleton.GetProperty("instance").GetValue(null);
                object group = sizesType.GetProperty("currentGroup", instanceFlags).GetValue(sizes);
                var groupType = group.GetType();
                var selectSize = gameViewType.GetMethod("SizeSelectionCallback", instanceFlags);
                var removeSize = groupType.GetMethod("RemoveCustomSize", instanceFlags);
                var addSize = groupType.GetMethod("AddCustomSize", instanceFlags);
                var getCount = groupType.GetMethod("GetTotalCount", instanceFlags);
                var selection = gameViewType.GetProperty("selectedSizeIndex", instanceFlags);
                object portrait = System.Activator.CreateInstance(sizeType,
                    System.Enum.Parse(kindType, "FixedResolution"), 390, 844, "Phase 4 test portrait");
                var mainWindow = (UnityEditor.EditorWindow)assembly.GetType("UnityEditor.PlayModeView", true)
                    .GetMethod("GetMainPlayModeView", System.Reflection.BindingFlags.Static |
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(null, null);
                var existingWindow = mainWindow && mainWindow.GetType() == gameViewType ? mainWindow :
                    Resources.FindObjectsOfTypeAll<UnityEditor.EditorWindow>()
                        .FirstOrDefault(candidate => candidate.GetType() == gameViewType);
                var fixture = new EditorPortraitViewport
                {
                    window = existingWindow ? existingWindow : UnityEditor.EditorWindow.GetWindow(gameViewType, false, null, false),
                    createdWindow = !existingWindow,
                    previousMainWindow = mainWindow,
                    group = group,
                    selectSize = selectSize,
                    removeSize = removeSize
                };
                try
                {
                    // A visible Simulator remains the main PlayModeView until a
                    // different view receives focus. Selecting a Game view size
                    // alone cannot return Screen or the device shims to it.
                    fixture.window.Show();
                    fixture.window.Focus();
                    fixture.previousIndex = (int)selection.GetValue(fixture.window);
                    fixture.temporaryIndex = (int)getCount.Invoke(group, null);
                    addSize.Invoke(group, new[] { portrait });
                    fixture.added = true;
                    selectSize.Invoke(fixture.window, new object[] { fixture.temporaryIndex, null });
                    fixture.window.Repaint();
                    return fixture;
                }
                catch
                {
                    fixture.Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                try
                {
                    if (added)
                    {
                        try
                        {
                            if (window) selectSize.Invoke(window, new object[] { previousIndex, null });
                        }
                        finally
                        {
                            // RemoveCustomSize expects the total index, including built-ins.
                            removeSize.Invoke(group, new object[] { temporaryIndex });
                            added = false;
                        }
                    }
                }
                finally
                {
                    if (window)
                    {
                        if (createdWindow) window.Close();
                        else window.Repaint();
                    }
                    if (previousMainWindow && previousMainWindow != window)
                        previousMainWindow.Focus();
                    window = null;
                    previousMainWindow = null;
                }
            }
        }
#endif

        [UnityTest]
        public IEnumerator CameraButtonsAndReadOnlyWalk()
        {
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            Press("2D");
            Assert.That(preview.Camera.orthographic, Is.True);
            Vector3 planStart = preview.Camera.transform.position;
            Vector2 blank = preview.Camera.WorldToScreenPoint(new Vector3(1.4f, 0, 0));
            Send(1, TouchPhase.Began, blank);
            yield return null;
            Send(1, TouchPhase.Moved, blank + Vector2.left * 48);
            yield return null;
            Assert.That(Vector3.Distance(planStart, preview.Camera.transform.position), Is.GreaterThan(.05f));
            Send(1, TouchPhase.Ended, blank);
            yield return null;
            Press("Fit");
            Assert.That(Vector3.Distance(planStart, preview.Camera.transform.position), Is.LessThan(.001f));

            Press("3D");
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            Assert.That(preview.Camera.orthographic, Is.False);
            var initialAngle = preview.Camera.transform.rotation;
            preview.Navigate(new Vector2(60, 20), false);
            Assert.That(Quaternion.Angle(initialAngle, preview.Camera.transform.rotation), Is.GreaterThan(5f));

            Press("Walk");
            yield return null;
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            var benchPosition = preview.Bench.position;
            Assert.That(preview.SelectBench(BenchPoint()), Is.False);
            preview.MoveBench(Vector3.one);
            Assert.That(preview.Bench.position, Is.EqualTo(benchPosition));
            Assert.That(preview.Camera.transform.position.y, Is.EqualTo(1.62f).Within(.001f));
            var eye = preview.Camera.transform.position;
            Press("Forward");
            Assert.That(Vector3.Distance(eye, preview.Camera.transform.position), Is.GreaterThan(.1f));
        }

        [UnityTest]
        public IEnumerator MousePressAndMoveInOneUpdateUsesPressPosition()
        {
            Press("2D");
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                Vector2 start = BenchPoint();
                Vector3 initial = preview.Bench.position;
                InputSystem.QueueStateEvent(mouse, new MouseState {position = start}.WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(mouse, new MouseState {position = start + Vector2.right * 55});
                InputSystem.Update();
                yield return null;
                Assert.That(preview.BenchSelected, Is.True);
                Assert.That(preview.Bench.position.x, Is.GreaterThan(initial.x + .05f));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator TouchDragAndPinchOwnership()
        {
            Press("2D");
            Vector3 initial = preview.Bench.position;
            Vector2 start = BenchPoint();
            Vector2 dragged = start + Vector2.right * 42;
            Send(1, TouchPhase.Began, start);
            yield return null;
            Assert.That(preview.BenchSelected, Is.True, DescribePoint(start));
            Send(1, TouchPhase.Moved, dragged);
            yield return null;
            Assert.That(preview.Bench.position.x, Is.GreaterThan(initial.x + .05f));
            Send(1, TouchPhase.Ended, dragged);
            yield return null;
            Vector3 committed = preview.Bench.position;

            start = BenchPoint();
            dragged = start + Vector2.left * 38;
            Send(2, TouchPhase.Began, start);
            yield return null;
            Send(2, TouchPhase.Moved, dragged);
            yield return null;
            Assert.That(Vector3.Distance(preview.Bench.position, committed), Is.GreaterThan(.05f));
            Vector2 second = dragged + Vector2.right * 70;
            Send(3, TouchPhase.Began, second);
            yield return null;
            Assert.That(preview.Bench.position, Is.EqualTo(committed));

            var panStart = preview.Camera.transform.position;
            Send(2, TouchPhase.Moved, dragged + Vector2.left * 39);
            Send(3, TouchPhase.Moved, second + Vector2.right * 15);
            yield return null;
            Assert.That(preview.Zoom, Is.GreaterThan(1.3f));
            Assert.That(Vector3.Distance(panStart, preview.Camera.transform.position), Is.GreaterThan(.01f));
            Send(3, TouchPhase.Ended, second);
            yield return null;
            Send(2, TouchPhase.Moved, dragged + Vector2.left * 80);
            yield return null;
            Assert.That(preview.Bench.position, Is.EqualTo(committed));
            Send(2, TouchPhase.Ended, dragged);
            yield return null;

            Press("Fit");
            start = BenchPoint();
            Send(4, TouchPhase.Began, start);
            yield return null;
            Send(4, TouchPhase.Moved, start + Vector2.left * 42);
            yield return null;
            Assert.That(Vector3.Distance(preview.Bench.position, committed), Is.GreaterThan(.05f));
            Send(4, TouchPhase.Canceled, start);
            yield return null;
            Assert.That(preview.Bench.position, Is.EqualTo(committed));
        }

        Vector2 BenchPoint() => preview.Camera.WorldToScreenPoint(preview.Bench.position + Vector3.up * .25f);

        string DescribePoint(Vector2 point)
        {
            var ui = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) {position = point}, ui);
            Physics.Raycast(preview.Camera.ScreenPointToRay(point), out var hit);
            return $"Touch {screen.primaryTouch.phase.ReadValue()} at {point}, " +
                $"object {hit.collider}, UI {string.Join(",", ui.Select(result => result.gameObject.name))}.";
        }

        void Send(int id, TouchPhase phase, Vector2 position)
        {
            InputSystem.QueueStateEvent(screen, new TouchState {touchId = id, phase = phase, position = position});
            InputSystem.Update();
        }

        static void Press(string name) => Object.FindObjectsByType<Button>()
            .Single(button => button.name == name).onClick.Invoke();
    }
}
