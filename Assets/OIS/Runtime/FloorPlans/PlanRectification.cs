using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Ois.RoomPreview
{
    internal sealed class PlanRectification
    {
        internal int Width { get; }
        internal int Height { get; }
        internal int Turns { get; }
        internal double Aspect { get; }
        internal PlanPixel[] Corners { get; }
        readonly double ax, bx, ay, by, g, h;

        internal PlanRectification(int width, int height, int turns, PlanPixel[] corners = null, double ratio = 0)
        {
            Turns = turns & 3;
            Aspect = ratio;
            (Width, Height) = Turns % 2 == 0 ? (width, height) : (height, width);
            if (corners == null) return;
            if (corners.Length != 4) throw new IOException("Mark all four corners in clockwise order.");
            for (int i = 0; i < 4; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % 4];
                var c = corners[(i + 2) % 4];
                if (!a.In(1, 1) || (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X) <= .00001)
                    throw new IOException("Mark the upper left, upper right, lower right and lower left corners in order.");
            }

            Corners = (PlanPixel[])corners.Clone();
            PlanPixel Scale(PlanPixel p) => new(p.X * Width, p.Y * Height);
            double w = (Scale(corners[0]).Distance(Scale(corners[1])) + Scale(corners[3]).Distance(Scale(corners[2]))) * .5;
            double d = (Scale(corners[0]).Distance(Scale(corners[3])) + Scale(corners[1]).Distance(Scale(corners[2]))) * .5;
            if (ratio != 0)
            {
                if (!(ratio >= .05 && ratio <= 20)) throw new IOException("Enter a width divided by height between 0.05 and 20.");
                w = Math.Min(w, d * ratio);
                d = w / ratio;
            }
            Width = (int)Math.Clamp(Math.Round(w), 1, PlanImportLimits.MaxSide);
            Height = (int)Math.Clamp(Math.Round(d), 1, PlanImportLimits.MaxSide);
            if (Width < 16 || Height < 16) throw new IOException("The corrected area is too small to calibrate.");

            var (p, q, r, s) = (corners[0], corners[1], corners[2], corners[3]);
            double dx1 = q.X - r.X, dx2 = s.X - r.X, dx3 = p.X - q.X + r.X - s.X;
            double dy1 = q.Y - r.Y, dy2 = s.Y - r.Y, dy3 = p.Y - q.Y + r.Y - s.Y;
            double det = dx1 * dy2 - dx2 * dy1;
            g = (dx3 * dy2 - dx2 * dy3) / det;
            h = (dx1 * dy3 - dx3 * dy1) / det;
            if (Math.Min(1 + g, Math.Min(1 + h, 1 + g + h)) <= .00001)
                throw new IOException("The four corners make an invalid perspective.");
            (ax, bx) = (q.X - p.X + g * q.X, s.X - p.X + h * s.X);
            (ay, by) = (q.Y - p.Y + g * q.Y, s.Y - p.Y + h * s.Y);
        }

        internal PlanPixel SourceAt(double u, double v)
        {
            if (Corners != null)
            {
                double denominator = 1 + g * u + h * v;
                (u, v) = ((Corners[0].X + ax * u + bx * v) / denominator,
                    (Corners[0].Y + ay * u + by * v) / denominator);
            }
            return Turns switch
            {
                1 => new PlanPixel(v, 1 - u),
                2 => new PlanPixel(1 - u, 1 - v),
                3 => new PlanPixel(1 - v, u),
                _ => new PlanPixel(u, v)
            };
        }

        internal Color32[] Resample(Color32[] pixels, int sourceWidth, int sourceHeight, CancellationToken cancellation)
        {
            var corrected = new Color32[Width * Height];
            for (int y = 0; y < Height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int x = 0; x < Width; x++)
                {
                    var p = SourceAt((x + .5) / Width, 1 - (y + .5) / Height);
                    var sx = (int)Math.Clamp(p.X * sourceWidth, 0, sourceWidth - 1);
                    var sy = (int)Math.Clamp((1 - p.Y) * sourceHeight, 0, sourceHeight - 1);
                    corrected[y * Width + x] = pixels[sy * sourceWidth + sx];
                }
            }
            return corrected;
        }
    }

    internal static class PlanRaster
    {
        internal static Texture2D Read(string path, int maxSide, bool readable)
        {
            var (bytes, width, height) = ReadPng(path, maxSide);
            return Read(bytes, width, height, readable);
        }

        internal static Texture2D Read(byte[] bytes, int width, int height, bool readable)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (texture.LoadImage(bytes, markNonReadable: !readable) && texture.width == width && texture.height == height)
                return texture;
            UnityEngine.Object.Destroy(texture);
            throw new IOException("The rendered plan image could not be read.");
        }

        internal static (byte[] bytes, int width, int height) ReadPng(string path, int maxSide)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < 24 || stream.Length > PlanImportLimits.MaxRasterBytes)
                throw new IOException("The rendered plan image exceeded its size limit.");
            using var reader = new BinaryReader(stream);
            var bytes = reader.ReadBytes((int)stream.Length);
            uint Read32(int i) => ((uint)bytes[i] << 24) | ((uint)bytes[i + 1] << 16) | ((uint)bytes[i + 2] << 8) | bytes[i + 3];
            uint width = Read32(16), height = Read32(20);
            if (Read32(0) != 0x89504e47 || Read32(4) != 0x0d0a1a0a || Read32(8) != 13 || Read32(12) != 0x49484452 ||
                width < 1 || height < 1 || width > maxSide || height > maxSide)
                throw new IOException("The rendered plan image has invalid dimensions.");
            return (bytes, (int)width, (int)height);
        }

        internal static async Task CorrectAsync(PlanImportPage page, int turns, PlanPixel[] corners, double ratio,
            CancellationToken cancellation, bool remember = true)
        {
            var (baseBytes, width, height) = ReadPng(page.BaseRasterPath, PlanImportLimits.MaxSide);
            var correction = new PlanRectification(width, height, turns, corners, ratio);
            string pending = page.RasterPath + ".tmp";
            Texture2D source = null, corrected = null;
            int outputWidth = correction.Width, outputHeight = correction.Height;
            try
            {
                bool enhanced = false;
                if (page.Kind == PlanFileKind.Pdf && corners != null &&
                    Math.Abs(corners[0].Y - corners[1].Y) < 1e-8 &&
                    Math.Abs(corners[1].X - corners[2].X) < 1e-8 &&
                    Math.Abs(corners[2].Y - corners[3].Y) < 1e-8 &&
                    Math.Abs(corners[3].X - corners[0].X) < 1e-8)
                {
                    var a = correction.SourceAt(0, 0);
                    var b = correction.SourceAt(1, 1);
                    double left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X);
                    double top = Math.Min(a.Y, b.Y), bottom = Math.Max(a.Y, b.Y);
                    if ((right - left) * (bottom - top) < .75)
                    {
                        bool regionRendered = false;
                        try
                        {
                            await PlanRegionRenderer.RenderAsync(page.SourcePath, page.PageIndex, PlanImportLimits.MaxSide,
                                left, top, right, bottom, pending, cancellation);
                            regionRendered = true;
                        }
                        catch (Exception error) when (PlanImportSession.IsPlanError(error))
                        {
                            // Region rendering is a resolution improvement. A provider's
                            // already validated preview remains a usable crop source.
                            if (File.Exists(pending)) File.Delete(pending);
                        }
                        if (regionRendered)
                        {
                            var (regionBytes, regionWidth, regionHeight) = ReadPng(pending, PlanImportLimits.MaxSide);
                            outputWidth = regionWidth;
                            outputHeight = regionHeight;
                            if (correction.Turns != 0 || ratio > 0)
                            {
                                source = Read(regionBytes, regionWidth, regionHeight, readable: true);
                                var pixels = source.GetPixels32();
                                UnityEngine.Object.Destroy(source);
                                source = null;
                                var rotate = new PlanRectification(regionWidth, regionHeight, correction.Turns,
                                    ratio > 0 ? new[] { new PlanPixel(0, 0), new PlanPixel(1, 0),
                                        new PlanPixel(1, 1), new PlanPixel(0, 1) } : null, ratio);
                                var rotated = await Task.Run(() => rotate.Resample(pixels, regionWidth, regionHeight, cancellation), cancellation);
                                corrected = new Texture2D(rotate.Width, rotate.Height, TextureFormat.RGBA32, false);
                                corrected.SetPixels32(rotated);
                                File.WriteAllBytes(pending, corrected.EncodeToPNG());
                                outputWidth = rotate.Width;
                                outputHeight = rotate.Height;
                            }
                            enhanced = true;
                        }
                    }
                }
                if (!enhanced && correction.Turns == 0 && corners == null) File.WriteAllBytes(pending, baseBytes);
                else if (!enhanced)
                {
                    source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!source.LoadImage(baseBytes)) throw new IOException("The rendered plan image could not be read.");
                    var pixels = source.GetPixels32();
                    UnityEngine.Object.Destroy(source);
                    source = null;
                    var result = await Task.Run(() => correction.Resample(pixels, width, height, cancellation), cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    corrected = new Texture2D(correction.Width, correction.Height, TextureFormat.RGBA32, false);
                    corrected.SetPixels32(result);
                    File.WriteAllBytes(pending, corrected.EncodeToPNG());
                }
                cancellation.ThrowIfCancellationRequested();
                if (File.Exists(page.RasterPath)) File.Replace(pending, page.RasterPath, null);
                else File.Move(pending, page.RasterPath);
                if (remember) page.ApplyRaster(correction, width, height, outputWidth, outputHeight);
            }
            finally
            {
                if (source) UnityEngine.Object.Destroy(source);
                if (corrected) UnityEngine.Object.Destroy(corrected);
                if (File.Exists(pending)) File.Delete(pending);
            }
        }
    }
}
