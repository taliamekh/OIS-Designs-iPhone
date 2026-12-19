#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using static Ois.RoomPreview.WindowsPlanNative;

namespace Ois.RoomPreview
{
    internal static class WindowsPlanImage
    {
        static readonly Guid WicFactoryClass = new Guid("317d06e8-5f24-433d-bdf7-79ce68d8abc2");
        static readonly Guid WicFactory = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
        static readonly Guid PngDecoder = new Guid("e018945b-aa86-4008-9bd4-6777a1e40c11");
        static readonly Guid JpegDecoder = new Guid("9456a480-e88b-43ea-9e73-0b2d9b71b1ca");
        static readonly Guid BitmapDecoder = new Guid("9edde9e7-8dee-47ea-99df-e6faf2ed44bf");
        static readonly Guid BitmapEncoder = new Guid("00000103-a8f2-4877-ba0a-fd2b6645fb94");
        static readonly Guid Bgra32 = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc90f");

        internal static int Inspect(string localPath, PlanFileKind kind, CancellationToken cancellation)
        {
            try
            {
                using var objects = new NativeRefs();
                Open(objects, localPath, kind, cancellation, out _);
                return 1;
            }
            catch (NativeFailure error) { throw InvalidImage(error); }
        }

        internal static void Render(string localPath, PlanFileKind kind, int maxSide, string outputPng,
            CancellationToken cancellation)
        {
            try
            {
                using var objects = new NativeRefs();
                IntPtr frame = Open(objects, localPath, kind, cancellation, out Header source);
                IntPtr factory = ComCreate(objects, WicFactoryClass, WicFactory);
                Check(Slot<OutPtr>(factory, 10)(factory, out IntPtr rawConverter)); // CreateFormatConverter
                IntPtr converter = objects.Own(rawConverter);
                Guid pixelFormat = Bgra32;
                Check(Slot<ConvertPixels>(converter, 8)(converter, frame, ref pixelFormat, 0, IntPtr.Zero, 0, 0));
                IntPtr raster = converter;
                var (width, height) = Fit(source.Width, source.Height, maxSide, false);
                if (width != source.Width || height != source.Height)
                {
                    Check(Slot<OutPtr>(factory, 11)(factory, out IntPtr rawScaler)); // CreateBitmapScaler
                    IntPtr scaler = objects.Own(rawScaler);
                    Check(Slot<Scale>(scaler, 8)(scaler, raster, width, height, 3)); // Fant interpolation
                    raster = scaler;
                }

                // EXIF transforms are explicit separate operations for mirrored quarter turns.
                var (flip, rotate) = source.Orientation switch
                {
                    2 => (8u, 0u), // flip horizontal
                    3 => (0u, 2u), // rotate clockwise 180
                    4 => (16u, 0u), // flip vertical
                    5 => (8u, 3u), // transpose
                    6 => (0u, 1u), // rotate clockwise 90
                    7 => (8u, 1u), // transverse
                    8 => (0u, 3u), // rotate clockwise 270
                    _ => (0u, 0u)
                };
                if (flip != 0 || rotate != 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    // A quarter turn requests source columns. Cache the scaled pixels to
                    // keep the rotator from re-decoding JPEG scanlines for successive columns.
                    Check(Slot<PtrUIntOut>(factory, 18)(factory, raster, 2, out IntPtr cached)); // WICBitmapCacheOnLoad
                    raster = objects.Own(cached);
                }
                if (flip != 0) raster = Transform(objects, factory, raster, flip);
                if (rotate != 0) raster = Transform(objects, factory, raster, rotate);
                if (rotate == 1 || rotate == 3) (width, height) = (height, width);
                cancellation.ThrowIfCancellationRequested();
                IntPtr output = EncodePng(objects, raster, width, height);
                WritePreview(output, outputPng, width, height, cancellation);
            }
            catch (NativeFailure error) { throw InvalidImage(error); }
        }

        static IntPtr Open(NativeRefs objects, string localPath, PlanFileKind kind, CancellationToken cancellation,
            out Header header)
        {
            byte[] bytes = ReadSource(localPath, cancellation);
            header = ReadHeader(bytes, kind);
            if (header.Width == 0 || header.Height == 0 || (ulong)header.Width * header.Height > PlanImportLimits.MaxSourcePixels)
                throw new IOException("Choose a drawing with at most 24 megapixels.");
            cancellation.ThrowIfCancellationRequested();
            IntPtr stream = MemoryStream(objects, bytes);
            // Activate only the built-in decoder matching the sniffed and independently checked format.
            IntPtr decoder = ComCreate(objects, kind == PlanFileKind.Png ? PngDecoder : JpegDecoder, BitmapDecoder);
            Check(Slot<PtrUInt>(decoder, 4)(decoder, stream, 0)); // MetadataCacheOnDemand
            Check(Slot<IndexOutPtr>(decoder, 13)(decoder, 0, out IntPtr rawFrame)); // GetFrame
            IntPtr frame = objects.Own(rawFrame);
            Check(Slot<GetWicSize>(frame, 3)(frame, out uint width, out uint height));
            if (width != header.Width || height != header.Height) throw InvalidImage();
            return frame;
        }

        static IntPtr Transform(NativeRefs objects, IntPtr factory, IntPtr source, uint transform)
        {
            Check(Slot<OutPtr>(factory, 13)(factory, out IntPtr rawRotator)); // CreateBitmapFlipRotator
            IntPtr rotator = objects.Own(rawRotator);
            Check(Slot<PtrUInt>(rotator, 8)(rotator, source, transform));
            return rotator;
        }

        static IntPtr EncodePng(NativeRefs objects, IntPtr raster, uint width, uint height)
        {
            IntPtr output = MemoryStream(objects, null);
            IntPtr encoder = ComCreate(objects, PngEncoder, BitmapEncoder);
            Check(Slot<PtrUInt>(encoder, 3)(encoder, output, 2)); // WICBitmapEncoderNoCache
            Check(Slot<NewWicFrame>(encoder, 10)(encoder, out IntPtr rawFrame, out IntPtr rawOptions));
            IntPtr frame = objects.Own(rawFrame);
            if (rawOptions != IntPtr.Zero) objects.Own(rawOptions);
            Check(Slot<TwoPtrs>(frame, 3)(frame, rawOptions)); // Initialize (optional property bag)
            Check(Slot<SetWicSize>(frame, 4)(frame, width, height));
            Guid format = Bgra32;
            Check(Slot<RefGuid>(frame, 6)(frame, ref format));
            if (format != Bgra32) throw InvalidImage();
            Check(Slot<ThreePtrs>(frame, 11)(frame, raster, IntPtr.Zero)); // WriteSource (full rectangle)
            Check(Slot<Invoke>(frame, 12)(frame));
            Check(Slot<Invoke>(encoder, 11)(encoder));
            return output;
        }

        static IOException InvalidImage(Exception error = null) =>
            new IOException("Windows could not open or render this drawing. Choose a valid JPEG or PNG.", error);

        readonly struct Header
        {
            internal readonly uint Width, Height;
            internal readonly int Orientation;
            internal Header(uint width, uint height, int orientation)
            {
                Width = width;
                Height = height;
                Orientation = orientation;
            }
        }

        static Header ReadHeader(byte[] bytes, PlanFileKind kind)
        {
            if (kind == PlanFileKind.Png && bytes.Length >= 33 && Big32(bytes, 0) == 0x89504e47 &&
                Big32(bytes, 4) == 0x0d0a1a0a && Big32(bytes, 8) == 13 && Big32(bytes, 12) == 0x49484452)
            {
                int orientation = 0;
                for (int i = 33; i <= bytes.Length - 12;)
                {
                    uint length = Big32(bytes, i);
                    uint type = Big32(bytes, i + 4);
                    if (length > bytes.Length - i - 12) throw InvalidImage();
                    if (type == 0x65584966 && orientation == 0) // eXIf TIFF payload
                        orientation = ExifOrientation(bytes, i + 8, (int)length);
                    if (type == 0x49454e44) // IEND
                        return new Header(Big32(bytes, 16), Big32(bytes, 20), orientation);
                    i += 12 + (int)length;
                }
            }
            else if (kind == PlanFileKind.Jpeg && bytes.Length >= 4 && bytes[0] == 255 && bytes[1] == 216)
            {
                uint width = 0, height = 0;
                int orientation = 0, i = 2;
                while (i < bytes.Length)
                {
                    if (bytes[i++] != 255) break;
                    while (i < bytes.Length && bytes[i] == 255) i++;
                    if (i == bytes.Length) break;
                    int marker = bytes[i++];
                    if (marker == 0xda && width != 0 && height != 0) // SOS
                        return new Header(width, height, orientation);
                    if (marker == 0 || marker == 0xd9 || i > bytes.Length - 2) break;
                    if (marker == 1 || (marker >= 0xd0 && marker <= 0xd8)) continue;
                    int length = Big16(bytes, i);
                    if (length < 2 || length > bytes.Length - i) break;
                    if (marker == 0xe1 && orientation == 0 && length >= 8 &&
                        Big32(bytes, i + 2) == 0x45786966 && Big16(bytes, i + 6) == 0) // Exif\0\0
                        orientation = ExifOrientation(bytes, i + 8, length - 8);
                    if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc)
                    {
                        if (length < 8 || bytes[i + 2] != 8 || (width != 0 || height != 0)) break;
                        height = (uint)Big16(bytes, i + 3);
                        width = (uint)Big16(bytes, i + 5);
                    }
                    i += length;
                }
            }
            throw InvalidImage();
        }

        static int Big16(byte[] bytes, int index) => bytes[index] << 8 | bytes[index + 1];

        static int ExifOrientation(byte[] bytes, int start, int size)
        {
            if (size < 8) return 0;
            bool littleEndian = bytes[start] == 'I' && bytes[start + 1] == 'I';
            if ((!littleEndian && (bytes[start] != 'M' || bytes[start + 1] != 'M')) || Read16(start + 2) != 42)
                return 0;
            uint offset = Read32(start + 4);
            if (offset < 8 || offset > size - 2) return 0;
            int first = start + (int)offset + 2;
            int count = Read16(first - 2);
            if (count > (start + size - first) / 12) return 0;
            for (int i = 0; i < count; i++)
            {
                int field = first + i * 12;
                if (Read16(field) != 0x112 || Read16(field + 2) != 3 || Read32(field + 4) != 1) continue;
                int orientation = Read16(field + 8);
                return orientation >= 1 && orientation <= 8 ? orientation : 0;
            }
            return 0;

            int Read16(int i) => littleEndian ? bytes[i] | bytes[i + 1] << 8 : Big16(bytes, i);
            uint Read32(int i) => littleEndian ? bytes[i] | (uint)bytes[i + 1] << 8 |
                (uint)bytes[i + 2] << 16 | (uint)bytes[i + 3] << 24 : Big32(bytes, i);
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TwoPtrs(IntPtr self, IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ThreePtrs(IntPtr self, IntPtr first, IntPtr second);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetWicSize(IntPtr self, out uint width, out uint height);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetWicSize(IntPtr self, uint width, uint height);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Scale(IntPtr self, IntPtr source, uint width, uint height, uint mode);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ConvertPixels(IntPtr self, IntPtr bitmap, ref Guid format,
            uint dither, IntPtr palette, double alphaThreshold, uint paletteType);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PtrUIntOut(IntPtr self, IntPtr bitmap, uint cache, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NewWicFrame(IntPtr self, out IntPtr frame, out IntPtr options);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RefGuid(IntPtr self, ref Guid value);
    }
}
#endif
