using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Ois.Recognition;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Ois.RoomPreview
{
    internal interface IPlanTextJob : IDisposable
    {
        string Poll();
        void Cancel();
        string Engine { get; }
    }

    internal static class PlanTextRecognition
    {
        internal const int TimeoutMilliseconds = 20000;
        const int MaximumCharacters = 1024 * 1024, MaximumLines = 1000;

        internal static async Task<PlanTextPage> RecognizeAsync(byte[] topDown, int width, int height,
            CancellationToken cancellation)
        {
            Validate(topDown, width, height);
            cancellation.ThrowIfCancellationRequested();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return await Task.Run(() => WindowsPlanOcr.Recognize(topDown, width, height, cancellation), cancellation);
#elif UNITY_IOS && !UNITY_EDITOR
            if (OisPlanTextAvailable() == 0) throw new IOException("Local text recognition is unavailable on this device.");
            int id = OisPlanTextStart(topDown, topDown.Length, width, height, TimeoutMilliseconds);
            if (id <= 0) throw new IOException("Local text recognition is busy or unavailable. Try again after the previous review closes.");
            return await ReadAsync(new AppleJob(id), width, height, cancellation);
#elif UNITY_ANDROID && !UNITY_EDITOR
            await Awaitable.MainThreadAsync();
            AndroidJavaClass bridge = null;
            try
            {
                bridge = new AndroidJavaClass("ca.ois.planimport.PlanTextRecognition");
                int id = bridge.CallStatic<int>("start", topDown, width, height, TimeoutMilliseconds);
                if (id <= 0) throw new IOException("Local text recognition is busy or unavailable. Try again after the previous review closes.");
                return await ReadAsync(new AndroidJob(bridge, id), width, height, cancellation);
            }
            catch (AndroidJavaException error)
            { throw new IOException("The bundled Android text provider could not read this page.", error); }
            finally { bridge?.Dispose(); }
#else
            throw new IOException("Local text recognition is unavailable on this platform.");
#endif
        }

        internal static void Validate(byte[] pixels, int width, int height)
        {
            if (width < 1 || height < 1 || width > 2048 || height > 2048 ||
                pixels == null || pixels.LongLength != (long)width * height)
                throw new ArgumentException("Text recognition requires the bounded upright page pixels.");
        }

        internal static async Task<PlanTextPage> ReadAsync(IPlanTextJob job, int width, int height,
            CancellationToken cancellation, int timeoutMilliseconds = TimeoutMilliseconds)
        {
            using (job)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    while (true)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        string packet = job.Poll();
                        if (packet != null)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            return Parse(packet, width, height, job.Engine);
                        }
                        if (timer.ElapsedMilliseconds >= timeoutMilliseconds)
                            throw new IOException("Local text recognition took too long. Review the room names manually or retry.");
                        await Task.Delay(25, cancellation);
                    }
                }
                catch { job.Cancel(); throw; }
            }
        }

        [Serializable, UnityEngine.Scripting.Preserve] sealed class Point { public double X, Y; }
        [Serializable, UnityEngine.Scripting.Preserve] sealed class Line
        {
            public string Text;
            public Point[] Points;
            public Word[] Words;
        }
        [Serializable, UnityEngine.Scripting.Preserve] sealed class Word { public string Text; public Point[] Points; }
        [Serializable, UnityEngine.Scripting.Preserve] sealed class Packet
        {
            public int Width, Height;
            public bool Canceled;
            public string Error;
            public Line[] Lines;
        }

        internal static PlanTextPage Parse(string json, int width, int height, string engine)
        {
            if (json == null || json.Length > MaximumCharacters)
                throw new IOException("The local text provider returned an oversized result.");
            Packet packet;
            try { packet = JsonConvert.DeserializeObject<Packet>(json, new JsonSerializerSettings { MaxDepth = 12 }); }
            catch (JsonException error) { throw new IOException("The local text provider returned malformed data.", error); }
            if (packet == null) throw new IOException("The local text provider returned no result.");
            if (packet.Canceled) throw new OperationCanceledException("Local text recognition was canceled.");
            if (!string.IsNullOrEmpty(packet.Error)) throw new IOException("Local text recognition failed. " + packet.Error.Substring(0, Math.Min(240, packet.Error.Length)));
            if (packet.Width != width || packet.Height != height || packet.Lines == null || packet.Lines.Length > MaximumLines)
                throw new IOException("The local text result does not match this page.");
            int words = 0;
            var lines = new List<PlanTextLine>();
            foreach (var line in packet.Lines)
            {
                if (line == null) throw new IOException("The local text provider returned an invalid line.");
                var bounds = Bounds(line.Points, width, height);
                string text = Clean(line.Text);
                var found = new List<PlanTextWord>();
                if (line.Words != null)
                    foreach (var word in line.Words)
                    {
                        if (++words > 8000 || word == null) throw new IOException("The page contains too much text.");
                        found.Add(new PlanTextWord(Clean(word.Text), Bounds(word.Points, width, height)));
                    }
                if (found.Count == 0) found.Add(new PlanTextWord(text, bounds));
                double angle = Math.Atan2(line.Points[1].Y - line.Points[0].Y,
                    line.Points[1].X - line.Points[0].X) * 180 / Math.PI;
                lines.Add(new PlanTextLine(text, found, angle));
            }
            return new PlanTextPage(width, height, lines, engine);
        }

        static string Clean(string text)
        {
            if (text == null || text.Length > 2048 || text.Any(char.IsControl))
                throw new IOException("The local text provider returned invalid text.");
            return text.Trim();
        }

        static PlanTextBounds Bounds(Point[] points, int width, int height)
        {
            if (points == null || points.Length != 4 || points.Any(p => p == null ||
                double.IsNaN(p.X) || double.IsInfinity(p.X) || double.IsNaN(p.Y) || double.IsInfinity(p.Y) ||
                p.X < -.5 || p.X > width + .5 || p.Y < -.5 || p.Y > height + .5))
                throw new IOException("The local text provider returned coordinates outside this page.");
            double left = Math.Max(0, points.Min(p => p.X)), top = Math.Max(0, points.Min(p => p.Y));
            double right = Math.Min(width, points.Max(p => p.X)), bottom = Math.Min(height, points.Max(p => p.Y));
            if (right <= left || bottom <= top) throw new IOException("The local text provider returned empty bounds.");
            return new PlanTextBounds(left, top, right - left, bottom - top);
        }

#if UNITY_IOS && !UNITY_EDITOR
        sealed class AppleJob : IPlanTextJob
        {
            readonly int id;
            internal AppleJob(int id) => this.id = id;
            public string Engine => "apple-vision-accurate-en-v1";
            public string Poll()
            {
                IntPtr result = OisPlanTextPoll(id);
                if (result == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUTF8(result); }
                finally { OisPlanTextFreeString(result); }
            }
            public void Cancel() => OisPlanTextCancel(id);
            public void Dispose() => OisPlanTextRelease(id);
        }
        [DllImport("__Internal")] static extern int OisPlanTextAvailable();
        [DllImport("__Internal")] static extern int OisPlanTextStart(byte[] data, int count, int width, int height, int timeoutMs);
        [DllImport("__Internal")] static extern IntPtr OisPlanTextPoll(int id);
        [DllImport("__Internal")] static extern void OisPlanTextCancel(int id);
        [DllImport("__Internal")] static extern void OisPlanTextRelease(int id);
        [DllImport("__Internal")] static extern void OisPlanTextFreeString(IntPtr value);
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
        sealed class AndroidJob : IPlanTextJob
        {
            readonly AndroidJavaClass bridge;
            readonly int id;
            internal AndroidJob(AndroidJavaClass bridge, int id) { this.bridge = bridge; this.id = id; }
            public string Engine => "mlkit-bundled-latin-16.0.1";
            public string Poll() => bridge.CallStatic<string>("poll", id);
            public void Cancel() => bridge.CallStatic("cancel", id);
            public void Dispose() => bridge.CallStatic("release", id);
        }
#endif
    }
}
