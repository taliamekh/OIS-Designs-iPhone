#if !UNITY_EDITOR && (UNITY_ANDROID || UNITY_IOS)
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#else
using System.Runtime.InteropServices;
#endif

namespace Ois.RoomPreview
{
    internal static class MobilePlanImport
    {
        static int requestId;

        [Serializable]
        sealed class DocumentPacket
        {
            public int PageCount = 0;
            public string Error = null;
        }
        internal static async Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation)
        {
            int nativeKind = NativeKind(kind);
#if UNITY_ANDROID
            string json = await RunAndroidDecoderAsync(bridge => bridge.CallStatic<string>("inspect", localPath, nativeKind), cancellation);
#else
            string json = await Task.Run(() => TakeString(OisPlanInspect(localPath, nativeKind)), cancellation);
#endif
            cancellation.ThrowIfCancellationRequested();
            var packet = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<DocumentPacket>(json);
            if (!string.IsNullOrEmpty(packet?.Error)) throw new IOException(packet.Error);
            if (packet == null || packet.PageCount < 1) throw new IOException("The selected file could not be inspected.");
            return new PlanDocumentInfo { PageCount = packet.PageCount };
        }

        internal static async Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide,
            string outputPng, CancellationToken cancellation)
        {
            int nativeKind = NativeKind(kind);
#if UNITY_ANDROID
            string error = await RunAndroidDecoderAsync(
                bridge => bridge.CallStatic<string>("render", localPath, nativeKind, pageIndex, maxSide, outputPng), cancellation);
#else
            string error = await Task.Run(() => TakeString(OisPlanRender(localPath, nativeKind, pageIndex, maxSide, outputPng)), cancellation);
#endif
            cancellation.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(error)) throw new IOException(error);
        }

        internal static async Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation, bool photos)
        {
            cancellation.ThrowIfCancellationRequested();
            int id = Interlocked.Increment(ref requestId);
#if UNITY_ANDROID
            try
            {
                using var bridge = new AndroidJavaClass("ca.ois.planimport.PlanImportActivity");
                if (!bridge.CallStatic<bool>("beginPick", AndroidApplication.currentActivity, id, stagingDirectory))
                    throw new IOException("The file picker is unavailable.");

                return await WaitForPickerAsync(() => bridge.CallStatic<string>("takePickResult", id),
                    () => bridge.CallStatic("cancelPick", id), cancellation);
            }
            catch (AndroidJavaException)
            {
                throw new IOException("The Android file picker could not open.");
            }
#else
            if (OisPlanBeginPick(id, stagingDirectory, photos ? 1 : 0) == 0) throw new IOException("The file picker is unavailable.");
            return await WaitForPickerAsync(() => TakeString(OisPlanTakePickResult(id)),
                () => OisPlanCancelPick(id), cancellation);
#endif
        }

        internal static async Task RenderRegionAsync(string path, int page, int maxSide,
            double left, double top, double right, double bottom, string output, CancellationToken cancellation)
        {
            PlanRegionRenderer.Validate(left, top, right, bottom);
            cancellation.ThrowIfCancellationRequested();
#if UNITY_ANDROID
            string error = await RunAndroidDecoderAsync(bridge =>
                bridge.CallStatic<string>("renderRegion", path, page, maxSide, left, top, right, bottom, output), cancellation);
#else
            // Await the synchronous native render before releasing the staged source,
            // including when cancellation arrives while PDFKit is drawing.
            string error = await Task.Run(() => TakeString(OisPlanRenderRegion(path, page, maxSide,
                left, top, right, bottom, output)), cancellation);
#endif
            cancellation.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(error)) throw new IOException(error);
        }

        static async Task<PlanPickResult> WaitForPickerAsync(Func<string> takeResult, Action cancelPick, CancellationToken cancellation)
        {
            bool cancelSent = false;
            string json;
            while (string.IsNullOrEmpty(json = takeResult()))
            {
                // Wait for the native copy before the caller removes its staging directory.
                if (cancellation.IsCancellationRequested && !cancelSent)
                {
                    cancelPick();
                    cancelSent = true;
                }
                await Task.Delay(50);
            }

            cancellation.ThrowIfCancellationRequested();
            var packet = JsonUtility.FromJson<PlanPickResult>(json);
            if (packet == null) throw new IOException("The file selection could not be read.");
            packet.Files ??= Array.Empty<PlanPickedFile>();
            packet.Errors ??= Array.Empty<string>();
            return packet;
        }

        static int NativeKind(PlanFileKind kind) => kind switch
        {
            PlanFileKind.Pdf => 0,
            PlanFileKind.Png => 1,
            PlanFileKind.Jpeg => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
#if UNITY_ANDROID
        static async Task<string> RunAndroidDecoderAsync(Func<AndroidJavaClass, string> decode, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var bridge = new AndroidJavaClass("ca.ois.planimport.PlanImportDecoder");
                return await Task.Run(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    string result = null;
                    AndroidJNI.InvokeAttached(() => { result = decode(bridge); });
                    return result;
                }, cancellation);
            }
            catch (AndroidJavaException)
            {
                throw new IOException("The Android plan decoder could not open this file.");
            }
        }
#else
        static string TakeString(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUTF8(pointer); }
            finally { OisPlanFreeString(pointer); }
        }

        [DllImport("__Internal")]
        static extern int OisPlanBeginPick(int requestId, [MarshalAs(UnmanagedType.LPUTF8Str)] string directory, int photos);

        [DllImport("__Internal")]
        static extern void OisPlanCancelPick(int requestId);

        [DllImport("__Internal")]
        static extern IntPtr OisPlanTakePickResult(int requestId);

        [DllImport("__Internal")]
        static extern IntPtr OisPlanInspect([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int kind);

        [DllImport("__Internal")]
        static extern IntPtr OisPlanRender([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int kind,
            int pageIndex, int maxSide, [MarshalAs(UnmanagedType.LPUTF8Str)] string outputPng);

        [DllImport("__Internal")]
        static extern IntPtr OisPlanRenderRegion([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
            int pageIndex, int maxSide, double left, double top, double right, double bottom,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string outputPng);

        [DllImport("__Internal")]
        static extern void OisPlanFreeString(IntPtr pointer);
#endif
    }
}
#endif
