#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Ois.RoomPreview.Editor
{
    // Explicit, one-shot local review setup. No polling, synthetic input or capture.
    [InitializeOnLoad]
    public static class RemoteReviewSetup
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        static bool Requested => Environment.GetCommandLineArgs().Contains("-oisRemoteReview");
        static string Evidence => Path.GetFullPath("Logs/stage3/remote-review");
        const string ReloadPending = "Ois.RemoteReview.SourceReloadPending";
        static string ReloadRequest => Path.Combine(Evidence, "reload-source.once");

        static RemoteReviewSetup()
        {
            if (!Requested || Application.isBatchMode) return;
            EditorApplication.playModeStateChanged += PlayChanged;
            if (File.Exists(ReloadRequest) || SessionState.GetBool(ReloadPending, false))
                EditorApplication.delayCall += ReloadSourceOnce;
        }

        // Explicit PID-bound request consumed once after a source refresh. Uses
        // Editor APIs so updating the review never requires foreground input.
        static void ReloadSourceOnce()
        {
            if (File.Exists(ReloadRequest))
            {
                if (!int.TryParse(File.ReadAllText(ReloadRequest).Trim(), out int target) ||
                    target != System.Diagnostics.Process.GetCurrentProcess().Id) return;
                File.Delete(ReloadRequest);
                SessionState.SetBool(ReloadPending, true);
            }
            if (!SessionState.GetBool(ReloadPending, false)) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.ExitPlaymode();
                return;
            }
            SessionState.EraseBool(ReloadPending);
            Debug.Log("OIS review: restarting Play with the updated source.");
            EnterReview();
        }

        [MenuItem("OIS/Remote review/Prepare iPhone review")]
        public static void Prepare()
        {
            var args = Environment.GetCommandLineArgs();
            int store = Array.IndexOf(args, "-oisSaveDirectory");
            if (!Requested || Application.isBatchMode || !args.Contains("-oisRemoteCompatibility") ||
                store < 0 || store + 1 >= args.Length || !Path.IsPathFullyQualified(args[store + 1]))
                throw new InvalidOperationException("Remote review needs an interactive opt-in session, compatibility flag and explicit absolute review save directory.");
            if (EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Start review from an idle Editor with its current scene saved.");
            Directory.CreateDirectory(Evidence);
            EditorSettings.enterPlayModeOptionsEnabled = false;
            EditorSettings.unityRemoteCompression = "PNG";
            EditorSettings.unityRemoteResolution = "Normal";
            EditorSettings.unityRemoteJoystickSource = "Remote";
            SelectConnectedPhone();
            EditorSceneManager.OpenScene("Assets/OIS/Scenes/MeasuredRoom.unity", OpenSceneMode.Single);
            Portrait();
            EditorApplication.delayCall += EnterReview;
        }

        static void EnterReview()
        {
            if (Requested && !EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.EnterPlaymode();
        }

        static void PlayChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(ReloadPending, false))
                EditorApplication.delayCall += ReloadSourceOnce;
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            var type = Find("Ois.RoomPreview.MeasuredOverlay");
            var profileType = Find("Ois.RoomPreview.PhoneLayout+Profile");
            var overlay = type == null ? null : UnityEngine.Object.FindAnyObjectByType(type);
            if (overlay && profileType != null)
            {
                var profile = Activator.CreateInstance(profileType, All, null, new object[] { 390, 844, 47, 34, 0, 0 }, null);
                type.GetProperty("PreviewProfile", All)?.SetValue(overlay, profile);
            }
            WriteCapabilities();
        }

        [MenuItem("OIS/Remote review/Write current capabilities")]
        public static void WriteCapabilities()
        {
            if (!Requested) return;
            var support = Find("UnityEngine.InputSystem.UnityRemoteSupport");
            var overlayType = Find("Ois.RoomPreview.MeasuredOverlay");
            var overlay = overlayType == null ? null : UnityEngine.Object.FindAnyObjectByType(overlayType);
            var report = new CapabilityReport
            {
                utc = DateTime.UtcNow.ToString("o"), unity = Application.unityVersion,
                playing = EditorApplication.isPlaying, focused = Application.isFocused,
                nativeRemoteConnected = Convert.ToString(typeof(EditorApplication).GetProperty("isRemoteConnected", All)?.GetValue(null)),
                inputSystemRemoteConnected = Convert.ToString(support?.GetProperty("isConnected", All)?.GetValue(null)),
                remoteTouchscreens = InputSystem.devices.Count(device => device is Touchscreen && device.remote && device.enabled),
                softwareKeyboardSupported = TouchScreenKeyboard.isSupported,
                softwareKeyboardVisible = TouchScreenKeyboard.visible,
                inputUpdateMode = InputSystem.settings.updateMode.ToString(),
                compression = EditorSettings.unityRemoteCompression, resolution = EditorSettings.unityRemoteResolution,
                width = UnityEngine.Device.Screen.width, height = UnityEngine.Device.Screen.height,
                screenSafeArea = UnityEngine.Device.Screen.safeArea.ToString(),
                appSafeArea = overlay ? Convert.ToString(overlayType.GetField("safePixels", All)?.GetValue(overlay)) : "unavailable",
                appScale = overlay ? Convert.ToString(overlayType.GetField("scale", All)?.GetValue(overlay)) : "unavailable",
                buildTarget = EditorUserBuildSettings.activeBuildTarget.ToString(), inputSystem = InputSystem.version.ToString(),
                fullReload = !EditorSettings.enterPlayModeOptionsEnabled || EditorSettings.enterPlayModeOptions == EnterPlayModeOptions.None,
                physicalTypingTested = false,
                scope = "Current connected Windows Editor/Remote capability only; physical typing and native iOS keyboard remain separate checks."
            };
            Directory.CreateDirectory(Evidence);
            string json = JsonUtility.ToJson(report, true);
            File.WriteAllText(Path.Combine(Evidence, "capabilities.json"), json);
            Debug.Log("OIS Remote review capabilities: " + json);
        }

        static void SelectConnectedPhone()
        {
            var type = Find("UnityEditor.DevDeviceList") ?? Find("UnityEditorInternal.DevDeviceList");
            var devices = type?.GetMethod("GetDevices", All)?.Invoke(null, null) as Array;
            var phones = (devices ?? Array.Empty<object>()).Cast<object>().Where(device =>
                string.Equals(Convert.ToString(Get(device, "isConnected")), "True", StringComparison.OrdinalIgnoreCase) &&
                Convert.ToString(Get(device, "features")).Contains("RemoteConnection") &&
                Convert.ToString(Get(device, "module")).IndexOf("iOS", StringComparison.OrdinalIgnoreCase) >= 0 &&
                Convert.ToString(Get(device, "id")) != "iOS.Any").ToArray();
            if (phones.Length == 1) EditorSettings.unityRemoteDevice = Convert.ToString(Get(phones[0], "id"));
            else Debug.LogWarning("Remote review could not select exactly one connected iPhone. Select the intended unlocked phone in Editor settings; no trust or security action was taken.");
        }

        static void Portrait()
        {
            var assembly = typeof(EditorWindow).Assembly;
            var viewType = assembly.GetType("UnityEditor.GameView", true);
            var sizesType = assembly.GetType("UnityEditor.GameViewSizes", true);
            var singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
            var sizes = singleton.GetProperty("instance", All | BindingFlags.FlattenHierarchy).GetValue(null);
            var group = sizesType.GetProperty("currentGroup", All).GetValue(sizes);
            var groupType = group.GetType();
            int count = (int)groupType.GetMethod("GetTotalCount", All).Invoke(group, null);
            int selected = -1;
            for (int i = 0; i < count; i++)
            {
                var item = groupType.GetMethod("GetGameViewSize", All).Invoke(group, new object[] { i });
                if (Convert.ToInt32(Get(item, "width")) == 1170 && Convert.ToInt32(Get(item, "height")) == 2532) { selected = i; break; }
            }
            if (selected < 0)
            {
                var sizeType = assembly.GetType("UnityEditor.GameViewSize", true);
                var kind = assembly.GetType("UnityEditor.GameViewSizeType", true);
                var item = Activator.CreateInstance(sizeType, All, null,
                    new object[] { Enum.Parse(kind, "FixedResolution"), 1170, 2532, "OIS iPhone 13 Remote" }, null);
                groupType.GetMethod("AddCustomSize", All).Invoke(group, new[] { item });
                selected = count;
            }
            var view = EditorWindow.GetWindow(viewType, false, "Game", true);
            viewType.GetMethod("SizeSelectionCallback", All).Invoke(view, new object[] { selected, null });
            view.maximized = true;
            view.Focus();
        }

        static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(name)).FirstOrDefault(type => type != null);
        static object Get(object value, string name) => value.GetType().GetProperty(name, All)?.GetValue(value) ?? value.GetType().GetField(name, All)?.GetValue(value);

        [Serializable] sealed class CapabilityReport
        {
            public string utc, unity, nativeRemoteConnected, inputSystemRemoteConnected, inputUpdateMode, compression, resolution, screenSafeArea, appSafeArea, appScale, buildTarget, inputSystem, scope;
            public bool playing, focused, softwareKeyboardSupported, softwareKeyboardVisible, fullReload, physicalTypingTested;
            public int remoteTouchscreens, width, height;
        }
    }
}
#endif
