using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    internal static class TrimPhotoFiles
    {
        const int MaxBytes = 8 * 1024 * 1024;
        internal const int MaxDimension = 8192, MaxPixels = 16 * 1024 * 1024;

        internal static string Pick()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var picker = new OpenFile
            {
                title = "Choose a trim reference photo",
                filter = "Pictures (*.jpg;*.jpeg;*.png)\0*.jpg;*.jpeg;*.png\0\0",

                maxFile = 32768,
                flags = 0x00000800 | 0x00001000 | 0x00000008
            };
            picker.size = Marshal.SizeOf<OpenFile>();
            picker.file = Marshal.AllocHGlobal(picker.maxFile * sizeof(char));
            try
            {
                Marshal.WriteInt16(picker.file, 0);
                if (Choose(picker)) return Marshal.PtrToStringUni(picker.file);
            }
            finally { Marshal.FreeHGlobal(picker.file); }
#endif
            return null;
        }

        internal static (Texture2D image, string sha) Read(string path)
        {
            byte[] bytes = ReadBounded(path);
            var size = Dimensions(bytes);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(bytes, markNonReadable: true) || texture.width != size.width || texture.height != size.height)
                    throw new IOException("The photo could not be opened.");
                return (texture, Hash(bytes));
            }
            catch (Exception error)
            {
                UnityEngine.Object.Destroy(texture);
                if (error is UnityException or ArgumentException) throw new IOException("The photo could not be opened.", error);
                throw;
            }
        }

        // Bound decoded memory before LoadImage allocates a GPU/CPU texture. A small
        // compressed PNG can otherwise expand into hundreds of megabytes.
        internal static (int width, int height) Dimensions(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 24) throw new IOException("The photo header is incomplete.");
            if (bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71 &&
                bytes[4] == 13 && bytes[5] == 10 && bytes[6] == 26 && bytes[7] == 10)
            {
                if (Read32(8) != 13 || bytes[12] != 'I' || bytes[13] != 'H' || bytes[14] != 'D' || bytes[15] != 'R')
                    throw new IOException("The PNG header is invalid.");
                return Check(Read32(16), Read32(20));
            }
            if (bytes[0] != 255 || bytes[1] != 216) throw new IOException("Choose a JPEG or PNG photo.");
            int offset = 2;
            while (offset < bytes.Length)
            {
                if (bytes[offset++] != 255) break;
                while (offset < bytes.Length && bytes[offset] == 255) offset++;
                if (offset >= bytes.Length) break;
                int marker = bytes[offset++];
                if (marker is 0 or 0xDA or 0xD9) break;
                if (marker == 0x01 || marker is >= 0xD0 and <= 0xD8) continue;
                if (offset + 2 > bytes.Length) break;
                int length = Read16(offset);
                if (length < 2 || length > bytes.Length - offset) break;
                if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
                {
                    if (length < 8 || bytes[offset + 2] != 8) break;
                    return Check((uint)Read16(offset + 5), (uint)Read16(offset + 3));
                }
                offset += length;
            }
            throw new IOException("The JPEG header is invalid or unsupported.");

            uint Read32(int index) => (uint)bytes[index] << 24 | (uint)bytes[index + 1] << 16 |
                (uint)bytes[index + 2] << 8 | bytes[index + 3];
            int Read16(int index) => bytes[index] << 8 | bytes[index + 1];
            static (int, int) Check(uint width, uint height)
            {
                if (width < 1 || height < 1 || width > MaxDimension || height > MaxDimension ||
                    (ulong)width * height > MaxPixels)
                    throw new IOException("Photo dimensions must be at most 8192 pixels per side and 16 megapixels total.");
                return ((int)width, (int)height);
            }
        }

        internal static void Keep(string source, string directory, string sha)
        {
            Directory.CreateDirectory(directory);
            byte[] bytes = ReadBounded(source);
            if (bytes.Length > MaxBytes || Hash(bytes) != sha) throw new IOException("The photo changed. Choose it again.");
            string target = Path.Combine(directory, sha + ".image");
            if (File.Exists(target) && Hash(ReadBounded(target)) == sha) return;
            string staging = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(staging, bytes);
            try
            {
                if (File.Exists(target)) File.Replace(staging, target, null);
                else File.Move(staging, target);
            }
            finally { if (File.Exists(staging)) File.Delete(staging); }
        }

        internal static Texture2D Reopen(string directory, TrimPhoto reference)
        {
            var (image, sha) = Read(Path.Combine(directory, reference.Sha256 + ".image"));
            if (sha == reference.Sha256) return image;
            UnityEngine.Object.Destroy(image);
            throw new IOException("The saved reference photo did not match its digest.");
        }

        static byte[] ReadBounded(string path)
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is < 24 or > MaxBytes) throw new IOException("Choose a JPEG or PNG under 8 MB.");
            var bytes = new byte[(int)file.Length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = file.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
            return bytes;
        }

        static string Hash(byte[] bytes)
        {
            using var digest = SHA256.Create();
            return BitConverter.ToString(digest.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        sealed class OpenFile
        {
            public int size;
            public IntPtr owner, instance;
            public string filter, customFilter;
            public int maxCustomFilter, filterIndex;
            public IntPtr file;
            public int maxFile;
            public string fileTitle;
            public int maxFileTitle;
            public string initialDir, title;
            public int flags;
            public short fileOffset, fileExtension;
            public string defaultExt;
            public IntPtr hookData, hook, template, reserved;
            public int reservedValue, flagsEx;
        }

        [DllImport("comdlg32.dll", EntryPoint = "GetOpenFileNameW", CharSet = CharSet.Unicode)]
        static extern bool Choose([In, Out] OpenFile data);
#endif
    }
}
