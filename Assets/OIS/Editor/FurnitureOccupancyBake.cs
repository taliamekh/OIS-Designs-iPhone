#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEngine;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview.Editor
{
public static class FurnitureOccupancyBake
{
    // Invoke only in the integration owner's isolated batch Editor. No scenes/saves/settings are opened.
    public static void Bake()
    {
        try
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Occupancy baking requires a separate batch Editor.");
            var command = Environment.GetCommandLineArgs();
            string Option(string key,string fallback = null) => command.FirstOrDefault(arg => arg.StartsWith(key + "=",StringComparison.Ordinal))?.Substring(key.Length + 1) ?? fallback;
            string index = Option("--ois-occupancy-index"),payload = Option("--ois-occupancy-payload");
            if (index == null || payload == null) throw new ArgumentException("Pass --ois-occupancy-index=PATH and --ois-occupancy-payload=PATH.");
            string resource = Option("--ois-occupancy-output",Path.Combine(Application.dataPath,"Resources/OisFurnitureOccupancy.bytes"));
            string report = Option("--ois-occupancy-report",Path.GetFullPath("Logs/geometry-profiles/generation-report.json"));
            string diagnostics = Option("--ois-occupancy-diagnostics",Path.GetFullPath("Logs/geometry-profiles/unity-desktop-diagnostic.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report)));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(diagnostics)));
            var arguments = new List<string> { index,payload,resource,
                "--decor=" + Option("--ois-occupancy-decor-index",Path.Combine(Application.dataPath,"Resources/OisDecorCatalogue.json")),
                "--decor-payload=" + Option("--ois-occupancy-decor-payload",Path.Combine(Application.dataPath,"StreamingAssets/OisDecor")),
                "--supports=" + Path.Combine(Application.dataPath,"Resources/OisShelfSupports.json"),"--report=" + report };
            string cache = Option("--ois-occupancy-cache");
            if (cache != null) arguments.Add("--cache-dir=" + cache);
            Run(arguments.ToArray());
            if (Path.GetFullPath(resource).StartsWith(Path.GetFullPath(Application.dataPath) + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) &&
                !File.Exists(resource + ".meta")) File.WriteAllText(resource + ".meta",
                    "fileFormatVersion: 2\nguid: 3dc1c7cfec124693adab93d6fbdb82fb\nTextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            FurnitureOccupancyBakeDiagnostics.Run(resource,diagnostics);
            UnityEngine.Debug.Log("Baked exact occupancy profiles: " + resource);
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            UnityEngine.Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }
    static string Digest(byte[] bytes)
    {
        using var algorithm = SHA256.Create();
        return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }

    static void Run(string[] args)
    {
        var catalogue = JsonConvert.DeserializeObject<CatalogueIndex>(File.ReadAllText(args[0]));
        var inputs = catalogue.Entries.Concat(catalogue.ArchivedEntries ?? Array.Empty<CatalogueEntry>())
            .Select(entry => (entry, root: args[1])).ToList();
        string Option(string key) => args.FirstOrDefault(arg => arg.StartsWith(key + "=", StringComparison.Ordinal))?.Substring(key.Length + 1);
        string filter = Option("--filter"), decor = Option("--decor"), cache = Option("--cache-dir");
        if (decor != null)
        {
            var index = JsonConvert.DeserializeObject<CatalogueIndex>(File.ReadAllText(decor));
            inputs.AddRange(index.Entries.Concat(index.ArchivedEntries ?? Array.Empty<CatalogueEntry>()).Select(entry => (entry, root: Option("--decor-payload"))));
        }
        string extras = Option("--supports");
        if (extras != null)
        {
            var index = JsonConvert.DeserializeObject<CatalogueIndex>(File.ReadAllText(extras));
            foreach (var extra in index.Entries)
            foreach (var input in inputs.Where(input => input.entry.Revision == extra.Revision)) input.entry.SupportSurfaces = extra.SupportSurfaces;
        }
        if (cache != null) Directory.CreateDirectory(cache);
        var profiles = new JArray(); var statistics = new JArray();
        var all = Stopwatch.StartNew();
        foreach (var (entry, root) in inputs.GroupBy(pair => pair.entry.Revision).Select(group => group.First()))
        {
            if (filter != null && !entry.Id.Contains(filter, StringComparison.Ordinal)) continue;
            var clock = Stopwatch.StartNew();
            var bytes = File.ReadAllBytes(Path.Combine(root, entry.File + ".model"));
            string digest = Digest(bytes);
            if (digest != entry.Sha256 || bytes.Length != entry.ModelBytes) throw new InvalidDataException("Payload identity mismatch: " + entry.Revision);
            string cachePath = cache == null ? null : Path.Combine(cache,entry.File + "-" + digest + ".json");
            if (cachePath != null && File.Exists(cachePath))
            {
                var cached = JObject.Parse(File.ReadAllText(cachePath));
                if ((string)cached["algorithmVersion"] != "clipped10mm-v3") throw new InvalidDataException("Stale profile cache.");
                if (args.Contains("--refresh-supports"))
                {
                    var patches = Supports(entry,ReadGlb(bytes));
                    cached["profile"]["supports"] = new JArray(patches.Select(row => new JArray(row)));
                    cached["statistics"]["supports"] = patches.Count;
                    File.WriteAllText(cachePath,cached.ToString(Formatting.None));
                }
                profiles.Add(cached["profile"]); statistics.Add(cached["statistics"]);
                Console.WriteLine(cached["statistics"].ToString(Formatting.None));
                continue;
            }
            var meshes = ReadGlb(bytes);
            var geometry = OccupancyMeshBuilder.Build(entry.Revision, digest, meshes);
            var supports = Supports(entry, meshes);
            profiles.Add(new JObject { ["revision"] = geometry.Revision, ["payloadSha256"] = geometry.PayloadSha256,
                ["horizontalTolerance"] = geometry.HorizontalTolerance,
                ["verticalTolerance"] = geometry.VerticalTolerance,
                ["regions"] = new JArray(geometry.Regions.Select(region => new JArray(region.MinX, region.MaxX, region.MinZ,
                    region.MaxZ, region.Bottom, region.Top))), ["supports"] = new JArray(supports.Select(row => new JArray(row))) });
            var stat = new JObject { ["id"] = entry.Id, ["revision"] = entry.Revision, ["regions"] = geometry.Regions.Count,
                ["supports"] = supports.Count, ["triangles"] = meshes.Sum(mesh => mesh.Triangles.Count / 3), ["milliseconds"] = clock.ElapsedMilliseconds };
            statistics.Add(stat);
            if (cachePath != null) File.WriteAllText(cachePath,new JObject { ["algorithmVersion"] = "clipped10mm-v3",
                ["profile"] = profiles[profiles.Count - 1].DeepClone(),["statistics"] = stat.DeepClone() }.ToString(Formatting.None));
            Console.WriteLine(stat.ToString(Formatting.None));
        }
        var output = new JObject { ["format"] = 1, ["coordinates"] = "Unity authored model metres; Y up; glTF X mirrored with winding reversed",
            ["algorithm"] = "OccupancyMeshBuilder: clipped 10mm horizontal columns, exact vertical spans, oriented interior union, identical-span rectangle merging",
            ["profiles"] = profiles };
        var data = Encoding.UTF8.GetBytes(output.ToString(Formatting.None));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
        string temporary = args[2] + ".baking";
        using (var file = File.Create(temporary))
        using (var gzip = new GZipStream(file, System.IO.Compression.CompressionLevel.Optimal))
        using (var writer = new BinaryWriter(gzip,Encoding.UTF8,true))
        {
            writer.Write(Encoding.ASCII.GetBytes(FurnitureOccupancyProfiles.BinaryHeader)); writer.Write(profiles.Count);
            foreach (var profile in profiles)
            {
                writer.Write((string)profile["revision"]); writer.Write((string)profile["payloadSha256"]);
                writer.Write((double)profile["horizontalTolerance"]); writer.Write((double)profile["verticalTolerance"]);
                writer.Write(profile["regions"].Count());
                foreach (var region in profile["regions"]) foreach (double value in region.Values<double>()) writer.Write(value);
                writer.Write(profile["supports"].Count());
                foreach (var patch in profile["supports"]) foreach (double value in patch.Values<double>()) writer.Write(value);
            }
        }
        File.Copy(temporary,args[2],true);
        File.Delete(temporary);
        var report = new JObject { ["profiles"] = profiles.Count, ["regionCount"] = statistics.Sum(stat => (int)stat["regions"]),
            ["maximumRegions"] = statistics.Max(stat => (int)stat["regions"]), ["jsonBytes"] = data.Length,
            ["gzipBytes"] = new FileInfo(args[2]).Length, ["resourceSha256"] = Digest(File.ReadAllBytes(args[2])),
            ["builderSha256"] = Digest(File.ReadAllBytes(Path.Combine(Application.dataPath,"OIS/Domain/OccupancyMeshBuilder.cs"))), ["elapsedMilliseconds"] = all.ElapsedMilliseconds, ["models"] = statistics };
        File.WriteAllText(Option("--report") ?? args[2] + ".report.json", report.ToString(Formatting.Indented) + "\n");
        Console.WriteLine(report.ToString(Formatting.None).Substring(0, Math.Min(240, report.ToString(Formatting.None).Length)));
    }

    public static OccupancyMesh[] ReadGlb(byte[] bytes)
    {
        if (BitConverter.ToUInt32(bytes, 0) != 0x46546c67 || BitConverter.ToInt32(bytes, 4) != 2 || BitConverter.ToInt32(bytes, 8) != bytes.Length)
            throw new InvalidDataException("Expected a complete GLB2 payload.");
        int jsonLength = BitConverter.ToInt32(bytes, 12);
        var document = JObject.Parse(Encoding.UTF8.GetString(bytes, 20, jsonLength));
        int binary = 28 + jsonLength;
        var result = new List<OccupancyMesh>();
        double[][] Accessor(int index)
        {
            var accessor = document["accessors"][index]; var view = document["bufferViews"][(int)accessor["bufferView"]];
            if (accessor["sparse"] != null) throw new NotSupportedException("Sparse accessor.");
            int component = (int)accessor["componentType"], components = (string)accessor["type"] == "VEC3" ? 3 : 1;
            int size = component is 5126 or 5125 ? 4 : component == 5123 ? 2 : 1;
            int stride = (int?)view["byteStride"] ?? size * components;
            int offset = binary + ((int?)view["byteOffset"] ?? 0) + ((int?)accessor["byteOffset"] ?? 0);
            var rows = new double[(int)accessor["count"]][];
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i] = new double[components];
                for (int c = 0; c < components; c++) rows[i][c] = component switch {
                    5126 => BitConverter.ToSingle(bytes, offset + i * stride + c * size),
                    5125 => BitConverter.ToUInt32(bytes, offset + i * stride + c * size),
                    5123 => BitConverter.ToUInt16(bytes, offset + i * stride + c * size),
                    5121 => bytes[offset + i * stride + c], _ => throw new NotSupportedException("Accessor component.") };
            }
            return rows;
        }
        void Visit(int nodeIndex, Matrix4x4 parent)
        {
            var node = document["nodes"][nodeIndex];
            float[] Values(string key, float[] fallback) => node[key]?.Values<float>().ToArray() ?? fallback;
            Matrix4x4 local;
            if (node["matrix"] is JArray matrix)
            {
                var m = matrix.Values<float>().ToArray();
                local = new Matrix4x4();
                for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++) local[row,column] = m[column * 4 + row];
            }
            else
            {
                var scale = Values("scale", new[] { 1f, 1f, 1f }); var rotation = Values("rotation", new[] { 0f, 0f, 0f, 1f });
                var translation = Values("translation", new[] { 0f, 0f, 0f });
                local = Matrix4x4.TRS(new Vector3(translation[0],translation[1],translation[2]),
                    new Quaternion(rotation[0],rotation[1],rotation[2],rotation[3]),new Vector3(scale[0],scale[1],scale[2]));
            }
            var transform = parent * local;
            if (node["mesh"] != null)
            foreach (var primitive in document["meshes"][(int)node["mesh"]]["primitives"])
            {
                if (((int?)primitive["mode"] ?? 4) != 4) throw new NotSupportedException("Nontriangle furniture.");
                var points = Accessor((int)primitive["attributes"]["POSITION"]).Select(row => {
                    var p = transform.MultiplyPoint3x4(new Vector3((float)row[0], (float)row[1], (float)row[2]));
                    return new GeometryPoint3(-p.x, p.y, p.z); }).ToArray();
                var indices = primitive["indices"] == null ? Enumerable.Range(0,points.Length).ToArray() :
                    Accessor((int)primitive["indices"]).Select(row => (int)row[0]).ToArray();
                for (int i = 0; i < indices.Length; i += 3) (indices[i + 1],indices[i + 2]) = (indices[i + 2],indices[i + 1]);
                result.Add(new OccupancyMesh(points,indices));
            }
            foreach (var child in node["children"]?.Values<int>() ?? Enumerable.Empty<int>()) Visit(child, transform);
        }
        int scene = (int?)document["scene"] ?? 0;
        foreach (var node in document["scenes"][scene]["nodes"].Values<int>()) Visit(node, Matrix4x4.identity);
        return result.ToArray();
    }

    static List<double[]> Supports(CatalogueEntry entry, OccupancyMesh[] meshes)
    {
        if (entry.SupportSurfaces?.Length > 0) return entry.SupportSurfaces.Select(p => new[] { p.MinX,p.MaxX,p.MinZ,p.MaxZ,p.Height }).ToList();
        var output = new List<double[]>();
        if (!Regex.IsMatch(entry.Name, "shelf|shelves|bookcase|table|desk|cabinet|nightstand|workstation|sideboard|credenza|console|dresser|island", RegexOptions.IgnoreCase)) return output;
        var planes = new Dictionary<double,List<GeometryPoint3[]>>();
        foreach (var mesh in meshes)
        for (int i = 0; i < mesh.Triangles.Count; i += 3)
        {
            var p = new[] { mesh.Vertices[mesh.Triangles[i]], mesh.Vertices[mesh.Triangles[i + 1]], mesh.Vertices[mesh.Triangles[i + 2]] };
            var ab = p[1] - p[0]; var ac = p[2] - p[0];
            double nx = ab.Y * ac.Z - ab.Z * ac.Y, ny = ab.Z * ac.X - ab.X * ac.Z, nz = ab.X * ac.Y - ab.Y * ac.X;
            if (ny <= 1e-9 || (nx * nx + nz * nz) / (ny * ny) > 1e-8 || p[0].Y <= .0005) continue;
            double key = Math.Round(p.Average(v => v.Y), 5);
            if (!planes.TryGetValue(key, out var list)) planes.Add(key,list = new List<GeometryPoint3[]>());
            list.Add(p);
        }
        foreach (var pair in planes.OrderBy(pair => pair.Key))
        {
            var all = pair.Value.SelectMany(p => p).ToArray();
            double minX = all.Min(p => p.X), maxX = all.Max(p => p.X), minZ = all.Min(p => p.Z), maxZ = all.Max(p => p.Z);
            const double step = .01;
            int width = (int)Math.Floor((maxX - minX) / step), depth = (int)Math.Floor((maxZ - minZ) / step);
            if (width < 5 || depth < 5) continue;
            bool Inside(double x, double z)
            {
                var q = new PlanPoint(x,z);
                return pair.Value.Any(p => {
                    double area = PlanPoint.Cross(p[1].Plan - p[0].Plan,p[2].Plan - p[0].Plan);
                    double u = PlanPoint.Cross(p[1].Plan - q,p[2].Plan - q) / area;
                    double v = PlanPoint.Cross(p[2].Plan - q,p[0].Plan - q) / area;
                    return u >= -1e-8 && v >= -1e-8 && u + v <= 1 + 1e-8; });
            }
            var mask = new bool[width,depth];
            for (int z = 0; z < depth; z++)
            for (int x = 0; x < width; x++) mask[x,z] = Inside(minX + x * step,minZ + z * step) && Inside(minX + (x + 1) * step,minZ + z * step) &&
                Inside(minX + x * step,minZ + (z + 1) * step) && Inside(minX + (x + 1) * step,minZ + (z + 1) * step);
            // Largest covered rectangle per real horizontal plane: a conservative support patch,
            // never the bounds of disconnected boards or a curved outline's empty corners.
            int areaBest = 0, bestX = 0,bestZ = 0,bestW = 0,bestD = 0; var heights = new int[width];
            for (int z = 0; z < depth; z++)
            {
                for (int x = 0; x < width; x++) heights[x] = mask[x,z] ? heights[x] + 1 : 0;
                var stack = new Stack<int>();
                for (int x = 0; x <= width; x++)
                {
                    int current = x == width ? 0 : heights[x];
                    while (stack.Count > 0 && heights[stack.Peek()] > current)
                    {
                        int h = heights[stack.Pop()], left = stack.Count == 0 ? 0 : stack.Peek() + 1;
                        int w = x - left, area = w * h;
                        if (w >= 5 && h >= 5 && area > areaBest) (areaBest,bestX,bestZ,bestW,bestD) = (area,left,z - h + 1,w,h);
                    }
                    if (x < width) stack.Push(x);
                }
            }
            if (areaBest * step * step >= .005) output.Add(new[] { minX + bestX * step + .001, minX + (bestX + bestW) * step - .001,
                minZ + bestZ * step + .001, minZ + (bestZ + bestD) * step - .001, all.Average(p => p.Y) });
        }
        // Preserve the historical index-zero tabletop for categories that previously had one.
        if (entry.Category is "tables" or "desks" or "cabinets") output = output.OrderByDescending(p => p[4]).ToList();
        return output;
    }
}

}
#endif
