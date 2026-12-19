using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.Rooms;
using Ois.Rooms.Scanning;

namespace Ois.RoomPreview.Scanning
{
    public static class ScanProjectArchive
    {
        static readonly UTF8Encoding Utf8 = new(false, true);

        public static void Create(RoomSaveStore target, string captureJson, ScanImportResult imported)
        {
            string destination = Path.GetFullPath(Path.GetDirectoryName(target.ReferenceDirectory));
            if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Choose a new scan project slot.");
            string parent = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(parent);
            string staging = Path.Combine(parent, ".scan-pending-" + Guid.NewGuid().ToString("N"));
            try
            {
                string source = Path.Combine(staging, "references", "scanning");
                Directory.CreateDirectory(source);
                var capture = Utf8.GetBytes(captureJson);
                var provenance = Utf8.GetBytes(imported.ProvenanceJson);
                File.WriteAllBytes(Path.Combine(source, "capture.json"), capture);
                File.WriteAllBytes(Path.Combine(source, "provenance.json"), provenance);
                var manifest = new JObject
                {
                    ["version"] = 1,
                    ["captureSha256"] = Hash(capture),
                    ["provenanceSha256"] = Hash(provenance),
                    ["containsCameraImages"] = false
                };
                File.WriteAllText(Path.Combine(source, "manifest.json"), manifest.ToString(Formatting.Indented), Utf8);
                Directory.Move(staging, destination);
            }
            finally
            {
                // The only recursive cleanup target is this freshly allocated child of the known project parent.
                if (Path.GetDirectoryName(Path.GetFullPath(staging)) == parent &&
                    Path.GetFileName(staging).StartsWith(".scan-pending-", StringComparison.Ordinal) && Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
        }

        public static string ReadVerified(RoomSaveStore target)
        {
            string source = Path.Combine(target.ReferenceDirectory, "scanning");
            var manifestFile = new FileInfo(Path.Combine(source, "manifest.json"));
            var captureFile = new FileInfo(Path.Combine(source, "capture.json"));
            var provenanceFile = new FileInfo(Path.Combine(source, "provenance.json"));
            if (!manifestFile.Exists || !captureFile.Exists || !provenanceFile.Exists || manifestFile.Length > 4096 ||
                captureFile.Length > ScanStreamProtocol.MaxResultBytes || provenanceFile.Length > 4 * ScanStreamProtocol.MaxResultBytes)
                throw new InvalidDataException("Scan source archive is missing or exceeds its limits.");
            var manifest = JObject.Parse(File.ReadAllText(manifestFile.FullName, Utf8));
            byte[] capture = File.ReadAllBytes(captureFile.FullName), provenance = File.ReadAllBytes(provenanceFile.FullName);
            if ((int?)manifest["version"] != 1 || (string)manifest["captureSha256"] != Hash(capture) ||
                (string)manifest["provenanceSha256"] != Hash(provenance))
                throw new InvalidDataException("Scan source archive changed. The room save remains separate.");
            return Utf8.GetString(capture);
        }

        static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}
