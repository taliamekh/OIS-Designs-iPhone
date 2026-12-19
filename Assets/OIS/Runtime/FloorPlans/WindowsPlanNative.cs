#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ois.RoomPreview
{
    // Windows SDK COM/WinRT interfaces are called directly so Windows desktop Mono/IL2CPP
    // need no WinMD projection, native plugin, helper process or third party PDF code.
    internal static class WindowsPlanNative
    {
        const int WrongPassword = unchecked((int)0x8007052b);
        static readonly Guid PdfDocumentStatics = new Guid("433a0b5f-c007-4788-90f2-08143d922599");
        static readonly Guid PdfPageRenderOptions = new Guid("3c98056f-b7cf-4c29-9a04-52d90267f425");
        static readonly Guid AsyncInfo = new Guid("00000036-0000-0000-c000-000000000046");
        static readonly Guid RandomAccessStream = new Guid("905a0fe1-bc53-11df-8c49-001e4fc686da");
        static readonly Guid Stream = new Guid("0000000c-0000-0000-c000-000000000046");
        internal static readonly Guid PngEncoder = new Guid("27949969-876a-41d7-9447-568f6a35a4dc");

        internal static Apartment Enter()
        {
            IntPtr dpiContext = IntPtr.Zero;
            try
            {
                // PDF uses DIPs for its destination dimensions. Scope DPI changes to this
                // worker, so the Unity editor/window and native picker keep their own DPI mode.
                dpiContext = SetThreadDpiAwarenessContext(new IntPtr(-2)); // DPI_AWARENESS_CONTEXT_SYSTEM_AWARE
                Check(RoInitialize(1)); // RO_INIT_MULTITHREADED; matched even for S_FALSE.
                return new Apartment(dpiContext);
            }
            catch (Exception error) when (error is NativeFailure || error is DllNotFoundException ||
                error is EntryPointNotFoundException)
            {
                if (dpiContext != IntPtr.Zero) SetThreadDpiAwarenessContext(dpiContext);
                throw new IOException("The Windows plan renderer is unavailable.", error);
            }
        }

        internal readonly struct Apartment : IDisposable
        {
            readonly IntPtr dpiContext;
            internal Apartment(IntPtr dpiContext) { this.dpiContext = dpiContext; }
            public void Dispose()
            {
                RoUninitialize();
                if (dpiContext != IntPtr.Zero) SetThreadDpiAwarenessContext(dpiContext);
            }
        }

        internal static int InspectPdf(string localPath, CancellationToken cancellation)
        {
            try
            {
                using var objects = new NativeRefs();
                IntPtr document = LoadPdf(objects, localPath, cancellation);
                return PageCount(document);
            }
            catch (NativeFailure error) { throw PdfFailure(error); }
        }

        internal static void RenderPdf(string localPath, int pageIndex, int maxSide, string outputPng,
            CancellationToken cancellation)
        {
            try
            {
                using var objects = new NativeRefs();
                IntPtr document = LoadPdf(objects, localPath, cancellation);
                if (pageIndex >= PageCount(document)) throw new IOException("This PDF page no longer exists.");
                Check(Slot<IndexOutPtr>(document, 6)(document, (uint)pageIndex, out IntPtr rawPage)); // IPdfDocument::GetPage
                IntPtr page = objects.Own(rawPage);
                Check(Slot<OutSize>(page, 10)(page, out Size size)); // IPdfPage::get_Size, includes crop/rotation.
                var (width, height) = Fit(size.Width, size.Height, maxSide, true);

                IntPtr options = Activate(objects, "Windows.Data.Pdf.PdfPageRenderOptions", PdfPageRenderOptions);
                uint dpi = Math.Max(96, GetDpiForSystem());
                // One destination side preserves the page aspect ratio. Round DIPs down
                // before rendering to avoid exceeding the pixel limit at 125%, 200%, etc.
                uint destination = Math.Max(1, (uint)maxSide * 96 / dpi);
                Check(Slot<SetUInt>(options, width >= height ? 9 : 11)(options, destination));
                Check(Slot<SetUInt>(options, 13)(options, 0xffffffff)); // Windows.UI.Color A,R,G,B: opaque white
                Check(Slot<SetByte>(options, 15)(options, 1));         // Ignore high contrast
                Check(Slot<SetGuid>(options, 17)(options, PngEncoder));
                IntPtr raster = Activate(objects, "Windows.Storage.Streams.InMemoryRandomAccessStream", RandomAccessStream);
                cancellation.ThrowIfCancellationRequested();
                Check(Slot<TwoPtrsOut>(page, 7)(page, raster, options, out IntPtr rawOperation)); // RenderWithOptionsToStreamAsync
                IntPtr operation = objects.Own(rawOperation);
                Wait(objects, operation, cancellation);
                Check(Slot<Invoke>(operation, 8)(operation)); // IAsyncAction::GetResults
                Guid stream = Stream;
                Check(CreateStreamOverRandomAccessStream(raster, ref stream, out IntPtr png));
                WritePreview(objects.Own(png), outputPng, width, height, cancellation, maxSide, (int)((dpi + 95) / 96));
            }
            catch (NativeFailure error) { throw PdfFailure(error); }
        }

        // Bounds are normalized against the upright full-page preview, top-left first.
        // Render the PDF source region itself, rather than enlarging a small portion of
        // the existing preview: glyphs and linework get the full bounded pixel budget.
        // The caller enters the same worker apartment used by RenderPdf.
        internal static void RenderPdfRegion(string localPath, int pageIndex, int maxSide,
            double normalizedLeft, double normalizedTop, double normalizedRight, double normalizedBottom,
            string outputPng, CancellationToken cancellation)
        {
            if (pageIndex < 0 || maxSide < 1 || maxSide > PlanImportLimits.MaxSide ||
                !Unit(normalizedLeft) || !Unit(normalizedTop) || !Unit(normalizedRight) || !Unit(normalizedBottom) ||
                normalizedRight <= normalizedLeft || normalizedBottom <= normalizedTop)
                throw new ArgumentException("Choose a valid rectangular region of the PDF page.");
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var objects = new NativeRefs();
                IntPtr document = LoadPdf(objects, localPath, cancellation);
                if (pageIndex >= PageCount(document)) throw new IOException("This PDF page no longer exists.");
                Check(Slot<IndexOutPtr>(document, 6)(document, (uint)pageIndex, out IntPtr rawPage));
                IntPtr page = objects.Own(rawPage);
                Check(Slot<OutSize>(page, 10)(page, out Size size));
                // PdfPage.Size is already based on CropBox, MediaBox and Rotation.
                // SourceRect uses that displayed page's DIP frame; applying PDF
                // rotation again here would select a different part of the preview.
                Fit(size.Width, size.Height, maxSide, true); // Validate before float coordinate conversion.
                var source = new Rect
                {
                    X = (float)(normalizedLeft * size.Width),
                    Y = (float)(normalizedTop * size.Height)
                };
                source.Width = Math.Min(size.Width - source.X, (float)((normalizedRight - normalizedLeft) * size.Width));
                source.Height = Math.Min(size.Height - source.Y, (float)((normalizedBottom - normalizedTop) * size.Height));
                var (width, height) = Fit(source.Width, source.Height, maxSide, true);
                IntPtr options = Activate(objects, "Windows.Data.Pdf.PdfPageRenderOptions", PdfPageRenderOptions);
                // SDK windows.data.pdf.idl: get_SourceRect=6, put_SourceRect=7.
                Check(Slot<SetRect>(options, 7)(options, source));
                uint dpi = Math.Max(96, GetDpiForSystem());
                // Explicitly size both sides to the region's aspect ratio. Each DIP
                // side is rounded down so Windows cannot exceed the raster bound.
                Check(Slot<SetUInt>(options, 9)(options, Math.Max(1, width * 96 / dpi)));
                Check(Slot<SetUInt>(options, 11)(options, Math.Max(1, height * 96 / dpi)));
                Check(Slot<SetUInt>(options, 13)(options, 0xffffffff));
                Check(Slot<SetByte>(options, 15)(options, 1));
                Check(Slot<SetGuid>(options, 17)(options, PngEncoder));
                IntPtr raster = Activate(objects, "Windows.Storage.Streams.InMemoryRandomAccessStream", RandomAccessStream);
                cancellation.ThrowIfCancellationRequested();
                Check(Slot<TwoPtrsOut>(page, 7)(page, raster, options, out IntPtr rawOperation));
                IntPtr operation = objects.Own(rawOperation);
                Wait(objects, operation, cancellation);
                Check(Slot<Invoke>(operation, 8)(operation));
                Guid stream = Stream;
                Check(CreateStreamOverRandomAccessStream(raster, ref stream, out IntPtr png));
                WritePreview(objects.Own(png), outputPng, width, height, cancellation, maxSide, (int)((dpi + 95) / 96));
            }
            catch (NativeFailure error) { throw PdfFailure(error); }
        }

        static bool Unit(double value) => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 && value <= 1;

        static IntPtr LoadPdf(NativeRefs objects, string localPath, CancellationToken cancellation)
        {
            byte[] source = ReadSource(localPath, cancellation);
            IntPtr content = MemoryStream(objects, source);
            Guid randomAccessStream = RandomAccessStream;
            Check(CreateRandomAccessStreamOverStream(content, 0, ref randomAccessStream, out IntPtr rawStream));
            IntPtr random = objects.Own(rawStream);
            const string className = "Windows.Data.Pdf.PdfDocument";
            Check(WindowsCreateString(className, (uint)className.Length, out IntPtr name));
            IntPtr factory;
            try
            {
                Guid id = PdfDocumentStatics;
                int result = RoGetActivationFactory(name, ref id, out IntPtr rawFactory);
                if (result < 0) throw new IOException("Windows PDF support is unavailable on this device.");
                factory = objects.Own(rawFactory);
            }
            finally { WindowsDeleteString(name); }
            cancellation.ThrowIfCancellationRequested();
            Check(Slot<PtrOutPtr>(factory, 8)(factory, random, out IntPtr rawOperation)); // LoadFromStreamAsync
            IntPtr operation = objects.Own(rawOperation);
            Wait(objects, operation, cancellation);
            Check(Slot<OutPtr>(operation, 8)(operation, out IntPtr rawDocument)); // IAsyncOperation<PdfDocument>::GetResults
            IntPtr document = objects.Own(rawDocument);
            Check(Slot<OutByte>(document, 8)(document, out byte protectedFile)); // IPdfDocument::get_IsPasswordProtected
            if (protectedFile != 0) throw new IOException("Password-protected PDFs cannot be imported.");
            return document;
        }

        static int PageCount(IntPtr document)
        {
            Check(Slot<OutUInt>(document, 7)(document, out uint count)); // IPdfDocument::get_PageCount
            if (count == 0) throw new IOException("The PDF has no pages.");
            if (count > PlanImportLimits.MaxPages) throw new IOException($"Choose a PDF with at most {PlanImportLimits.MaxPages} pages.");
            return (int)count;
        }

        static IOException PdfFailure(NativeFailure error) => new IOException(
            error.HResult == WrongPassword ? "Password-protected PDFs cannot be imported." :
            "Windows could not open or render this PDF. Try exporting a fresh copy.", error);

        static IntPtr Activate(NativeRefs objects, string className, Guid iid)
        {
            Check(WindowsCreateString(className, (uint)className.Length, out IntPtr name));
            try
            {
                Check(RoActivateInstance(name, out IntPtr instance));
                return Query(objects, objects.Own(instance), iid);
            }
            finally { WindowsDeleteString(name); }
        }

        static void Wait(NativeRefs objects, IntPtr operation, CancellationToken cancellation)
        {
            IntPtr info = Query(objects, operation, AsyncInfo);
            var status = Slot<OutUInt>(info, 7); // IAsyncInfo::get_Status
            var time = Stopwatch.StartNew();
            for (;;)
            {
                if (cancellation.IsCancellationRequested || time.Elapsed.TotalSeconds >= 20)
                {
                    Slot<Invoke>(info, 9)(info); // IAsyncInfo::Cancel is best effort.
                    cancellation.ThrowIfCancellationRequested();
                    throw new IOException("Windows took too long to read this PDF. Try exporting a simpler copy.");
                }
                Check(status(info, out uint value));
                if (value == 1) return; // Completed
                if (value == 3)
                {
                    Check(Slot<OutInt>(info, 8)(info, out int error)); // get_ErrorCode
                    Check(error < 0 ? error : unchecked((int)0x80004005));
                }
                if (value != 0) throw new IOException("Windows stopped reading this PDF.");
                Thread.Sleep(8);
            }
        }

        internal static byte[] ReadSource(string path, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                long length = file.Length;
                if (length < 1 || length > PlanImportLimits.MaxBytes)
                    throw new IOException("The source exceeds the 25 MiB limit or is empty.");
                var data = new byte[(int)length];
                int position = 0;
                while (position < data.Length)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int read = file.Read(data, position, Math.Min(data.Length - position, 65536));
                    if (read == 0) throw new IOException("The selected source could not be read.");
                    position += read;
                }
                return data;
            }
            catch (Exception error) when (error is FileNotFoundException || error is DirectoryNotFoundException ||
                error is UnauthorizedAccessException)
            {
                throw new IOException("The selected source is no longer available.", error);
            }
        }

        internal static (uint width, uint height) Fit(double width, double height, int maxSide, bool enlarge)
        {
            if (width <= 0 || height <= 0 || double.IsNaN(width) || double.IsNaN(height) ||
                double.IsInfinity(width) || double.IsInfinity(height))
                throw new IOException("This page does not have valid dimensions.");
            double scale = maxSide / Math.Max(width, height);
            if (!enlarge) scale = Math.Min(scale, 1);
            return ((uint)Math.Max(1, Math.Min(maxSide, Math.Round(width * scale))),
                (uint)Math.Max(1, Math.Min(maxSide, Math.Round(height * scale))));
        }

        internal static IntPtr MemoryStream(NativeRefs objects, byte[] bytes) =>
            objects.Own(SHCreateMemStream(bytes, (uint)(bytes?.Length ?? 0)));

        internal static void WritePreview(IntPtr source, string path, uint width, uint height,
            CancellationToken cancellation, int maxSide = PlanImportLimits.MaxSide, int tolerance = 0)
        {
            var seek = Slot<SeekStream>(source, 5); // IStream::Seek
            Check(seek(source, 0, 2, out ulong size));
            if (size < 24 || size > PlanImportLimits.MaxRasterBytes) throw new IOException("The preview is too large or incomplete.");
            Check(seek(source, 0, 0, out _));
            var read = Slot<ReadStream>(source, 3); // ISequentialStream::Read
            var buffer = new byte[65536];
            var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                WritePreview(source, path, width, height, maxSide, tolerance, size, read, buffer, pin.AddrOfPinnedObject(), cancellation);
            }
            finally { pin.Free(); }
        }

        internal static bool MatchesPreview(uint width, uint height, uint actualWidth, uint actualHeight, int tolerance)
        {
            if (Math.Abs((long)actualWidth - width) <= tolerance && Math.Abs((long)actualHeight - height) <= tolerance)
                return true;
            // PDF destination DIPs can use a different display scale from GetDpiForSystem.
            // Only allow proportional downscaling. Image decoders require exact dimensions.
            return tolerance > 0 && actualWidth <= width && actualHeight <= height &&
                actualWidth * 2 >= width && actualHeight * 2 >= height &&
                Math.Abs((long)actualWidth * height - (long)actualHeight * width) <= (long)tolerance * Math.Max(width, height);
        }

        static void WritePreview(IntPtr source, string path, uint width, uint height, int maxSide,
            int tolerance, ulong size, ReadStream read, byte[] buffer, IntPtr pinned, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Check(read(source, pinned, (uint)Math.Min((ulong)buffer.Length, size), out uint bytes));
            uint actualWidth = Big32(buffer, 16), actualHeight = Big32(buffer, 20);
            if (bytes < 24 || buffer[0] != 137 || buffer[1] != 80 || buffer[2] != 78 || buffer[3] != 71 ||
                buffer[4] != 13 || buffer[5] != 10 || buffer[6] != 26 || buffer[7] != 10 ||
                actualWidth == 0 || actualHeight == 0 || actualWidth > maxSide || actualHeight > maxSide ||
                !MatchesPreview(width, height, actualWidth, actualHeight, tolerance))
                throw new IOException($"Windows returned an invalid plan preview. ({actualWidth} x {actualHeight}; expected {width} x {height})");
            bool created = false;
            try
            {
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created = true;
                file.Write(buffer, 0, (int)bytes);
                for (ulong position = bytes; position < size; position += bytes)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Check(read(source, pinned, (uint)Math.Min((ulong)buffer.Length, size - position), out bytes));
                    if (bytes == 0) throw new IOException("The plan preview was incomplete.");
                    file.Write(buffer, 0, (int)bytes);
                }
                cancellation.ThrowIfCancellationRequested();
            }
            catch
            {
                if (created)
                    try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        internal static uint Big32(byte[] data, int index) => (uint)data[index] << 24 |
            (uint)data[index + 1] << 16 | (uint)data[index + 2] << 8 | data[index + 3];

        internal static IntPtr ComCreate(NativeRefs objects, Guid clsid, Guid iid)
        {
            Check(CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out IntPtr result)); // CLSCTX_INPROC_SERVER
            return objects.Own(result);
        }

        static IntPtr Query(NativeRefs objects, IntPtr instance, Guid iid)
        {
            Check(Slot<QueryInterface>(instance, 0)(instance, ref iid, out IntPtr result));
            return objects.Own(result);
        }

        internal static T Slot<T>(IntPtr instance, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

        internal static void Check(int result)
        {
            if (result < 0) throw new NativeFailure(result);
        }

        internal sealed class NativeFailure : IOException
        {
            internal NativeFailure(int result) : base("A Windows imaging call failed.") { HResult = result; }
        }

        internal sealed class NativeRefs : IDisposable
        {
            readonly List<IntPtr> owned = new List<IntPtr>();
            internal IntPtr Own(IntPtr value)
            {
                if (value == IntPtr.Zero) throw new NativeFailure(unchecked((int)0x80004003));
                owned.Add(value);
                return value;
            }
            public void Dispose()
            {
                for (int i = owned.Count - 1; i >= 0; i--)
                    Slot<Release>(owned[i], 2)(owned[i]);
                owned.Clear();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Size { public float Width, Height; }

        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public float X, Y, Width, Height; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int Invoke(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int OutPtr(IntPtr self, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int OutUInt(IntPtr self, out uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int IndexOutPtr(IntPtr self, uint index, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int PtrOutPtr(IntPtr self, IntPtr ptr, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int PtrUInt(IntPtr self, IntPtr ptr, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutSize(IntPtr self, out Size value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetUInt(IntPtr self, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetByte(IntPtr self, byte value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetGuid(IntPtr self, Guid value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetRect(IntPtr self, Rect value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutInt(IntPtr self, out int value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutByte(IntPtr self, out byte value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TwoPtrsOut(IntPtr self, IntPtr a, IntPtr b, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QueryInterface(IntPtr self, ref Guid iid, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint Release(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SeekStream(IntPtr self, long move, uint origin, out ulong position);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ReadStream(IntPtr self, IntPtr bytes, uint count, out uint read);

        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int RoInitialize(uint mode);
        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern void RoUninitialize();
        [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int WindowsCreateString(string value, uint length, out IntPtr result);
        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr result);
        [DllImport("combase.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int RoActivateInstance(IntPtr className, out IntPtr result);
        [DllImport("ole32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr result);
        [DllImport("shlwapi.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr SHCreateMemStream([In] byte[] data, uint length);
        [DllImport("shcore.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int CreateRandomAccessStreamOverStream(IntPtr stream, uint options, ref Guid iid, out IntPtr result);
        [DllImport("shcore.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int CreateStreamOverRandomAccessStream(IntPtr stream, ref Guid iid, out IntPtr result);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint GetDpiForSystem();
    }
}
#endif
