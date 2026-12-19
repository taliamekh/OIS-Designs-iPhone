using System;
using System.Collections.Generic;
using System.Threading;

namespace Ois.Recognition
{
    internal sealed class RecognitionMask
    {
        readonly bool[] ink, darkInk, symbolInk;
        readonly int originX, originY;
        readonly double angle;
        public int Width { get; }
        public int Height { get; }
        public bool HasInk { get; }
        public double PixelsPerMetre { get; }
        public double AngleRadians => angle;

        public RecognitionMask(byte[] luminance, int width, int height, double pixelsPerMetre,
            CancellationToken cancellation, double? fixedAngleRadians = null)
        {
            PixelsPerMetre = pixelsPerMetre;
            int threshold = Threshold(luminance, cancellation);
            if (threshold >= 0)
            {
                var sample = SampleInk(luminance, width, height, threshold, cancellation);
                HasInk = sample.Count >= 35;
                if (HasInk) angle = fixedAngleRadians ?? FindAngle(sample, width, height, cancellation);
            }

            var a = RecognitionFrame.Rotate(new PlanCoordinate(width - 1, 0), -angle);
            var b = RecognitionFrame.Rotate(new PlanCoordinate(0, height - 1), -angle);
            var c = a + b;
            originX = (int)Math.Floor(Math.Min(0, Math.Min(a.X, Math.Min(b.X, c.X))));
            originY = (int)Math.Floor(Math.Min(0, Math.Min(a.Y, Math.Min(b.Y, c.Y))));
            Width = 1 + (int)Math.Ceiling(Math.Max(0, Math.Max(a.X, Math.Max(b.X, c.X)))) - originX;
            Height = 1 + (int)Math.Ceiling(Math.Max(0, Math.Max(a.Y, Math.Max(b.Y, c.Y)))) - originY;
            if (!HasInk) return;
            ink = new bool[Width * Height];
            darkInk = new bool[Width * Height];
            symbolInk = new bool[Width * Height];
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            for (int y = 0; y < Height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                var sx = originX * cos - (y + originY) * sin;
                var sy = originX * sin + (y + originY) * cos;
                for (int x = 0; x < Width; x++, sx += cos, sy += sin)
                {
                    int px = (int)Math.Floor(sx + .5);
                    int py = (int)Math.Floor(sy + .5);
                    if (px >= 0 && px < width && py >= 0 && py < height)
                    {
                        int value = luminance[py * width + px];
                        ink[y * Width + x] = value <= threshold;
                        // Antialiased hairlines can be lighter than the structural threshold.
                        symbolInk[y * Width + x] = value <= 192;
                        // A separate high-contrast cue leaves gray furniture
                        // fills out of structural stock. It shares precisely
                        // the same deskew and raster frame as normal evidence.
                        darkInk[y * Width + x] = value <= Math.Min(threshold, 90);
                    }
                }
            }
        }

        public bool At(bool horizontal, int along, int across, bool strongDark = false)
        {
            int x = horizontal ? along : across;
            int y = horizontal ? across : along;
            return ink != null && x >= 0 && y >= 0 && x < Width && y < Height &&
                (strongDark ? darkInk[y * Width + x] : ink[y * Width + x]);
        }

        public bool SymbolAt(bool horizontal, int along, int across)
        {
            int x = horizontal ? along : across;
            int y = horizontal ? across : along;
            return symbolInk != null && x >= 0 && y >= 0 && x < Width && y < Height && symbolInk[y * Width + x];
        }

        public RecognitionFrame Frame(PlanCoordinate sourceOrigin) => new(sourceOrigin, PixelsPerMetre, angle);

        public PlanCoordinate SourceToMask(PlanCoordinate pixel) =>
            RecognitionFrame.Rotate(pixel, -angle) - new PlanCoordinate(originX, originY);

        public PlanCoordinate MaskToSource(PlanCoordinate pixel) =>
            RecognitionFrame.Rotate(pixel + new PlanCoordinate(originX, originY), angle);

        public PlanCoordinate ToMetres(double x, double y, PlanCoordinate sourceOrigin) =>
            (new PlanCoordinate(x + originX, y + originY) -
                RecognitionFrame.Rotate(sourceOrigin, -angle)) * (1 / PixelsPerMetre);

        static int Threshold(byte[] pixels, CancellationToken cancellation)
        {
            var histogram = new int[256];
            long total = 0;
            for (int i = 0; i < pixels.Length; i += 3)
            {
                if ((i & 8191) == 0) cancellation.ThrowIfCancellationRequested();
                histogram[pixels[i]]++;
                total += pixels[i];
            }
            int count = (pixels.Length + 2) / 3;
            long lowerSum = 0;
            int lowerCount = 0;
            double best = 0;
            int split = -1;
            for (int value = 0; value < 255; value++)
            {
                lowerCount += histogram[value];
                lowerSum += (long)histogram[value] * value;
                int upperCount = count - lowerCount;
                if (lowerCount == 0 || upperCount == 0) continue;
                var separation = (double)(total - lowerSum) / upperCount - (double)lowerSum / lowerCount;
                double score = (double)lowerCount * upperCount * separation * separation;
                if (score <= best) continue;
                best = score;
                split = separation >= 26 ? (int)Math.Min(192, (double)lowerSum / lowerCount + separation * .48) : -1;
            }
            return split;
        }

        static List<PlanCoordinate> SampleInk(byte[] pixels, int width, int height, int threshold,
            CancellationToken cancellation)
        {
            const int maximum = 32000;
            var points = new List<PlanCoordinate>();
            int stride = Math.Max(1, pixels.Length / 210000);
            for (int y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                // A linear row phase (y % stride) samples a diagonal lattice.
                // Its projection creates an artificial peak at exactly -45°
                // on larger previews, stronger than genuine thick wall ink.
                // Scramble the phase deterministically while keeping a bounded,
                // repeatable sample that has no preferred diagonal direction.
                uint phaseBits = unchecked((uint)y * 2654435761u);
                phaseBits ^= phaseBits >> 16;
                phaseBits = unchecked(phaseBits * 2246822519u);
                phaseBits ^= phaseBits >> 13;
                int phase = (int)(phaseBits % (uint)stride);
                for (int x = phase; x < width; x += stride)
                {
                    if (pixels[y * width + x] <= threshold) points.Add(new PlanCoordinate(x, y));
                }
            }
            if (points.Count <= maximum) return points;
            var subset = new List<PlanCoordinate>(maximum);
            for (int i = 0; i < maximum; i++) subset.Add(points[(int)((long)i * points.Count / maximum)]);
            return subset;
        }

        static double FindAngle(IReadOnlyList<PlanCoordinate> points, int width, int height,
            CancellationToken cancellation)
        {
            int extent = width + height + 4;
            var u = new int[2 * extent];
            var v = new int[2 * extent];
            var best = Score(0);
            double bestDegrees = 0;
            for (int degrees = -45; degrees < 45; degrees += 3) Evaluate(degrees);
            double seed = bestDegrees;
            for (int step = -15; step <= 15; step++) Evaluate(seed + step * .2);
            return bestDegrees * Math.PI / 180;

            void Evaluate(double degrees)
            {
                cancellation.ThrowIfCancellationRequested();
                if (degrees < -45) degrees += 90;
                if (degrees >= 45) degrees -= 90;
                var score = Score(degrees);
                if (score > best)
                {
                    best = score;
                    bestDegrees = degrees;
                }
            }

            double Score(double degrees)
            {
                Array.Clear(u, 0, u.Length);
                Array.Clear(v, 0, v.Length);
                double angle = degrees * Math.PI / 180;
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                foreach (var point in points)
                {
                    u[extent + (int)Math.Floor(cos * point.X + sin * point.Y + .5)]++;
                    v[extent + (int)Math.Floor(-sin * point.X + cos * point.Y + .5)]++;
                }
                // Integrate nearby bins to avoid choosing a tiny rotation just to change
                // the rounding of thick, perfectly horizontal marks.
                double energy = 0;
                for (int i = 1; i + 1 < u.Length; i++)
                    energy += (double)u[i] * (u[i] + u[i - 1] + u[i + 1]) +
                        (double)v[i] * (v[i] + v[i - 1] + v[i + 1]);
                return energy / (1 + .0004 * Math.Abs(degrees));
            }
        }
    }
}
