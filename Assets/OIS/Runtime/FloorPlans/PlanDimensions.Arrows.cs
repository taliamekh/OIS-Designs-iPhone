using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ois.Recognition;

namespace Ois.RoomPreview
{
    internal sealed partial class PlanDimensions
    {
        // Work along the shaft in either orientation. Neighbouring tips can touch,
        // so split a chain at flared strokes instead of scanning to the last ink.
        readonly struct Arrow
        {
            internal readonly bool Vertical;
            internal readonly int First, Last, Row;
            internal int Middle => (First + Last) / 2;

            internal Arrow(bool vertical, int first, int last, int row)
            {
                Vertical = vertical;
                First = first;
                Last = last;
                Row = row;
            }

            internal PlanPixel Point(int x) => Vertical
                ? new PlanPixel(Row + .5, x + .5) : new PlanPixel(x + .5, Row + .5);
        }

        static List<Arrow> Arrows(byte[] gray, int w, int h, CancellationToken token)
        {
            var result = new List<Arrow>();
            Scan(false);
            Scan(true);
            return result;

            void Scan(bool vertical)
            {
                int extent = vertical ? h : w, depth = vertical ? w : h;
                int Ink(int x, int y) => 255 - gray[vertical ? x * w + y : y * w + x];
                for (int y = 2; y < depth - 2 && result.Count <= 48; y++)
                {
                    token.ThrowIfCancellationRequested();
                    bool Flare(int x) => Ink(x, y - 1) > 43 && Ink(x, y + 1) > 43;
                    int Tip(int start, int step)
                    {
                        int end = start;
                        while (end >= 0 && end < extent && Flare(end))
                        {
                            if (Math.Abs(end - start) >= 12) return -1;
                            end += step;
                        }
                        int count = Math.Abs(end - start);
                        if (count < 3) return -1;
                        // Triangles narrow towards the tip. Reject rectangular wall
                        // intersections and look for ink on both sides of the base.
                        int Width(int x) => Ink(x, y - 2) + Ink(x, y + 2);
                        int wide = Math.Max(Width(start), Width(start + step));
                        if (wide < 240 || wide < Width(end - step) + 100) return -1;
                        int tip = end - step;
                        for (int i = 0; i < count / 2 && tip + step >= 0 && tip + step < extent &&
                            Ink(tip + step, y) > 35; i++) tip += step;
                        return tip;
                    }
                    for (int x = 0; x < extent; x++)
                    {
                        if (Ink(x, y) <= 35 || Flare(x)) continue;
                        int start = x;
                        while (x < extent && Ink(x, y) > 35 && !Flare(x)) x++;
                        if (x - start < 36 || start == 0 || x == extent) continue;
                        int mid = (start + x) / 2;
                        if (Ink(mid, y - 2) > 35 || Ink(mid, y + 2) > 35) continue;
                        int first = Tip(start - 1, -1), last = Tip(x, 1);
                        if (first >= 0 && last - first >= 48)
                            result.Add(new Arrow(vertical, first, last, y));
                    }
                }
            }
        }

        // Small annotation text is typically 5-9 pixels tall. Leave a gap
        // to exclude the shaft and white padding between OCR lines.
        const int CropWidth = 36, CropHeight = 11, Gap = 4, Zoom = 6;
        const int CellWidth = (CropWidth + 12) * Zoom, CellHeight = (CropHeight + 9) * Zoom;
        const int MaxCells = PlanImportLimits.MaxSide / CellHeight;

        // Pack isolated tiny labels into one bounded OCR request. Keep this
        // separate from room text so enlarged coordinates never reach geometry.
        static byte[] Enlarge(byte[] gray, int w, int h, List<Arrow> arrows,
            List<Arrow> cells, CancellationToken token)
        {
            var sheet = new byte[CellWidth * CellHeight * MaxCells];
            Array.Fill(sheet, (byte)255);
            foreach (var arrow in arrows)
            {
                token.ThrowIfCancellationRequested();
                for (int side = -1; side <= 1; side += 2)
                {
                    // Rotate side labels into the horizontal reading direction.
                    int Sample(int x, int y)
                    {
                        int along = arrow.Middle + (arrow.Vertical ? side : 1) * (x - CropWidth / 2);
                        int across = arrow.Row + side * (Gap + CropHeight / 2) +
                            (arrow.Vertical ? -side : 1) * (y - CropHeight / 2);
                        int u = arrow.Vertical ? across : along, v = arrow.Vertical ? along : across;
                        return u < 0 || v < 0 || u >= w || v >= h ? 255 : gray[v * w + u];
                    }
                    int ink = 0;
                    for (int y = 0; y < CropHeight; y++)
                        for (int x = 0; x < CropWidth; x++)
                            if (Sample(x, y) < 210) ink++;
                    if (ink < 12 || ink > 150) continue;
                    bool clipped = false;
                    for (int y = 0; y < CropHeight; y++)
                        if (Sample(0, y) < 210 || Sample(CropWidth - 1, y) < 210) clipped = true;
                    if (clipped) continue;
                    if (cells.Count == MaxCells) return null;
                    int offset = (cells.Count * CellHeight + 4 * Zoom) * CellWidth + 6 * Zoom;
                    cells.Add(arrow);
                    for (int y = 0; y < CropHeight * Zoom; y++)
                        for (int x = 0; x < CropWidth * Zoom; x++)
                        {
                            double sx = Math.Max(0, Math.Min(CropWidth - 1, (x + .5) / Zoom - .5));
                            double sy = Math.Max(0, Math.Min(CropHeight - 1, (y + .5) / Zoom - .5));
                            int i = (int)sx, j = (int)sy;
                            double dx = sx - i, dy = sy - j;
                            double Mix(int row) => Sample(i, row) * (1 - dx) + Sample(i + 1, row) * dx;
                            double value = Mix(j) * (1 - dy) + Mix(j + 1) * dy;
                            sheet[offset + y * CellWidth + x] = (byte)Math.Max(0, 255 - (255 - value) * 1.6);
                        }
                }
            }
            Array.Resize(ref sheet, cells.Count * CellHeight * CellWidth);
            return sheet;
        }

        internal static async Task<PlanDimensions> ReadAsync(byte[] gray, PlanTextPage text, CancellationToken token)
        {
            int w = text.Width, h = text.Height;
            if (gray.Length != (long)w * h) return null;
            var cells = new List<Arrow>();
            var arrows = await Task.Run(() => Arrows(gray, w, h, token), token);
            var original = await Task.Run(() => Find(gray, text, token, arrows, null), token);
            if (original != null || arrows.Count > 48 || !arrows.Exists(a => a.Vertical) ||
                !arrows.Exists(a => !a.Vertical)) return original;

            var sheet = await Task.Run(() => Enlarge(gray, w, h, arrows, cells, token), token);
            if (sheet == null || cells.Count < 2) return null;
            var detail = await PlanTextRecognition.RecognizeAsync(sheet, CellWidth, cells.Count * CellHeight, token);
            var readings = new List<(Arrow, string, double)>();
            foreach (var line in detail.Lines)
            {
                token.ThrowIfCancellationRequested();
                var box = line.Bounds;
                int index = (int)(box.Top / CellHeight);
                if (box.Left < 0 || box.Right > CellWidth || box.Width < 2 * Zoom || box.Top < 0 ||
                    index >= cells.Count || box.Bottom > (index + 1) * CellHeight ||
                    Math.Abs(box.Centre.X - CellWidth / 2) > 5 * Zoom || box.Height < 3 * Zoom) continue;
                string label = line.Text.Trim();
                // Windows can merge the two tiny inch strokes into a bullet.
                // Require an explicit feet separator and raised terminal ink.
                if (label.EndsWith("\u2022", StringComparison.Ordinal) && label.Contains("'") &&
                    RaisedMark(sheet, box)) label = label.Substring(0, label.Length - 1) + "\"";
                if (Length(label, out double metres))
                {
                    if (readings.Count >= 48) return null;
                    readings.Add((cells[index], label, metres));
                }
            }
            return await Task.Run(() => Find(gray, text, token, arrows, readings), token);
        }

        static bool RaisedMark(byte[] sheet, PlanTextBounds box)
        {
            int upper = 0;
            for (int y = (int)box.Top; y < box.Bottom; y++)
                for (int x = (int)box.Right - 2 * Zoom; x < box.Right; x++)
                    if (sheet[y * CellWidth + x] < 160)
                    {
                        if (y >= box.Centre.Y) return false;
                        upper++;
                    }
            return upper >= Zoom * Zoom;
        }
    }
}
