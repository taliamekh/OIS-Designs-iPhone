using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Recognition;

namespace Ois.RecognitionFloor
{
    public enum ObservedFacadeSide { MinX, MaxX, MinY, MaxY }

    public sealed class ObservedFacadeProjection
    {
        public ObservedFacadeSide Side { get; }
        public double AxisMetres { get; }
        public double? ObservedInnerFaceOffsetMetres { get; }
        public double? ObservedBandWidthMetres { get; }
        public double CorrectionMetres { get; }
        public int EligibleSamples { get; }
        public int AcceptedSamples { get; }
        public int OpeningSamplesSkipped { get; }
        public double? MedianAbsoluteDeviationMetres { get; }
        public string Mode { get; }
        public double SupportFraction => EligibleSamples == 0 ? 0 : AcceptedSamples / (double)EligibleSamples;

        internal ObservedFacadeProjection(ObservedFacadeSide side, double axis, string mode,
            double correction = 0, int eligible = 0, int accepted = 0, int skipped = 0,
            double? face = null, double? width = null, double? deviation = null)
        {
            Side = side;
            AxisMetres = axis;
            Mode = mode;
            CorrectionMetres = correction;
            EligibleSamples = eligible;
            AcceptedSamples = accepted;
            OpeningSamplesSkipped = skipped;
            ObservedInnerFaceOffsetMetres = face;
            ObservedBandWidthMetres = width;
            MedianAbsoluteDeviationMetres = deviation;
        }
    }

    /// <summary>Fit the default thin rendered exterior walls inside independently
    /// observed wall bands. This does not estimate structural wall thickness, alter
    /// scale, or adjust room dimensions to printed text.</summary>
    public sealed class ObservedInteriorProjection
    {
        public const string ScopeDescription = "Only straight outer envelope axes are fitted; irregular exterior steps retain the default wall approximation.";
        const double AxisTolerance = .0001, ScanLimit = .35, ScanStep = .01;
        const double MaximumCorrection = .25, MinimumCorrection = .02;
        const int ScanSamples = 71, MinimumSamples = 6, MaximumSamples = 128;
        readonly ObservedFacadeProjection[] facades;
        public IReadOnlyList<ObservedFacadeProjection> Facades { get; }
        public bool HasCorrections { get; }
        public string Mode { get; }
        public string Scope => ScopeDescription;

        ObservedInteriorProjection(ObservedFacadeProjection[] projections)
        {
            facades = projections;
            Facades = Array.AsReadOnly(projections);
            HasCorrections = projections.Any(facade => facade.CorrectionMetres > 0);
            Mode = HasCorrections ? "observed-outer-envelope-inner-faces" : "identity";
        }

        public PlanCoordinate Map(PlanCoordinate point)
        {
            if (!HasCorrections) return point;
            double x = point.X, y = point.Y;
            if (Math.Abs(point.X - facades[0].AxisMetres) <= AxisTolerance) x += facades[0].CorrectionMetres;
            else if (Math.Abs(point.X - facades[1].AxisMetres) <= AxisTolerance) x -= facades[1].CorrectionMetres;
            if (Math.Abs(point.Y - facades[2].AxisMetres) <= AxisTolerance) y += facades[2].CorrectionMetres;
            else if (Math.Abs(point.Y - facades[3].AxisMetres) <= AxisTolerance) y -= facades[3].CorrectionMetres;
            return new PlanCoordinate(x, y);
        }

        public static ObservedInteriorProjection Create(PlanRecognitionResult result,
            PlanStructuralEvidence evidence, double modelHalfWall = .06)
        {
            var points = result?.Rooms.Where(room => room != null).SelectMany(room => room.Boundary).ToArray()
                ?? Array.Empty<PlanCoordinate>();
            var axes = points.Length == 0 ? new double[4] : new[]
                { points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y) };
            string unavailable = result == null || points.Length < 3 ? "missing-room-envelope" :
                result.Rooms.Any(room => room == null || room.Boundary.Count < 3) ||
                    points.Any(point => !Finite(point.X) || !Finite(point.Y)) ? "invalid-room-envelope" :
                evidence == null ? "missing-structural-evidence" :
                result.Engine == PlanRecognitionResult.HeuristicEngine || result.Engine != evidence.Engine ? "heuristic-or-unmatched-evidence" :
                !(modelHalfWall > 0 && modelHalfWall <= .25) || !Finite(modelHalfWall) ? "invalid-model-wall" :
                !(result.Frame.PixelsPerMetre >= 8 && result.Frame.PixelsPerMetre <= 4096) ||
                    !Finite(result.Frame.SourceAngleDegrees) || !Finite(result.Frame.SourceOrigin.X) || !Finite(result.Frame.SourceOrigin.Y) ||
                    axes.Any(axis => !Finite(axis)) ? "invalid-source-frame" :
                result.Scale is not (ScaleCheck.Verified or ScaleCheck.Unverified) ? "uncalibrated-source" :
                axes[1] - axes[0] < .25 || axes[3] - axes[2] < .25 ? "degenerate-room-envelope" : null;
            var projections = new ObservedFacadeProjection[4];
            for (int i = 0; i < projections.Length; i++)
                projections[i] = unavailable == null ? Observe(result, evidence, (ObservedFacadeSide)i, axes[i], modelHalfWall) :
                    new ObservedFacadeProjection((ObservedFacadeSide)i, axes[i], unavailable);
            return new ObservedInteriorProjection(projections);
        }

        static ObservedFacadeProjection Observe(PlanRecognitionResult result, PlanStructuralEvidence evidence,
            ObservedFacadeSide side, double axis, double halfWall)
        {
            bool vertical = side is ObservedFacadeSide.MinX or ObservedFacadeSide.MaxX;
            var normal = side switch
            {
                ObservedFacadeSide.MinX => new PlanCoordinate(1, 0),
                ObservedFacadeSide.MaxX => new PlanCoordinate(-1, 0),
                ObservedFacadeSide.MinY => new PlanCoordinate(0, 1),
                _ => new PlanCoordinate(0, -1)
            };
            var positions = new List<double>();
            foreach (var room in result.Rooms)
            for (int i = 0; i < room.Boundary.Count; i++)
            {
                var a = room.Boundary[i];
                var b = room.Boundary[(i + 1) % room.Boundary.Count];
                if (Math.Abs((vertical ? a.X : a.Y) - axis) > AxisTolerance ||
                    Math.Abs((vertical ? b.X : b.Y) - axis) > AxisTolerance) continue;
                double low = Math.Min(vertical ? a.Y : a.X, vertical ? b.Y : b.X);
                double high = Math.Max(vertical ? a.Y : a.X, vertical ? b.Y : b.X);
                int count = Math.Min(256, Math.Max(1, (int)Math.Ceiling((high - low) / .12)));
                for (int sample = 0; sample < count; sample++)
                {
                    double along = low + (sample + .5) * (high - low) / count;
                    // Avoid both exterior corners and T junctions at room-edge ends.
                    if (along - low >= .18 && high - along >= .18) positions.Add(along);
                }
            }
            positions.Sort();
            var unique = new List<double>();
            foreach (double position in positions)
                if (unique.Count == 0 || position - unique[^1] >= .02) unique.Add(position);
            if (unique.Count > MaximumSamples)
                unique = Enumerable.Range(0, MaximumSamples).Select(i => unique[(int)((i + .5) * unique.Count / MaximumSamples)]).ToList();
            if (unique.Count == 0) return new ObservedFacadeProjection(side, axis, "no-straight-envelope-edge");

            int eligible = 0, skipped = 0;
            var observed = new List<(double face, double width)>();
            foreach (double along in unique)
            {
                var point = vertical ? new PlanCoordinate(axis, along) : new PlanCoordinate(along, axis);
                if (result.Openings.Any(opening => opening.Kind != ProposedOpeningKind.Unclassified &&
                    Distance(point, opening.Start, opening.End) < .10)) { skipped++; continue; }
                if (ObserveBand(point, normal, result.Frame, evidence, out bool typed, out double face, out double width))
                    observed.Add((face, width));
                if (typed) skipped++;
                else eligible++;
            }
            if (observed.Count < MinimumSamples || observed.Count < eligible * .5)
                return new ObservedFacadeProjection(side, axis, "insufficient-wall-evidence", eligible: eligible,
                    accepted: observed.Count, skipped: skipped);
            double median = Median(observed.Select(sample => sample.face));
            double deviation = Median(observed.Select(sample => Math.Abs(sample.face - median)));
            var inliers = observed.Where(sample => Math.Abs(sample.face - median) <= Math.Max(.02, deviation * 3)).ToArray();
            if (deviation > .03 || inliers.Length < MinimumSamples || inliers.Length < eligible * .5)
                return new ObservedFacadeProjection(side, axis, "inconsistent-inner-face-evidence", eligible: eligible,
                    accepted: inliers.Length, skipped: skipped, face: median, deviation: deviation);
            median = Median(inliers.Select(sample => sample.face));
            double correction = Math.Max(0, median - halfWall);
            string mode = correction <= MinimumCorrection ? "thin-wall-or-tiny-correction" :
                correction > MaximumCorrection ? "bounded-observed-inner-face" : "observed-inner-face";
            if (correction <= MinimumCorrection) correction = 0;
            correction = Math.Min(MaximumCorrection, correction);
            return new ObservedFacadeProjection(side, axis, mode, correction, eligible, inliers.Length,
                skipped, median, Median(inliers.Select(sample => sample.width)), deviation);
        }

        static bool ObserveBand(PlanCoordinate point, PlanCoordinate normal, RecognitionFrame frame,
            PlanStructuralEvidence evidence, out bool typed, out double innerFace, out double bandWidth)
        {
            typed = false;
            innerFace = bandWidth = 0;
            Span<double> wall = stackalloc double[ScanSamples];
            for (int i = 0; i < ScanSamples; i++)
            {
                var pixel = frame.MetresToSource(point + normal * (-ScanLimit + i * ScanStep));
                wall[i] = Probability(evidence.WallProbability, evidence.Width, evidence.Height, pixel);
                if (Probability(evidence.DoorProbability, evidence.Width, evidence.Height, pixel) >= 128 ||
                    Probability(evidence.WindowProbability, evidence.Width, evidence.Height, pixel) >= 128) typed = true;
            }
            if (typed) return false;
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < ScanSamples; i++)
            {
                if (wall[i] < 128) continue;
                int first = i;
                while (i + 1 < ScanSamples && wall[i + 1] >= 128) i++;
                int last = i;
                // Both transitions must be observed. A clipped or broad wall blob
                // provides no independently supported inner face.
                if (first == 0 || last == ScanSamples - 1 || wall[first - 1] < 0 || wall[last + 1] < 0) continue;
                double low = -ScanLimit + (first - 1 + (128 - wall[first - 1]) / (wall[first] - wall[first - 1])) * ScanStep;
                double high = -ScanLimit + (last + (wall[last] - 128) / (wall[last] - wall[last + 1])) * ScanStep;
                double width = high - low;
                if (width < .06 || width > .50) continue;
                double distance = low > 0 ? low : high < 0 ? -high : 0;
                if (distance > .12) continue;
                double score = distance + Math.Abs((low + high) / 2) * .001;
                if (score >= nearest) continue;
                nearest = score;
                innerFace = high;
                bandWidth = width;
            }
            return !double.IsPositiveInfinity(nearest);
        }

        static double Probability(ReadOnlyMemory<byte> pixels, int width, int height, PlanCoordinate point)
        {
            if (!Finite(point.X) || !Finite(point.Y) || point.X < 0 || point.Y < 0 || point.X > width - 1 || point.Y > height - 1) return -1;
            int x = (int)Math.Floor(point.X), y = (int)Math.Floor(point.Y);
            int x1 = Math.Min(x + 1, width - 1), y1 = Math.Min(y + 1, height - 1);
            double dx = point.X - x, dy = point.Y - y;
            var data = pixels.Span;
            return (data[y * width + x] * (1 - dx) + data[y * width + x1] * dx) * (1 - dy) +
                (data[y1 * width + x] * (1 - dx) + data[y1 * width + x1] * dx) * dy;
        }

        static double Distance(PlanCoordinate point, PlanCoordinate a, PlanCoordinate b)
        {
            var delta = b - a;
            double squared = delta.X * delta.X + delta.Y * delta.Y;
            if (squared <= 1e-12) return (point - a).Length;
            var relative = point - a;
            double t = Math.Clamp((relative.X * delta.X + relative.Y * delta.Y) / squared, 0, 1);
            return (point - a - delta * t).Length;
        }

        static double Median(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(value => value).ToArray();
            return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
        }

        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
