using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Ois.RoomPreview.Scanning
{
    /// <summary>One callback target per explicit capture prevents callbacks crossing review sessions.</summary>
    public sealed class ScanNativeBridge : MonoBehaviour
    {
        Action<string> result, error;
        bool active;
        public static bool Supported
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return OISScanIsSupported() != 0;
#else
                return false;
#endif
            }
        }

        public static ScanNativeBridge Present(Action<string> onResult, Action<string> onError)
        {
            if (!Supported) throw new InvalidOperationException("Native capture requires the signed iPhone app.");
            var target = new GameObject("OISScan-" + Guid.NewGuid().ToString("N")).AddComponent<ScanNativeBridge>();
            DontDestroyOnLoad(target.gameObject);
            target.result = onResult;
            target.error = onError;
            target.active = true;
#if UNITY_IOS && !UNITY_EDITOR
            OISScanPresent(target.name);
#endif
            return target;
        }

        [UnityEngine.Scripting.Preserve]
        public void OnOISScanResult(string json)
        {
            if (!active) return;
            active = false;
            try { result?.Invoke(json); }
            finally { Destroy(gameObject); }
        }

        [UnityEngine.Scripting.Preserve]
        public void OnOISScanError(string message)
        {
            if (!active) return;
            active = false;
            try { error?.Invoke(string.IsNullOrWhiteSpace(message) ? "Capture ended. Try again." : message); }
            finally { Destroy(gameObject); }
        }

        public void Cancel()
        {
            if (active)
            {
                active = false;
#if UNITY_IOS && !UNITY_EDITOR
                OISScanCancel();
#endif
            }
            result = error = null;
            Destroy(gameObject);
        }

        void OnDestroy()
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (active) OISScanCancel();
#endif
            active = false;
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int OISScanIsSupported();
        [DllImport("__Internal")] static extern void OISScanPresent([MarshalAs(UnmanagedType.LPUTF8Str)] string target);
        [DllImport("__Internal")] static extern void OISScanCancel();
#endif
    }
}
