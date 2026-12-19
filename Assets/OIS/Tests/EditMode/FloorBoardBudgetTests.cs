using System;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class FloorBoardBudgetTests
    {
        [Test]
        public void MinimumRepeatOnMaximumOutlineRetainsCoverageWithoutPerTriangleGarbage()
        {
            // Legal maximum spans and corner count, with the smallest permitted repeat.
            // Stream pieces so the allocation measurement includes tessellation rather
            // than retaining every output in a test-only list.
            var loop = Enumerable.Range(0, 32).Select(i => new PlanPoint(
                6 * Math.Cos(i * Math.PI / 16), 6 * Math.Sin(i * Math.PI / 16))).ToArray();
            var room = new PlanRoom("budget", "Budget", RoomShape.Drawn, default, new RoomState(12, 12, 2.6),
                loop.Select(p => p * (1.0 / 12)).ToArray(), surfaces: RoomSurfaces.Default.WithFloor(.25, 37));
            Assert.That(room.Validate(), Is.Null);
            // Warm the iterator before measuring its workload; no timing assertion depends on the host.
            FloorBoards.Clip(new[] { new PlanPoint(0, 0), new PlanPoint(1, 0), new PlanPoint(0, 1) },
                FloorFinish.Herringbone, 2, 0).Count();
            var timer = Stopwatch.StartNew();
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            int pieces = 0, vertices = 0;
            double area = 0, smallest = double.MaxValue;
            foreach (var piece in FloorBoards.Clip(loop, FloorFinish.Herringbone, .25, 37))
            {
                double size = Math.Abs(PlanGeometry.Area(piece.Polygon));
                area += size;
                smallest = Math.Min(smallest, size);
                pieces++;
                vertices += piece.Polygon.Length;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            timer.Stop();
            string allocation = allocated > 0 ? $"{allocated / (1024.0 * 1024):F2} MiB allocated"
                : "allocation counter unavailable on this runtime; allocation budget not measured";
            TestContext.WriteLine($"Dense floor: {pieces} polygons, {vertices} vertices, " +
                $"{allocation}, {timer.Elapsed.TotalMilliseconds:F0} ms; 12 m, 32 corners, repeat 0.25 m.");
            Assert.That(area, Is.EqualTo(PlanGeometry.Area(loop)).Within(1e-6));
            Assert.That(smallest, Is.GreaterThan(1e-12));
            Assert.That(pieces, Is.GreaterThan(95000));
            Assert.That(vertices, Is.LessThanOrEqualTo(pieces * 7));
            if (allocated > 0)
                Assert.That(allocated, Is.LessThan(128L * 1024 * 1024),
                    "The clipping scratch space must not allocate lists for every triangle of every candidate board.");
        }

        [Test]
        public void InterleavedEnumerationsOwnTheirScratchBuffersAndKeepStableBoardIds()
        {
            var loop = new[] { new PlanPoint(-2, -1), new PlanPoint(2, -.8), new PlanPoint(1.3, 2), new PlanPoint(-1.8, 1.4) };
            var sequence = FloorBoards.Clip(loop, FloorFinish.Herringbone, 1.1, 23, .0012);
            using var first = sequence.GetEnumerator();
            using var second = sequence.GetEnumerator();
            int count = 0;
            while (first.MoveNext())
            {
                var piece = first.Current;
                var copy = piece.Polygon.ToArray();
                Assert.That(second.MoveNext(), Is.True);
                Assert.That(second.Current.Seed, Is.EqualTo(piece.Seed));
                Assert.That(second.Current.Origin.X, Is.EqualTo(piece.Origin.X));
                Assert.That(second.Current.Origin.Z, Is.EqualTo(piece.Origin.Z));
                Assert.That(second.Current.Vertical, Is.EqualTo(piece.Vertical));
                CollectionAssert.AreEqual(copy, second.Current.Polygon);
                CollectionAssert.AreEqual(copy, piece.Polygon, "A yielded polygon cannot alias the scratch arrays.");
                count++;
            }
            Assert.That(second.MoveNext(), Is.False);
            Assert.That(count, Is.GreaterThan(100));
        }
    }
}
