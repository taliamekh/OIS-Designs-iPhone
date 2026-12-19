using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ois.Recognition
{
    // Converts source-frame structural confidence maps into measured wall
    // hypotheses. Room semantics and expected layouts are never inputs.
    internal static class LearnedWallCandidate
    {
        public static bool TryExtract(PlanStructuralEvidence evidence, RecognitionMask source,
            CancellationToken cancellation, out RecognitionMask mask,
            out List<WallEvidence.Line> horizontal, out List<WallEvidence.Line> vertical)
        {
            var raster = new byte[evidence.Width * evidence.Height];
            var wall = evidence.WallProbability.Span;
            var door = evidence.DoorProbability.Span;
            var window = evidence.WindowProbability.Span;
            for (int i = 0; i < raster.Length; i++)
            {
                if ((i & 8191) == 0) cancellation.ThrowIfCancellationRequested();
                // The model's icon masks occupy the wall throat, independently
                // of the source leaf/arc. Include them as apertures in a wall
                // boundary, then retain their source confidence for explicit cuts.
                int probability = Math.Max(wall[i], Math.Max(door[i], window[i]));
                raster[i] = probability >= 128 ? (byte)0 : (byte)255;
            }
            mask = new RecognitionMask(raster, evidence.Width, evidence.Height, source.PixelsPerMetre,
                cancellation, source.AngleRadians);
            horizontal = vertical = null;
            if (!mask.HasInk) return false;
            horizontal = WallEvidence.Extract(mask, true, cancellation);
            vertical = WallEvidence.Extract(mask, false, cancellation);
            return horizontal != null && vertical != null && horizontal.Count >= 2 && vertical.Count >= 2;
        }

        public static void ProjectOpenings(RoomGraph graph, PlanStructuralEvidence evidence,
            RecognitionFrame frame, CancellationToken cancellation)
        {
            if (graph.Rooms.Count == 0) return;
            var residual = graph.Openings.ToArray();
            graph.Openings.Clear();
            foreach (var wall in graph.Walls)
            {
                cancellation.ThrowIfCancellationRequested();
                var delta = wall.End - wall.Start;
                double length = delta.Length;
                if (length < .30) continue;
                var a = frame.MetresToSource(wall.Start);
                var b = frame.MetresToSource(wall.End);
                var sourceAxis = (b - a) * (1 / (b - a).Length);
                var normal = new PlanCoordinate(-sourceAxis.Y, sourceAxis.X);
                int steps = Math.Max(1, (int)Math.Ceiling(length * frame.PixelsPerMetre));
                int radius = Math.Max(1, (int)Math.Ceiling(.12 * frame.PixelsPerMetre));
                int crossStep = Math.Max(1, (int)Math.Round(.025 * frame.PixelsPerMetre));
                int bridge = Math.Max(1, (int)Math.Ceiling(.06 * frame.PixelsPerMetre));
                int start = -1, last = -1, hits = 0;
                ProposedOpeningKind active = ProposedOpeningKind.Unclassified;
                for (int step = 0; step <= steps + bridge + 1; step++)
                {
                    ProposedOpeningKind kind = ProposedOpeningKind.Unclassified;
                    if (step <= steps)
                    {
                        var point = a + (b - a) * ((double)step / steps);
                        byte door = Maximum(evidence.DoorProbability, evidence.Width, evidence.Height,
                            point, normal, radius, crossStep);
                        byte window = Maximum(evidence.WindowProbability, evidence.Width, evidence.Height,
                            point, normal, radius, crossStep);
                        if (Math.Max(door, window) >= 128)
                            kind = door >= window ? ProposedOpeningKind.Door : ProposedOpeningKind.Window;
                    }
                    if (kind != ProposedOpeningKind.Unclassified && (start < 0 || kind == active))
                    {
                        if (start < 0) { start = step; active = kind; }
                        last = step;
                        hits++;
                        continue;
                    }
                    if (start < 0 || (kind == ProposedOpeningKind.Unclassified && step - last <= bridge)) continue;
                    Emit();
                    if (graph.Openings.Count > 128) { RejectExcess(graph); return; }
                    start = -1;
                    hits = 0;
                    if (kind != ProposedOpeningKind.Unclassified)
                    {
                        start = last = step;
                        active = kind;
                        hits = 1;
                    }
                }

                void Emit()
                {
                    double t0 = Math.Max(0, (start - .5) / steps);
                    double t1 = Math.Min(1, (last + .5) / steps);
                    if ((t1 - t0) * length < .30 || hits < .70 * (last - start + 1)) return;
                    graph.Openings.Add(new ProposedOpening(active, wall.Start + delta * t0, wall.Start + delta * t1));
                }
            }
            // Model confidence does not erase an unexplained gap in its own
            // reconstructed boundary. Keep such residual evidence pending.
            foreach (var opening in residual)
            {
                if (graph.Openings.Any(candidate => SameAperture(candidate, opening))) continue;
                graph.Openings.Add(new ProposedOpening(ProposedOpeningKind.Unclassified, opening.Start, opening.End));
                if (!graph.Issues.Contains(RecognitionIssue.UnverifiedOpening)) graph.Issues.Add(RecognitionIssue.UnverifiedOpening);
                if (graph.Openings.Count > 128) { RejectExcess(graph); return; }
            }
        }

        static byte Maximum(ReadOnlyMemory<byte> probabilities, int width, int height,
            PlanCoordinate point, PlanCoordinate normal, int radius, int step)
        {
            byte value = 0;
            var map = probabilities.Span;
            for (int across = -radius; across <= radius; across += step)
            {
                var at = point + normal * across;
                int x = (int)Math.Floor(at.X + .5), y = (int)Math.Floor(at.Y + .5);
                if (x >= 0 && x < width && y >= 0 && y < height) value = Math.Max(value, map[y * width + x]);
            }
            return value;
        }

        static bool SameAperture(ProposedOpening a, ProposedOpening b)
        {
            var axis = a.End - a.Start;
            double length = axis.Length;
            if (length < 1e-8) return false;
            axis *= 1 / length;
            var other = b.End - b.Start;
            if (Math.Abs(axis.X * other.Y - axis.Y * other.X) > .05 * other.Length) return false;
            var start = b.Start - a.Start;
            var end = b.End - a.Start;
            if (Math.Max(Math.Abs(start.X * axis.Y - start.Y * axis.X),
                Math.Abs(end.X * axis.Y - end.Y * axis.X)) > .15) return false;
            double lo = Math.Min(start.X * axis.X + start.Y * axis.Y, end.X * axis.X + end.Y * axis.Y);
            double hi = Math.Max(start.X * axis.X + start.Y * axis.Y, end.X * axis.X + end.Y * axis.Y);
            return Math.Min(length, hi) - Math.Max(0, lo) > .40 * Math.Min(length, other.Length);
        }

        static void RejectExcess(RoomGraph graph)
        {
            graph.Rooms.Clear();
            graph.Walls.Clear();
            graph.Openings.Clear();
            graph.Issues.Add(RecognitionIssue.ExcessLinework);
        }
    }
}
