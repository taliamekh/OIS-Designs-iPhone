#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Ois.RoomPreview.Editor
{
    // Explicit user testing configuration. Contains no synthetic input or replay.
    [InitializeOnLoad]
    public static class PhoneTestingSession
    {
        const string Remembered = "UserSettings/OisPhoneTesting.json", Output = "Logs/phone-testing";
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static PhoneTestingProfile profile;
        static InputSettings originalInput, sessionInput;
        static bool priorBackground;
        static double deadline, traceDeadline;
        static int steadyFrames, lastFrame = -1, traceCount;
        static double startDeadline;
        const string StartPending = "Ois.PhoneTesting.StartPending";
        const string LocalPreparation = "Ois.PhoneTesting.LocalPreparation";
        static readonly Dictionary<string, string> touchStates = new();
        [Serializable] sealed class Choice { public string profileId, saveDirectory, compression; }
        const string CompressionKey = "Ois.PhoneTesting.Compression";

        static PhoneTestingSession()
        {
            if (!File.Exists(Remembered) || Application.isBatchMode) return;
            profile = PhoneTestingProfile.Load();
            EditorApplication.playModeStateChanged += PlayChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
            EditorApplication.quitting += Cleanup;
            // Register before a real Remote Hello. Never fabricate handshake messages.
            EditorApplication.delayCall += () =>
            {
                OisRemoteCompatibility.EnableTestingSession();
                if (EditorApplication.isPlaying && !sessionInput) PlayChanged(PlayModeStateChange.EnteredPlayMode);
            };
            if (SessionState.GetBool(StartPending, false)) RequestPlay();
        }

        [MenuItem("OIS/Phone testing/Prepare saved iPhone13 Remote profile")]
        public static void Prepare() => PrepareCore(selectDevice: true);

        // Opens the saved testing profile while the user owns phone connection.
        public static void PrepareLocal() => PrepareCore(selectDevice: false);

        static void PrepareCore(bool selectDevice)
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Save/close the app project and stop Play before preparing Remote testing.");
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Save the current Unity scene before preparing Remote testing.");
            profile = PhoneTestingProfile.Load();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.iOS)
                throw new InvalidOperationException("Use Tools/Launch-PhoneTesting.ps1 to activate the saved iOS testing target; no native export is needed.");
            SessionState.SetBool(LocalPreparation, !selectDevice);
            StopTrace();
            Directory.CreateDirectory("UserSettings");
            Directory.CreateDirectory(Output);
            var args = Environment.GetCommandLineArgs();
            int store = Array.IndexOf(args, "-oisSaveDirectory");
            string saveDirectory = store >= 0 && store + 1 < args.Length ? args[store + 1] :
                File.Exists(Remembered) ? JsonUtility.FromJson<Choice>(File.ReadAllText(Remembered)).saveDirectory : "Logs/phone-testing/saves";
            if (Path.IsPathFullyQualified(saveDirectory) && Path.GetFullPath(saveDirectory).StartsWith(Path.GetFullPath(".") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                saveDirectory = Path.GetRelativePath(".", saveDirectory);
            var choice = File.Exists(Remembered) ? JsonUtility.FromJson<Choice>(File.ReadAllText(Remembered)) : new Choice();
            choice.profileId = profile.id; choice.saveDirectory = saveDirectory;
            if (string.IsNullOrEmpty(choice.compression)) choice.compression = profile.compression;
            int codec = Array.IndexOf(args, "-oisPhoneTestingCompression");
            string selectedCompression = codec >= 0 && codec + 1 < args.Length ? args[codec + 1] : choice.compression;
            if (selectedCompression != "PNG" && selectedCompression != "JPEG") throw new InvalidDataException("Remote compression must be PNG or JPEG.");
            SessionState.SetString(CompressionKey, selectedCompression);
            File.WriteAllText(Remembered, JsonUtility.ToJson(choice, true));
            EditorApplication.playModeStateChanged -= PlayChanged;
            EditorApplication.playModeStateChanged += PlayChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Cleanup;
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
            EditorApplication.quitting -= Cleanup;
            EditorApplication.quitting += Cleanup;
            EditorSettings.enterPlayModeOptionsEnabled = false;
            EditorSettings.unityRemoteCompression = selectedCompression;
            EditorSettings.unityRemoteResolution = profile.resolution;
            EditorSettings.unityRemoteJoystickSource = "Remote";
            OisRemoteCompatibility.EnableTestingSession();
            if (selectDevice) typeof(RemoteReviewSetup).GetMethod("SelectConnectedPhone", All).Invoke(null, null);
            SetGameView();
            EditorSceneManager.OpenScene("Assets/OIS/Scenes/MeasuredRoom.unity");
            SessionState.SetBool(StartPending, true);
            RequestPlay();
        }

        static void RequestPlay()
        {
            startDeadline = EditorApplication.timeSinceStartup + 45;
            EditorApplication.update -= StartWhenIdle;
            EditorApplication.update += StartWhenIdle;
        }
        static void StartWhenIdle()
        {
            if (EditorApplication.timeSinceStartup > startDeadline)
            {
                EditorApplication.update -= StartWhenIdle;
                SessionState.EraseBool(StartPending);
                Debug.LogError("Editor did not become idle for the bounded phone testing activation.");
                return;
            }
            if (EditorApplication.isPlaying) { EditorApplication.update -= StartWhenIdle; return; }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            EditorApplication.update -= StartWhenIdle;
            EditorApplication.isPlaying = true;
        }

        static void SetGameView()
        {
            var assembly = typeof(EditorWindow).Assembly;
            var sizesType = assembly.GetType("UnityEditor.GameViewSizes", true);
            var singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
            var sizes = singleton.GetProperty("instance", All | BindingFlags.FlattenHierarchy).GetValue(null);
            var group = sizesType.GetProperty("currentGroup", All).GetValue(sizes);
            var groupType = group.GetType();
            int count = (int)groupType.GetMethod("GetTotalCount", All).Invoke(group, null), selected = -1;
            for (int i = 0; i < count; i++)
            {
                var size = groupType.GetMethod("GetGameViewSize", All).Invoke(group, new object[] { i });
                if (Convert.ToInt32(Get(size, "width")) == profile.pixelWidth && Convert.ToInt32(Get(size, "height")) == profile.pixelHeight) { selected = i; break; }
            }
            if (selected < 0)
            {
                var kind = assembly.GetType("UnityEditor.GameViewSizeType", true);
                var size = Activator.CreateInstance(assembly.GetType("UnityEditor.GameViewSize", true), All, null,
                    new object[] { Enum.Parse(kind, "FixedResolution"), profile.pixelWidth, profile.pixelHeight, "OIS iPhone13 Remote 1170x2532" }, null);
                groupType.GetMethod("AddCustomSize", All).Invoke(group, new[] { size });
                selected = count;
            }
            var gameType = assembly.GetType("UnityEditor.GameView", true);
            var game = EditorWindow.GetWindow(gameType, false, "Game", true);
            gameType.GetMethod("SizeSelectionCallback", All).Invoke(game, new object[] { selected, null });
            game.maximized = true;
            game.Show();
        }
        internal static void ConfigureGameView(PhoneTestingProfile value) { profile = value; SetGameView(); }
        internal static void ApplyViewportProfile() { profile ??= PhoneTestingProfile.Load(); ApplyProfile(); }

        static void PlayChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) { Cleanup(); return; }
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            SessionState.EraseBool(StartPending);
            EditorApplication.update -= StartWhenIdle;
            profile ??= PhoneTestingProfile.Load();
            originalInput = InputSystem.settings;
            sessionInput = UnityEngine.Object.Instantiate(originalInput);
            sessionInput.hideFlags = HideFlags.HideAndDontSave;
            sessionInput.name = "OIS explicit Remote testing (session only)";
            sessionInput.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            sessionInput.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            sessionInput.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            InputSystem.settings = sessionInput;
            priorBackground = Application.runInBackground;
            Application.runInBackground = true;
            OisRemoteCompatibility.EnableTestingSession();
            ApplyProfile();
            steadyFrames = 0; lastFrame = -1; deadline = EditorApplication.timeSinceStartup + 30;
            EditorApplication.update -= Settle;
            EditorApplication.update += Settle;
        }

        static object Overlay => Find("Ois.RoomPreview.MeasuredOverlay") is Type type ? UnityEngine.Object.FindAnyObjectByType(type) : null;
        static void ApplyProfile()
        {
            var overlay = Overlay;
            if (overlay == null) return;
            var type = overlay.GetType();
            var value = Activator.CreateInstance(Find("Ois.RoomPreview.PhoneLayout+Profile"), All, null,
                new object[] { profile.pointWidth, profile.pointHeight, profile.topPoints, profile.bottomPoints, 0, 0 }, null);
            type.GetProperty("PreviewProfile", All).SetValue(overlay, value);
            type.GetMethod("UpdateSafeArea", All).Invoke(overlay, null);
        }
        static bool LayoutReady()
        {
            var overlay = Overlay;
            return overlay != null && EditorRenderReadiness.Matches(profile.pixelWidth, profile.pixelHeight) && profile.Matches(UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height,
                (Rect)Get(overlay, "safePixels"), (float)Get(overlay, "scale"));
        }
        static void Settle()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                steadyFrames = 0;
                lastFrame = -1;
                if (EditorApplication.timeSinceStartup >= deadline)
                {
                    EditorApplication.update -= Settle;
                    Snapshot("preflight-incomplete");
                }
                return;
            }
            ApplyProfile();
            if (Time.frameCount != lastFrame) { lastFrame = Time.frameCount; steadyFrames = LayoutReady() ? steadyFrames + 1 : 0; }
            if (steadyFrames < 4 && EditorApplication.timeSinceStartup < deadline) return;
            EditorApplication.update -= Settle;
            Snapshot("preflight");
            if (steadyFrames >= 4 && !SessionState.GetBool(LocalPreparation, false)) ArmRealPhoneTrace();
        }

        [MenuItem("OIS/Phone testing/Trace real phone input for three minutes")]
        public static void ArmRealPhoneTrace()
        {
            StopTrace(); touchStates.Clear(); traceCount = 0;
            traceDeadline = EditorApplication.timeSinceStartup + 180;
            InputSystem.onAfterUpdate += TraceTouches;
            EditorApplication.update += TraceExpiry;
            Snapshot("trace-armed");
        }
        static void TraceExpiry() { if (EditorApplication.timeSinceStartup >= traceDeadline || traceCount >= 256) StopTrace(); }
        static void TraceTouches()
        {
            foreach (var screen in InputSystem.devices.OfType<Touchscreen>().Where(d => d.remote && d.enabled))
            foreach (var touch in screen.touches)
            {
                int id = touch.touchId.ReadValue();
                var phase = touch.phase.ReadValue();
                if (id == 0 || phase == UnityEngine.InputSystem.TouchPhase.None) continue;
                var point = touch.position.ReadValue();
                string key = screen.deviceId + ":" + touch.name;
                string state = id + ":" + phase + ":" + point;
                if (touchStates.TryGetValue(key, out var old) && old == state) continue;
                touchStates[key] = state;
                var hits = new List<RaycastResult>();
                if (phase != UnityEngine.InputSystem.TouchPhase.Moved && EventSystem.current)
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
                File.AppendAllText(Output + "/real-phone-events.jsonl", JsonConvert.SerializeObject(new {
                    utc = DateTime.UtcNow.ToString("o"), device = screen.deviceId, remote = screen.remote, enabled = screen.enabled,
                    id, phase = phase.ToString(), pixels = new[] { point.x, point.y }, width = UnityEngine.Device.Screen.width,
                    height = UnityEngine.Device.Screen.height, page = Overlay == null ? "" : Convert.ToString(Get(Overlay, "page")),
                    hits = hits.Take(5).Select(h => h.gameObject.name).ToArray(), focused = Application.isFocused
                }) + "\n");
                traceCount++;
                if (phase != UnityEngine.InputSystem.TouchPhase.Moved) EditorApplication.delayCall += () => Snapshot("after-real-phone-event");
                if (phase == UnityEngine.InputSystem.TouchPhase.Moved && Environment.GetCommandLineArgs().Contains("-oisCapturePhoneCpu") &&
                    !SessionState.GetBool("Ois.PhoneTesting.CpuCaptured", false) && Overlay != null &&
                    (Convert.ToString(Get(Overlay, "page")) == "Editor" || Convert.ToString(Get(Overlay, "page")) == "FurniturePlacement"))
                {
                    SessionState.SetBool("Ois.PhoneTesting.CpuCaptured", true);
                    EditorApplication.delayCall += PhoneTestingCpuCapture.Start;
                }
            }
        }
        static void Snapshot(string phase)
        {
            Directory.CreateDirectory(Output);
            var overlay = Overlay;
            bool localOnly = SessionState.GetBool(LocalPreparation, false);
            var support = localOnly ? null : Find("UnityEngine.InputSystem.UnityRemoteSupport");
            var remoteState = support?.GetField("s_State", All)?.GetValue(null);
            var runtime = Find("UnityEngine.InputSystem.LowLevel.InputRuntime")?.GetField("s_Instance", All)?.GetValue(null);
            var canvas = overlay is Component component ? component.GetComponent<Canvas>() : null;
            var report = new {
                utc = DateTime.UtcNow.ToString("o"), phase, localPreparationOnly = localOnly, pid = System.Diagnostics.Process.GetCurrentProcess().Id,
                profile = profile.id, playing = EditorApplication.isPlaying, compiling = EditorApplication.isCompiling,
                buildTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
                layoutReady = LayoutReady(), width = UnityEngine.Device.Screen.width, height = UnityEngine.Device.Screen.height,
                actualRender = EditorRenderReadiness.Snapshot(),
                unityScreen = new[] { Screen.width, Screen.height }, gameView = Convert.ToString(typeof(Handles).GetMethod("GetMainGameViewSize", All)?.Invoke(null, null)),
                safe = overlay == null ? "" : Convert.ToString(Get(overlay, "safePixels")),
                frame = overlay == null ? "" : Convert.ToString(Get(overlay, "frame")), canvasScale = canvas ? canvas.scaleFactor : 0,
                page = overlay == null ? "" : Convert.ToString(Get(overlay, "page")),
                compression = EditorSettings.unityRemoteCompression, resolution = EditorSettings.unityRemoteResolution,
                frameMs = Time.unscaledDeltaTime * 1000, targetFrameRate = Application.targetFrameRate, vSync = QualitySettings.vSyncCount,
                compatibility = OisRemoteCompatibility.TestingHandlerRegistered,
                nativeConnected = localOnly ? null : Convert.ToString(typeof(EditorApplication).GetProperty("isRemoteConnected", All)?.GetValue(null)),
                packageConnected = Convert.ToString(support?.GetProperty("isConnected", All)?.GetValue(null)),
                remoteCoordinateSize = remoteState == null ? "" : Convert.ToString(Get(remoteState, "screenSize")),
                inputRuntimeLocalSize = runtime == null ? "" : Convert.ToString(Get(runtime, "screenSize")),
                canvasPixelRect = canvas ? canvas.pixelRect.ToString() : "", hasCanvasScaler = canvas && canvas.GetComponent<CanvasScaler>() != null,
                touchscreens = InputSystem.devices.OfType<Touchscreen>().Where(d => !localOnly).Select(d => new { d.deviceId, d.remote, d.enabled, current = d == Touchscreen.current }).ToArray(),
                update = InputSystem.settings.updateMode.ToString(), focus = InputSystem.settings.editorInputBehaviorInPlayMode.ToString(),
                background = InputSystem.settings.backgroundBehavior.ToString(), Application.runInBackground, traceCount,
                inputModule = EventSystem.current?.currentInputModule?.GetType().FullName,
                modal = overlay == null ? "" : Convert.ToString(Get(overlay, "editorModal"))
            };
            File.WriteAllText(Output + "/" + phase + ".json", JsonConvert.SerializeObject(report, Formatting.Indented));
        }
        static void StopTrace()
        {
            InputSystem.onAfterUpdate -= TraceTouches;
            EditorApplication.update -= TraceExpiry;
        }
        static void Cleanup()
        {
            StopTrace(); EditorApplication.update -= Settle; EditorApplication.update -= StartWhenIdle;
            if (sessionInput)
            {
                if (InputSystem.settings == sessionInput && originalInput) InputSystem.settings = originalInput;
                UnityEngine.Object.DestroyImmediate(sessionInput);
                sessionInput = null;
                Application.runInBackground = priorBackground;
            }
        }
        static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);
        static object Get(object value, string name) => value.GetType().GetProperty(name, All)?.GetValue(value) ?? value.GetType().GetField(name, All)?.GetValue(value);
    }
}
#endif
