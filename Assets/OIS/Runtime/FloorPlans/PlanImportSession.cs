using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ois.RoomPreview
{
    internal interface IPlanImportProvider
    {
        Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation);
        Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation);
        Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng,
            CancellationToken cancellation);
    }

    internal sealed class PlatformPlanImport : IPlanImportProvider
    {
        readonly bool photos;
        internal PlatformPlanImport(bool photos = false) => this.photos = photos;

        public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return WindowsPlanImport.PickAsync(stagingDirectory, cancellation);
#elif (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            return MobilePlanImport.PickAsync(stagingDirectory, cancellation, photos);
#else
            throw new NotSupportedException("Opening floor plans is unavailable in this build.");
#endif
        }

        public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return WindowsPlanImport.InspectAsync(localPath, kind, cancellation);
#elif (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            return MobilePlanImport.InspectAsync(localPath, kind, cancellation);
#else
            throw new NotSupportedException("Opening floor plans is unavailable in this build.");
#endif
        }

        public Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng,
            CancellationToken cancellation)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return WindowsPlanImport.RenderAsync(localPath, kind, pageIndex, maxSide, outputPng, cancellation);
#elif (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            return MobilePlanImport.RenderAsync(localPath, kind, pageIndex, maxSide, outputPng, cancellation);
#else
            throw new NotSupportedException("Opening floor plans is unavailable in this build.");
#endif
        }
    }

    internal sealed partial class PlanImportSession
    {
        readonly IPlanImportProvider provider;
        readonly string workspace;
        readonly CancellationTokenSource lifetime = new();
        readonly List<PlanImportPage> pages = new(), assigned = new();
        internal IReadOnlyList<PlanImportPage> Pages => pages;
        internal IReadOnlyList<PlanImportPage> Assigned => assigned;
        internal CancellationToken Token => lifetime.Token;
        internal List<string> Errors { get; } = new();
        internal bool Canceled { get; private set; }
        internal string Progress { get; private set; } = "Choose local plans…";

        internal PlanImportSession(string cacheDirectory, IPlanImportProvider provider = null)
        {
            this.provider = provider ?? new PlatformPlanImport();
            var cache = Path.GetFullPath(Path.Combine(cacheDirectory, "floor-plan-import"));
            Directory.CreateDirectory(cache);
            foreach (var old in Directory.EnumerateDirectories(cache))
                if (Guid.TryParseExact(Path.GetFileName(old), "N", out _) &&
                    Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1))
                    TryDelete(old);
            workspace = Path.Combine(cache, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workspace);
        }

        internal async Task OpenAsync()
        {
            var cancel = lifetime.Token;
            var result = await provider.PickAsync(workspace, cancel);
            cancel.ThrowIfCancellationRequested();
            if (Canceled = result.Canceled) return;
            if (result.Errors != null) Errors.AddRange(result.Errors.Take(PlanImportLimits.MaxPages));
            if (result.Files == null) return;
            if (result.Files.Length > PlanImportLimits.MaxFiles)
                Errors.Add("Only the first 20 files within the batch limits were considered.");
            var picked = result.Files.Where(file => file != null)
                .GroupBy(file => file.Path, StringComparer.Ordinal).Select(group => group.First())
                .OrderBy(file => file.DisplayName, StringComparer.OrdinalIgnoreCase).Take(PlanImportLimits.MaxFiles);
            long accepted = 0;
            foreach (var file in picked)
            {
                cancel.ThrowIfCancellationRequested();
                file.DisplayName = CleanName(file.DisplayName, "Selected file", 120);
                Progress = "Opening " + file.DisplayName + "…";
                string local = null;
                try
                {
                    var staged = await StageAsync(file, PlanImportLimits.MaxBytes - accepted, cancel);
                    local = staged.path;
                    var kind = PlanImportLimits.ReadKind(local);
                    var info = await provider.InspectAsync(local, kind, cancel);
                    if (info.PageCount < 1) throw new InvalidDataException("No readable pages were found.");
                    if (info.PageCount > PlanImportLimits.MaxPages || pages.Count + info.PageCount > PlanImportLimits.MaxPages)
                        throw new InvalidDataException($"The batch can contain up to {PlanImportLimits.MaxPages} pages across all files.");
                    string id = Guid.NewGuid().ToString("N");
                    var labels = kind == PlanFileKind.Pdf ? PdfPlanLabels.Read(local, info) : null;
                    for (int i = 0; i < info.PageCount; i++)
                    {
                        string label = labels != null && i < labels.Length ? CleanName(labels[i], "", 80) : "";
                        var page = new PlanImportPage(id, file, local, kind, i, label, workspace);
                        try
                        {
                            await provider.RenderAsync(local, kind, i, PlanImportLimits.ThumbSide, page.ThumbnailPath, cancel);
                            PlanRaster.ReadPng(page.ThumbnailPath, PlanImportLimits.ThumbSide);
                        }
                        catch (Exception problem) when (IsPlanError(problem))
                        {
                            page.PreviewError = ErrorText(problem, "Could not render this page.");
                        }
                        pages.Add(page);
                    }
                    accepted += staged.bytes;
                }
                catch (Exception problem) when (IsPlanError(problem))
                {
                    if (local != null && File.Exists(local)) File.Delete(local);
                    Errors.Add(file.DisplayName + " · " + ErrorText(problem, "Could not open this file."));
                }
            }
            cancel.ThrowIfCancellationRequested();
            Progress = "Ordering pages…";
            var ordered = await PlanBatchOrdering.AssignAsync(pages, provider, cancel);
            assigned.AddRange(ordered.Take(PlanImportLimits.MaxFloors));
            foreach (var page in assigned) page.Selected = true;
            Progress = "";
        }

        internal async Task PrepareAsync(PlanImportPage page)
        {
            if (!File.Exists(page.RasterPath))
            {
                if (!File.Exists(page.BaseRasterPath))
                {
                    string pending = page.BaseRasterPath + ".tmp";
                    try
                    {
                        await provider.RenderAsync(page.SourcePath, page.Kind, page.PageIndex, PlanImportLimits.MaxSide, pending, lifetime.Token);
                        PlanRaster.ReadPng(pending, PlanImportLimits.MaxSide);
                        lifetime.Token.ThrowIfCancellationRequested();
                        File.Move(pending, page.BaseRasterPath);
                    }
                    finally { if (File.Exists(pending)) File.Delete(pending); }
                }
                await PlanRaster.CorrectAsync(page, page.Turns, page.Quad, page.Aspect, lifetime.Token, remember: page.Width == 0);
            }

            // Selected pages retain one full output each. Other pages stay at thumbnail resolution.
            foreach (var other in pages.Where(other => other != page && !other.Selected))
                RemoveRaster(other);
        }

        internal Task CorrectAsync(PlanImportPage page, int turns, PlanPixel[] corners, double aspect) =>
            PlanRaster.CorrectAsync(page, turns, corners, aspect, lifetime.Token);

        internal async Task<string> CorrectProportionsAsync(PlanImportPage page)
        {
            if (page == null || !pages.Contains(page) || page.Rooms.Count != 0 || page.Draft.Count != 0)
                return "Remove editable geometry before correcting the drawing proportions.";
            var first = page.Primary;
            var second = page.Check;
            if (!(first.Metres > 0 && second.Metres > 0))
                return "Measure one horizontal and one vertical known span first.";
            bool Horizontal(PlanSpan span) => Math.Abs(span.B.Y - span.A.Y) <= .03 * Math.Abs(span.B.X - span.A.X);
            bool Vertical(PlanSpan span) => Math.Abs(span.B.X - span.A.X) <= .03 * Math.Abs(span.B.Y - span.A.Y);
            PlanSpan horizontal, vertical;
            if (Horizontal(first) && Vertical(second)) (horizontal, vertical) = (first, second);
            else if (Vertical(first) && Horizontal(second)) (horizontal, vertical) = (second, first);
            else return "Proportion correction needs one horizontal and one vertical measured span.";
            double xScale = horizontal.Metres / Math.Abs(horizontal.B.X - horizontal.A.X);
            double yScale = vertical.Metres / Math.Abs(vertical.B.Y - vertical.A.Y);
            double aspect = page.Width * xScale / (page.Height * yScale);
            var oldWidth = page.Width;
            var oldHeight = page.Height;
            var quad = page.Quad ?? new[] { new PlanPixel(0, 0), new PlanPixel(1, 0),
                new PlanPixel(1, 1), new PlanPixel(0, 1) };
            await CorrectAsync(page, page.Turns, quad, aspect);
            PlanSpan Map(PlanSpan span) => new()
            {
                A = new PlanPixel(span.A.X / oldWidth * page.Width, span.A.Y / oldHeight * page.Height),
                B = new PlanPixel(span.B.X / oldWidth * page.Width, span.B.Y / oldHeight * page.Height),
                Metres = span.Metres
            };
            return page.Calibrate(Map(first)) ?? page.Verify(Map(second));
        }

        internal PlanImportPage AddPageLevel(PlanImportPage source)
        {
            if (source == null || !pages.Contains(source) || source.PreviewError != null)
                throw new InvalidDataException("Choose a readable source page.");
            if (assigned.Count >= PlanImportLimits.MaxFloors)
                throw new InvalidDataException("Remove a selected level before splitting another page.");
            var copy = new PlanImportPage(source.DocumentId,
                new PlanPickedFile { DisplayName = source.DisplayName }, source.SourcePath, source.Kind,
                source.PageIndex, source.PageLabel, workspace);
            File.Copy(source.ThumbnailPath, copy.ThumbnailPath);
            string name = "Level " + (assigned.Count + 1);
            int suffix = assigned.Count + 1;
            while (pages.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = "Level " + ++suffix;
            copy.Name = copy.ProposedName = name;
            copy.ProposedOrder = assigned.Count;
            copy.AssignmentNote = "Separate crop of the same source page. Select the floor area.";
            copy.Flags |= PlanReviewFlags.UserAssignedLevel;
            copy.Selected = true;
            pages.Add(copy);
            assigned.Add(copy);
            return copy;
        }

        internal string Toggle(PlanImportPage page)
        {
            if (page.PreviewError != null) return page.PreviewError;
            if (page.Selected)
            {
                page.Selected = false;
                assigned.Remove(page);
                return null;
            }
            if (assigned.Count >= PlanImportLimits.MaxFloors) return "Remove a selected page before adding another level.";
            page.Selected = true;
            page.Flags |= PlanReviewFlags.UserAssignedLevel;
            assigned.Add(page);
            return null;
        }

        internal void Move(int index, int direction)
        {
            int next = index + direction;
            if (next < 0 || next >= assigned.Count) return;
            (assigned[index], assigned[next]) = (assigned[next], assigned[index]);
            assigned[index].Flags |= PlanReviewFlags.UserAssignedLevel;
            assigned[next].Flags |= PlanReviewFlags.UserAssignedLevel;
        }

        internal string Validate()
        {
            if (assigned.Count == 0) return "Select at least one floor-plan page.";
            if (assigned.Select(page => page.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != assigned.Count)
                return "Give each level a distinct name.";
            return assigned.Select(page => page.Validate()).FirstOrDefault(error => error != null);
        }

        internal IReadOnlyList<PlanProposalInput> ProposalInputs() =>
            assigned.Where(page => page.Width > 0 && File.Exists(page.RasterPath)).Select(page => new PlanProposalInput(page, assigned.IndexOf(page))).ToArray();

        internal void Cancel() => lifetime.Cancel();

        internal async Task CloseAsync(Task operation)
        {
            Cancel();
            try { if (operation != null) await operation; }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (IsPlanError(ex)) { }
            finally
            {
                TryDelete(workspace);
                lifetime.Dispose();
            }
        }

        async Task<(string path, long bytes)> StageAsync(PlanPickedFile picked, long remaining, CancellationToken cancellation)
        {
            var original = Path.GetFullPath(picked.Path ?? "");
            var local = Path.Combine(workspace, Guid.NewGuid().ToString("N") + ".source");
            bool inWorkspace = string.Equals(Path.GetDirectoryName(original), workspace, StringComparison.OrdinalIgnoreCase);
            try
            {
                using var from = new FileStream(original, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
                if (from.Length > remaining) throw new InvalidDataException("The batch can contain up to 25 MiB of source files.");
                if (inWorkspace) return (original, from.Length);
                using var to = new FileStream(local, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
                byte[] buffer = new byte[65536];
                long written = 0;
                int read;
                while ((read = await from.ReadAsync(buffer, 0, buffer.Length, cancellation)) != 0)
                {
                    written += read;
                    if (written > remaining) throw new InvalidDataException("The batch can contain up to 25 MiB of source files.");
                    await to.WriteAsync(buffer, 0, read, cancellation);
                }
                return (local, written);
            }
            catch
            {
                if (File.Exists(local)) File.Delete(local);
                throw;
            }
        }

        static void RemoveRaster(PlanImportPage page)
        {
            if (File.Exists(page.RasterPath)) File.Delete(page.RasterPath);
            if (File.Exists(page.BaseRasterPath)) File.Delete(page.BaseRasterPath);
        }

        internal static void TryDelete(string path)
        {
            try { Directory.Delete(path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static bool IsPlanError(Exception error) =>
            error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
                or NotSupportedException or System.Runtime.InteropServices.ExternalException or UnityEngine.UnityException;

        internal static string ErrorText(Exception error, string fallback)
        {
            string message = error.Message;
            if (error is InvalidDataException or NotSupportedException ||
                (error is IOException && message.IndexOfAny(new[] { '/', '\\', '\r', '\n' }) < 0 && message.Length <= 180))
                return message;
            return fallback;
        }

        internal static string CleanName(string value, string fallback, int limit)
        {
            if (value == null) return fallback;
            string clean = new string(value.Where(c => !char.IsControl(c)).Take(limit).ToArray()).Trim();
            return clean.Length > 0 ? clean : fallback;
        }
    }
}
