#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Ois.Recognition;
using static Ois.RoomPreview.WindowsPlanNative;

namespace Ois.RoomPreview
{
    // Offline, in-process Windows OCR. ABI GUIDs and slot order are from Microsoft's
    // Windows SDK 10.0.26100.0 winrt/windows.media.ocr.idl, windows.globalization.idl,
    // windows.graphics.imaging.idl and windows.security.cryptography.idl. No WinMD
    // projection, helper executable, native plugin, network or language download.
    internal static class WindowsPlanOcr
    {
        static readonly Guid OcrStatics = new("5bffa85a-3384-3540-9940-699120d428a8");
        static readonly Guid LanguageFactory = new("9b0252ac-0c27-44f8-b792-9793fb66c63e");
        static readonly Guid BitmapStatics = new("df0385db-672f-4a9d-806e-c2442f343e86");
        static readonly Guid CryptoStatics = new("320b7e22-3cb0-4cdf-8663-1d28910065eb");
        static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");
        static readonly Guid Closable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
        const int MaxLines = 4096;
        const int MaxWords = 16384;
        const double TimeoutSeconds = 20;

        // Input is already bounded, alpha-composited onto white, top-down luminance
        // from the exact rectified page used by geometry recognition. Call on a worker.
        // Failure is explicit; the caller may retain geometry with an OCR review notice.
        internal static PlanTextPage Recognize(byte[] topDownLuminance, int width, int height,
            CancellationToken cancellation)
        {
            if (width <= 0 || height <= 0 || width > PlanImportLimits.MaxSide || height > PlanImportLimits.MaxSide ||
                topDownLuminance == null || topDownLuminance.Length != (long)width * height)
                throw new ArgumentException("OCR requires the bounded rectified page pixels.");
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var apartment = Enter();
                using var objects = new NativeRefs();
                var timer = Stopwatch.StartNew();
                IntPtr factory = Factory(objects, "Windows.Media.Ocr.OcrEngine", OcrStatics);
                Check(Slot<OutUInt>(factory, 6)(factory, out uint maximum));
                if (width > maximum || height > maximum)
                    throw new IOException("This page exceeds the Windows OCR image limit.");
                IntPtr languageFactory = Factory(objects, "Windows.Globalization.Language", LanguageFactory);
                IntPtr tag = HString("en-US");
                IntPtr language;
                try
                {
                    Check(Slot<PtrOutPtr>(languageFactory, 6)(languageFactory, tag, out IntPtr rawLanguage));
                    language = objects.Own(rawLanguage);
                }
                finally { WindowsDeleteString(tag); }
                Check(Slot<PtrOutPtr>(factory, 9)(factory, language, out IntPtr rawEngine));
                if (rawEngine == IntPtr.Zero)
                    throw new IOException("English OCR is unavailable on this Windows device. Room names need manual review.");
                IntPtr engine = objects.Own(rawEngine);
                IntPtr bufferFactory = Factory(objects, "Windows.Security.Cryptography.CryptographicBuffer", CryptoStatics);
                IntPtr bitmapFactory = Factory(objects, "Windows.Graphics.Imaging.SoftwareBitmap", BitmapStatics);
                var lines = new List<PlanTextLine>();
                int wordCount = 0;
                // OcrResult.TextAngle applies to the page, not individual lines. Explicit
                // quarter-turn passes recover mixed vertical and horizontal room labels.
                // Each pass is mapped back to the original raster before de-duplication.
                for (int turn = 0; turn < 4; turn++)
                    ReadRaster(engine, bufferFactory, bitmapFactory, topDownLuminance, width, height,
                        turn, new PlanTextBounds(0, 0, width, height), lines, ref wordCount, timer, cancellation);

                // A thin door arc or fitting outline can join a thicker label glyph
                // and split it during OCR. A 3x3 grayscale maximum suppresses thin
                // dark strokes in two optional reading-axis passes. Original text
                // observations remain; only this OCR input is filtered, in exactly
                // the same pixel frame. Source imagery and geometry are unchanged.
                bool optionalBudgetExhausted = wordCount >= MaxWords - 1024 ||
                    timer.Elapsed.TotalSeconds >= TimeoutSeconds - 1;
                if (!optionalBudgetExhausted)
                {
                    byte[] thinInkSuppressed = SuppressThinInk3x3(topDownLuminance, width, height, cancellation);
                    for (int turn = 0; turn < 2; turn++)
                    {
                        if (wordCount >= MaxWords - 1024) { optionalBudgetExhausted = true; break; }
                        try
                        {
                            ReadRaster(engine, bufferFactory, bitmapFactory, thinInkSuppressed, width, height,
                                turn, new PlanTextBounds(0, 0, width, height), lines, ref wordCount, timer, cancellation);
                        }
                        catch (IOException error) when (error is OcrTimeout || error is OcrLimit)
                        {
                            optionalBudgetExhausted = true;
                            break;
                        }
                    }
                }

                // Local segmentation can recover text joined to a door arc or fitting
                // that the full-page pass splits or overlooks. Overlapping tiles use
                // the same pixels, enlarged within the existing 2048 bound. Every
                // word is mapped through the exact tile scale/offset; no schedule text
                // or inferred spelling is substituted for an interior observation.
                int tileWidth = (int)Math.Ceiling(width * .62);
                int tileHeight = (int)Math.Ceiling(height * .62);
                bool tileBudgetExhausted = optionalBudgetExhausted;
                for (int row = 0; row < 2 && !tileBudgetExhausted; row++)
                    for (int column = 0; column < 2 && !tileBudgetExhausted; column++)
                    {
                        if (timer.Elapsed.TotalSeconds >= TimeoutSeconds - 1) { tileBudgetExhausted = true; break; }
                        int left = column == 0 ? 0 : width - tileWidth;
                        int top = row == 0 ? 0 : height - tileHeight;
                        var window = new PlanTextBounds(left, top, tileWidth, tileHeight);
                        int tileMaxSide = (int)Math.Min(maximum, (uint)PlanImportLimits.MaxSide);
                        // Enlarge by at most 2x; a tiny raster cannot gain detail by
                        // turning a few source pixels into a page-sized OCR image.
                        int sampleSide = Math.Min(tileMaxSide, Math.Max(tileWidth, tileHeight) * 2);
                        var (sampleWidth, sampleHeight) = Fit(tileWidth, tileHeight, sampleSide, true);
                        byte[] tile = ResizeWindow(topDownLuminance, width, left, top, tileWidth, tileHeight,
                            (int)sampleWidth, (int)sampleHeight, cancellation);
                        // Full-page passes retain all four orientations. Optional
                        // detail passes cover the two perpendicular reading axes.
                        for (int turn = 0; turn < 2; turn++)
                        {
                            if (wordCount >= MaxWords - 1024) { tileBudgetExhausted = true; break; }
                            try
                            {
                                ReadRaster(engine, bufferFactory, bitmapFactory, tile, (int)sampleWidth, (int)sampleHeight,
                                    turn, window, lines, ref wordCount, timer, cancellation);
                            }
                            catch (IOException error) when (error is OcrTimeout || error is OcrLimit)
                            {
                                // The full-page observations remain usable if an
                                // optional tile reaches the shared time/text budget. Caller
                                // cancellation still propagates without this fallback.
                                tileBudgetExhausted = true;
                                break;
                            }
                        }
                    }
                cancellation.ThrowIfCancellationRequested();
                return new PlanTextPage(width, height, lines);
            }
            catch (Exception error) when (error is NativeFailure || error is DllNotFoundException ||
                error is EntryPointNotFoundException)
            {
                throw new IOException("Windows could not read the plan text. Room names need manual review.", error);
            }
        }

        static void ReadRaster(IntPtr engine, IntPtr bufferFactory, IntPtr bitmapFactory,
            byte[] luminance, int width, int height, int turn, PlanTextBounds sourceWindow,
            List<PlanTextLine> lines, ref int wordCount, Stopwatch timer, CancellationToken cancellation)
        {
            Deadline(timer, cancellation);
            using var pass = new NativeRefs();
            int rasterWidth = turn % 2 == 0 ? width : height;
            int rasterHeight = turn % 2 == 0 ? height : width;
            byte[] pixels = Bgra(luminance, width, height, turn, cancellation);
            IntPtr buffer;
            var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                Check(Slot<BytesOutPtr>(bufferFactory, 9)(bufferFactory, (uint)pixels.Length,
                    pinned.AddrOfPinnedObject(), out IntPtr rawBuffer));
                buffer = pass.Own(rawBuffer);
            }
            finally { pinned.Free(); }
            // ISoftwareBitmapStatics::CreateCopyWithAlphaFromBuffer,
            // BitmapPixelFormat.Bgra8=87, BitmapAlphaMode.Ignore=2.
            Check(Slot<BitmapFromBuffer>(bitmapFactory, 10)(bitmapFactory, buffer, 87,
                rasterWidth, rasterHeight, 2, out IntPtr rawBitmap));
            IntPtr bitmap = pass.Own(rawBitmap);
            bool mayClose = true;
            try
            {
                Deadline(timer, cancellation);
                Check(Slot<PtrOutPtr>(engine, 6)(engine, bitmap, out IntPtr rawOperation));
                IntPtr operation = pass.Own(rawOperation);
                mayClose = false;
                Wait(pass, operation, timer, cancellation);
                mayClose = true;
                Check(Slot<OutPtr>(operation, 8)(operation, out IntPtr rawResult));
                ReadResult(pass, pass.Own(rawResult), turn, width, height, sourceWindow, lines, ref wordCount, timer, cancellation);
            }
            // On timeout/cancel, release our references without explicitly
            // closing pixel memory still owned by the asynchronous operation.
            finally { if (mayClose) Close(pass, bitmap); }
        }

        static void ReadResult(NativeRefs objects, IntPtr result, int turn, int width, int height,
            PlanTextBounds sourceWindow, List<PlanTextLine> lines, ref int wordCount, Stopwatch timer, CancellationToken cancellation)
        {
            Check(Slot<OutPtr>(result, 7)(result, out IntPtr rawAngle));
            double angle = 0;
            if (rawAngle != IntPtr.Zero)
            {
                IntPtr reference = objects.Own(rawAngle);
                Check(Slot<OutDouble>(reference, 6)(reference, out angle)); // IReference<double>::Value
                if (double.IsNaN(angle) || double.IsInfinity(angle) || Math.Abs(angle) > 360)
                    throw new IOException("Windows returned invalid plan text coordinates.");
            }
            Check(Slot<OutPtr>(result, 6)(result, out IntPtr rawLines));
            IntPtr collection = objects.Own(rawLines);
            Check(Slot<OutUInt>(collection, 7)(collection, out uint count));
            if (count > MaxLines) throw new OcrLimit();
            for (uint lineIndex = 0; lineIndex < count; lineIndex++)
            {
                Deadline(timer, cancellation);
                using var lineObjects = new NativeRefs();
                Check(Slot<IndexOutPtr>(collection, 6)(collection, lineIndex, out IntPtr rawLine));
                IntPtr line = lineObjects.Own(rawLine);
                string text = ReadText(line, 7);
                Check(Slot<OutPtr>(line, 6)(line, out IntPtr rawWords));
                IntPtr words = lineObjects.Own(rawWords);
                Check(Slot<OutUInt>(words, 7)(words, out uint wordsInLine));
                if (wordsInLine > MaxWords || wordCount + wordsInLine > MaxWords)
                    throw new OcrLimit();
                var extracted = new List<PlanTextWord>();
                for (uint wordIndex = 0; wordIndex < wordsInLine; wordIndex++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    using var wordObjects = new NativeRefs();
                    Check(Slot<IndexOutPtr>(words, 6)(words, wordIndex, out IntPtr rawWord));
                    IntPtr word = wordObjects.Own(rawWord);
                    Check(Slot<OutRect>(word, 6)(word, out Rect rect));
                    var bounds = SourceBounds(rect, angle, turn, width, height, sourceWindow);
                    string wordText = ReadText(word, 7);
                    if (bounds.Width > 0 && bounds.Height > 0 && wordText.Length > 0)
                        extracted.Add(new PlanTextWord(wordText, bounds));
                }
                wordCount += (int)wordsInLine;
                if (extracted.Count == 0 || text.Length == 0) continue;
                var candidate = new PlanTextLine(text, extracted, angle - turn * 90);
                if (!Duplicate(lines, candidate))
                {
                    if (lines.Count >= MaxLines) throw new OcrLimit();
                    lines.Add(candidate);
                }
            }
        }

        static PlanTextBounds SourceBounds(Rect rectangle, double angle, int turn, int width, int height,
            PlanTextBounds sourceWindow)
        {
            if (!Finite(rectangle.X) || !Finite(rectangle.Y) || !Finite(rectangle.Width) || !Finite(rectangle.Height) ||
                rectangle.Width < 0 || rectangle.Height < 0)
                throw new IOException("Windows returned invalid plan text coordinates.");
            return RestoreBounds(new PlanTextBounds(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height),
                angle, turn, width, height, sourceWindow);
        }

        // Restore OCR deskew, quarter-turn sampling, and an optional enlarged tile to
        // the original source pixels. Kept pure for independent coordinate regression.
        internal static PlanTextBounds RestoreBounds(PlanTextBounds rectangle, double angle, int turn,
            int width, int height, PlanTextBounds sourceWindow)
        {
            if (turn < 0 || turn > 3 || width <= 0 || height <= 0 || sourceWindow.Width <= 0 || sourceWindow.Height <= 0 ||
                double.IsNaN(angle) || double.IsInfinity(angle)) throw new ArgumentException("Invalid OCR coordinate frame.");
            double radians = angle * Math.PI / 180;
            double cos = Math.Cos(radians), sin = Math.Sin(radians);
            double rasterWidth = turn % 2 == 0 ? width : height;
            double rasterHeight = turn % 2 == 0 ? height : width;
            double left = width, top = height, right = 0, bottom = 0;
            for (int corner = 0; corner < 4; corner++)
            {
                double x = rectangle.Left + (corner % 2) * rectangle.Width - rasterWidth / 2;
                double y = rectangle.Top + (corner / 2) * rectangle.Height - rasterHeight / 2;
                // Microsoft OcrResult.TextAngle: rotate OCR rectangles clockwise
                // around the raster centre to overlay the original image correctly.
                double rotatedX = cos * x - sin * y + rasterWidth / 2;
                double rotatedY = sin * x + cos * y + rasterHeight / 2;
                double sourceX = turn == 0 ? rotatedX : turn == 1 ? rotatedY :
                    turn == 2 ? width - rotatedX : width - rotatedY;
                double sourceY = turn == 0 ? rotatedY : turn == 1 ? height - rotatedX :
                    turn == 2 ? height - rotatedY : rotatedX;
                left = Math.Min(left, sourceX); right = Math.Max(right, sourceX);
                top = Math.Min(top, sourceY); bottom = Math.Max(bottom, sourceY);
            }
            left = Math.Max(0, Math.Min(width, left)); right = Math.Max(left, Math.Min(width, right));
            top = Math.Max(0, Math.Min(height, top)); bottom = Math.Max(top, Math.Min(height, bottom));
            return new PlanTextBounds(sourceWindow.Left + left * sourceWindow.Width / width,
                sourceWindow.Top + top * sourceWindow.Height / height,
                (right - left) * sourceWindow.Width / width, (bottom - top) * sourceWindow.Height / height);
        }

        static byte[] ResizeWindow(byte[] source, int sourceWidth, int left, int top, int width, int height,
            int sampleWidth, int sampleHeight, CancellationToken cancellation)
        {
            var pixels = new byte[checked(sampleWidth * sampleHeight)];
            for (int y = 0; y < sampleHeight; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                double sy = Math.Max(0, Math.Min(height - 1, (y + .5) * height / sampleHeight - .5));
                int y0 = (int)sy, y1 = Math.Min(height - 1, y0 + 1);
                double fy = sy - y0;
                for (int x = 0; x < sampleWidth; x++)
                {
                    double sx = Math.Max(0, Math.Min(width - 1, (x + .5) * width / sampleWidth - .5));
                    int x0 = (int)sx, x1 = Math.Min(width - 1, x0 + 1);
                    double fx = sx - x0;
                    double a = source[(top + y0) * sourceWidth + left + x0] * (1 - fx) +
                        source[(top + y0) * sourceWidth + left + x1] * fx;
                    double b = source[(top + y1) * sourceWidth + left + x0] * (1 - fx) +
                        source[(top + y1) * sourceWidth + left + x1] * fx;
                    pixels[y * sampleWidth + x] = (byte)Math.Round(a * (1 - fy) + b * fy);
                }
            }
            return pixels;
        }

        static bool Duplicate(List<PlanTextLine> lines, PlanTextLine candidate)
        {
            foreach (var line in lines)
            {
                if (!string.Equals(line.Text, candidate.Text, StringComparison.OrdinalIgnoreCase)) continue;
                double overlap = Math.Max(0, Math.Min(line.Bounds.Right, candidate.Bounds.Right) - Math.Max(line.Bounds.Left, candidate.Bounds.Left)) *
                    Math.Max(0, Math.Min(line.Bounds.Bottom, candidate.Bounds.Bottom) - Math.Max(line.Bounds.Top, candidate.Bounds.Top));
                double smaller = Math.Min(line.Bounds.Width * line.Bounds.Height, candidate.Bounds.Width * candidate.Bounds.Height);
                if (overlap >= smaller * .65) return true;
            }
            return false;
        }

        internal static byte[] SuppressThinInk3x3(byte[] source, int width, int height, CancellationToken cancellation)
        {
            if (width <= 0 || height <= 0 || width > PlanImportLimits.MaxSide || height > PlanImportLimits.MaxSide ||
                source == null || source.Length != (long)width * height) throw new ArgumentException("Invalid OCR filter raster.");
            cancellation.ThrowIfCancellationRequested();
            // Separable 3x3 max with clamped image edges. Both arrays retain the
            // exact top-down dimensions and source pixels are never modified.
            var across = new byte[source.Length];
            var filtered = new byte[source.Length];
            for (int y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    byte value = source[row + x];
                    if (x > 0 && source[row + x - 1] > value) value = source[row + x - 1];
                    if (x + 1 < width && source[row + x + 1] > value) value = source[row + x + 1];
                    across[row + x] = value;
                }
            }
            for (int y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    byte value = across[row + x];
                    if (y > 0 && across[row + x - width] > value) value = across[row + x - width];
                    if (y + 1 < height && across[row + x + width] > value) value = across[row + x + width];
                    filtered[row + x] = value;
                }
            }
            return filtered;
        }

        static byte[] Bgra(byte[] source, int width, int height, int turn, CancellationToken cancellation)
        {
            int targetWidth = turn % 2 == 0 ? width : height;
            int targetHeight = turn % 2 == 0 ? height : width;
            var pixels = new byte[checked(width * height * 4)];
            for (int y = 0; y < targetHeight; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int x = 0; x < targetWidth; x++)
                {
                    int sx = turn == 0 ? x : turn == 1 ? y : turn == 2 ? width - 1 - x : width - 1 - y;
                    int sy = turn == 0 ? y : turn == 1 ? height - 1 - x : turn == 2 ? height - 1 - y : x;
                    byte value = source[sy * width + sx];
                    int destination = (y * targetWidth + x) * 4;
                    pixels[destination] = value; pixels[destination + 1] = value;
                    pixels[destination + 2] = value; pixels[destination + 3] = 255;
                }
            }
            return pixels;
        }

        static void Wait(NativeRefs objects, IntPtr operation, Stopwatch timer, CancellationToken cancellation)
        {
            IntPtr info = Query(objects, operation, AsyncInfo);
            var status = Slot<OutUInt>(info, 7);
            for (;;)
            {
                if (cancellation.IsCancellationRequested || timer.Elapsed.TotalSeconds >= TimeoutSeconds)
                {
                    Slot<Invoke>(info, 9)(info); // Cancellation is best effort; COM retains its own operation inputs.
                    Deadline(timer, cancellation);
                }
                Check(status(info, out uint value));
                if (value == 1) return;
                if (value == 3)
                {
                    Check(Slot<OutInt>(info, 8)(info, out int error));
                    Check(error < 0 ? error : unchecked((int)0x80004005));
                }
                if (value != 0) throw new IOException("Windows stopped reading the plan text. Room names need manual review.");
                Thread.Sleep(8);
            }
        }

        static void Deadline(Stopwatch timer, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (timer.Elapsed.TotalSeconds >= TimeoutSeconds)
                throw new OcrTimeout();
        }

        sealed class OcrTimeout : IOException
        {
            internal OcrTimeout() : base("Windows took too long to read the plan text. Room names need manual review.") { }
        }

        sealed class OcrLimit : IOException
        {
            internal OcrLimit() : base("This page contains too much text for room label review.") { }
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static string ReadText(IntPtr instance, int slot)
        {
            Check(Slot<OutPtr>(instance, slot)(instance, out IntPtr value));
            try
            {
                IntPtr characters = WindowsGetStringRawBuffer(value, out uint length);
                if (length > 4096) throw new IOException("Windows returned an excessively long text annotation.");
                return length == 0 ? "" : Marshal.PtrToStringUni(characters, (int)length);
            }
            finally { WindowsDeleteString(value); }
        }

        static IntPtr Factory(NativeRefs objects, string className, Guid iid)
        {
            IntPtr name = HString(className);
            try
            {
                Check(RoGetActivationFactory(name, ref iid, out IntPtr factory));
                return objects.Own(factory);
            }
            finally { WindowsDeleteString(name); }
        }

        static IntPtr HString(string value)
        {
            Check(WindowsCreateString(value, (uint)value.Length, out IntPtr result));
            return result;
        }

        static IntPtr Query(NativeRefs objects, IntPtr instance, Guid iid)
        {
            Check(Slot<QueryInterface>(instance, 0)(instance, ref iid, out IntPtr value));
            return objects.Own(value);
        }

        static void Close(NativeRefs objects, IntPtr bitmap)
        {
            // Release also frees it; explicit Close releases its pixel allocation now.
            Guid iid = Closable;
            if (Slot<QueryInterface>(bitmap, 0)(bitmap, ref iid, out IntPtr rawClose) >= 0 && rawClose != IntPtr.Zero)
                Slot<Invoke>(objects.Own(rawClose), 6)(rawClose);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public float X, Y, Width, Height; }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QueryInterface(IntPtr self, ref Guid iid, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BytesOutPtr(IntPtr self, uint length, IntPtr bytes, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BitmapFromBuffer(IntPtr self, IntPtr buffer, int format, int width, int height, int alpha, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutDouble(IntPtr self, out double value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutInt(IntPtr self, out int value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutRect(IntPtr self, out Rect value);

        [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int WindowsCreateString(string value, uint length, out IntPtr result);
        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);
        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr result);
    }
}
#endif
