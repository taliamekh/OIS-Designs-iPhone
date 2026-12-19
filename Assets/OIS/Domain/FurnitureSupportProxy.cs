using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public sealed class AuthoredSupportPatch
    {
        public double MinX { get; }
        public double MaxX { get; }
        public double MinZ { get; }
        public double MaxZ { get; }
        public double Height { get; }
        public AuthoredSupportPatch(double minX, double maxX, double minZ, double maxZ, double height)
        {
            if (!double.IsFinite(minX + maxX + minZ + maxZ + height) || maxX <= minX || maxZ <= minZ || height <= 0)
                throw new ArgumentException("Invalid support patch.");
            (MinX, MaxX, MinZ, MaxZ, Height) = (minX, maxX, minZ, maxZ, height);
        }
    }

    public static class FurnitureSupportProxy
    {
        static readonly Dictionary<string, IReadOnlyList<AuthoredSupportPatch>> Profiles = new(StringComparer.Ordinal);
        static readonly object Gate = new();
        public static bool TryGet(string revision, out IReadOnlyList<AuthoredSupportPatch> patches)
        {
            lock (Gate) return Profiles.TryGetValue(revision ?? "", out patches);
        }
        public static void Register(string revision, IEnumerable<AuthoredSupportPatch> patches)
        {
            if (string.IsNullOrWhiteSpace(revision)) throw new ArgumentException("An exact revision is required.", nameof(revision));
            var copy = Array.AsReadOnly(patches.ToArray());
            lock (Gate) if (!Profiles.ContainsKey(revision)) Profiles.Add(revision, copy);
        }
        public static void Clear() { lock (Gate) Profiles.Clear(); }
    }

    public static class FurnitureOccupancyProfiles
    {
        public const string BinaryHeader = "OISGEO1\n";
        // Stream decoding avoids allocating a full JSON string and hundreds of thousands of
        // intermediate double[] objects when the shipped catalogue is registered at startup.
        public static int InstallProfiles(Stream stream)
        {
            LegacyFurnitureOccupancyProfiles.Install();
            using var reader = new BinaryReader(stream,Encoding.UTF8,true);
            var prefix = reader.ReadBytes(8);
            if (Encoding.ASCII.GetString(prefix) != BinaryHeader)
            {
                using var text = new StreamReader(stream,Encoding.UTF8,true,4096,true);
                return InstallProfiles(Encoding.UTF8.GetString(prefix) + text.ReadToEnd());
            }
            int count = reader.ReadInt32();
            if (count < 0) throw new InvalidDataException("Invalid occupancy profile count.");
            for (int p = 0; p < count; p++)
            {
                string revision = reader.ReadString(), hash = reader.ReadString();
                double horizontal = reader.ReadDouble(), vertical = reader.ReadDouble();
                int regionCount = reader.ReadInt32();
                if (regionCount <= 0) throw new InvalidDataException("Missing occupied regions.");
                var regions = new OccupancyRegion[regionCount];
                for (int r = 0; r < regions.Length; r++) regions[r] = new OccupancyRegion(reader.ReadDouble(),reader.ReadDouble(),
                    reader.ReadDouble(),reader.ReadDouble(),reader.ReadDouble(),reader.ReadDouble());
                var geometry = new OccupancyGeometry(revision,hash,regions,horizontal,vertical);
                int patchCount = reader.ReadInt32();
                if (patchCount < 0) throw new InvalidDataException("Invalid support patch count.");
                var patches = new AuthoredSupportPatch[patchCount];
                for (int s = 0; s < patches.Length; s++) patches[s] = new AuthoredSupportPatch(reader.ReadDouble(),reader.ReadDouble(),
                    reader.ReadDouble(),reader.ReadDouble(),reader.ReadDouble());
                FurnitureOccupancyGeometry.Register(geometry);
                FurnitureSupportProxy.Register(revision,patches);
            }
            return count;
        }
        // Compact resource format: every region is [minX,maxX,minZ,maxZ,bottom,top];
        // every support patch is [minX,maxX,minZ,maxZ,height], ordered low to high.
        // The resource is generated from verified payload bytes, never from catalogue bounds.
        public static int InstallProfiles(string json)
        {
            LegacyFurnitureOccupancyProfiles.Install();
            var file = JsonConvert.DeserializeObject<ProfileFile>(json) ?? throw new ArgumentException("Missing occupancy profiles.", nameof(json));
            if (file.Format != 1 || file.Profiles == null) throw new ArgumentException("Unsupported occupancy profile format.", nameof(json));
            int count = 0;
            foreach (var profile in file.Profiles)
            {
                if (profile.Regions == null) throw new ArgumentException("Missing occupied regions.", nameof(json));
                var geometry = new OccupancyGeometry(profile.Revision, profile.PayloadSha256, profile.Regions.Select(row =>
                {
                    if (row == null || row.Length != 6) throw new ArgumentException("Invalid occupied region.", nameof(json));
                    return new OccupancyRegion(row[0], row[1], row[2], row[3], row[4], row[5]);
                }), profile.HorizontalTolerance, profile.VerticalTolerance);
                var patches = (profile.Supports ?? Array.Empty<double[]>()).Select(row =>
                {
                    if (row == null || row.Length != 5) throw new ArgumentException("Invalid support patch.", nameof(json));
                    return new AuthoredSupportPatch(row[0], row[1], row[2], row[3], row[4]);
                }).ToArray();
                FurnitureOccupancyGeometry.Register(geometry);
                FurnitureSupportProxy.Register(geometry.Revision, patches);
                count++;
            }
            return count;
        }
        sealed class ProfileFile { public int Format { get; set; } public Profile[] Profiles { get; set; } }
        sealed class Profile
        {
            public string Revision { get; set; }
            public string PayloadSha256 { get; set; }
            public double HorizontalTolerance { get; set; }
            public double VerticalTolerance { get; set; }
            public double[][] Regions { get; set; }
            public double[][] Supports { get; set; }
        }
    }
}
