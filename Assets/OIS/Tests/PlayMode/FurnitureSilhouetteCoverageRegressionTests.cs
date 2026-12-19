using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSilhouetteCoverageRegressionTests
    {
        [TestCase(256)] [TestCase(128)] [TestCase(64)] [TestCase(16)]
        public void RandomizedTriangleUnionsKeepEveryLegacyCellAndContour(int resolution)
        {
            var random = new System.Random(73691);
            for (int batch = 0; batch < 8; batch++)
            {
                var area = batch % 2 == 0 ? new Rect(-3, -2, 7, 4) : new Rect(11, -17, 3, 8);
                Compare(area, resolution, Add);
                void Add(Action<Vector2, Vector2, Vector2> triangle)
                {
                    for (int i = 0; i < 40; i++) triangle(Point(), Point(), Point());
                    Vector2 Point() => new(area.xMin + ((float)random.NextDouble() * 2 - .5f) * area.width,
                        area.yMin + ((float)random.NextDouble() * 2 - .5f) * area.height);
                }
            }
        }

        [Test]
        public void HolesDisconnectedPartsAndClippedNearPlaneFansKeepExactCoverage()
        {
            var area = new Rect(0, 0, 8, 4);
            Compare(area, 256, add =>
            {
                Rectangle(0, 0, 3, 1); Rectangle(0, 1, 1, 3);
                Rectangle(2, 1, 3, 3); Rectangle(1, 2, 2, 3);
                Rectangle(5, 1, 6, 2);
                // Fan after near-plane clipping: large offscreen coordinates
                // exercise clipping to the coverage grid without loose bounds.
                add(new(-1000, -30), new(2000, -10), new(7.7f, .2f));
                add(new(-1000, -30), new(7.7f, .2f), new(7.5f, .6f));
                void Rectangle(float x, float y, float right, float top)
                {
                    add(new(x, y), new(right, y), new(right, top));
                    add(new(x, y), new(right, top), new(x, top));
                }
            }, actual =>
            {
                Assert.That(actual.Contains(new Vector2(1.5f, 1.5f)), Is.False, "The hole stays empty.");
                Assert.That(actual.Contains(new Vector2(4, 2)), Is.False, "Disconnected pieces do not bridge.");
                Assert.That(actual.Contains(new Vector2(5.5f, 1.5f)), Is.True);
            });
        }

        [Test]
        public void HalfPixelVerticesDegeneratesAndEveryWordBoundaryKeepExactCoverage()
        {
            Compare(new Rect(0, 0, 256, 256), 256, add =>
            {
                foreach (float x in new[] { -.5f, .5f, 63.5f, 64.5f, 127.5f, 128.5f, 191.5f, 192.5f, 255.5f, 256.5f })
                {
                    add(new(x, .5f), new(x + .5f, 128.5f), new(x - .5f, 255.5f));
                    add(new(x, 64.5f), new(x + 2, 64.5f), new(x + 7, 64.5f));
                    add(new(x, 128.5f), new(x, 128.5f), new(x, 192.5f));
                }
                add(new(-500, -500), new(500, -500), new(500, -.5f));
                add(new(-500, 256.5f), new(500, 256.5f), new(500, 500));
            });
        }

        [Test]
        public void DenseOverlappingUnionReducesCpuWithoutChangingContours()
        {
            var actual = new FurnitureSilhouetteCoverage(); var expected = new LegacyCoverage();
            var area = new Rect(0, 0, 256, 256);
            var triangles = new (Vector2 a, Vector2 b, Vector2 c)[1500];
            for (int i = 0; i < triangles.Length; i++)
            {
                float shift = i % 17 * .21f;
                triangles[i] = (new Vector2(3 + shift, 2), new Vector2(251, 13 + shift), new Vector2(100 + shift, 251));
            }
            var watch = new System.Diagnostics.Stopwatch();
            var bitset = new List<double>(); var legacy = new List<double>();
            for (int pass = 0; pass < 4; pass++)
            {
                watch.Restart(); actual.Reset(area);
                foreach (var triangle in triangles) actual.AddTriangle(triangle.a, triangle.b, triangle.c);
                actual.Trace(); watch.Stop(); if (pass > 0) bitset.Add(watch.Elapsed.TotalMilliseconds);
                watch.Restart(); expected.Reset(area);
                foreach (var triangle in triangles) expected.AddTriangle(triangle.a, triangle.b, triangle.c);
                expected.Trace(); watch.Stop(); if (pass > 0) legacy.Add(watch.Elapsed.TotalMilliseconds);
            }
            Assert.That(actual.Edges, Is.EqualTo(expected.Edges));
            bitset.Sort(); legacy.Sort();
            Debug.Log($"OIS silhouette union CPU: bitset median {bitset[1]:F3} ms, legacy median {legacy[1]:F3} ms.");
            Assert.That(bitset[1], Is.LessThan(legacy[1] * .8), "Keep a material reduction for repeated overlapping triangle spans.");
        }

        static void Compare(Rect area, int resolution, Action<Action<Vector2, Vector2, Vector2>> add,
            Action<FurnitureSilhouetteCoverage> inspect = null)
        {
            var actual = new FurnitureSilhouetteCoverage(); var expected = new LegacyCoverage();
            actual.Reset(area, resolution); expected.Reset(area, resolution);
            add((a, b, c) => { actual.AddTriangle(a, b, c); expected.AddTriangle(a, b, c); });
            actual.Trace(); expected.Trace();
            var cells = new bool[256 * 256]; var reference = new bool[cells.Length];
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                var point = new Vector2(area.xMin + area.width * (x + .5f) / 256,
                    area.yMin + area.height * (y + .5f) / 256);
                cells[y * 256 + x] = actual.Contains(point); reference[y * 256 + x] = expected.Contains(point);
            }
            Assert.That(cells, Is.EqualTo(reference), "Every sampled cell retains the old raster result; no boundary tolerance.");
            Assert.That(actual.Edges, Is.EqualTo(expected.Edges), "Contour endpoints and order stay exact.");
            inspect?.Invoke(actual);
        }

        // Retained pre-optimization implementation, including operation order.
        // This reference is independent of the new edge pairing and bitset union.
        sealed class LegacyCoverage
        {
            const int Maximum = 256;
            readonly bool[] covered = new bool[Maximum * Maximum];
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
                int low = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - .5f));
                int high = Mathf.Min(height - 1, Mathf.FloorToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - .5f));
                for (int row = low; row <= high; row++)
                {
                    float y = row + .5f, left = float.PositiveInfinity, right = float.NegativeInfinity;
                    Cross(a, b); Cross(b, c); Cross(c, a);
                    if (!float.IsFinite(left) || !float.IsFinite(right)) continue;
                    int start = Mathf.Max(0, Mathf.CeilToInt(left - .5f));
                    int stop = Mathf.Min(width - 1, Mathf.FloorToInt(right - .5f));
                    if (stop >= start) Array.Fill(covered, true, row * Maximum + start, stop - start + 1);
                    void Cross(Vector2 p, Vector2 q)
                    {
                        if (p.y == q.y || y < Mathf.Min(p.y, q.y) || y >= Mathf.Max(p.y, q.y)) return;
                        float x = Mathf.LerpUnclamped(p.x, q.x, (y - p.y) / (q.y - p.y));
                        left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                    }
                }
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
            bool At(int x, int y) => x >= 0 && x < width && y >= 0 && y < height && covered[y * Maximum + x];
            Vector2 Grid(Vector2 point) => new((point.x - bounds.xMin) / bounds.width * width, (point.y - bounds.yMin) / bounds.height * height);
            Vector2 Point(int x, int y) => new(bounds.xMin + bounds.width * x / width, bounds.yMin + bounds.height * y / height);
        }
    }
}
