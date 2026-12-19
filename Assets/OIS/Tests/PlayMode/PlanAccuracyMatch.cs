using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Recognition;

// Shared by the synthetic CLI scorer and the standalone Unity acceptance run.
internal static class PlanAccuracyMatch
{
    internal readonly struct Segment
    {
        public PlanCoordinate Start { get; }
        public PlanCoordinate End { get; }
        public string Kind { get; }
        public double Length => (End - Start).Length;
        public PlanCoordinate Midpoint => (Start + End) * .5;
        public Segment(PlanCoordinate start, PlanCoordinate end, string kind = null)
        {
            Start = start;
            End = end;
            Kind = kind;
        }
    }

    internal static bool Covered(Segment source, IEnumerable<Segment> targets, Func<string, double> limit)
    {
        double threshold = limit("wallMinimumOverlapFraction");
        double offset = limit("wallOffsetMetres");
        double minimumCos = Math.Cos(limit("wallAngleDegrees") * Math.PI / 180);
        var unit = (source.End - source.Start) * (1 / source.Length);
        var intervals = new List<(double start, double end)>();
        foreach (var target in targets)
        {
            var a = target.Start - source.Start;
            var b = target.End - source.Start;
            if (!SimilarDirection(source, target, minimumCos) ||
                Math.Max(Math.Abs(a.X * unit.Y - a.Y * unit.X), Math.Abs(b.X * unit.Y - b.Y * unit.X)) > offset) continue;
            double t0 = Dot(a, unit), t1 = Dot(b, unit);
            intervals.Add((Math.Max(0, Math.Min(t0, t1)), Math.Min(source.Length, Math.Max(t0, t1))));
        }
        double end = 0, covered = 0;
        foreach (var interval in intervals.OrderBy(item => item.start))
        {
            covered += Math.Max(0, interval.end - Math.Max(end, interval.start));
            end = Math.Max(end, interval.end);
        }
        return covered >= source.Length * threshold;
    }

    internal static int MatchOpenings(Segment[] proposals, Segment[] labels, Func<string, double> limit)
    {
        double minimumCos = Math.Cos(limit("openingAngleDegrees") * Math.PI / 180);
        double centre = limit("openingCenterMetres");
        double metres = limit("openingLengthMetres");
        double relative = limit("openingLengthRelative");
        var matches = new List<(int proposal, int label, double distance)>();
        for (int i = 0; i < proposals.Length; i++)
        for (int j = 0; j < labels.Length; j++)
        {
            var a = proposals[i];
            var b = labels[j];
            double distance = (a.Midpoint - b.Midpoint).Length;
            if (a.Kind == b.Kind && distance <= centre && SimilarDirection(a, b, minimumCos) &&
                Math.Abs(a.Length - b.Length) <= Math.Max(metres, relative * b.Length))
                matches.Add((i, j, distance));
        }
        var usedPredictions = new HashSet<int>();
        var usedTruth = new HashSet<int>();
        foreach (var match in matches.OrderBy(x => x.distance))
        {
            if (usedPredictions.Contains(match.proposal) || usedTruth.Contains(match.label)) continue;
            usedPredictions.Add(match.proposal);
            usedTruth.Add(match.label);
        }
        return usedTruth.Count;
    }

    static double Dot(PlanCoordinate a, PlanCoordinate b) => a.X * b.X + a.Y * b.Y;
    static bool SimilarDirection(Segment a, Segment b, double minimumCos) =>
        Math.Abs(Dot(a.End - a.Start, b.End - b.Start)) >= a.Length * b.Length * minimumCos;
}
