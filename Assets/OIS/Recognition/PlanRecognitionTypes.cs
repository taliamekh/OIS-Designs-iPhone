using System;
using System.Collections.Generic;
using System.Linq;

namespace Ois.Recognition
{
    // Pixel points use the top-left as origin. Measured points use metres, with Y down
    // on the plan. Consumers map that Y axis into the editor's floor plane.
    public readonly struct PlanCoordinate
    {
        public double X { get; }
        public double Y { get; }
        public double Length => Math.Sqrt(X * X + Y * Y);
        internal bool Finite => IsFinite(X) && IsFinite(Y);

        public PlanCoordinate(double x, double y) { X = x; Y = y; }
        public static PlanCoordinate operator +(PlanCoordinate a, PlanCoordinate b) => new(a.X + b.X, a.Y + b.Y);
        public static PlanCoordinate operator -(PlanCoordinate a, PlanCoordinate b) => new(a.X - b.X, a.Y - b.Y);
        public static PlanCoordinate operator *(PlanCoordinate point, double scale) => new(point.X * scale, point.Y * scale);
        internal static bool IsFinite(double value) => !double.IsInfinity(value) && !double.IsNaN(value);
    }

    public readonly struct MeasuredSpan
    {
        public PlanCoordinate Start { get; }
        public PlanCoordinate End { get; }
        public double Metres { get; }
        public MeasuredSpan(PlanCoordinate start, PlanCoordinate end, double metres)
        {
            Start = start;
            End = end;
            Metres = metres;
        }

        internal bool Valid(int width, int height) =>
            InImage(Start, width, height) && InImage(End, width, height) &&
            PlanCoordinate.IsFinite(Metres) && Metres > 0 && (End - Start).Length >= 4;

        internal static bool InImage(PlanCoordinate point, int width, int height) =>
            point.Finite && point.X >= 0 && point.X <= width && point.Y >= 0 && point.Y <= height;
    }

    public enum ScaleCheck { Missing, Unverified, Verified, Mismatch }

    public readonly struct PlanCalibration
    {
        public MeasuredSpan Primary { get; }
        public MeasuredSpan? Check { get; }
        public PlanCoordinate Origin { get; }

        public PlanCalibration(MeasuredSpan primary, PlanCoordinate origin, MeasuredSpan? check = null)
        {
            Primary = primary;
            Origin = origin;
            Check = check;
        }

        internal ScaleCheck Assess(int width, int height, out double pixelsPerMetre, out double? errorMetres)
        {
            pixelsPerMetre = 0;
            errorMetres = null;
            if (!Primary.Valid(width, height) || !MeasuredSpan.InImage(Origin, width, height))
                return ScaleCheck.Missing;
            pixelsPerMetre = (Primary.End - Primary.Start).Length / Primary.Metres;
            if (!(pixelsPerMetre >= 8 && pixelsPerMetre <= 4096)) return ScaleCheck.Missing;
            if (Check is not MeasuredSpan check || !check.Valid(width, height)) return ScaleCheck.Unverified;
            // Rechecking an overlapping part of the same line cannot verify another dimension.
            var line = Primary.End - Primary.Start;
            var unit = line * (1 / line.Length);
            var a = check.Start - Primary.Start;
            var b = check.End - Primary.Start;
            const double margin = 5;
            double Along(PlanCoordinate point) => point.X * unit.X + point.Y * unit.Y;
            double Off(PlanCoordinate point) => Math.Abs(point.X * unit.Y - point.Y * unit.X);
            if (Off(a) <= margin && Off(b) <= margin &&
                Math.Max(Along(a), Along(b)) > margin && Math.Min(Along(a), Along(b)) < line.Length - margin)
                return ScaleCheck.Unverified;
            errorMetres = Math.Abs((check.End - check.Start).Length / pixelsPerMetre - check.Metres);
            return errorMetres <= Math.Max(.05, check.Metres * .02) ? ScaleCheck.Verified : ScaleCheck.Mismatch;
        }
    }

    public readonly struct RecognitionFrame
    {
        public PlanCoordinate SourceOrigin { get; }
        public double PixelsPerMetre { get; }
        // Clockwise rotation of the dominant plan axis in the normalized input.
        public double SourceAngleDegrees { get; }

        internal RecognitionFrame(PlanCoordinate origin, double pixelsPerMetre, double angle)
        {
            SourceOrigin = origin;
            PixelsPerMetre = pixelsPerMetre;
            SourceAngleDegrees = angle * 180 / Math.PI;
        }

        public PlanCoordinate SourceToMetres(PlanCoordinate pixel)
        {
            if (!(PixelsPerMetre > 0)) throw new InvalidOperationException("Calibrate the page first.");
            return Rotate(pixel - SourceOrigin, -SourceAngleDegrees * Math.PI / 180) * (1 / PixelsPerMetre);
        }

        public PlanCoordinate MetresToSource(PlanCoordinate point)
        {
            if (!(PixelsPerMetre > 0)) throw new InvalidOperationException("Calibrate the page first.");
            return SourceOrigin + Rotate(point * PixelsPerMetre, SourceAngleDegrees * Math.PI / 180);
        }

        internal static PlanCoordinate Rotate(PlanCoordinate p, double angle)
        {
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            return new PlanCoordinate(cos * p.X - sin * p.Y, sin * p.X + cos * p.Y);
        }
    }

    public enum RecognitionIssue
    {
        ScaleRequired, VerifyScale, ScaleMismatch, InsufficientLinework, ExcessLinework,
        NoClosedRooms, UnusedLinework, DisconnectedRooms, RoomLimit, UnverifiedOpening
    }

    public enum ProposedOpeningKind { Door, Window, Unclassified }

    public readonly struct ProposedWall
    {
        public PlanCoordinate Start { get; }
        public PlanCoordinate End { get; }
        public ProposedWall(PlanCoordinate start, PlanCoordinate end) { Start = start; End = end; }
    }

    public readonly struct ProposedOpening
    {
        public ProposedOpeningKind Kind { get; }
        public PlanCoordinate Start { get; }
        public PlanCoordinate End { get; }
        public ProposedOpening(ProposedOpeningKind kind, PlanCoordinate start, PlanCoordinate end)
        {
            Kind = kind;
            Start = start;
            End = end;
        }
    }

    public sealed class ProposedRoom
    {
        // The room loop follows wall centrelines. The shared FloorPlan editor applies its
        // own wall thickness when turning these references into inside faces.
        public IReadOnlyList<PlanCoordinate> Boundary { get; }
        internal ProposedRoom(IEnumerable<PlanCoordinate> boundary) => Boundary = Array.AsReadOnly(boundary.ToArray());
    }

    public sealed class PlanRecognitionResult
    {
        public const string HeuristicEngine = "ois-wall-graph-v2";
        public RecognitionFrame Frame { get; }
        public ScaleCheck Scale { get; }
        public double? CheckErrorMetres { get; }
        public IReadOnlyList<ProposedWall> Walls { get; }
        public IReadOnlyList<ProposedRoom> Rooms { get; }
        public IReadOnlyList<ProposedOpening> Openings { get; }
        public IReadOnlyList<RecognitionIssue> Issues { get; }
        public IReadOnlyList<ProposedWall> LineEvidence { get; }
        public string Engine { get; }
        public string Interpretation { get; }
        public bool HasEditableProposal => Rooms.Count > 0 &&
            (Scale == ScaleCheck.Verified || Scale == ScaleCheck.Unverified) &&
            !Issues.Contains(RecognitionIssue.RoomLimit);

        internal PlanRecognitionResult(RecognitionFrame frame, ScaleCheck scale, double? errorMetres,
            IEnumerable<ProposedWall> walls, IEnumerable<ProposedRoom> rooms,
            IEnumerable<ProposedOpening> openings, IEnumerable<RecognitionIssue> issues,
            IEnumerable<ProposedWall> lineEvidence = null, string engine = null, string interpretation = null)
        {
            Frame = frame;
            Scale = scale;
            CheckErrorMetres = errorMetres;
            Walls = Array.AsReadOnly(walls.ToArray());
            Rooms = Array.AsReadOnly(rooms.ToArray());
            Openings = Array.AsReadOnly(openings.ToArray());
            Issues = Array.AsReadOnly(issues.Distinct().ToArray());
            LineEvidence = Array.AsReadOnly((lineEvidence ?? Array.Empty<ProposedWall>()).ToArray());
            Engine = string.IsNullOrWhiteSpace(engine) ? HeuristicEngine : engine;
            Interpretation = string.IsNullOrWhiteSpace(interpretation) ? "heuristic" : interpretation;
        }
    }
}
