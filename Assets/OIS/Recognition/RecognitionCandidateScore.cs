using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ois.Recognition
{
    // Ranks interpretations of the same observed ink. No fixture counts, names,
    // ground-truth polygons or inferred rectangular floor envelope enter here.
    internal readonly struct RecognitionCandidateScore
    {
        public double Value { get; }
        public double SourceValue { get; }
        public bool StrongSource { get; }
        public double InkCoverage { get; }
        public double LabelCoverage { get; }
        public double StructuralCoverage { get; }
        public double StructuralSupport { get; }

        RecognitionCandidateScore(double value, double inkCoverage, double labelCoverage,
            double structuralCoverage = 0, double structuralSupport = 0,
            double sourceValue = -100000, bool strongSource = false)
        { Value = value; SourceValue = sourceValue; StrongSource = strongSource; InkCoverage = inkCoverage; LabelCoverage = labelCoverage;
            StructuralCoverage = structuralCoverage; StructuralSupport = structuralSupport; }

        internal readonly struct InkSpan
        {
            public PlanCoordinate A { get; }
            public PlanCoordinate B { get; }
            public double Weight { get; }
            public double Length => (B - A).Length;
            public InkSpan(PlanCoordinate a, PlanCoordinate b, double weight = 1)
            { A = a; B = b; Weight = weight; }
        }

        public static IReadOnlyList<InkSpan> Reference(RecognitionMask mask, PlanCoordinate origin,
            IEnumerable<WallEvidence.Line> lines)
        {
            var result = new List<InkSpan>();
            foreach (var line in lines)
            foreach (var span in line.Ink)
            {
                var a = line.Horizontal ? mask.ToMetres(span.Start, line.Centre, origin) :
                    mask.ToMetres(line.Centre, span.Start, origin);
                var b = line.Horizontal ? mask.ToMetres(span.End, line.Centre, origin) :
                    mask.ToMetres(line.Centre, span.End, origin);
                result.Add(new InkSpan(a, b, Math.Clamp(line.Thickness / mask.PixelsPerMetre, .025, .25)));
            }
            return result;
        }

        public static RecognitionCandidateScore Assess(RoomGraph graph, IReadOnlyList<InkSpan> reference,
            RecognitionFrame frame, PlanTextPage text, CancellationToken cancellation,
            PlanStructuralEvidence structure = null)
        {
            if (graph.Rooms.Count == 0 || graph.Issues.Contains(RecognitionIssue.RoomLimit) ||
                graph.Issues.Contains(RecognitionIssue.ExcessLinework))
                return new RecognitionCandidateScore(-100000, 0, 0);
            var walls = graph.Walls.Select(wall => new InkSpan(wall.Start, wall.End)).ToArray();
            double referenceLength = reference.Sum(span => span.Length);
            double weightedTotal = reference.Sum(span => span.Length * span.Weight);
            double coverage = 0;
            foreach (var span in reference)
            {
                cancellation.ThrowIfCancellationRequested();
                coverage += Covered(span, walls) * span.Weight;
            }
            coverage /= Math.Max(.001, weightedTotal);
            double supported = 0, total = 0;
            foreach (var wall in walls)
            {
                cancellation.ThrowIfCancellationRequested();
                total += wall.Length;
                supported += Covered(wall, reference);
            }

            int invalid = 0;
            double area = 0, outside = 0;
            var envelope = reference.Count > 0 ? reference : walls;
            double left = envelope.Min(span => Math.Min(span.A.X, span.B.X)) - .35;
            double right = envelope.Max(span => Math.Max(span.A.X, span.B.X)) + .35;
            double top = envelope.Min(span => Math.Min(span.A.Y, span.B.Y)) - .35;
            double bottom = envelope.Max(span => Math.Max(span.A.Y, span.B.Y)) + .35;
            foreach (var room in graph.Rooms)
            {
                double width = room.Boundary.Max(p => p.X) - room.Boundary.Min(p => p.X);
                double depth = room.Boundary.Max(p => p.Y) - room.Boundary.Min(p => p.Y);
                // The shared model currently allows .5..30 m interior spans
                // after its total .12 m wall inset. Invalid interpretations
                // remain inspectable; their artificial regions are not rewarded.
                if (width < .619 || depth < .619 || width > 30.121 || depth > 30.121) invalid++;
                double currentArea = Area(room.Boundary);
                var clipped = Clip(room.Boundary, p => p.X - left);
                clipped = Clip(clipped, p => right - p.X);
                clipped = Clip(clipped, p => p.Y - top);
                clipped = Clip(clipped, p => bottom - p.Y);
                area += currentArea;
                outside += Math.Max(0, currentArea - Area(clipped));
            }

            double labelCoverage = 1;
            if (text != null && text.Lines.Count > 0)
            {
                var polygons = graph.Rooms.Select(room => (IReadOnlyList<PlanCoordinate>)
                    room.Boundary.Select(frame.MetresToSource).ToArray()).ToArray();
                var matched = PlanRoomLabels.Match(text, polygons);
                var known = PlanRoomLabels.CandidateBounds(text).Where(bounds =>
                {
                    var point = frame.SourceToMetres(bounds.Centre);
                    return point.X >= left && point.X <= right && point.Y >= top && point.Y <= bottom;
                }).ToArray();
                if (known.Length > 0)
                    labelCoverage = (double)known.Count(bounds =>
                        matched.Any(label => Inside(polygons[label.RoomIndex], bounds.Centre))) / known.Length;
            }
            // Coverage rewards retained wall stock, while unsupported additional
            // perimeter penalizes dimension chains or large phantom enclosures.
            // Exact source-label containment is a confidence cue, not room truth.
            double netSupported = (supported - 1.2 * Math.Max(0, total - supported)) /
                Math.Max(1, referenceLength);
            double value = 4 * coverage + 3 * netSupported + 5 * labelCoverage -
                2.5 * invalid - 2 * outside / Math.Max(.01, area);
            double sourceValue = value;
            bool strongSource = invalid == 0 && coverage >= .90 && labelCoverage >= .90 &&
                !graph.Issues.Contains(RecognitionIssue.DisconnectedRooms) &&
                !graph.Issues.Contains(RecognitionIssue.UnverifiedOpening);
            double structuralCoverage = 0, structuralSupport = 0;
            if (structure != null)
            {
                StructuralAgreement(walls, structure, frame, cancellation,
                    out structuralCoverage, out structuralSupport, out bool hasEvidence);
                // Every interpretation is compared with the SAME source-frame
                // probabilities. Coverage includes all observed structural ink,
                // so a sparse small enclosure does not earn perfect confidence.
                if (hasEvidence) value += 4 * structuralCoverage + 2 * (2 * structuralSupport - 1) -
                    2 * coverage - 1.5 * netSupported;
            }
            return new RecognitionCandidateScore(value, coverage, labelCoverage, structuralCoverage, structuralSupport,
                sourceValue, strongSource);
        }

        static void StructuralAgreement(IReadOnlyList<InkSpan> walls, PlanStructuralEvidence evidence,
            RecognitionFrame frame, CancellationToken cancellation, out double coverage, out double support,
            out bool hasEvidence)
        {
            // A bounded source grid and chamfer distance transform avoid an
            // all-pixels by all-walls search. Sampling and tolerances are shared
            // by heuristic, raw-mask and junction interpretations.
            int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(evidence.Width, evidence.Height) / 256.0));
            int width = (evidence.Width + stride - 1) / stride, height = (evidence.Height + stride - 1) / stride;
            var distance = Enumerable.Repeat(1e6, width * height).ToArray();
            foreach (var wall in walls)
            {
                var a = frame.MetresToSource(wall.A);
                var b = frame.MetresToSource(wall.B);
                int count = Math.Max(1, (int)Math.Ceiling((b - a).Length / (stride * .5)));
                for (int i = 0; i <= count; i++)
                {
                    var at = a + (b - a) * ((double)i / count);
                    int x = (int)Math.Floor(at.X / stride), y = (int)Math.Floor(at.Y / stride);
                    if (x >= 0 && y >= 0 && x < width && y < height) distance[y * width + x] = 0;
                }
            }
            for (int pass = 0; pass < 2; pass++)
            for (int row = 0; row < height; row++)
            {
                cancellation.ThrowIfCancellationRequested();
                int y = pass == 0 ? row : height - 1 - row;
                for (int column = 0; column < width; column++)
                {
                    int x = pass == 0 ? column : width - 1 - column, index = y * width + x;
                    int dx = pass == 0 ? -1 : 1, dy = pass == 0 ? -1 : 1;
                    if (x + dx >= 0 && x + dx < width) distance[index] = Math.Min(distance[index], distance[index + dx] + 1);
                    if (y + dy < 0 || y + dy >= height) continue;
                    distance[index] = Math.Min(distance[index], distance[index + dy * width] + 1);
                    if (x > 0) distance[index] = Math.Min(distance[index], distance[index + dy * width - 1] + 1.41421356237);
                    if (x + 1 < width) distance[index] = Math.Min(distance[index], distance[index + dy * width + 1] + 1.41421356237);
                }
            }
            double total = 0, covered = 0;
            double radius = Math.Max(1.5, .16 * frame.PixelsPerMetre / stride);
            for (int y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                {
                    int sx = Math.Min(evidence.Width - 1, x * stride + stride / 2);
                    int sy = Math.Min(evidence.Height - 1, y * stride + stride / 2);
                    int index = sy * evidence.Width + sx;
                    double weight = Math.Max(0, evidence.WallProbability.Span[index] - 127) +
                        .5 * Math.Max(0, Math.Max(evidence.DoorProbability.Span[index], evidence.WindowProbability.Span[index]) - 127);
                    total += weight;
                    if (distance[y * width + x] <= radius) covered += weight;
                }
            }
            coverage = total > 0 ? covered / total : 0;
            hasEvidence = total >= 128 * 8;
            double supportedLength = 0, wallLength = 0;
            foreach (var wall in walls)
            {
                cancellation.ThrowIfCancellationRequested();
                var a = frame.MetresToSource(wall.A); var b = frame.MetresToSource(wall.B);
                var axis = (b - a) * (1 / Math.Max(1e-8, (b - a).Length));
                var normal = new PlanCoordinate(-axis.Y, axis.X);
                int count = Math.Clamp((int)Math.Ceiling(wall.Length / .04), 2, 2048);
                double probability = 0;
                for (int i = 0; i <= count; i++)
                {
                    var at = a + (b - a) * ((double)i / count);
                    byte maximum = 0;
                    for (int across = -2; across <= 2; across++)
                    {
                        var p = at + normal * (across * .06 * frame.PixelsPerMetre);
                        int x = (int)Math.Floor(p.X + .5), y = (int)Math.Floor(p.Y + .5);
                        if (x < 0 || y < 0 || x >= evidence.Width || y >= evidence.Height) continue;
                        int index = y * evidence.Width + x;
                        maximum = Math.Max(maximum, Math.Max(evidence.WallProbability.Span[index],
                            Math.Max(evidence.DoorProbability.Span[index], evidence.WindowProbability.Span[index])));
                    }
                    probability += maximum / 255.0;
                }
                supportedLength += wall.Length * probability / (count + 1);
                wallLength += wall.Length;
            }
            support = supportedLength / Math.Max(.001, wallLength);
        }

        static double Covered(InkSpan source, IReadOnlyList<InkSpan> targets)
        {
            if (source.Length <= 1e-8) return 0;
            var unit = (source.B - source.A) * (1 / source.Length);
            var intervals = new List<(double start, double end)>();
            foreach (var target in targets)
            {
                var delta = target.B - target.A;
                if (Math.Abs(delta.X * unit.Y - delta.Y * unit.X) > .01 * target.Length) continue;
                var a = target.A - source.A;
                var b = target.B - source.A;
                if (Math.Max(Math.Abs(a.X * unit.Y - a.Y * unit.X),
                    Math.Abs(b.X * unit.Y - b.Y * unit.X)) > .11) continue;
                double t0 = a.X * unit.X + a.Y * unit.Y, t1 = b.X * unit.X + b.Y * unit.Y;
                intervals.Add((Math.Max(0, Math.Min(t0, t1)), Math.Min(source.Length, Math.Max(t0, t1))));
            }
            double end = 0, covered = 0;
            foreach (var interval in intervals.OrderBy(span => span.start))
            {
                covered += Math.Max(0, interval.end - Math.Max(end, interval.start));
                end = Math.Max(end, interval.end);
            }
            return covered;
        }

        static double Area(IReadOnlyList<PlanCoordinate> loop)
        {
            double area = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % loop.Count];
                area += a.X * b.Y - b.X * a.Y;
            }
            return Math.Abs(area) * .5;
        }

        static List<PlanCoordinate> Clip(IReadOnlyList<PlanCoordinate> loop, Func<PlanCoordinate, double> distance)
        {
            var result = new List<PlanCoordinate>();
            if (loop.Count == 0) return result;
            var previous = loop[loop.Count - 1];
            double before = distance(previous);
            foreach (var point in loop)
            {
                double after = distance(point);
                if ((before >= 0) != (after >= 0))
                    result.Add(previous + (point - previous) * (before / (before - after)));
                if (after >= 0) result.Add(point);
                previous = point;
                before = after;
            }
            return result;
        }

        static bool Inside(IReadOnlyList<PlanCoordinate> loop, PlanCoordinate point)
        {
            bool inside = false;
            for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
            {
                var a = loop[i];
                var b = loop[j];
                if ((a.Y > point.Y) != (b.Y > point.Y) &&
                    point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            return inside;
        }
    }
}
