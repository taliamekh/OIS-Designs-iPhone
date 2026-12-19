using System;
using System.Collections.Generic;
using System.Threading;

namespace Ois.Recognition
{
    public readonly struct VectorStroke
    {
        public PlanCoordinate Start { get; }
        public PlanCoordinate End { get; }
        public double WidthPixels { get; }
        public byte Luminance { get; }

        public VectorStroke(PlanCoordinate start, PlanCoordinate end, double widthPixels, byte luminance = 0)
        {
            Start = start;
            End = end;
            WidthPixels = widthPixels;
            Luminance = luminance;
        }
    }

    public readonly struct VectorFill
    {
        public IReadOnlyList<PlanCoordinate> Contour { get; }
        public byte Luminance { get; }
        public VectorFill(IReadOnlyList<PlanCoordinate> contour, byte luminance = 0)
        {
            Contour = contour;
            Luminance = luminance;
        }
    }

    // For a provider that supplies flattened plan ink after PDF crop/rotation
    // and preview scaling. Coordinates must match the calibrated raster.
    public static class CalibratedVectorPage
    {
        public static PlanRecognitionResult Propose(int width, int height, PlanCalibration calibration,
            IReadOnlyList<VectorStroke> strokes, IReadOnlyList<VectorFill> fills,
            CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (width < 16 || height < 16 || width > PlanRecognizer.MaximumSide || height > PlanRecognizer.MaximumSide)
                throw new ArgumentOutOfRangeException(nameof(width), "Vector ink must fit the normalized page.");
            if (strokes == null || fills == null || strokes.Count > 40000 || fills.Count > 4000)
                throw new ArgumentException("Vector path count exceeds the analysis limit.");
            var pixels = new byte[width * height];
            Array.Fill(pixels, (byte)255);
            int budget = 32 * 1024 * 1024;

            foreach (var fill in fills)
            {
                cancellation.ThrowIfCancellationRequested();
                var contour = fill.Contour;
                if (contour == null || contour.Count < 3 || contour.Count > 512)
                    throw new ArgumentException("Check the vector contour.");
                double yMin = double.MaxValue, yMax = double.MinValue;
                foreach (var point in contour)
                {
                    CheckPoint(point);
                    yMin = Math.Min(yMin, point.Y);
                    yMax = Math.Max(yMax, point.Y);
                }
                var crossings = new List<double>();
                for (int row = Lower(yMin, height); row < Upper(yMax, height); row++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Spend(contour.Count);
                    crossings.Clear();
                    for (int i = 0; i < contour.Count; i++)
                    {
                        var a = contour[i];
                        var b = contour[(i + 1) % contour.Count];
                        if ((a.Y > row) != (b.Y > row))
                            crossings.Add(a.X + (b.X - a.X) * (row - a.Y) / (b.Y - a.Y));
                    }
                    crossings.Sort();
                    for (int i = 0; i + 1 < crossings.Count; i += 2)
                    {
                        int lo = Lower(Math.Ceiling(crossings[i]), width), hi = Upper(crossings[i + 1], width);
                        Spend(hi - lo);
                        for (int x = lo; x < hi; x++) Ink(x, row, fill.Luminance);
                    }
                }
            }
            foreach (var stroke in strokes)
            {
                cancellation.ThrowIfCancellationRequested();
                CheckPoint(stroke.Start);
                CheckPoint(stroke.End);
                if (!PlanCoordinate.IsFinite(stroke.WidthPixels) || stroke.WidthPixels < 0 || stroke.WidthPixels > 256)
                    throw new ArgumentException("Check the vector stroke width.");
                var radius = Math.Max(.60, stroke.WidthPixels / 2);
                var delta = stroke.End - stroke.Start;
                double lengthSquared = delta.X * delta.X + delta.Y * delta.Y;
                int bottom = Upper(Math.Max(stroke.Start.Y, stroke.End.Y) + radius, height);
                for (int row = Lower(Math.Min(stroke.Start.Y, stroke.End.Y) - radius, height); row < bottom; row++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    double t0 = 0, t1 = 1;
                    if (Math.Abs(delta.Y) > 1e-8)
                    {
                        var a = (row - radius - stroke.Start.Y) / delta.Y;
                        var b = (row + radius - stroke.Start.Y) / delta.Y;
                        t0 = Math.Clamp(Math.Min(a, b), 0, 1);
                        t1 = Math.Clamp(Math.Max(a, b), 0, 1);
                    }
                    double aX = stroke.Start.X + delta.X * t0, bX = stroke.Start.X + delta.X * t1;
                    int lo = Lower(Math.Min(aX, bX) - radius, width), hi = Upper(Math.Max(aX, bX) + radius, width);
                    Spend(hi - lo);
                    for (int x = lo; x < hi; x++)
                    {
                        var p = new PlanCoordinate(x, row) - stroke.Start;
                        double t = lengthSquared <= 1e-8 ? 0 :
                            Math.Clamp((p.X * delta.X + p.Y * delta.Y) / lengthSquared, 0, 1);
                        var difference = p - delta * t;
                        if (difference.X * difference.X + difference.Y * difference.Y <= radius * radius)
                            Ink(x, row, stroke.Luminance);
                    }
                }
            }
            return PlanRecognizer.Propose(pixels, width, height, calibration, cancellation);

            void Ink(int x, int y, byte gray)
            {
                int index = y * width + x;
                pixels[index] = Math.Min(pixels[index], gray);
            }

            void Spend(int charge)
            {
                budget -= Math.Max(1, charge);
                if (budget < 0) throw new ArgumentException("Vector ink exceeds the analysis limit.");
            }

            void CheckPoint(PlanCoordinate point)
            {
                if (!point.Finite || Math.Abs(point.X) > 4 * width || Math.Abs(point.Y) > 4 * height)
                    throw new ArgumentException("Vector ink falls outside the supported page range.");
            }
        }

        static int Lower(double value, int bound) => Math.Clamp((int)Math.Floor(value), 0, bound);
        static int Upper(double value, int bound) => Math.Clamp((int)Math.Floor(value) + 1, 0, bound);
    }
}
