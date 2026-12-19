using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ois.Recognition
{
    // Physical-wall decoder for the OIS oriented-junction channel contract.
    // Direction bits are right=1, down=2, left=4, up=8 in top-down image space.
    // Channels 13..16 are opening endpoints facing right, left, down, up.
    internal static class StructuralJunctionCandidate
    {
        const int MaximumPeaksPerChannel = 100;
        const int MaximumConnectionTests = 4096;
        static readonly int[] Directions =
        {
            2, 4, 8, 1,           // I: down, left, up, right
            12, 9, 3, 6,         // L: up-left, up-right, right-down, down-left
            7, 14, 13, 11, 15    // T missing up/right/down/left; X
        };

        sealed class Peak
        {
            public int GridX, GridY, Channel, Confidence;
            public PlanCoordinate Point;
            public readonly int[] Neighbors = { -1, -1, -1, -1 };
        }

        readonly struct Edge
        {
            public int A { get; }
            public int B { get; }
            public bool Horizontal { get; }
            public Edge(int a, int b, bool horizontal) { A = a; B = b; Horizontal = horizontal; }
        }

        public sealed class Context
        {
            public RecognitionMask Mask { get; }
            public IReadOnlyList<WallEvidence.Line> Horizontal { get; }
            public IReadOnlyList<WallEvidence.Line> Vertical { get; }
            internal Context(RecognitionMask mask, List<WallEvidence.Line> horizontal, List<WallEvidence.Line> vertical)
            { Mask = mask; Horizontal = horizontal; Vertical = vertical; }
        }

        public static bool TryExtract(PlanStructuralEvidence evidence, RecognitionMask source,
            CancellationToken cancellation, out Context context, Action<string> diagnostics = null)
        {
            context = null;
            var grid = evidence.Heatmaps;
            if (grid == null) return false;
            var points = new List<Peak>();
            for (int channel = 0; channel < 13; channel++)
                points.AddRange(Peaks(grid, channel, source, cancellation, null));
            if (points.Count < 4) return false;
            double gridStep = Math.Max((double)grid.SourceWidth / grid.GridWidth, (double)grid.SourceHeight / grid.GridHeight);
            double gap = 10 * gridStep;
            int tests = 0;
            for (int i = 0; i < points.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int direction = 0; direction < 4; direction++)
                {
                    if ((Directions[points[i].Channel] & (1 << direction)) == 0) continue;
                    var eligible = new List<(int index, double distance)>();
                    for (int j = 0; j < points.Count; j++)
                    {
                        if (j == i || (Directions[points[j].Channel] & (1 << ((direction + 2) % 4))) == 0) continue;
                        if (Facing(points[i].Point, points[j].Point, direction, gap, .15 * source.PixelsPerMetre, out double distance))
                            eligible.Add((j, distance));
                    }
                    foreach (var next in eligible.OrderBy(item => item.distance))
                    {
                        if (++tests > MaximumConnectionTests)
                        {
                            diagnostics?.Invoke("junction-cap=connection-tests");
                            return false;
                        }
                        if (!Supported(evidence, source, points[i].Point, points[next.index].Point, gridStep)) continue;
                        points[i].Neighbors[direction] = next.index;
                        break;
                    }
                }
            }
            var edges = new List<Edge>();
            for (int i = 0; i < points.Count; i++)
            for (int direction = 0; direction < 4; direction++)
            {
                int other = points[i].Neighbors[direction];
                if (other <= i || points[other].Neighbors[(direction + 2) % 4] != i) continue;
                edges.Add(new Edge(i, other, direction % 2 == 0));
            }
            if (edges.Count < 4 || edges.Count > 360) return false;
            // Align each connected same-axis group. A junction shared by a
            // horizontal and vertical segment keeps both coordinate constraints.
            Align(points, edges, horizontal: true);
            Align(points, edges, horizontal: false);
            var horizontal = new List<WallEvidence.Line>();
            var vertical = new List<WallEvidence.Line>();
            foreach (var group in edges.GroupBy(edge => (edge.Horizontal,
                Across: edge.Horizontal ? points[edge.A].Point.Y : points[edge.A].Point.X)))
            {
                var spans = new List<WallEvidence.Interval>();
                var widths = new List<double>();
                foreach (var edge in group)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var a = points[edge.A].Point;
                    var b = points[edge.B].Point;
                    if (!Supported(evidence, source, a, b, gridStep)) continue;
                    double start = edge.Horizontal ? Math.Min(a.X, b.X) : Math.Min(a.Y, b.Y);
                    double end = edge.Horizontal ? Math.Max(a.X, b.X) : Math.Max(a.Y, b.Y);
                    spans.Add(new WallEvidence.Interval(start, end));
                    widths.Add(Thickness(evidence, source, a, b, gridStep));
                }
                if (spans.Count == 0) continue;
                var merged = Merge(spans, Math.Max(1, .04 * source.PixelsPerMetre));
                var line = new WallEvidence.Line(group.Key.Horizontal, group.Key.Across, widths.Max(), merged);
                (group.Key.Horizontal ? horizontal : vertical).Add(line);
            }
            if (horizontal.Count < 2 || vertical.Count < 2 ||
                horizontal.Count > WallEvidence.MaximumLines || vertical.Count > WallEvidence.MaximumLines) return false;
            diagnostics?.Invoke($"junctions={points.Count}; supported-links={edges.Count}; wall-axes={horizontal.Count + vertical.Count}");
            context = new Context(source, horizontal, vertical);
            return true;
        }

        public static void ProjectOpenings(RoomGraph graph, PlanStructuralEvidence evidence, Context context,
            RecognitionFrame frame, CancellationToken cancellation)
        {
            LearnedWallCandidate.ProjectOpenings(graph, evidence, frame, cancellation);
            if (graph.Rooms.Count == 0 || evidence.Heatmaps == null) return;
            var grid = evidence.Heatmaps;
            double step = Math.Max((double)grid.SourceWidth / grid.GridWidth, (double)grid.SourceHeight / grid.GridHeight);
            var hosts = graph.Walls.Select(wall =>
                (wall, a: context.Mask.SourceToMask(frame.MetresToSource(wall.Start)),
                    b: context.Mask.SourceToMask(frame.MetresToSource(wall.End)))).ToArray();
            bool OnWall(int x, int y)
            {
                var point = context.Mask.SourceToMask(grid.SourcePoint(x, y));
                return hosts.Any(host => Distance(point, host.a, host.b) <= 5 * step);
            }
            var openingPoints = new List<Peak>();
            // Endpoint traversal order: down, left, up, right.
            foreach (int channel in new[] { 15, 14, 16, 13 })
                openingPoints.AddRange(Peaks(grid, channel, context.Mask, cancellation, OnWall));
            var proposals = new List<(int first, int second, ProposedOpening opening, double confidence)>();
            for (int i = 0; i < openingPoints.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                int direction = EndpointDirection(openingPoints[i].Channel);
                var candidates = openingPoints.Select((point, index) => (point, index))
                    .Where(item => item.index != i && EndpointDirection(item.point.Channel) == (direction + 2) % 4 &&
                        Facing(openingPoints[i].Point, item.point.Point, direction, 10 * step, .20 * frame.PixelsPerMetre, out _))
                    .OrderBy(item => (item.point.Point - openingPoints[i].Point).Length);
                foreach (var other in candidates)
                {
                    // Evaluate each undirected pair once. Endpoint selection is
                    // global, so a weak early peak cannot consume a stronger
                    // aperture merely because its directional layer came first.
                    if (other.index <= i) continue;
                    var a = openingPoints[i].Point;
                    var b = other.point.Point;
                    bool horizontal = direction % 2 == 0;
                    var host = hosts.Where(item => (Math.Abs(item.b.X - item.a.X) > Math.Abs(item.b.Y - item.a.Y)) == horizontal &&
                        Distance(a, item.a, item.b) <= 5 * step && Distance(b, item.a, item.b) <= 5 * step)
                        .OrderBy(item => Distance(a, item.a, item.b) + Distance(b, item.a, item.b)).FirstOrDefault();
                    if ((host.b - host.a).Length < 1) continue;
                    a = OnSegment(a, host.a, host.b);
                    b = OnSegment(b, host.a, host.b);
                    if ((b - a).Length < .30 * frame.PixelsPerMetre) continue;
                    double door = Mean(evidence.DoorProbability, evidence, context.Mask, a, b, step);
                    double window = Mean(evidence.WindowProbability, evidence, context.Mask, a, b, step);
                    if (Math.Max(door, window) < 51) continue;
                    var start = context.Mask.ToMetres(a.X, a.Y, frame.SourceOrigin);
                    var end = context.Mask.ToMetres(b.X, b.Y, frame.SourceOrigin);
                    var opening = new ProposedOpening(door >= window ? ProposedOpeningKind.Door : ProposedOpeningKind.Window, start, end);
                    double confidence = Math.Max(door, window) *
                        Math.Min(openingPoints[i].Confidence, other.point.Confidence);
                    proposals.Add((i, other.index, opening, confidence));
                }
            }
            var used = new HashSet<int>();
            var selected = new List<ProposedOpening>();
            foreach (var proposal in proposals.OrderByDescending(item => item.confidence)
                .ThenBy(item => (item.opening.End - item.opening.Start).Length)
                .ThenBy(item => item.first).ThenBy(item => item.second))
            {
                cancellation.ThrowIfCancellationRequested();
                if (used.Contains(proposal.first) || used.Contains(proposal.second) ||
                    selected.Any(opening => SameHostAperture(opening, proposal.opening))) continue;
                used.Add(proposal.first); used.Add(proposal.second);
                selected.Add(proposal.opening);
                // Raw icon extents and oriented endpoints are two estimates of
                // the same cut. Compare their wall intervals, not similar length
                // or centre; nested extents can differ substantially in length.
                graph.Openings.RemoveAll(opening => SameHostAperture(opening, proposal.opening));
            }
            graph.Openings.AddRange(selected);
            if (graph.Openings.Count > 128)
            {
                graph.Rooms.Clear(); graph.Walls.Clear(); graph.Openings.Clear();
                graph.Issues.Add(RecognitionIssue.ExcessLinework);
            }
        }

        internal static bool SameHostAperture(ProposedOpening a, ProposedOpening b)
        {
            var delta = a.End - a.Start;
            double length = delta.Length, otherLength = (b.End - b.Start).Length;
            if (length < 1e-8 || otherLength < 1e-8) return false;
            var axis = delta * (1 / length);
            var other = b.End - b.Start;
            if (Math.Abs(axis.X * other.Y - axis.Y * other.X) > .01 * otherLength) return false;
            var start = b.Start - a.Start; var end = b.End - a.Start;
            // Both estimates have already been snapped to a host wall. Keep
            // distinct nearby parallel walls and perpendicular corner cues.
            if (Math.Max(Math.Abs(start.X * axis.Y - start.Y * axis.X),
                Math.Abs(end.X * axis.Y - end.Y * axis.X)) > .025) return false;
            double lo = Math.Min(start.X * axis.X + start.Y * axis.Y, end.X * axis.X + end.Y * axis.Y);
            double hi = Math.Max(start.X * axis.X + start.Y * axis.Y, end.X * axis.X + end.Y * axis.Y);
            return Math.Min(length, hi) - Math.Max(0, lo) > .40 * Math.Min(length, otherLength);
        }

        static int EndpointDirection(int channel) => channel == 13 ? 0 : channel == 15 ? 1 : channel == 14 ? 2 : 3;

        static List<Peak> Peaks(PlanStructuralHeatmaps grid, int channel, RecognitionMask source,
            CancellationToken cancellation, Func<int, int, bool> hostMask)
        {
            int width = grid.GridWidth, height = grid.GridHeight, size = width * height, offset = channel * size;
            var values = grid.Values.Span;
            var maxima = new List<int>();
            for (int y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x, value = values[offset + index];
                    if (value <= 51 || (hostMask != null && !hostMask(x, y))) continue;
                    if ((x > 0 && values[offset + index - 1] > value && (hostMask == null || hostMask(x - 1, y))) ||
                        (x + 1 < width && values[offset + index + 1] > value && (hostMask == null || hostMask(x + 1, y))) ||
                        (y > 0 && values[offset + index - width] > value && (hostMask == null || hostMask(x, y - 1))) ||
                        (y + 1 < height && values[offset + index + width] > value && (hostMask == null || hostMask(x, y + 1)))) continue;
                    maxima.Add(index);
                    if (maxima.Count > 65536) return new List<Peak>();
                }
            }
            // Cannot capture ReadOnlySpan in the comparison closure.
            var ordered = maxima.Select(index => (index, value: (int)grid.Values.Span[offset + index]))
                .OrderByDescending(item => item.value).ThenBy(item => item.index);
            var suppressed = new bool[size];
            var result = new List<Peak>();
            foreach (var item in ordered)
            {
                if (suppressed[item.index]) continue;
                int x = item.index % width, y = item.index / width;
                result.Add(new Peak { GridX = x, GridY = y, Channel = channel, Confidence = item.value,
                    Point = source.SourceToMask(grid.SourcePoint(x, y)) });
                if (result.Count == MaximumPeaksPerChannel) break;
                // Suppress the descending connected response, not only a
                // small box. Keep this iterative to bound stack use on a
                // broad quantized peak.
                var flood = new Stack<int>();
                flood.Push(item.index);
                suppressed[item.index] = true;
                while (flood.Count > 0)
                {
                    int at = flood.Pop(), px = at % width, py = at / width;
                    int value = grid.Values.Span[offset + at];
                    for (int direction = 0; direction < 4; direction++)
                    {
                        int nx = px + (direction == 0 ? 1 : direction == 2 ? -1 : 0);
                        int ny = py + (direction == 1 ? 1 : direction == 3 ? -1 : 0);
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        int next = ny * width + nx, nextValue = grid.Values.Span[offset + next];
                        if (suppressed[next] || nextValue <= 51 || nextValue > value ||
                            (hostMask != null && !hostMask(nx, ny))) continue;
                        suppressed[next] = true;
                        flood.Push(next);
                    }
                }
                for (int yy = Math.Max(0, y - 10); yy <= Math.Min(height - 1, y + 10); yy++)
                for (int xx = Math.Max(0, x - 10); xx <= Math.Min(width - 1, x + 10); xx++)
                    suppressed[yy * width + xx] = true;
            }
            return result;
        }

        static bool Facing(PlanCoordinate a, PlanCoordinate b, int direction, double gap, double minimum, out double distance)
        {
            bool horizontal = direction % 2 == 0;
            double along = horizontal ? b.X - a.X : b.Y - a.Y;
            double cross = horizontal ? Math.Abs(b.Y - a.Y) : Math.Abs(b.X - a.X);
            if (direction >= 2) along = -along;
            distance = along;
            return cross <= gap && along >= Math.Max(minimum, cross);
        }

        static void Align(List<Peak> points, IReadOnlyList<Edge> edges, bool horizontal)
        {
            var parent = Enumerable.Range(0, points.Count).ToArray();
            int Find(int value) { while (parent[value] != value) { parent[value] = parent[parent[value]]; value = parent[value]; } return value; }
            foreach (var edge in edges.Where(edge => edge.Horizontal == horizontal)) parent[Find(edge.A)] = Find(edge.B);
            foreach (var group in Enumerable.Range(0, points.Count).GroupBy(Find))
            {
                double coordinate = group.Average(index => horizontal ? points[index].Point.Y : points[index].Point.X);
                foreach (int index in group)
                {
                    var point = points[index].Point;
                    points[index].Point = horizontal ? new PlanCoordinate(point.X, coordinate) : new PlanCoordinate(coordinate, point.Y);
                }
            }
        }

        static bool Supported(PlanStructuralEvidence evidence, RecognitionMask source, PlanCoordinate a, PlanCoordinate b, double step)
        {
            int count = Math.Clamp((int)Math.Ceiling((b - a).Length / Math.Max(1, step)), 2, 1024);
            double wallTotal = 0, supportTotal = 0;
            int supported = 0, blank = 0, longestBlank = 0;
            for (int i = 0; i <= count; i++)
            {
                var point = source.MaskToSource(a + (b - a) * ((double)i / count));
                int wall = Sample(evidence.WallProbability, evidence, point);
                int cue = Math.Max(Sample(evidence.DoorProbability, evidence, point),
                    Sample(evidence.WindowProbability, evidence, point));
                int union = Math.Max(wall, cue);
                wallTotal += wall;
                supportTotal += union;
                if (union >= 64) { supported++; blank = 0; }
                else { blank++; longestBlank = Math.Max(longestBlank, blank); }
            }
            // A long unsupported stretch cannot become a solid partition just
            // because one end has strong wall evidence. In particular, no
            // railing-class evidence is used to fill such a stretch.
            return wallTotal / (count + 1) >= 20 && supportTotal / (count + 1) >= 77 &&
                supported >= .60 * (count + 1) &&
                longestBlank * (b - a).Length / count <= .35 * source.PixelsPerMetre;
        }

        static double Mean(ReadOnlyMemory<byte> map, PlanStructuralEvidence evidence, RecognitionMask source,
            PlanCoordinate a, PlanCoordinate b, double step)
        {
            int count = Math.Clamp((int)Math.Ceiling((b - a).Length / Math.Max(1, step)), 2, 1024);
            double total = 0;
            for (int i = 0; i <= count; i++) total += Sample(map, evidence, source.MaskToSource(a + (b - a) * ((double)i / count)));
            return total / (count + 1);
        }

        static byte Sample(ReadOnlyMemory<byte> map, PlanStructuralEvidence evidence, PlanCoordinate point)
        {
            int x = (int)Math.Floor(point.X + .5), y = (int)Math.Floor(point.Y + .5);
            return x >= 0 && y >= 0 && x < evidence.Width && y < evidence.Height ? map.Span[y * evidence.Width + x] : (byte)0;
        }

        static double Thickness(PlanStructuralEvidence evidence, RecognitionMask source, PlanCoordinate a, PlanCoordinate b, double step)
        {
            var direction = (b - a) * (1 / (b - a).Length);
            var normal = new PlanCoordinate(-direction.Y, direction.X);
            var widths = new List<double>();
            double stride = Math.Max(1, step * .5), maximum = .45 * source.PixelsPerMetre;
            for (int i = 1; i < 10; i++)
            {
                var at = a + (b - a) * (i / 10.0);
                if (Sample(evidence.WallProbability, evidence, source.MaskToSource(at)) < 64) continue;
                double before = 0, after = 0;
                while (before < maximum && Sample(evidence.WallProbability, evidence, source.MaskToSource(at - normal * (before + stride))) >= 64) before += stride;
                while (after < maximum && Sample(evidence.WallProbability, evidence, source.MaskToSource(at + normal * (after + stride))) >= 64) after += stride;
                if (before + after < maximum) widths.Add(before + after + stride);
            }
            widths.Sort();
            return Math.Clamp(widths.Count == 0 ? .12 * source.PixelsPerMetre : widths[widths.Count / 2],
                Math.Max(2, .055 * source.PixelsPerMetre), Math.Max(2, .45 * source.PixelsPerMetre));
        }

        static List<WallEvidence.Interval> Merge(IEnumerable<WallEvidence.Interval> spans, double tolerance)
        {
            var result = new List<WallEvidence.Interval>();
            foreach (var span in spans.OrderBy(item => item.Start))
            {
                if (result.Count == 0 || span.Start > result[result.Count - 1].End + tolerance) result.Add(span);
                else result[result.Count - 1] = new WallEvidence.Interval(result[result.Count - 1].Start,
                    Math.Max(result[result.Count - 1].End, span.End));
            }
            return result;
        }

        static PlanCoordinate OnSegment(PlanCoordinate point, PlanCoordinate a, PlanCoordinate b)
        {
            var delta = b - a;
            double length = delta.X * delta.X + delta.Y * delta.Y;
            if (length < 1e-8) return a;
            double t = Math.Clamp(((point.X - a.X) * delta.X + (point.Y - a.Y) * delta.Y) / length, 0, 1);
            return a + delta * t;
        }

        static double Distance(PlanCoordinate point, PlanCoordinate a, PlanCoordinate b) => (point - OnSegment(point, a, b)).Length;
    }
}
