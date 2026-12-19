using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ois.Recognition
{
    public static class PlanRecognizer
    {
        public const int MaximumSide = 2048;

        // Input is the bounded, orientation-corrected page preview, or its calibrated
        // vector strokes rasterized into the exact same coordinate frame. Rectify
        // perspective before calibration. Callers retain the original source transform.
        public static PlanRecognitionResult Propose(byte[] luminance, int width, int height,
            PlanCalibration calibration, CancellationToken cancellation = default, PlanTextPage text = null,
            Action<string> diagnostics = null, Action<string, PlanRecognitionResult> candidateGeometry = null,
            PlanStructuralEvidence structure = null)
        {
            cancellation.ThrowIfCancellationRequested();
            if (width < 16 || height < 16 || width > MaximumSide || height > MaximumSide)
                throw new ArgumentOutOfRangeException(nameof(width), "Use a normalized plan preview from 16 to 2,048 pixels per side.");
            if (luminance == null || luminance.Length != width * height)
                throw new ArgumentException("The page must have one luminance byte per pixel.", nameof(luminance));
            if (structure != null && (structure.Width != width || structure.Height != height))
                throw new ArgumentException("Structural confidence maps must use the exact source raster frame.", nameof(structure));

            var issues = new List<RecognitionIssue>();
            var scale = calibration.Assess(width, height, out var pixelsPerMetre, out var errorMetres);
            var frame = new RecognitionFrame(calibration.Origin, pixelsPerMetre, 0);
            switch (scale)
            {
                case ScaleCheck.Missing:
                    return Empty(RecognitionIssue.ScaleRequired);
                case ScaleCheck.Unverified:
                    issues.Add(RecognitionIssue.VerifyScale);
                    break;
                case ScaleCheck.Mismatch:
                    // The inconsistent measurement can still be inspected in the overlay,
                    // but the result cannot become editable geometry without correction.
                    issues.Add(RecognitionIssue.ScaleMismatch);
                    break;
            }
            var mask = new RecognitionMask(luminance, width, height, pixelsPerMetre, cancellation);
            frame = mask.Frame(calibration.Origin);
            if (!mask.HasInk) return Empty(RecognitionIssue.InsufficientLinework);
            var rows = WallEvidence.Extract(mask, true, cancellation);
            if (rows == null && structure == null) return Empty(RecognitionIssue.ExcessLinework);
            rows = rows ?? new List<WallEvidence.Line>();
            var columns = WallEvidence.Extract(mask, false, cancellation);
            if (columns == null && structure == null) return Empty(RecognitionIssue.ExcessLinework);
            columns = columns ?? new List<WallEvidence.Line>();
            if (structure == null && (rows.Count < 2 || columns.Count < 2)) return Empty(RecognitionIssue.InsufficientLinework);
            // Filled structural walls offer a stronger cue than furniture,
            // dimensions and tile hatching. Use this cue only when both axes
            // have enough physical wall stock to support a plan. Thin double-
            // line drawings keep the complete rail-based path above.
            var solidRows = WallEvidence.Extract(mask, true, cancellation, filledWallStock: true, diagnostics: diagnostics);
            var solidColumns = WallEvidence.Extract(mask, false, cancellation, filledWallStock: true, diagnostics: diagnostics);
            var darkRows = WallEvidence.Extract(mask, true, cancellation, filledWallStock: true, diagnostics: diagnostics, strongDark: true);
            var darkColumns = WallEvidence.Extract(mask, false, cancellation, filledWallStock: true, diagnostics: diagnostics, strongDark: true);
            bool strongDarkStock = HasPlanSupport(darkRows, darkColumns);
            if (strongDarkStock)
            {
                solidRows = darkRows;
                solidColumns = darkColumns;
            }
            // Paired wall faces can be physically substantial without any
            // solid fill. Keep these as a second structural interpretation;
            // single thin dimension chains do not meet the width test.
            var physicalRows = rows.Where(line => line.Thickness >= Math.Max(3, .055 * pixelsPerMetre)).ToList();
            var physicalColumns = columns.Where(line => line.Thickness >= Math.Max(3, .055 * pixelsPerMetre)).ToList();
            var interpretations = new List<(string name, IReadOnlyList<WallEvidence.Line> rows,
                IReadOnlyList<WallEvidence.Line> columns, RecognitionMask mask, string engine, bool learned)>();
            if (HasPlanSupport(solidRows, solidColumns))
            {
                interpretations.Add((strongDarkStock ? "dark-stock" : "filled-stock", solidRows, solidColumns,
                    mask, PlanRecognitionResult.HeuristicEngine, false));
                interpretations.Add((strongDarkStock ? "dark-stock-with-rails" : "stock-with-rails",
                    WallEvidence.ReinforceStock(solidRows, rows, pixelsPerMetre),
                    WallEvidence.ReinforceStock(solidColumns, columns, pixelsPerMetre),
                    mask, PlanRecognitionResult.HeuristicEngine, false));
            }
            if (HasPlanSupport(physicalRows, physicalColumns)) interpretations.Add(("paired-physical", physicalRows, physicalColumns,
                mask, PlanRecognitionResult.HeuristicEngine, false));
            interpretations.Add(("complete-lines", rows, columns, mask, PlanRecognitionResult.HeuristicEngine, false));
            if (structure != null && LearnedWallCandidate.TryExtract(structure, mask, cancellation,
                out var learnedMask, out var learnedRows, out var learnedColumns))
                interpretations.Add(("learned-structural", learnedRows, learnedColumns, learnedMask, structure.Engine, true));
            StructuralJunctionCandidate.Context junctionContext = null;
            if (structure != null && StructuralJunctionCandidate.TryExtract(structure, mask, cancellation,
                out junctionContext, diagnostics))
                interpretations.Add(("learned-junctions", junctionContext.Horizontal, junctionContext.Vertical,
                    junctionContext.Mask, structure.Engine, true));
            var reference = RecognitionCandidateScore.Reference(mask, calibration.Origin,
                HasPlanSupport(solidRows, solidColumns) ? solidRows.Concat(solidColumns) :
                    HasPlanSupport(physicalRows, physicalColumns) ? physicalRows.Concat(physicalColumns) : rows.Concat(columns));
            (int index, RoomGraph graph, RecognitionCandidateScore score) best = default, source = default;
            for (int i = 0; i < interpretations.Count; i++)
            {
                var interpretation = interpretations[i];
                cancellation.ThrowIfCancellationRequested();
                var candidate = new RoomGraph(interpretation.mask, calibration.Origin, cancellation);
                candidate.Reconstruct(interpretation.rows, interpretation.columns);
                if (interpretation.learned)
                {
                    if (interpretation.name == "learned-junctions")
                        StructuralJunctionCandidate.ProjectOpenings(candidate, structure, junctionContext, frame, cancellation);
                    else LearnedWallCandidate.ProjectOpenings(candidate, structure, frame, cancellation);
                }
                var score = RecognitionCandidateScore.Assess(candidate, reference, frame, text, cancellation, structure);
                candidateGeometry?.Invoke(interpretation.name, new PlanRecognitionResult(frame, scale, errorMetres,
                    candidate.Walls, candidate.Rooms, candidate.Openings, candidate.Issues,
                    Evidence(interpretation.rows.Concat(interpretation.columns)), interpretation.engine, interpretation.name));
                diagnostics?.Invoke(FormattableString.Invariant(
                    $"candidate={interpretation.name}; rooms={candidate.Rooms.Count}; inkCoverage={score.InkCoverage:F3}; labelCoverage={score.LabelCoverage:F3}; structuralCoverage={score.StructuralCoverage:F3}; structuralSupport={score.StructuralSupport:F3}; score={score.Value:F3}"));
                if (!interpretation.learned && (source.graph == null || score.SourceValue > source.score.SourceValue))
                    source = (i, candidate, score);
                if (best.graph == null || score.Value > best.score.Value)
                    best = (i, candidate, score);
            }
            // A small gain in detector agreement can erase clear door and window symbols.
            // Keep the complete source graph unless the alternative recovers more linework.
            if (structure != null && source.graph != null && source.score.StrongSource &&
                best.score.InkCoverage <= source.score.InkCoverage + .02 &&
                best.score.LabelCoverage <= source.score.LabelCoverage)
                best = source;
            var graph = best.graph;
            var selectedScore = best.score;
            var selected = interpretations[best.index];
            rows = selected.rows.ToList();
            columns = selected.columns.ToList();
            diagnostics?.Invoke("selected=" + selected.name);
            if (graph.Rooms.Count > 0 && (selectedScore.InkCoverage < .70 || selectedScore.LabelCoverage < .70))
                issues.Add(RecognitionIssue.UnusedLinework);
            issues.AddRange(graph.Issues);
            if (graph.Rooms.Count == 0 && !graph.Issues.Contains(RecognitionIssue.ExcessLinework) &&
                !graph.Issues.Contains(RecognitionIssue.RoomLimit))
                issues.Add(RecognitionIssue.NoClosedRooms);
            var evidence = Evidence(rows.Concat(columns));
            return new PlanRecognitionResult(frame, scale, errorMetres, graph.Walls, graph.Rooms, graph.Openings, issues,
                evidence, selected.engine, selected.name);

            IEnumerable<ProposedWall> Evidence(IEnumerable<WallEvidence.Line> source) => source.Select(line => line.Horizontal
                ? new ProposedWall(mask.ToMetres(line.Extent.Start, line.Centre, calibration.Origin),
                    mask.ToMetres(line.Extent.End, line.Centre, calibration.Origin))
                : new ProposedWall(mask.ToMetres(line.Centre, line.Extent.Start, calibration.Origin),
                    mask.ToMetres(line.Centre, line.Extent.End, calibration.Origin)));
            double SolidLength(IEnumerable<WallEvidence.Line> lines) =>
                lines.Sum(line => line.Ink.Sum(span => span.Length));

            bool HasPlanSupport(IReadOnlyList<WallEvidence.Line> horizontal, IReadOnlyList<WallEvidence.Line> vertical) =>
                horizontal != null && vertical != null && horizontal.Count >= 2 && vertical.Count >= 2 &&
                SolidLength(horizontal) >= 3 * pixelsPerMetre && SolidLength(vertical) >= 3 * pixelsPerMetre &&
                SolidLength(horizontal) + SolidLength(vertical) >= 10 * pixelsPerMetre;

            PlanRecognitionResult Empty(RecognitionIssue issue)
            {
                issues.Add(issue);
                return new PlanRecognitionResult(frame, scale, errorMetres, Array.Empty<ProposedWall>(),
                    Array.Empty<ProposedRoom>(), Array.Empty<ProposedOpening>(), issues, interpretation: "none");
            }
        }
    }
}
