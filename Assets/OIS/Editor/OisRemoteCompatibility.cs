#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ois.RoomPreview.Editor
{
    // Temporary UUM-155327 compatibility for the pinned package. This only
    // forwards real native messages to the package's existing handler.
    [InitializeOnLoad]
    internal static class OisRemoteCompatibility
    {
        const string SessionKey = "Ois.UnityRemote.InputCompatibility.Session";
        const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static HandlerRegistration registration;
        static bool observingSettings, reportedError;

        static OisRemoteCompatibility()
        {
            EditorApplication.delayCall += Reconcile;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Shutdown;
            EditorApplication.quitting += Shutdown;
        }

        static bool Enabled => SessionEnabled(Array.IndexOf(Environment.GetCommandLineArgs(), "-oisRemoteCompatibility") >= 0,
            SessionState.GetInt(SessionKey, 0));

        internal static bool SessionEnabled(bool commandLine, int sessionOverride) =>
            sessionOverride == 0 ? commandLine : sessionOverride > 0;

        [MenuItem("OIS/Unity Remote/Enable input compatibility for this session")]
        static void EnableSession()
        {
            SessionState.SetInt(SessionKey, 1);
            Reconcile();
        }

        internal static void EnableTestingSession() => EnableSession();
        internal static bool TestingHandlerRegistered => registration?.Registered == true;

        [MenuItem("OIS/Unity Remote/Disable input compatibility for this session")]
        static void DisableSession()
        {
            SessionState.SetInt(SessionKey, -1);
            Reconcile();
        }

        static void PlayModeChanged(PlayModeStateChange state)
        {
            // Also covers entering play with domain reload disabled. The package
            // may replace its settings/handler during runtime initialization.
            StopObservingSettings();
            ReleaseHandler();
            if (state is PlayModeStateChange.EnteredEditMode or PlayModeStateChange.EnteredPlayMode) Reconcile();
        }

        static void Reconcile()
        {
            try
            {
                if (!Enabled || !SupportedVersion(InputSystem.version))
                {
                    StopObservingSettings();
                    ReleaseHandler();
                    return;
                }
                if (!observingSettings)
                {
                    InputSystem.onSettingsChange += Reconcile;
                    observingSettings = true;
                }
                var support = typeof(InputSystem).Assembly.GetType("UnityEngine.InputSystem.UnityRemoteSupport");
                var resolver = support?.GetMethod("GetUnityRemoteAPIMethod", Static);
                var field = support?.GetField("s_RegisteredNativeHandler", Static);
                var handler = field?.GetValue(null) as Func<IntPtr, bool>;
                var oldType = typeof(EditorApplication).Assembly.GetType("UnityEditor.Remote.GenericRemote");
                var movedType = Type.GetType("UnityEditor.Remote.GenericRemote, UnityEditor.GenericRemoteModule", false);
                bool matchingApi = TryMethods(movedType, out var add, out var remove) &&
                    resolver?.ReturnType == typeof(MethodInfo) && field?.FieldType == typeof(Func<IntPtr, bool>);
                bool packageResolved = resolver?.Invoke(null, new object[] { "AddMessageHandler" }) is MethodInfo;
                if (!CanApply(InputSystem.version, true, oldType != null, packageResolved, movedType != null, matchingApi, handler != null))
                {
                    ReleaseHandler();
                    return;
                }
                registration ??= new HandlerRegistration(
                    value => add.Invoke(null, new object[] { value }),
                    value => remove.Invoke(null, new object[] { value }));
                registration.Reconcile(handler);
            }
            catch (Exception error)
            {
                if (reportedError) return;
                reportedError = true;
                Debug.LogWarning("OIS Unity Remote compatibility could not attach its package handler: " + error.GetBaseException().Message);
            }
        }

        internal static bool CanApply(Version version, bool enabled, bool oldLookupResolved, bool packageLookupResolved,
            bool movedLookupResolved, bool matchingApi, bool realPackageHandler) =>
            enabled && SupportedVersion(version) && !oldLookupResolved && !packageLookupResolved &&
            movedLookupResolved && matchingApi && realPackageHandler;

        static bool SupportedVersion(Version version) => version != null && version.Major == 1 && version.Minor == 20 &&
            version.Build == 1 && (version.Revision == -1 || version.Revision == 0);

        internal static bool TryMethods(Type type, out MethodInfo add, out MethodInfo remove)
        {
            var parameters = new[] { typeof(Func<IntPtr, bool>) };
            add = type?.GetMethod("AddMessageHandler", Static, null, parameters, null);
            remove = type?.GetMethod("RemoveMessageHandler", Static, null, parameters, null);
            return add != null && remove != null && add.ReturnType == typeof(void) && remove.ReturnType == typeof(void) &&
                !add.ContainsGenericParameters && !remove.ContainsGenericParameters;
        }

        static void StopObservingSettings()
        {
            if (!observingSettings) return;
            InputSystem.onSettingsChange -= Reconcile;
            observingSettings = false;
        }

        static void ReleaseHandler()
        {
            registration?.Dispose();
            registration = null;
        }

        static void Shutdown()
        {
            EditorApplication.delayCall -= Reconcile;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Shutdown;
            EditorApplication.quitting -= Shutdown;
            StopObservingSettings();
            ReleaseHandler();
        }

        internal sealed class HandlerRegistration : IDisposable
        {
            readonly Action<Func<IntPtr, bool>> add, remove;
            Func<IntPtr, bool> owned;

            internal bool Registered => owned != null;

            internal HandlerRegistration(Action<Func<IntPtr, bool>> add, Action<Func<IntPtr, bool>> remove) =>
                (this.add, this.remove) = (add, remove);

            internal void Reconcile(Func<IntPtr, bool> handler)
            {
                if (owned == handler) return;
                if (owned != null)
                {
                    remove(owned);
                    owned = null;
                }
                if (handler == null) return;
                add(handler);
                owned = handler;
            }

            public void Dispose() => Reconcile(null);
        }
    }
}
#endif
