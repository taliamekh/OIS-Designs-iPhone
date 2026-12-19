using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ois.RoomPreview
{
    // Union of projected triangles. Disconnected parts and empty spaces remain empty;
    // bounds are used only to choose a sampling area, never as the selection shape.
    internal sealed class FurnitureSilhouetteCoverage
    {
        const int Maximum = 256;
        const int WordsPerRow = Maximum / 64;
        readonly ulong[] covered = new ulong[Maximum * WordsPerRow];
        readonly List<(Vector2 a, Vector2 b)> edges = new();
        Rect bounds;
        int width, height;
        internal IReadOnlyList<(Vector2 a, Vector2 b)> Edges => edges;

        internal void Reset(Rect area, int resolution = Maximum)
        {
            bounds = area;
            float longest = Mathf.Max(area.width, area.height);
            width = Mathf.Clamp(Mathf.CeilToInt(area.width / longest * resolution), 1, Maximum);
            height = Mathf.Clamp(Mathf.CeilToInt(area.height / longest * resolution), 1, Maximum);
            Array.Clear(covered, 0, covered.Length); edges.Clear();
        }

        internal void AddTriangle(Vector2 a, Vector2 b, Vector2 c)
        {
            a = Grid(a); b = Grid(b); c = Grid(c);
            var ab = new RasterEdge(a, b, height);
            var bc = new RasterEdge(b, c, height);
            var ca = new RasterEdge(c, a, height);
            // Exactly two nonhorizontal edges cross each half-open scanline.
            // Pair their precomputed row ranges rather than testing all three
            // edges and recomputing their min/max Y for every covered row.
            FillPair(ab, bc); FillPair(bc, ca); FillPair(ca, ab);
        }

        void FillPair(RasterEdge a, RasterEdge b)
        {
            int first = Mathf.Max(a.First, b.First), last = Mathf.Min(a.Last, b.Last);
            for (int row = first; row <= last; row++)
            {
                float x = a.Cross(row), y = b.Cross(row);
                float left = Mathf.Min(x, y), right = Mathf.Max(x, y);
                if (!float.IsFinite(left) || !float.IsFinite(right)) continue;
                int start = Mathf.Max(0, Mathf.CeilToInt(left - .5f));
                int stop = Mathf.Min(width - 1, Mathf.FloorToInt(right - .5f));
                if (stop >= start) FillSpan(row, start, stop);
            }
        }

        void FillSpan(int row, int start, int stop)
        {
            int first = start >> 6, last = stop >> 6, offset = row * WordsPerRow;
            ulong low = ulong.MaxValue << (start & 63), high = ulong.MaxValue >> (63 - (stop & 63));
            if (first == last) { covered[offset + first] |= low & high; return; }
            covered[offset + first] |= low;
            for (int word = first + 1; word < last; word++) covered[offset + word] = ulong.MaxValue;
            covered[offset + last] |= high;
        }

        readonly struct RasterEdge
        {
            readonly Vector2 a, b;
            readonly float deltaY;
            internal readonly int First, Last;
            internal RasterEdge(Vector2 from, Vector2 to, int rows)
            {
                a = from; b = to; deltaY = to.y - from.y;
                if (from.y == to.y) { First = 1; Last = 0; return; }
                First = Mathf.Clamp(Mathf.CeilToInt(Mathf.Min(from.y, to.y) - .5f), 0, rows);
                Last = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(from.y, to.y) - .5f), 0, rows) - 1;
            }
            // Preserve the old endpoint order and division/Lerp operation order;
            // reversing edges or using inverse slopes can move boundary pixels.
            internal float Cross(int row) => Mathf.LerpUnclamped(a.x, b.x, (row + .5f - a.y) / deltaY);
        }

        internal bool Contains(Vector2 point)
        {
            var grid = Grid(point);
            return At(Mathf.FloorToInt(grid.x), Mathf.FloorToInt(grid.y));
        }

        internal void Trace()
        {
            edges.Clear();
            for (int y = 0; y <= height; y++)
            {
                int start = -1;
                for (int x = 0; x <= width; x++)
                {
                    bool edge = x < width && At(x, y) != At(x, y - 1);
                    if (edge && start < 0) start = x;
                    if (!edge && start >= 0) { edges.Add((Point(start, y), Point(x, y))); start = -1; }
                }
            }
            for (int x = 0; x <= width; x++)
            {
                int start = -1;
                for (int y = 0; y <= height; y++)
                {
                    bool edge = y < height && At(x, y) != At(x - 1, y);
                    if (edge && start < 0) start = y;
                    if (!edge && start >= 0) { edges.Add((Point(x, start), Point(x, y))); start = -1; }
                }
            }
        }

        bool At(int x, int y) => x >= 0 && x < width && y >= 0 && y < height &&
            (covered[y * WordsPerRow + (x >> 6)] & (1UL << (x & 63))) != 0;
        Vector2 Grid(Vector2 point) => new((point.x - bounds.xMin) / bounds.width * width, (point.y - bounds.yMin) / bounds.height * height);
        Vector2 Point(int x, int y) => new(bounds.xMin + bounds.width * x / width, bounds.yMin + bounds.height * y / height);
    }
}
