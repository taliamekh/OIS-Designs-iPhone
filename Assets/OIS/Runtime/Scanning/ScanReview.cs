using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Ois.Rooms.Scanning;

namespace Ois.RoomPreview.Scanning
{
    /// <summary>Transport and native callbacks share the exact parser and canonical importer.</summary>
    public sealed class ScanReviewSession
    {
        public string CaptureJson { get; private set; }
        public ScanImportResult Import { get; private set; }
        public ScanCapture Capture { get; private set; }
        public string Error { get; private set; }
        public bool Complete { get; private set; }
        public long Revision { get; private set; }

        public bool LoadCapture(string json)
        {
            Clear();
            if (!ScanCaptureJson.TryRead(json, out var capture, out var error) ||
                !ScanImporter.TryImport(capture, out var imported, out error))
            { Error = error; return false; }
            CaptureJson = json;
            Capture = capture;
            Import = imported;
            Complete = true;
            return true;
        }

        public void Accept(ScanPacket packet)
        {
            switch (packet.Type)
            {
                case "hello": case "reset": Clear(); break;
                case "result":
                    LoadCapture(packet.Payload.ToString(Formatting.None));
                    // A stream can still reset or fail before end. Keep review pending until complete.
                    Complete = false;
                    break;
                case "end": Complete = Import != null; Revision++; break;
                case "error": Clear(); Error = "Capture ended with an error. Reconnect and retry."; break;
            }
        }

        public bool LoadFile(string path)
        {
            Clear();
            try
            {
                if (string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                {
                    using var file = File.OpenRead(path);
                    if (file.Length > ScanStreamProtocol.MaxResultBytes) throw new InvalidDataException("Capture exceeds its size limit.");
                    using var reader = new StreamReader(file, new UTF8Encoding(false, true), false);
                    return LoadCapture(reader.ReadToEnd());
                }
                foreach (var packet in ScanStreamReceiver.Replay(path)) Accept(packet);
                if (Import == null) throw new InvalidDataException(Error ?? "The replay has no complete reviewed room.");
                return Complete;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException)
            { Clear(); Error = problem.Message; return false; }
        }

        public void Fail(string error) { Clear(); Error = error; }
        public void Clear()
        {
            CaptureJson = null;
            Capture = null;
            Import = null;
            Complete = false;
            Error = null;
            Revision++;
        }
    }
}
