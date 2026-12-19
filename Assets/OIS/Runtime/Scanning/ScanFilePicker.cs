using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Ois.RoomPreview.Scanning
{
    internal static class ScanFilePicker
    {
        internal static string Pick()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorUtility.OpenFilePanel("Open scan capture or replay", "", "");
#elif UNITY_STANDALONE_WIN
            var dialog = new OpenFileName
            {
                structSize = Marshal.SizeOf<OpenFileName>(),
                filter = "Scan capture or replay\0*.json;*.ndjson;*.oisreplay\0\0",
                filterIndex = 1,
                file = new StringBuilder(32768),
                maxFile = 32768,
                title = "Open scan capture or replay",
                flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008 | 0x02000000
            };
            return GetOpenFileName(ref dialog) ? dialog.file.ToString() : null;
#else
            return null;
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFileName
        {
            public int structSize;
            public IntPtr owner, instance;
            [MarshalAs(UnmanagedType.LPWStr)] public string filter;
            public IntPtr customFilter;
            public int maxCustomFilter, filterIndex;
            public StringBuilder file;
            public int maxFile;
            public IntPtr fileTitle;
            public int maxFileTitle;
            [MarshalAs(UnmanagedType.LPWStr)] public string initialDirectory, title;
            public int flags;
            public short fileOffset, fileExtension;
            [MarshalAs(UnmanagedType.LPWStr)] public string defaultExtension;
            public IntPtr customData, hook, templateName, reserved;
            public int reservedSize, flagsEx;
        }
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern bool GetOpenFileName(ref OpenFileName dialog);
#endif
    }
}
