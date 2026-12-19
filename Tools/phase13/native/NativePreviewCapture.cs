using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Ois.RoomPreview;

// Reuse the real Windows provider for a separate subset that needs no manual
// rotation or four-corner correction. Nothing under the fixture root is changed.
internal static class NativePreviewCapture
{
    public static async Task<string> Run(string fixtureManifest, string output)
    {
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Choose an empty directory for native preview outputs.");
        Directory.CreateDirectory(output);
        var sourceRoot = Path.GetDirectoryName(fixtureManifest);
        var manifest = JsonNode.Parse(File.ReadAllText(fixtureManifest)).AsObject();
        JsonArray original = manifest["documents"].AsArray(), processed = new();
        var renderTimes = new List<double>();
        foreach (var document in original)
        {
            string id = document["id"].GetValue<string>();
            if (Path.GetFileName(id) != id) throw new IOException("Capture IDs must be plain filenames.");
            string source = Path.GetFullPath(document["path"].GetValue<string>(), sourceRoot);
            var pages = new JsonArray();
            foreach (var originalPage in document["pages"].AsArray())
            {
                var normalization = originalPage["normalization"];
                string mode = normalization["mode"].GetValue<string>();
                if (mode != "identity" && !(mode == "pdfCropRotation" &&
                    normalization["pdfRotationDegrees"].GetValue<int>() == 0)) continue;
                var page = originalPage.DeepClone().AsObject();
                int index = page["index"].GetValue<int>();
                string name = $"{id}-{index}";
                string png = Path.Combine(output, name + ".png");
                var kind = PlanImportLimits.ReadKind(source);
                var timer = Stopwatch.StartNew();
                await WindowsPlanImport.RenderAsync(source, kind, index, PlanImportLimits.MaxSide, png, default);
                double renderMs = timer.Elapsed.TotalMilliseconds;
                renderTimes.Add(renderMs);
                using var preview = new Bitmap(png);
                double sx = (double)preview.Width / originalPage["width"].GetValue<int>();
                double sy = (double)preview.Height / originalPage["height"].GetValue<int>();
                if (Math.Abs(sx - sy) > .005 * Math.Max(sx, sy))
                    throw new IOException($"The native preview for {name} does not match the calibrated paper aspect.");
                string pgm = name + ".pgm";
                WritePgm(preview, Path.Combine(output, pgm));
                page["width"] = preview.Width;
                page["height"] = preview.Height;
                page["normalizedImage"] = pgm;
                page.Remove("vectorStrokes");
                if (page["calibration"] is JsonObject calibration)
                {
                    ScalePoint(page["metricOrigin"], sx, sy);
                    foreach (var span in calibration)
                    {
                        ScalePoint(span.Value["start"], sx, sy);
                        ScalePoint(span.Value["end"], sx, sy);
                    }
                }
                pages.Add(page);
                Console.WriteLine($"Windows render {id}/{index + 1}: {preview.Width}×{preview.Height}, " +
                    $"scale factors x {sx:F6}, y {sy:F6}, {renderMs:F1} ms");
            }
            if (pages.Count == 0) continue;
            var copy = document.DeepClone().AsObject();
            copy["group"] = document["format"].GetValue<string>() != "pdf" ? "Windows native PNG/JPEG" :
                document["group"].GetValue<string>() == "vector" ? "Windows native vector PDF" : "Windows native scanned PDF";
            copy["path"] = source;
            copy["pages"] = pages;
            processed.Add(copy);
        }
        if (renderTimes.Count == 0) throw new IOException("No directly comparable native previews were found.");
        renderTimes.Sort();
        Console.WriteLine($"Windows native decode + preview PNG write: {renderTimes.Count} pages, p95 " +
            $"{renderTimes[(int)Math.Ceiling(.95 * renderTimes.Count) - 1]:F1} ms");
        manifest["documents"] = processed;
        string captureManifest = Path.Combine(output, "manifest.json");
        File.WriteAllText(captureManifest, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Native preview scoring input: {captureManifest}");
        return captureManifest;
    }

    static void ScalePoint(JsonNode point, double x, double y)
    {
        point[0] = point[0].GetValue<double>() * x;
        point[1] = point[1].GetValue<double>() * y;
    }

    static void WritePgm(Bitmap preview, string path)
    {
        using var output = File.Create(path);
        var header = Encoding.ASCII.GetBytes($"P5\n{preview.Width} {preview.Height}\n255\n");
        output.Write(header, 0, header.Length);
        var data = preview.LockBits(new Rectangle(0, 0, preview.Width, preview.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bgra = new byte[preview.Width * 4];
            var luminance = new byte[preview.Width];
            for (int y = 0; y < preview.Height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bgra, 0, bgra.Length);
                for (int x = 0; x < preview.Width; x++)
                {
                    int i = x * 4;
                    luminance[x] = (byte)((bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8);
                }
                output.Write(luminance, 0, luminance.Length);
            }
        }
        finally { preview.UnlockBits(data); }
    }
}

namespace Ois.RoomPreview
{
    // PlanInput.cs also exposes a snapshot of the Unity review session. The
    // provider methods under test use the file path and preview bounds directly.
    internal sealed class PlanImportPage
    {
        public string Id, DocumentId, DisplayName, PageLabel, SourcePath, RasterPath, ProposedName, Name;
        public int PageIndex, Width, Height, ProposedOrder, SourceWidth, SourceHeight, Turns;
        public PlanFileKind Kind;
        public PlanPixelTransform Transform;
        public double Aspect;
        public PlanReviewFlags Flags;
        public PlanPixel[] Quad;
    }
}
