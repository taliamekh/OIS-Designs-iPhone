using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Ois.Recognition;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    // Evidence only. Neither OCR nor page DPI may set a floor's scale without confirmation.
    internal sealed partial class PlanDimensions
    {
        internal PlanSpan Horizontal { get; }
        internal PlanSpan Vertical { get; }
        internal string Caption { get; }

        PlanDimensions(PlanSpan horizontal, PlanSpan vertical, string caption)
        {
            Horizontal = horizontal;
            Vertical = vertical;
            Caption = caption;
        }

        static bool Length(string label, out double metres)
        {
            metres = 0;
            if (label.Length > 32) return false;
            label = label.Replace('\u2032', '\'').Replace('\u2033', '"');
            var match = Regex.Match(label, @"^([0-9]+(?:\.[0-9]+)?)\s*(mm|cm|m|ft)$");
            if (!match.Success)
                return label.Contains("'") && label.EndsWith("\"", StringComparison.Ordinal) &&
                    Measurement.Read(label, 0, MeasurementUnit.FeetAndInches, out metres);
            if (!double.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out double value)) return false;
            metres = value * (match.Groups[2].Value switch { "mm" => .001, "cm" => .01, "ft" => .3048, _ => 1 });
            return true;
        }

        internal static PlanDimensions Find(byte[] gray, PlanTextPage text, CancellationToken token)
        {
            return Find(gray, text, token, null, null);
        }

        static PlanDimensions Find(byte[] gray, PlanTextPage text, CancellationToken token,
            List<Arrow> arrows, List<(Arrow arrow, string label, double metres)> enlarged)
        {
            int w = text.Width, h = text.Height;
            if (gray.Length != (long)w * h) return null;
            arrows ??= Arrows(gray, w, h, token);
            if (arrows.Count > 48) arrows = new List<Arrow>();
            var across = new List<(PlanSpan span, string label)>();
            var down = new List<(PlanSpan span, string label)>();
            void Add(bool vertical, PlanSpan span, string label)
            {
                // Apply recognition resolution limits before counting competing readings.
                double pixelsPerMetre = span.Length / span.Metres;
                var found = vertical ? down : across;
                if (pixelsPerMetre >= 8 && pixelsPerMetre <= 4096 && span.IsValid(w, h) &&
                    !found.Exists(f => f.span.Equals(span))) found.Add((span, label));
            }

            void AddArrow(Arrow arrow, string label, double metres) => Add(arrow.Vertical, new PlanSpan
            {
                A = arrow.Point(arrow.First), B = arrow.Point(arrow.Last), Metres = metres
            }, label);

            if (enlarged != null)
                foreach (var reading in enlarged)
                    AddArrow(reading.arrow, reading.label, reading.metres);

            int labels = 0;
            foreach (var line in text.Lines)
            {
                token.ThrowIfCancellationRequested();
                string label = line.Text.Trim();
                var box = line.Bounds;
                if (!Length(label, out double metres) || box.Width < 3 || box.Height < 3 ||
                    box.Left < 0 || box.Top < 0 || box.Right > w || box.Bottom > h) continue;
                if (++labels > 48) return null;
                foreach (var arrow in arrows)
                {
                    if (arrow.Vertical ? box.Width >= box.Height : box.Height >= box.Width) continue;
                    double along = arrow.Vertical ? box.Centre.Y : box.Centre.X;
                    double acrossLine = arrow.Vertical ? box.Centre.X : box.Centre.Y;
                    double size = Math.Min(box.Width, box.Height);
                    if (Math.Abs(along - arrow.Middle) <= .11 * (arrow.Last - arrow.First) &&
                        Math.Abs(acrossLine - arrow.Row) <= 3 * size) AddArrow(arrow, label, metres);
                }
                Scan(false);
                Scan(true);

                void Scan(bool vertical)
                {
                    int extent = vertical ? h : w, depth = vertical ? w : h;
                    int mid = (int)(vertical ? box.Centre.Y : box.Centre.X);
                    int size = Math.Min(48, (int)Math.Min(box.Width, box.Height));
                    int from = Math.Max(0, (int)(vertical ? box.Left : box.Top) - 3 * size);
                    int to = Math.Min(depth, (int)(vertical ? box.Right : box.Bottom) + 3 * size);
                    bool Dark(int x, int y) => gray[vertical ? x * w + y : y * w + x] < 175;
                    PlanPixel Point(int x, int y) => vertical ? new PlanPixel(y + .5, x + .5) : new PlanPixel(x + .5, y + .5);
                    for (int y = from; y < to; y++)
                    {
                        if (!Dark(mid, y)) continue;
                        int first = y;
                        while (y + 1 < to && Dark(mid, y + 1)) y++;
                        if (y - first + 1 > Math.Max(2, size / 3)) continue;
                        int row = (first + y) / 2;
                        int a = mid, b = mid;
                        while (a > 0 && Dark(a - 1, row)) a--;
                        while (b + 1 < extent && Dark(b + 1, row)) b++;
                        if (b - a < Math.Max(48, 6 * size) || Math.Abs(a + b - 2 * mid) > .22 * (b - a)) continue;
                        // Require extension lines crossing both ends, not just a nearby wall.
                        int Cross(int end)
                        {
                            int reach = Math.Max(3, size / 3);
                            if (row < reach || row + reach >= depth) return -1;
                            for (int x = Math.Max(0, end - 4); x <= Math.Min(extent - 1, end + 4); x++)
                            {
                                int i = -reach;
                                while (i <= reach && Dark(x, row + i)) i++;
                                if (i > reach) return x;
                            }
                            return -1;
                        }
                        int left = Cross(a), right = Cross(b);
                        if (left < 0 || right < 0) continue;
                        var span = new PlanSpan { A = Point(left, row), B = Point(right, row), Metres = metres };
                        Add(vertical, span, label);
                    }
                }
            }

            // A chain can supply many independent checks. Retain the longest
            // observed pair, never an average or an inferred overall dimension.
            if (across.Count == 0 || down.Count == 0) return null;
            var x = across[0];
            var y = down[0];
            foreach (var a in across)
                if (a.span.Length > x.span.Length) x = a;
            foreach (var b in down)
                if (b.span.Length > y.span.Length) y = b;
            foreach (var axis in new[] { across, down })
                foreach (var reading in axis)
                {
                    var span = reading.span;
                    if (axis.Exists(other => other.span.A.Distance(span.A) <= 3 &&
                        other.span.B.Distance(span.B) <= 3 && other.span.Metres != span.Metres)) return null;
                    double error = span.Length * x.span.Metres / x.span.Length - span.Metres;
                    if (Math.Abs(error) > .02 * span.Metres) return null;
                }
            return new PlanDimensions(x.span, y.span, $"Width {x.label} / height {y.label}");
        }
    }
}
