using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Ois.RoomPreview
{
    internal static class PlanRegionRenderer
    {
        internal static void Validate(double left, double top, double right, double bottom)
        {
            if (double.IsNaN(left) || double.IsInfinity(left) || double.IsNaN(top) || double.IsInfinity(top) ||
                double.IsNaN(right) || double.IsInfinity(right) || double.IsNaN(bottom) || double.IsInfinity(bottom) ||
                left < 0 || top < 0 || right > 1 || bottom > 1 || right - left < .00001 || bottom - top < .00001)
                throw new IOException("The PDF crop coordinates are invalid.");
        }

        internal static async Task RenderAsync(string source, int page, int maxSide,
            double left, double top, double right, double bottom, string output, CancellationToken cancellation)
        {
            Validate(left, top, right, bottom);
            cancellation.ThrowIfCancellationRequested();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            await Task.Run(() =>
            {
                using var apartment = WindowsPlanNative.Enter();
                WindowsPlanNative.RenderPdfRegion(source, page, maxSide, left, top, right, bottom, output, cancellation);
            }, cancellation);
#elif !UNITY_EDITOR && (UNITY_IOS || UNITY_ANDROID)
            await MobilePlanImport.RenderRegionAsync(source, page, maxSide, left, top, right, bottom, output, cancellation);
#else
            throw new IOException("Native PDF crop rendering is unavailable on this platform.");
#endif
            cancellation.ThrowIfCancellationRequested();
        }
    }
}
