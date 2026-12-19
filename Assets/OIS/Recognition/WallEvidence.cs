using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ois.Recognition
{
    internal static class WallEvidence
    {
        internal const int MaximumLines = 180;
        const int MaximumTracks = 2200;

        internal readonly struct Interval
        {
            public double Start { get; }
            public double End { get; }
            public double Length => End - Start;
            public Interval(double start, double end) { Start = start; End = end; }
            public double Overlap(Interval other) => Math.Max(0, Math.Min(End, other.End) - Math.Max(Start, other.Start));
        }

        sealed class Track
        {
            public bool Used { get; set; }
            public int First { get; }
            public int Last { get; private set; }
            public double Centre => (First + Last) * .5;
            public double Thickness => Last - First + 1;
            public Interval Latest => runs[runs.Count - 1];
            public Interval Extent
            {
                get
                {
                    var mid = runs.OrderByDescending(run => run.Length).Take((runs.Count + 1) / 2).ToArray();
                    return new Interval(mid.Average(run => run.Start), mid.Average(run => run.End));
                }
            }

            readonly List<Interval> runs = new();
            public Track(int row, Interval run) { First = row; Extend(row, run); }
            public void Extend(int row, Interval run) { Last = row; runs.Add(run); }
        }

        sealed class Rail
        {
            public double Centre { get; }
            public double Thickness { get; }
            public List<Interval> Spans { get; }
            public bool Paired { get; set; }
            public Rail(double centre, double thickness, IEnumerable<Interval> spans)
            {
                Centre = centre;
                Thickness = thickness;
                Spans = Merge(spans, 0);
            }
        }

        internal sealed class Line
        {
            public bool Horizontal { get; }
            public double Centre { get; }
            public double Thickness { get; }
            public Interval Extent { get; }
            public IReadOnlyList<Interval> Ink { get; }
            public Line(bool horizontal, double centre, double thickness, List<Interval> ink)
            {
                Horizontal = horizontal;
                Centre = centre;
                Thickness = thickness;
                Extent = new Interval(ink[0].Start, ink[ink.Count - 1].End);
                Ink = ink;
            }
        }

        public static List<Line> Extract(RecognitionMask mask, bool horizontal, CancellationToken cancellation,
            bool filledWallStock = false, double minimumStockRun = .06, Action<string> diagnostics = null,
            bool strongDark = false)
        {
            var tracks = TraceRuns(mask, horizontal, cancellation, filledWallStock, minimumStockRun, strongDark);
            if (tracks == null) return RetryStock();
            var ppm = mask.PixelsPerMetre;
            var measured = tracks.Where(track => track.Thickness <= Math.Max(2, .40 * ppm) &&
                    (!filledWallStock || track.Thickness >= Math.Max(3, .055 * ppm)))
                .Select(track => new Rail(track.Centre, track.Thickness, new[] { track.Extent })).ToArray();
            if (filledWallStock)
            {
                // A square cut through a perpendicular wall is not evidence
                // for a new long wall axis. Short jambs need an independent,
                // elongated collinear wall segment or a pair of window rails
                // between two pieces of stock before they can support it.
                var elongated = measured.Where(rail =>
                    rail.Spans[0].Length >= Math.Max(.38 * ppm, 3 * rail.Thickness)).ToArray();
                measured = measured.Where(rail => elongated.Contains(rail) || elongated.Any(anchor =>
                    Math.Abs(anchor.Centre - rail.Centre) <= Math.Max(1.5, .045 * ppm) &&
                    Math.Max(anchor.Spans[0].Start - rail.Spans[0].End,
                        rail.Spans[0].Start - anchor.Spans[0].End) <= 1.65 * ppm) ||
                    measured.Any(other => Math.Abs(other.Centre - rail.Centre) <= Math.Max(1.2, .028 * ppm) &&
                        HasGlazing(rail, other))).ToArray();

                bool HasGlazing(Rail a, Rail b)
                {
                    var left = a.Spans[0];
                    var right = b.Spans[0];
                    var gap = new Interval(Math.Min(left.End, right.End), Math.Max(left.Start, right.Start));
                    return gap.Length >= .42 * ppm && gap.Length <= 2.65 * ppm &&
                        WindowStripes(mask, horizontal, a.Centre, a.Thickness, gap);
                }
            }
            var rails = Collinear(measured, Math.Max(1.2, .028 * ppm));
            var walls = new List<Rail>();
            for (int i = 0; i < rails.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var a = rails[i];
                if (a.Paired || a.Thickness > Math.Max(2, .07 * ppm)) continue;
                Rail partner = null;
                double best = 0;
                for (int j = i + 1; j < rails.Count; j++)
                {
                    var b = rails[j];
                    var separation = b.Centre - a.Centre;
                    if (separation > .36 * ppm) break;
                    if (b.Paired || b.Thickness > Math.Max(2, .07 * ppm) ||
                        separation < Math.Max(2.2, .075 * ppm)) continue;
                    var aLength = a.Spans.Sum(span => span.Length);
                    var bLength = b.Spans.Sum(span => span.Length);
                    var overlap = a.Spans.Sum(x => b.Spans.Sum(y => x.Overlap(y)));
                    // The two sides need comparable coverage. This rules out most short
                    // strokes in a window or a dimension string alongside one wall face.
                    if (overlap < Math.Max(.46 * ppm, .64 * Math.Max(aLength, bLength)) &&
                        !(overlap >= .46 * ppm && overlap >= .89 * Math.Min(aLength, bLength)
                          && Math.Abs(aLength - bLength) <= .68 * ppm)) continue;
                    var score = overlap - separation * .15;
                    if (score <= best) continue;
                    best = score;
                    partner = b;
                }
                if (partner == null) continue;
                a.Paired = partner.Paired = true;
                // Either face can remain readable when noise or a crossing symbol
                // obscures the other. Window cues are read from the wall cross section.
                walls.Add(new Rail((a.Centre + partner.Centre) * .5,
                    partner.Centre - a.Centre + (a.Thickness + partner.Thickness) * .5,
                    a.Spans.Concat(partner.Spans)));
            }
            walls.AddRange(rails.Where(r => !r.Paired));
            var lines = new List<Line>();
            foreach (var wall in Collinear(walls, Math.Max(1.2, .045 * ppm)))
            {
                var spans = Merge(wall.Spans, .12 * ppm);
                var section = new List<Interval>();
                for (int i = 0; i < spans.Count; i++)
                {
                    var span = spans[i];
                    if (i > 0 && !Connected(i))
                    {
                        lines.Add(new Line(horizontal, wall.Centre, wall.Thickness, section));
                        section = new List<Interval>();
                    }
                    section.Add(span);
                }
                if (section.Count > 0) lines.Add(new Line(horizontal, wall.Centre, wall.Thickness, section));
                if (lines.Count > MaximumLines) return RetryStock();

                bool Connected(int i)
                {
                    double length = spans[i].Start - spans[i - 1].End;
                    if (length > 2.65 * ppm) return false;
                    if (length <= 1.8 * (spans[i - 1].Length + spans[i].Length)) return true;
                    // A jamb shared by adjacent openings can be very short.
                    // Check for glazing in this gap or either neighbouring one.
                    if (!filledWallStock) return false;
                    for (int j = Math.Max(1, i - 1); j <= Math.Min(spans.Count - 1, i + 1); j++)
                    {
                        var gap = new Interval(spans[j - 1].End, spans[j].Start);
                        if (gap.Length >= .42 * ppm && gap.Length <= 2.65 * ppm &&
                            WindowStripes(mask, horizontal, wall.Centre, wall.Thickness, gap)) return true;
                    }
                    return false;
                }
            }
            return lines.Where(line => !lines.Any(wall => IsWallFringe(line, wall, ppm))).ToList();

            List<Line> RetryStock()
            {
                if (!filledWallStock || minimumStockRun >= .16) return null;
                diagnostics?.Invoke("stock-cap-retry=" + (horizontal ? "horizontal" : "vertical") +
                    "; minimumRunMetres=0.16; strongDark=" + strongDark);
                return Extract(mask, horizontal, cancellation, true, .16, diagnostics, strongDark);
            }
        }

        static bool IsWallFringe(Line line, Line wall, double ppm) =>
            line.Thickness < .065 * ppm && wall.Thickness >= .11 * ppm &&
            Math.Abs(line.Centre - wall.Centre) <= .60 * wall.Thickness + 1 &&
            line.Ink.Sum(a => wall.Ink.Sum(a.Overlap)) >= .50 * line.Ink.Sum(span => span.Length);

        public static List<Line> ReinforceStock(IReadOnlyList<Line> stock, IReadOnlyList<Line> complete,
            double pixelsPerMetre)
        {
            var result = new List<Line>();
            foreach (var line in stock)
            {
                // Thin window rails and jambs may bridge a large aperture, but
                // they must align with wall stock seen independently nearby.
                // Do not reinstate unrelated dimension chains or furniture.
                var alongWall = complete.Where(candidate =>
                    Math.Abs(candidate.Centre - line.Centre) <= Math.Max(1.5,
                        line.Thickness * .5 + .04 * pixelsPerMetre) &&
                    line.Ink.Sum(a => candidate.Ink.Sum(a.Overlap)) >=
                        Math.Min(.50 * pixelsPerMetre, .50 * line.Ink.Sum(a => a.Length)));
                double start = line.Extent.Start - .095 * pixelsPerMetre;
                double end = line.Extent.End + .095 * pixelsPerMetre;
                var infill = alongWall.SelectMany(candidate => candidate.Ink).Select(span =>
                    new Interval(Math.Max(start, span.Start), Math.Min(end, span.End))).Where(span => span.Length > 0);
                // A rail can fill an aperture between observed stock pieces,
                // but cannot extrude a short jamb into a furniture partition.
                var spans = Merge(line.Ink.Concat(infill),
                    .12 * pixelsPerMetre);
                result.Add(new Line(line.Horizontal, line.Centre, line.Thickness, spans));
            }
            return result;
        }

        static List<Track> TraceRuns(RecognitionMask mask, bool horizontal, CancellationToken cancellation,
            bool filledWallStock, double minimumStockRun, bool strongDark)
        {
            int rows = horizontal ? mask.Height : mask.Width;
            int columns = horizontal ? mask.Width : mask.Height;
            double ppm = mask.PixelsPerMetre;
            // A short, thick jamb can close a small store even though it is
            // shorter than an ordinary line candidate. Its physical thickness
            // must still pass the filled-stock filter before graph creation.
            int minRun = Math.Max(4, (int)Math.Ceiling((filledWallStock ? minimumStockRun : .38) * ppm));
            double minimumThickness = filledWallStock ? Math.Max(3, .055 * ppm) : 0;
            double endpointContinuity = Math.Max(2, .08 * ppm);
            int speckle = Math.Max(1, (int)Math.Ceiling(.024 * ppm));
            var active = new List<Track>();
            var ended = new List<Track>();
            for (int row = 0; row < rows; row++)
            {
                cancellation.ThrowIfCancellationRequested();
                var next = new List<Track>();
                int start = -1, last = -1;
                for (int column = 0; column <= columns; column++)
                {
                    if (column < columns && mask.At(horizontal, column, row, strongDark))
                    {
                        if (start < 0) start = column;
                        last = column;
                    }
                    else if (start >= 0 && (column - last > speckle || column == columns))
                    {
                        if (last + 1 - start >= minRun)
                        {
                            var run = new Interval(start - .5, last + .5);
                            Track match = null;
                            double best = 0;
                            double observedCornerAllowance = -1;
                            foreach (var track in active)
                            {
                                var overlap = track.Latest.Overlap(run);
                                if (track.Used || overlap < .52 * Math.Max(track.Latest.Length, run.Length) || overlap <= best)
                                    continue;
                                // Overlap alone can swallow a tee's horizontal
                                // branch into the long vertical wall cross section.
                                // Split when a run endpoint moves physically far;
                                // collinear grouping later reunites real wall pieces.
                                double jump = Math.Max(Math.Abs(track.Latest.Start - run.Start),
                                    Math.Abs(track.Latest.End - run.End));
                                if (jump > endpointContinuity)
                                {
                                    if (observedCornerAllowance < 0)
                                        observedCornerAllowance = CornerAllowance(mask, horizontal, row, run, strongDark);
                                    if (jump > Math.Max(endpointContinuity, observedCornerAllowance)) continue;
                                }
                                best = overlap;
                                match = track;
                            }
                            if (match == null) match = new Track(row, run);
                            else { match.Used = true; match.Extend(row, run); }
                            next.Add(match);
                        }
                        start = -1;
                    }
                }
                ended.AddRange(active.Where(track => !track.Used && track.Thickness >= minimumThickness));
                foreach (var track in next) track.Used = false;
                if (ended.Count + next.Count > MaximumTracks) return null;
                active = next;
            }
            ended.AddRange(active.Where(track => track.Thickness >= minimumThickness));
            return ended;
        }

        static double CornerAllowance(RecognitionMask mask, bool horizontal, int across, Interval run, bool strongDark)
        {
            int maximum = Math.Max(2, (int)Math.Ceiling(.40 * mask.PixelsPerMetre));
            double widest = 0;
            for (int sample = 1; sample <= 3; sample++)
            {
                double fraction = sample * .25;
                int along = (int)Math.Round(run.Start + run.Length * fraction);
                if (!mask.At(horizontal, along, across, strongDark)) continue;
                int low = across, high = across;
                while (across - low <= maximum && mask.At(horizontal, along, low - 1, strongDark)) low--;
                while (high - across <= maximum && mask.At(horizontal, along, high + 1, strongDark)) high++;
                int thickness = high - low + 1;
                // A perpendicular branch can be arbitrarily long in this
                // direction; it cannot provide a plausible wall-width cue.
                if (thickness > maximum) continue;
                widest = Math.Max(widest, thickness);
            }
            return Math.Min(.20 * mask.PixelsPerMetre, widest * .5 + 1);
        }

        static List<Rail> Collinear(IEnumerable<Rail> source, double tolerance)
        {
            var ordered = source.OrderBy(rail => rail.Centre).ToArray();
            var output = new List<Rail>();
            int start = 0;
            while (start < ordered.Length)
            {
                int end = start + 1;
                while (end < ordered.Length && ordered[end].Centre - ordered[start].Centre <= tolerance) end++;
                var group = ordered.Skip(start).Take(end - start).ToArray();
                double length = 0, weighted = 0;
                foreach (var rail in group)
                {
                    var weight = rail.Spans.Sum(span => span.Length);
                    length += weight;
                    weighted += weight * rail.Centre;
                }
                output.Add(new Rail(weighted / length, group.Max(rail => rail.Thickness), group.SelectMany(rail => rail.Spans)));
                start = end;
            }
            return output;
        }

        static List<Interval> Merge(IEnumerable<Interval> input, double tolerance)
        {
            var output = new List<Interval>();
            foreach (var next in input.OrderBy(span => span.Start))
            {
                int last = output.Count - 1;
                if (last < 0 || next.Start - output[last].End > tolerance) output.Add(next);
                else output[last] = new Interval(output[last].Start, Math.Max(output[last].End, next.End));
            }
            return output;
        }

        internal static bool WindowStripes(RecognitionMask mask, bool horizontal, double axis, double thickness, Interval gap)
        {
            int centre = (int)Math.Round(axis);
            int start = (int)Math.Ceiling(gap.Start + .17 * gap.Length);
            int end = (int)Math.Floor(gap.End - .17 * gap.Length);
            int rows = (int)Math.Ceiling(Math.Max(2, Math.Min(.12 * mask.PixelsPerMetre, thickness * .52 + 1)));
            int stripeCount = 0;
            bool previous = false;
            for (int row = centre - rows; row <= centre + rows; row++)
            {
                int hits = 0;
                for (int column = start; column <= end; column++)
                    if (mask.SymbolAt(horizontal, column, row)) hits++;
                bool stripe = hits >= .76 * Math.Max(1, end - start + 1);
                if (stripe && !previous) stripeCount++;
                previous = stripe;
            }
            return stripeCount >= 2;
        }

        public static ProposedOpeningKind OpeningKind(RecognitionMask mask, Line wall, Interval gap)
        {
            double ppm = mask.PixelsPerMetre;
            int centre = (int)Math.Round(wall.Centre);
            if (WindowStripes(mask, wall.Horizontal, wall.Centre, wall.Thickness, gap)) return ProposedOpeningKind.Window;
            int near = Math.Max(2, (int)Math.Ceiling(wall.Thickness / 2 + ppm * .03));
            int far = (int)Math.Floor(gap.Length * .85);
            if (gap.Length > 1.65 * ppm || far - near < .32 * ppm) return ProposedOpeningKind.Unclassified;
            foreach (double jamb in new[] { gap.Start, gap.End })
            foreach (int side in new[] { -1, 1 })
            for (int column = (int)Math.Floor(jamb - .07 * ppm); column <= (int)Math.Ceiling(jamb + .07 * ppm); column++)
            {
                int hits = 0;
                for (int distance = near; distance <= far; distance++)
                    if (mask.SymbolAt(wall.Horizontal, column, centre + side * distance)) hits++;
                if (hits >= .77 * (far - near + 1)) return ProposedOpeningKind.Door;
            }
            return ProposedOpeningKind.Unclassified;
        }

        // A swinging leaf can be drawn obliquely instead of square to the wall.
        // Require matching leaves for a wide double door. For a single door next
        // to glazing, stop the cut at the rails so it excludes the fixed panel.
        internal static bool TrySwingDoor(RecognitionMask mask, Line wall, Interval gap, out Interval door)
        {
            door = gap;
            double ppm = mask.PixelsPerMetre;
            if (gap.Length < .60 * ppm || gap.Length > 2.65 * ppm) return false;
            foreach (int side in new[] { -1, 1 })
            {
                if (gap.Length >= 1.2 * ppm &&
                    Leaf(gap.Start, 1, side, gap.Length / 2) && Leaf(gap.End, -1, side, gap.Length / 2))
                    return true;
                foreach (int direction in new[] { 1, -1 })
                {
                    double hinge = direction > 0 ? gap.Start : gap.End;
                    double far = direction > 0 ? gap.End : gap.Start;
                    int panel = 0;
                    int axis = (int)Math.Round(wall.Centre);
                    while (panel < gap.Length - .55 * ppm)
                    {
                        int along = (int)Math.Round(far - direction * (panel + .5));
                        if (!mask.SymbolAt(wall.Horizontal, along, axis) &&
                            !mask.SymbolAt(wall.Horizontal, along, axis - 1) &&
                            !mask.SymbolAt(wall.Horizontal, along, axis + 1)) break;
                        panel++;
                    }
                    if (panel < .20 * ppm || gap.Length - panel > 1.65 * ppm) continue;
                    double jamb = far - direction * panel;
                    var glass = new Interval(Math.Min(jamb, far), Math.Max(jamb, far));
                    if (!WindowStripes(mask, wall.Horizontal, wall.Centre, wall.Thickness, glass) ||
                        !Leaf(hinge, direction, side, gap.Length - panel)) continue;
                    door = new Interval(Math.Min(hinge, jamb), Math.Max(hinge, jamb));
                    return true;
                }
            }
            return false;

            bool Leaf(double hinge, int direction, int side, double length)
            {
                for (int degrees = 25; degrees <= 65; degrees += 5)
                {
                    double radians = degrees * Math.PI / 180;
                    double dx = direction * Math.Cos(radians), dy = side * Math.Sin(radians);
                    int hits = 0, samples = 0;
                    for (int step = (int)Math.Ceiling(.22 * length); step <= .92 * length; step++)
                    {
                        int x = (int)Math.Round(hinge + step * dx);
                        int y = (int)Math.Round(wall.Centre + side * wall.Thickness * .5 + step * dy);
                        samples++;
                        // A broad fill or a thick crossing wall is not a leaf.
                        if (mask.SymbolAt(wall.Horizontal, x, y - 3) && mask.SymbolAt(wall.Horizontal, x, y + 3)) continue;
                        if (mask.SymbolAt(wall.Horizontal, x, y) || mask.SymbolAt(wall.Horizontal, x, y - 1) ||
                            mask.SymbolAt(wall.Horizontal, x, y + 1)) hits++;
                    }
                    if (samples >= 8 && hits >= .78 * samples) return true;
                }
                return false;
            }
        }

        // A window drawn with narrow rails can look continuous in plan projection.
        // Read its cross section: the two ink bands sit inside the thicker wall
        // section, leaving clear margins at the wall faces and a clear band between.
        public static IEnumerable<Interval> InsetWindowRails(RecognitionMask mask, Line wall, double start, double end)
        {
            if (wall.Thickness < 8) yield break;
            int first = (int)Math.Ceiling(start), last = (int)Math.Floor(end);
            int lo = (int)Math.Ceiling(wall.Centre - .57 * wall.Thickness);
            int hi = (int)Math.Floor(wall.Centre + .57 * wall.Thickness);
            double innerLimit = .385 * wall.Thickness + .45;
            int minLength = (int)Math.Ceiling(.46 * mask.PixelsPerMetre);
            int maxSkip = Math.Max(2, (int)(.045 * mask.PixelsPerMetre));
            int flankReach = Math.Max(3, (int)Math.Ceiling(.09 * mask.PixelsPerMetre));
            int entry = -1, exit = -1, count = 0;
            for (int along = first; along <= last + maxSkip + 1; along++)
            {
                if (along <= last && PairedInk(along))
                {
                    if (entry < 0) entry = along;
                    exit = along;
                    count++;
                    continue;
                }
                if (entry < 0 || along - exit <= maxSkip) continue;
                int length = exit - entry + 1;
                // Both jambs must give way to broader wall stock. Two faces of
                // a thinner partition or rails bordering an open door are
                // otherwise indistinguishable from the inside of a window.
                if (length >= minLength && count >= .82 * length &&
                    HasWallFace(entry, -1) && HasWallFace(exit, 1))
                    yield return new Interval(entry - .5, exit + .5);
                entry = -1;
                count = 0;
            }

            bool PairedInk(int along)
            {
                int runs = 0, lowerEnd = 0, upperStart = 0;
                bool previous = false;
                for (int row = lo; row <= hi; row++)
                {
                    bool hit = mask.At(wall.Horizontal, along, row);
                    if (hit)
                    {
                        if (Math.Abs(row - wall.Centre) > innerLimit) return false;
                        if (!previous && ++runs == 2) upperStart = row;
                        if (runs == 1) lowerEnd = row;
                    }
                    previous = hit;
                }
                return runs == 2 && lowerEnd < wall.Centre && upperStart > wall.Centre;
            }

            bool HasWallFace(int boundary, int direction)
            {
                int hits = 0;
                for (int offset = 1; offset <= flankReach; offset++)
                {
                    int along = boundary + offset * direction;
                    bool lowerFace = false, upperFace = false;
                    for (int row = lo; row < wall.Centre - innerLimit; row++)
                        if (mask.At(wall.Horizontal, along, row)) { lowerFace = true; break; }
                    for (int row = hi; row > wall.Centre + innerLimit; row--)
                        if (mask.At(wall.Horizontal, along, row)) { upperFace = true; break; }
                    if (lowerFace && upperFace && ++hits >= 2) return true;
                }
                return false;
            }
        }
    }
}
