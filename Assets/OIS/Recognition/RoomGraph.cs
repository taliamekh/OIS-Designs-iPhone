using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static Ois.Recognition.WallEvidence;

namespace Ois.Recognition
{
    internal sealed class RoomGraph
    {
        const int MaximumJunctions = 2048;
        const int MaximumRooms = 64;
        // Match the maximum number of openings accepted by the editable floor.
        const int MaximumOpenings = 128;
        readonly RecognitionMask mask;
        readonly PlanCoordinate origin;
        readonly CancellationToken cancellation;
        readonly List<Node> nodes = new();
        readonly List<Edge> edges = new();
        readonly List<(Node[] corners, Edge[] walls)> boundaries = new();

        sealed class Node
        {
            public double X { get; }
            public double Y { get; }
            public Edge[] Directions { get; } = new Edge[4];
            public bool Seen { get; set; }
            public Node(double x, double y) { X = x; Y = y; }
        }

        sealed class Edge
        {
            public Node A { get; }
            public Node B { get; }
            public Line Line { get; }
            public int Direction => Line.Horizontal ? 0 : 1;
            public double Start => Line.Horizontal ? A.X : A.Y;
            public double End => Line.Horizontal ? B.X : B.Y;
            public bool ForwardVisited { get; set; }
            public bool BackVisited { get; set; }
            public bool Used { get; set; }
            public Edge(Node a, Node b, Line line) { A = a; B = b; Line = line; }
            public Node Other(Node node) => node == A ? B : A;
        }

        public List<ProposedRoom> Rooms { get; } = new();
        public List<ProposedWall> Walls { get; } = new();
        public List<ProposedOpening> Openings { get; } = new();
        public List<RecognitionIssue> Issues { get; } = new();

        public RoomGraph(RecognitionMask mask, PlanCoordinate origin, CancellationToken cancellation)
        {
            this.mask = mask;
            this.origin = origin;
            this.cancellation = cancellation;
        }

        public void Reconstruct(IReadOnlyList<Line> horizontal, IReadOnlyList<Line> vertical)
        {
            if (!Join(horizontal, vertical))
            {
                Issues.Add(RecognitionIssue.ExcessLinework);
                return;
            }
            RemoveDanglingEdges();
            foreach (var edge in edges)
            {
                cancellation.ThrowIfCancellationRequested();
                if (edge.A.Directions[edge.Direction] != edge) continue;
                Walk(edge, edge.A);
                Walk(edge, edge.B);
                if (boundaries.Count > MaximumRooms)
                {
                    Issues.Add(RecognitionIssue.RoomLimit);
                    return;
                }
            }
            if (boundaries.Count == 0) return;

            // At higher preview resolutions a thin furniture outline can form
            // its own closed loop. Suppress a small, thin island enclosed by a
            // substantially thicker room outline. Structural islands stay ambiguous:
            // the current floor model cannot save two overlapping room loops.
            var decorativeLoops = boundaries.Where(inner => boundaries.Any(outer =>
                inner.corners != outer.corners && Inside(outer.corners, inner.corners[0]) &&
                IsContainedDetail(inner.corners, inner.walls, outer.corners, outer.walls))).Select(loop => loop.corners).ToHashSet();
            boundaries.RemoveAll(loop => decorativeLoops.Contains(loop.corners));
            var ambiguous = new HashSet<Node[]>();
            foreach (var outer in boundaries)
            foreach (var inner in boundaries)
            {
                if (inner.corners == outer.corners || !Inside(outer.corners, inner.corners[0])) continue;
                ambiguous.Add(outer.corners);
                ambiguous.Add(inner.corners);
            }
            if (ambiguous.Count > 0)
            {
                // Only these regions have an unresolved overlap. Preserve other
                // independent faces for review; never flatten a nested island
                // into a fabricated enclosing room or return overlapping rooms.
                boundaries.RemoveAll(loop => ambiguous.Contains(loop.corners));
                Issues.Add(RecognitionIssue.DisconnectedRooms);
                Issues.Add(RecognitionIssue.UnusedLinework);
            }
            if (boundaries.Count == 0) return;
            foreach (var boundary in boundaries)
            {
                Rooms.Add(new ProposedRoom(boundary.corners.Select(point => Point(point.X, point.Y))));
                foreach (var wall in boundary.walls) wall.Used = true;
            }
            if (CountComponents() > 1) Issues.Add(RecognitionIssue.DisconnectedRooms);
            double used = edges.Where(edge => edge.Used).Sum(edge => edge.End - edge.Start);
            double unused = edges.Where(edge => !edge.Used).Sum(edge => edge.End - edge.Start);
            // Report substantial unjoined wall ink as well as edges rejected while
            // walking faces, so a partial outline doesn't appear complete.
            var wallInk = horizontal.Concat(vertical);
            var usedByLine = edges.Where(edge => edge.Used).ToLookup(edge => edge.Line);
            var ppm = mask.PixelsPerMetre;
            double unjoined = 0;
            foreach (var line in wallInk.Where(line => line.Thickness >= .09 * ppm))
            {
                var visible = line.Ink.Sum(span => span.Length);
                var joined = usedByLine[line].Sum(edge => line.Ink.Sum(span =>
                    span.Overlap(new Interval(edge.Start, edge.End))));
                unjoined += Math.Max(0, visible - joined - .32 * ppm);
            }
            unused = Math.Max(unused, unjoined);
            if (unused > Math.Max(2 * mask.PixelsPerMetre, used * .12))
                Issues.Add(RecognitionIssue.UnusedLinework);
            foreach (var edge in edges.Where(candidate => candidate.Used))
            {
                var previous = edge.A.Directions[edge.Direction + 2];
                if (previous != null && previous.Used && UsedDegree(edge.A) == 2) continue;
                var last = edge;
                while (UsedDegree(last.B) == 2 && last.B.Directions[edge.Direction] is Edge following && following.Used)
                    last = following;
                Walls.Add(new ProposedWall(Point(edge.A.X, edge.A.Y), Point(last.B.X, last.B.Y)));
                FindOpenings(edge.Line, edge.Start, last.End);
                if (Openings.Count <= MaximumOpenings) continue;
                Rooms.Clear();
                Walls.Clear();
                Openings.Clear();
                Issues.Add(RecognitionIssue.ExcessLinework);
                return;
            }
        }

        bool Join(IReadOnlyList<Line> horizontal, IReadOnlyList<Line> vertical)
        {
            var down = horizontal.ToDictionary(line => line, _ => new List<Node>());
            var across = vertical.ToDictionary(line => line, _ => new List<Node>());
            foreach (var line in horizontal)
            {
                cancellation.ThrowIfCancellationRequested();
                foreach (var column in vertical)
                {
                    if (!Reaches(line, column.Centre, column.Thickness) ||
                        !Reaches(column, line.Centre, line.Thickness)) continue;
                    var node = new Node(column.Centre, line.Centre);
                    down[line].Add(node);
                    across[column].Add(node);
                    nodes.Add(node);
                    if (nodes.Count > MaximumJunctions) return false;
                }
            }
            var lines = down.Concat(across).ToArray();
            // One perpendicular contact can be a door leaf, tick, or interrupted
            // marking. It cannot help close a room and must not split a real wall
            // into two segments at the end of an aperture.
            var excluded = new HashSet<Node>();
            bool changed;
            do
            {
                cancellation.ThrowIfCancellationRequested();
                changed = false;
                foreach (var pair in lines)
                {
                    Node only = null;
                    foreach (var node in pair.Value)
                    {
                        if (excluded.Contains(node)) continue;
                        if (only != null) { only = null; break; }
                        only = node;
                    }
                    if (only != null) changed |= excluded.Add(only);
                }
            } while (changed);
            foreach (var pair in lines)
            {
                var line = pair.Key;
                AddEdges(pair.Value.Where(node => !excluded.Contains(node)).OrderBy(node => line.Horizontal ? node.X : node.Y).ToArray(), line);
            }
            return true;
        }

        bool Reaches(Line line, double at, double otherThickness)
        {
            // Snap tees and corners around the physical width of the junction. Do not
            // create one at an arbitrary position in a large proposed opening.
            var ppm = mask.PixelsPerMetre;
            var tolerance = .095 * ppm + otherThickness * .55;
            if (line.Ink.Any(span => span.Start - tolerance <= at && span.End + tolerance >= at)) return true;
            if (line.Thickness < .09 * ppm || otherThickness < .09 * ppm) return false;
            double end = Math.Clamp(at, line.Extent.Start, line.Extent.End);
            double extension = Math.Abs(at - end);
            if (extension <= tolerance || extension > .53 * ppm) return false;

            // Short tail pieces may vanish from the line extraction after deskew,
            // even when their pixels are visible. Recover a junction only when
            // a narrow strip contains ink leading all the way towards it.
            int from = (int)Math.Ceiling(Math.Min(end, at)), to = (int)Math.Floor(Math.Max(end, at));
            var limit = line.Thickness * .58 + 1;
            int low = (int)Math.Ceiling(line.Centre - limit), high = (int)Math.Floor(line.Centre + limit);
            int supported = 0, blank = 0;
            for (int along = from; along <= to; along++)
            {
                int cross = low;
                while (cross <= high && !mask.At(line.Horizontal, along, cross)) cross++;
                if (cross <= high) { supported++; blank = 0; }
                else if (++blank > Math.Max(2, .13 * ppm)) return false;
            }
            return supported >= (to - from + 1) * .68;
        }

        void AddEdges(IReadOnlyList<Node> connected, Line line)
        {
            for (int i = 1; i < connected.Count; i++)
            {
                var edge = new Edge(connected[i - 1], connected[i], line);
                var span = new Interval(edge.Start, edge.End);
                if (span.Length < .045 * mask.PixelsPerMetre) continue;
                double support = line.Ink.Sum(stock => stock.Overlap(span));
                if (support < span.Length * .34)
                {
                    for (int j = 1; j < line.Ink.Count; j++)
                    {
                        var gap = new Interval(line.Ink[j - 1].End, line.Ink[j].Start);
                        if (gap.Start >= span.Start && gap.End <= span.End &&
                            gap.Length >= .42 * mask.PixelsPerMetre &&
                            WindowStripes(mask, line.Horizontal, line.Centre, line.Thickness, gap)) support += gap.Length;
                    }
                    if (support < span.Length * .34) continue;
                }
                edge.A.Directions[edge.Direction] = edge;
                edge.B.Directions[edge.Direction + 2] = edge;
                edges.Add(edge);
            }
        }

        void RemoveDanglingEdges()
        {
            var ends = new Queue<Node>(nodes.Where(node => Degree(node) == 1));
            while (ends.Count > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                var end = ends.Dequeue();
                var edge = end.Directions.FirstOrDefault(candidate => candidate != null);
                if (edge == null || Degree(end) != 1) continue;
                edge.A.Directions[edge.Direction] = null;
                edge.B.Directions[edge.Direction + 2] = null;
                var next = edge.Other(end);
                if (Degree(next) == 1) ends.Enqueue(next);
            }
        }

        static int Degree(Node node) => node.Directions.Count(edge => edge != null);
        static int UsedDegree(Node node) => node.Directions.Count(edge => edge != null && edge.Used);

        void Walk(Edge start, Node from)
        {
            if (Visited(start, from)) return;
            var loop = new List<Node>();
            var traversed = new List<Edge>();
            var edge = start;
            var node = from;
            do
            {
                if (Visited(edge, node)) return;
                var forward = node == edge.A;
                if (forward) edge.ForwardVisited = true;
                else edge.BackVisited = true;
                loop.Add(node);
                traversed.Add(edge);
                node = edge.Other(node);
                int heading = edge.Direction + (forward ? 0 : 2);
                // Keep the face on the right in screen coordinates.
                for (int turn = 1; turn >= -2; turn--)
                {
                    var next = node.Directions[(heading + turn + 4) % 4];
                    if (next == null) continue;
                    edge = next;
                    break;
                }
            } while (edge != start || node != from);
            if (loop.Count < 4 || loop.Distinct().Count() != loop.Count ||
                SignedArea(loop) < .34 * mask.PixelsPerMetre * mask.PixelsPerMetre) return;
            var corners = new List<Node>();
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[(i + loop.Count - 1) % loop.Count];
                var b = loop[i];
                var c = loop[(i + 1) % loop.Count];
                if ((a.X != b.X || b.X != c.X) && (a.Y != b.Y || b.Y != c.Y)) corners.Add(b);
            }
            if (corners.Count < 4 || corners.Count > 32) return;
            // Dimensions and furniture can close very thin strips alongside
            // actual walls. Such strips cannot be represented by the editable
            // model after its 12 cm wall inset. Keep the missed evidence visible
            // rather than handing an invalid room to the floor mapper.
            double minimumSpan = .619 * mask.PixelsPerMetre;
            if (corners.Max(point => point.X) - corners.Min(point => point.X) < minimumSpan ||
                corners.Max(point => point.Y) - corners.Min(point => point.Y) < minimumSpan)
            {
                if (!Issues.Contains(RecognitionIssue.UnusedLinework)) Issues.Add(RecognitionIssue.UnusedLinework);
                return;
            }
            double minEdge = .16 * mask.PixelsPerMetre;
            for (int i = 0; i < corners.Count; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % corners.Count];
                if (Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y) < minEdge) return;
            }
            boundaries.Add((corners.ToArray(), traversed.ToArray()));
        }

        bool IsContainedDetail(IReadOnlyList<Node> corners, IReadOnlyList<Edge> detail,
            IReadOnlyList<Node> enclosingCorners, IReadOnlyList<Edge> enclosure)
        {
            double ppm = mask.PixelsPerMetre;
            double area = SignedArea(corners) / (ppm * ppm);
            double enclosingArea = SignedArea(enclosingCorners) / (ppm * ppm);
            return (area <= 2 || (area <= 8 && area <= enclosingArea * .35)) &&
                detail.All(edge => edge.Line.Thickness <= Math.Max(2, .045 * ppm)) &&
                enclosure.Where(edge => edge.Line.Thickness >= .09 * ppm).Sum(edge => edge.End - edge.Start) >=
                    enclosure.Sum(edge => edge.End - edge.Start) * .60;
        }

        static bool Visited(Edge edge, Node node) => node == edge.A ? edge.ForwardVisited : edge.BackVisited;

        static double SignedArea(IReadOnlyList<Node> loop)
        {
            double total = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % loop.Count];
                total += a.X * b.Y - b.X * a.Y;
            }
            return total * .5;
        }

        static bool Inside(IReadOnlyList<Node> loop, Node point)
        {
            bool inside = false;
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % loop.Count];
                if (point.X >= Math.Min(a.X, b.X) && point.X <= Math.Max(a.X, b.X) &&
                    point.Y >= Math.Min(a.Y, b.Y) && point.Y <= Math.Max(a.Y, b.Y)) return false;
                if (a.X > point.X && (a.Y > point.Y) != (b.Y > point.Y)) inside = !inside;
            }
            return inside;
        }

        int CountComponents()
        {
            int count = 0;
            var queue = new Queue<Node>();
            foreach (var node in nodes)
            {
                if (node.Seen || !node.Directions.Any(edge => edge != null && edge.Used)) continue;
                count++;
                node.Seen = true;
                queue.Enqueue(node);
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    foreach (var edge in current.Directions)
                    {
                        if (edge == null || !edge.Used) continue;
                        var next = edge.Other(current);
                        if (next.Seen) continue;
                        next.Seen = true;
                        queue.Enqueue(next);
                    }
                }
            }
            return count;
        }

        void FindOpenings(Line line, double startOfWall, double endOfWall)
        {
            var ppm = mask.PixelsPerMetre;
            var startLimit = startOfWall + .13 * ppm;
            var endLimit = endOfWall - .13 * ppm;
            var windows = InsetWindowRails(mask, line, startLimit, endLimit).ToArray();
            for (int i = 1; i < line.Ink.Count; i++)
            {
                var gap = new Interval(line.Ink[i - 1].End, line.Ink[i].Start);
                if (gap.Start < startLimit || gap.End > endLimit ||
                    windows.Any(window => gap.Overlap(window) > .35 * Math.Min(gap.Length, window.Length))) continue;
                if (gap.Length < .42 * ppm)
                {
                    if (gap.Length >= .25 * ppm) Issues.Add(RecognitionIssue.UnverifiedOpening);
                    continue;
                }
                var kind = OpeningKind(mask, line, gap);
                if (kind == ProposedOpeningKind.Unclassified && TrySwingDoor(mask, line, gap, out var door))
                    AddOpening(ProposedOpeningKind.Door, door);
                else AddOpening(kind, gap);
            }
            foreach (var window in windows) AddOpening(ProposedOpeningKind.Window, window);

            void AddOpening(ProposedOpeningKind kind, Interval gap)
            {
                if (kind == ProposedOpeningKind.Unclassified) Issues.Add(RecognitionIssue.UnverifiedOpening);
                var start = line.Horizontal ? Point(gap.Start, line.Centre) : Point(line.Centre, gap.Start);
                var end = line.Horizontal ? Point(gap.End, line.Centre) : Point(line.Centre, gap.End);
                Openings.Add(new ProposedOpening(kind, start, end));
            }
        }

        PlanCoordinate Point(double x, double y) => mask.ToMetres(x, y, origin);
    }
}
