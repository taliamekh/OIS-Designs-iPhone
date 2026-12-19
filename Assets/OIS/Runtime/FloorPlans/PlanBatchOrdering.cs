using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Ois.Recognition;
using UnityEngine;

namespace Ois.RoomPreview
{
    internal static class PlanBatchOrdering
    {
        internal static async Task<IReadOnlyList<PlanImportPage>> AssignAsync(IReadOnlyList<PlanImportPage> pages,
            IPlanImportProvider provider, CancellationToken cancellation)
        {
            var contentKeys = await ContentKeysAsync(pages, provider, cancellation);
            cancellation.ThrowIfCancellationRequested();

            var byId = pages.ToDictionary(page => page.Id, StringComparer.Ordinal);
            var result = LevelOrdering.Propose(pages.Select(page => new LevelPage(page.Id, page.DocumentId,
                page.DisplayName, page.PageIndex + 1,
                page.PreviewError == null ? PageGeometry.Uninspected : PageGeometry.NoEvidence,
                pdfLabel: page.PageLabel, contentKey: contentKeys.TryGetValue(page.Id, out var key) ? key : null)).ToArray());
            var names = new HashSet<string>(result.Pages.Select(LevelName).Where(name => name != null),
                StringComparer.OrdinalIgnoreCase);
            int next = 1;
            foreach (var decision in result.OrderedPages.Concat(result.Pages.Where(item => !item.SuggestedOrder.HasValue)))
            {
                var page = byId[decision.Page.PageId];
                bool nonFloor = (decision.SheetPurpose & LevelSheetPurpose.Plan) == 0 &&
                    decision.SheetPurpose != LevelSheetPurpose.None;
                bool inferred = decision.SuggestedOrder.HasValue && result.OrderBasis == LevelOrderBasis.DocumentPageOrder;
                if (nonFloor) page.Flags |= PlanReviewFlags.ExplicitNonFloorPage;
                if (inferred) page.Flags |= PlanReviewFlags.InferredLevelOrder;
                if (decision.Issues != LevelPageIssue.None) page.Flags |= PlanReviewFlags.AmbiguousLevelOrder;
                if (decision.Status == LevelPageStatus.Duplicate) page.Flags |= PlanReviewFlags.DuplicatePage;

                string name = LevelName(decision);
                if (name == null && (nonFloor || page.PreviewError != null || decision.Status == LevelPageStatus.Duplicate))
                    name = $"Page {page.PageIndex + 1}";
                if (name == null)
                {
                    page.Flags |= PlanReviewFlags.UnlabeledPage;
                    do name = $"Level {next++}"; while (!names.Add(name));
                }
                page.Name = page.ProposedName = name;
                page.ProposedOrder = decision.SuggestedOrder.GetValueOrDefault() - 1;
                page.AssignmentNote = AssignmentNote(decision, byId, inferred);
            }
            return result.OrderedPages.Select(decision => byId[decision.Page.PageId]).ToArray();
        }

        static string LevelName(LevelPageDecision decision)
        {
            if (decision.LevelLabel == null || decision.Status == LevelPageStatus.NonPlan) return null;
            string first = decision.LevelLabel.Split(' ', '-', ':')[0].ToLowerInvariant();
            switch (first)
            {
                case "ground": case "main": case "gf": return "Ground floor";
                case "upper": return "Upper floor";
                case "lower": return "Lower floor";
                case "basement": case "bas": case "cellar":
                    if (!decision.LevelNumber.HasValue) return "Basement";
                    break;
                case "first": case "second": case "third": case "fourth": case "fifth":
                case "sixth": case "seventh": case "eighth": case "ninth": case "tenth":
                    return char.ToUpperInvariant(first[0]) + first.Substring(1) + " floor";
            }
            return decision.LevelNumber is int number ? "Level " + number.ToString(CultureInfo.InvariantCulture) : "Basement";
        }

        static string AssignmentNote(LevelPageDecision decision, IReadOnlyDictionary<string, PlanImportPage> pages, bool inferred)
        {
            var issues = decision.Issues;
            if (decision.DuplicateOfPageId != null)
            {
                var original = pages[decision.DuplicateOfPageId];
                var description = $"Exact duplicate of {original.DisplayName} · {original.PageName}.";
                return issues.HasFlag(LevelPageIssue.ConflictingDuplicateContent)
                    ? description + " The labels disagree."
                    : description;
            }
            if (decision.Status == LevelPageStatus.NonPlan)
                return $"Marked as a {SheetDescription(decision.SheetPurpose)} by its label.";
            if (issues.HasFlag(LevelPageIssue.ConflictingDuplicateContent))
                return "An identical page has a different label. Confirm the level.";
            if (issues.HasFlag(LevelPageIssue.MixedSheetPurpose))
                return "The label describes both a plan and another sheet type. Review this page.";
            if (issues.HasFlag(LevelPageIssue.ConflictingLabels))
                return "The labels indicate conflicting levels. Choose this page manually if needed.";
            if (issues.HasFlag(LevelPageIssue.RepeatedLevel))
                return "Different pages indicate the same level. Choose the pages to use.";
            if (issues.HasFlag(LevelPageIssue.UncertainOrder))
                return "Order unclear. Choose and order the levels.";
            if (decision.Status == LevelPageStatus.NeedsReview || decision.Status == LevelPageStatus.NoGeometry)
                return "A readable preview is required before assigning this page.";
            if (inferred) return "Inferred from page order. Confirm the level order.";
            if (decision.LabelSource == LevelLabelSource.PdfLabel) return "Level suggested from the PDF page label.";
            if (decision.LabelSource == LevelLabelSource.Basename) return "Level suggested from the file name.";
            return "Confirm the level name for this page.";
        }

        static string SheetDescription(LevelSheetPurpose purpose) => purpose switch
        {
            LevelSheetPurpose.Cover => "cover sheet",
            LevelSheetPurpose.Legend => "legend",
            LevelSheetPurpose.Schedule => "schedule",
            LevelSheetPurpose.Index => "drawing index",
            LevelSheetPurpose.Notes => "notes sheet",
            _ => "non-floor sheet"
        };

        static async Task<Dictionary<string, string>> ContentKeysAsync(IReadOnlyList<PlanImportPage> pages,
            IPlanImportProvider provider, CancellationToken cancellation)
        {
            var readable = pages.Where(page => page.PreviewError == null).ToArray();
            if (readable.Length < 2) return new Dictionary<string, string>();

            // Identical source bytes at the same page index need no image comparison.
            var sources = await Task.Run(() => readable.GroupBy(page => page.DocumentId)
                .ToDictionary(group => group.Key, group => SourceKey(group.First(), cancellation)), cancellation);
            var sourcePages = readable.GroupBy(page => sources[page.DocumentId] + ":" + page.PageIndex).ToArray();
            var contentKeys = sourcePages.ToDictionary(group => group.Key, group => group.Key);

            // A thumbnail match only nominates a candidate. Compare the decoded full
            // preview pixels and dimensions before excluding a page from assignment.
            var candidates = sourcePages.Select(group => (pages: group, thumb: RasterKey(group.First().ThumbnailPath,
                PlanImportLimits.ThumbSide))).Where(candidate => candidate.thumb != null).GroupBy(candidate => candidate.thumb);
            foreach (var sheets in candidates.Where(group => group.Count() > 1))
            foreach (var sheet in sheets)
            {
                cancellation.ThrowIfCancellationRequested();
                var page = sheet.pages.First();
                string path = page.BaseRasterPath + ".compare.png";
                try
                {
                    try
                    {
                        await provider.RenderAsync(page.SourcePath, page.Kind, page.PageIndex, PlanImportLimits.MaxSide, path, cancellation);
                        cancellation.ThrowIfCancellationRequested();
                        var key = RasterKey(path, PlanImportLimits.MaxSide);
                        if (key != null) contentKeys[sheet.pages.Key] = "raster:" + key;
                    }
                    finally { File.Delete(path); }
                }
                catch (Exception error) when (PlanImportSession.IsPlanError(error)) { }
            }
            return sourcePages.SelectMany(group => group.Select(page => (page.Id, key: contentKeys[group.Key])))
                .ToDictionary(item => item.Id, item => item.key, StringComparer.Ordinal);
        }

        static string SourceKey(PlanImportPage page, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var stream = File.OpenRead(page.SourcePath);
                using var hash = SHA256.Create();
                return "source:" + Convert.ToBase64String(hash.ComputeHash(stream));
            }
            catch (Exception error) when (PlanImportSession.IsPlanError(error)) { return "document:" + page.DocumentId; }
        }

        static string RasterKey(string path, int side)
        {
            Texture2D texture = null;
            try
            {
                texture = PlanRaster.Read(path, side, readable: true);
                var pixels = texture.GetPixels32();
                var data = MemoryMarshal.AsBytes(pixels.AsSpan());
                using var hash = SHA256.Create();
                var digest = new byte[32];
                return hash.TryComputeHash(data, digest, out _) ?
                    $"{texture.width}x{texture.height}:{Convert.ToBase64String(digest)}" : null;
            }
            catch (Exception error) when (PlanImportSession.IsPlanError(error)) { return null; }
            finally { if (texture) UnityEngine.Object.Destroy(texture); }
        }
    }
}
