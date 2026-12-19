// Platform smoke harness. Compile with PlanInput.cs and WindowsPlan*.cs using Windows .NET 8.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Ois.RoomPreview;

static class WindowsPlanSmoke
{
    static async Task Main(string[] args)
    {
        string fixtures = Path.GetFullPath(args[0]);
        string output = Path.Combine(Path.GetTempPath(), "OisWindowsPlanSmoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        try
        {
            if (args.Contains("--picker", StringComparer.Ordinal))
            {
                await VerifyPicker(fixtures, output);
                return;
            }
            bool benchmark = args.Contains("--benchmark", StringComparer.Ordinal);
            await ExpectCanceled(WindowsPlanImport.PickAsync(null, new CancellationToken(true)));

            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, "manifest.json")));
            int files = 0, pagesRendered = 0, rejected = 0;
            var samples = new List<(string name, int page, double ms, long increase, long peak)>();
            if (benchmark)
            {
                await WindowsPlanImport.RenderAsync(Path.Combine(fixtures, "fixtures", "01-vector-cottage.pdf"), PlanFileKind.Pdf, 0,
                    PlanImportLimits.MaxSide, Path.Combine(output, "warm-pdf.png"), default);
                await WindowsPlanImport.RenderAsync(Path.Combine(fixtures, "fixtures", "08-duplex-upper-24mp.png"), PlanFileKind.Png, 0,
                    PlanImportLimits.MaxSide, Path.Combine(output, "warm-image.png"), default);
            }
            foreach (var item in manifest.RootElement.GetProperty("cases").EnumerateArray())
            {
                string path = Path.Combine(fixtures, item.GetProperty("path").GetString());
                string name = Path.GetFileName(path);
                if (!File.Exists(path))
                    throw new FileNotFoundException("Generate the complete synthetic fixture pack before running this smoke test.", path);
                var kind = PlanImportLimits.ReadKind(path);
                // The original fixture pack marked a 21-page PDF as over the former
                // limit. Keep exercising those unchanged source bytes under today's
                // cap rather than asserting that a supported document is invalid.
                if (item.GetProperty("expected").GetString() == "reject" &&
                    item.GetProperty("reason").GetString() == "too-many-pages" &&
                    item.TryGetProperty("pdfPageCount", out var legacyPageCount) &&
                    legacyPageCount.GetInt32() <= PlanImportLimits.MaxPages)
                {
                    var accepted = await WindowsPlanImport.InspectAsync(path, kind, default);
                    Need(accepted.PageCount == legacyPageCount.GetInt32(), name + " supported legacy page count");
                    foreach (int page in new[] { 0, accepted.PageCount - 1 }.Distinct())
                    {
                        string png = Path.Combine(output, files + "-legacy-" + page + ".png");
                        await WindowsPlanImport.RenderAsync(path, kind, page, PlanImportLimits.ThumbSide, png, default);
                        using var preview = new Bitmap(png);
                        Need(Math.Max(preview.Width, preview.Height) <= PlanImportLimits.ThumbSide, name + " bounded legacy preview");
                        pagesRendered++;
                    }
                    files++;
                    Console.WriteLine("Accepted formerly over-limit fixture " + name + " (" + accepted.PageCount + " pages)");
                    continue;
                }
                if (item.GetProperty("expected").GetString() == "reject")
                {
                    try { await WindowsPlanImport.InspectAsync(path, kind, default); }
                    catch (IOException error)
                    {
                        string reason = item.GetProperty("reason").GetString();
                        string expected = reason switch
                        {
                            "password-required" => "Password",
                            "file-too-large" => "25 MiB",
                            "too-many-pages" => PlanImportLimits.MaxPages + " pages",
                            "too-many-pixels" => "24 megapixels",
                            _ => "could not open"
                        };
                        Need(error.Message.Contains(expected, StringComparison.OrdinalIgnoreCase), name + ": " + error.Message);
                        Console.WriteLine("Rejected " + name + ": " + error.Message);
                        rejected++;
                        continue;
                    }
                    throw new Exception("Accepted invalid fixture: " + name);
                }

                var pages = item.GetProperty("pages").EnumerateArray().ToArray();
                var doc = await WindowsPlanImport.InspectAsync(path, kind, default);
                Need(doc.PageCount == pages.Length, name + " page count");
                for (int i = 0; i < pages.Length; i++)
                {
                    int side = benchmark || name.StartsWith("03-") || name.StartsWith("04-") ||
                        name.StartsWith("08-") || name.StartsWith("11-") ? PlanImportLimits.MaxSide : PlanImportLimits.ThumbSide;
                    string png = Path.Combine(output, files + "-" + i + ".png");
                    if (benchmark)
                    {
                        var (ms, increase, peak) = await Measure(path, kind, i, side, png);
                        samples.Add((name, i + 1, ms, increase, peak));
                    }
                    else await WindowsPlanImport.RenderAsync(path, kind, i, side, png, default);
                    using var preview = new Bitmap(png);
                    Need(Math.Max(preview.Width, preview.Height) <= side, name + " bounded raster size");
                    if (pages[i].TryGetProperty("sizePx", out var dimensions))
                    {
                        bool angled = pages[i].TryGetProperty("photo", out var photo) &&
                            photo.GetProperty("requiresRectification").GetBoolean();
                        if (angled) dimensions = photo.GetProperty("orientedImageSizePx");
                        var wh = dimensions.EnumerateArray().Select(p => p.GetInt32()).ToArray();
                        double scale = (double)side / wh.Max();
                        if (kind != PlanFileKind.Pdf) scale = Math.Min(1, scale);
                        Need(Math.Abs(preview.Width - Math.Round(wh[0] * scale)) <= 2 &&
                            Math.Abs(preview.Height - Math.Round(wh[1] * scale)) <= 2,
                            name + $" expected size; got {preview.Width}x{preview.Height}");
                        if (side == PlanImportLimits.MaxSide)
                        {
                            var coordinates = angled ? photo : pages[i];
                            string first = angled ? "calibrationInOrientedImage" : "calibration";
                            string second = angled ? "independentInOrientedImage" : "independent";
                            if (coordinates.TryGetProperty(first, out var primary) && primary.ValueKind == JsonValueKind.Object)
                                Need(InkAtMeasurement(preview, primary, wh), name + " calibration location");
                            if (coordinates.TryGetProperty(second, out var independent) && independent.ValueKind == JsonValueKind.Object)
                                Need(InkAtMeasurement(preview, independent, wh), name + " independent location");
                            if (benchmark && IsSpanSample(name))
                            {
                                double calibration = ObservedSpan(preview, primary, wh);
                                double expected = independent.GetProperty("metres").GetDouble();
                                double observed = ObservedSpan(preview, independent, wh) * primary.GetProperty("metres").GetDouble() / calibration;
                                double error = observed - expected;
                                Need(Math.Abs(error) <= Math.Max(.05, expected * .02), name + " independent measurement tolerance");
                                Console.WriteLine($"  {name} {preview.Width} × {preview.Height}, independent span {observed:F4} m " +
                                    $"vs {expected:F4} m, error {error:+0.0000;-0.0000;0.0000} m");
                            }
                        }
                    }
                    pagesRendered++;
                }
                Console.WriteLine("Rendered " + name + " (" + pages.Length + " pages)");
                files++;
            }
            string valid = Path.Combine(fixtures, "fixtures", "01-vector-cottage.pdf");
            string canceled = Path.Combine(output, "canceled.png");
            await ExpectCanceled(WindowsPlanImport.RenderAsync(valid, PlanFileKind.Pdf, 0, 256, canceled, new CancellationToken(true)));
            Need(!File.Exists(canceled), "pre-canceled preview leaves no output");
            Console.WriteLine($"PASS: {files} documents, {pagesRendered} previews, {rejected} rejected documents and pre-cancellation.");
            if (benchmark)
            {
                double[] elapsed = samples.Select(s => s.ms).OrderBy(ms => ms).ToArray();
                double p95 = elapsed[(int)Math.Ceiling(elapsed.Length * 0.95) - 1];
                Console.WriteLine($"Warm render n={elapsed.Length} p95={p95:F1} ms max={elapsed[^1]:F1} ms. " +
                    $"Maximum sampled working-set increase={samples.Max(s => s.increase) / 1048576.0:F1} MiB, " +
                    $"absolute peak={samples.Max(s => s.peak) / 1048576.0:F1} MiB.");
                foreach (var sample in samples.OrderByDescending(s => s.ms).Take(3))
                    Console.WriteLine($"  {sample.name} page {sample.page}: {sample.ms:F1} ms, {sample.increase / 1048576.0:F1} MiB increase");
            }
        }
        finally { Directory.Delete(output, recursive: true); }
    }

    static async Task<(double ms, long increase, long peak)> Measure(string path, PlanFileKind kind, int page, int side,
        string preview)
    {
        using (var bytes = File.OpenRead(path)) bytes.CopyTo(Stream.Null);
        using var measuredProcess = Process.GetCurrentProcess();
        using var done = new ManualResetEventSlim();
        using var ready = new ManualResetEventSlim();
        long baseline = 0, peak = 0;
        var monitor = new Thread(() =>
        {
            measuredProcess.Refresh();
            peak = baseline = measuredProcess.WorkingSet64;
            ready.Set();
            do
            {
                measuredProcess.Refresh();
                peak = Math.Max(peak, measuredProcess.WorkingSet64);
            } while (!done.Wait(5));
            measuredProcess.Refresh();
            peak = Math.Max(peak, measuredProcess.WorkingSet64);
        }) { IsBackground = true };
        monitor.Start();
        ready.Wait();
        var elapsed = Stopwatch.StartNew();
        try { await WindowsPlanImport.RenderAsync(path, kind, page, side, preview, default); }
        finally
        {
            elapsed.Stop();
            done.Set();
            monitor.Join();
        }
        return (elapsed.Elapsed.TotalMilliseconds, peak - baseline, peak);
    }

    static async Task VerifyPicker(string fixtures, string output)
    {
        string first = Path.Combine(output, "café level plan.pdf"), second = Path.Combine(output, "upper floor.png");
        File.Copy(Path.Combine(fixtures, "fixtures", "01-vector-cottage.pdf"), first);
        File.Copy(Path.Combine(fixtures, "fixtures", "10-straight-photo.png"), second);
        string expectedTitle = "Choose floor plans or reference drawings";
        var selection = WindowsPlanImport.PickAsync(output, default);
        IntPtr dialog = await FindPicker(expectedTitle);
        try
        {
            var edit = await FindFileNameEdit(dialog);
            string filenames = "\"" + first + "\" \"" + second + "\"";
            Need(SendText(edit, 0x000c, IntPtr.Zero, filenames, 2, 6000, out _) != IntPtr.Zero,
                $"picker filename input update (Win32 {Marshal.GetLastWin32Error()})");
            var open = GetDlgItem(dialog, 1);
            Need(open != IntPtr.Zero && PostMessage(dialog, 0x0111, new IntPtr(1), open), "picker open command");
            var selected = await selection.WaitAsync(TimeSpan.FromSeconds(6));
            Need(!selected.Canceled && selected.Files.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)
                .SetEquals(new[] { first, second }), "actual mixed-format Unicode native selection");
        }
        finally
        {
            if (!selection.IsCompleted) PostMessage(dialog, 0x0010, IntPtr.Zero, IntPtr.Zero);
        }

        var cancellation = WindowsPlanImport.PickAsync(output, default);
        dialog = await FindPicker(expectedTitle);
        var cancel = GetDlgItem(dialog, 2);
        Need(cancel != IntPtr.Zero && PostMessage(dialog, 0x0111, new IntPtr(2), cancel), "picker cancel command");
        var canceled = await cancellation.WaitAsync(TimeSpan.FromSeconds(6));
        Need(canceled.Canceled && canceled.Files.Length == 0, "actual native cancel result");
        Console.WriteLine("PASS: actual Windows filename dialog selected a synthetic PDF and PNG with spaced Unicode paths and returned cancellation on reopen.");
    }

    static async Task<IntPtr> FindFileNameEdit(IntPtr dialog)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed.TotalSeconds < 6)
        {
            IntPtr edit = IntPtr.Zero;
            EnumChildWindows(dialog, (handle, _) =>
            {
                if (!IsWindowVisible(handle) || WindowClass(handle) != "Edit") return true;
                for (IntPtr ancestor = GetParent(handle); ancestor != IntPtr.Zero && ancestor != dialog; ancestor = GetParent(ancestor))
                {
                    if (WindowClass(ancestor) != "ComboBoxEx32" && GetDlgCtrlID(ancestor) != 1148) continue;
                    edit = handle;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            if (edit != IntPtr.Zero) return edit;
            await Task.Delay(100);
        }
        throw new TimeoutException("The smoke process's picker filename input was not found.");
    }

    static string WindowClass(IntPtr handle)
    {
        var name = new StringBuilder(64);
        GetClassName(handle, name, name.Capacity);
        return name.ToString();
    }

    static async Task<IntPtr> FindPicker(string expectedTitle)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed.TotalSeconds < 6)
        {
            IntPtr result = IntPtr.Zero;
            EnumWindows((handle, _) =>
            {
                GetWindowThreadProcessId(handle, out uint processId);
                if (processId != Environment.ProcessId) return true;
                var title = new StringBuilder(128);
                GetWindowText(handle, title, title.Capacity);
                if (title.ToString() != expectedTitle) return true;
                result = handle;
                return false;
            }, IntPtr.Zero);
            if (result != IntPtr.Zero) return result;
            await Task.Delay(25);
        }
        throw new TimeoutException("The smoke process's Windows dialog was not found.");
    }

    delegate bool EnumWindow(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindow callback, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumWindow callback, IntPtr parameter);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr window, uint message, IntPtr first, IntPtr second);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    static extern IntPtr SendText(IntPtr window, uint message, IntPtr first, string second, uint flags, uint timeout, out IntPtr result);

    static bool InkAtMeasurement(Bitmap image, JsonElement measurement, int[] frame)
    {
        double[] start = measurement.GetProperty("startPx").EnumerateArray().Select(p => p.GetDouble()).ToArray();
        double[] end = measurement.GetProperty("endPx").EnumerateArray().Select(p => p.GetDouble()).ToArray();
        int hits = 0;
        for (int step = 1; step <= 9; step++)
        {
            int x = (int)Math.Round((start[0] + (end[0] - start[0]) * step / 10) * image.Width / frame[0]);
            int y = (int)Math.Round((start[1] + (end[1] - start[1]) * step / 10) * image.Height / frame[1]);
            bool found = false;
            for (int dy = -2; dy <= 2 && !found; dy++)
                for (int dx = -2; dx <= 2 && !found; dx++)
                    if ((uint)(x + dx) < (uint)image.Width && (uint)(y + dy) < (uint)image.Height)
                    {
                        var pixel = image.GetPixel(x + dx, y + dy);
                        found = pixel.R < 190 && pixel.G < 205 && pixel.B < 220;
                    }
            if (found) hits++;
        }
        return hits >= 8;
    }

    static bool IsSpanSample(string filename) => filename.StartsWith("01-") || filename.StartsWith("02-") ||
        filename.StartsWith("04-") || filename.StartsWith("10-") || filename.StartsWith("11-");

    static double ObservedSpan(Bitmap image, JsonElement measurement, int[] frame)
    {
        var (ax, ay) = FindInk("startPx");
        var (bx, by) = FindInk("endPx");
        return Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));

        // The manifest supplies the search location. Dark pixels around each drawn tick
        // locate its center on the actual rendered preview.
        (double x, double y) FindInk(string endpoint)
        {
            double[] point = measurement.GetProperty(endpoint).EnumerateArray().Select(p => p.GetDouble()).ToArray();
            int cx = (int)Math.Round(point[0] * image.Width / frame[0]);
            int cy = (int)Math.Round(point[1] * image.Height / frame[1]);
            double total = 0, sumX = 0, sumY = 0;
            for (int y = cy - 5; y <= cy + 5; y++)
            for (int x = cx - 5; x <= cx + 5; x++)
            {
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height ||
                    (x - cx) * (x - cx) + (y - cy) * (y - cy) > 25) continue;
                var pixel = image.GetPixel(x, y);
                double weight = Math.Max(0, 180 - (.2126 * pixel.R + .7152 * pixel.G + .0722 * pixel.B));
                total += weight;
                sumX += weight * (x + .5);
                sumY += weight * (y + .5);
            }
            Need(total > 0, "no observed tick pixels near " + endpoint);
            return (sumX / total, sumY / total);
        }
    }

    static async Task ExpectCanceled(Task operation)
    {
        try { await operation; }
        catch (OperationCanceledException) { return; }
        throw new Exception("Expected cancellation.");
    }

    static void Need(bool value, string problem)
    {
        if (!value) throw new Exception(problem);
    }
}

// The provider itself is compiled unchanged. These placeholders only satisfy other
// PlanInput types that depend on the Unity domain/review layer outside this harness.
namespace Ois.Rooms
{
    static class MeasuredLevel
    {
        public const int MaxLevels = 12;
    }

    public readonly struct PlanPoint
    {
        public double X { get; }
        public double Z { get; }
        public PlanPoint(double x, double z) { X = x; Z = z; }
    }
}
namespace Ois.RoomPreview
{
    sealed class PlanImportPage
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
