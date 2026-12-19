using System;
using System.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class FloorBoardTests
    {
        [TestCase(0)] [TestCase(37)] [TestCase(90)] [TestCase(179)]
        public void BoardsTileMeasuredConcaveAndAngledInsideWithoutOverlapOrOverhang(double angle)
        {
            var loops = new[]
            {
                new[] { new PlanPoint(-3.7, -3.4), new PlanPoint(3.7, -3.4), new PlanPoint(3.7, 3.4), new PlanPoint(-3.7, 3.4) },
                new[] { new PlanPoint(0, 0), new PlanPoint(4.3, 0), new PlanPoint(4.3, 1.5), new PlanPoint(1.7, 1.5), new PlanPoint(1.7, 3.8), new PlanPoint(0, 3.8) },
                new[] { new PlanPoint(-2.1, -1.7), new PlanPoint(2.8, -1.2), new PlanPoint(2.2, 2.3), new PlanPoint(-1.4, 2.7) }
            };
            foreach (var loop in loops)
            foreach (var finish in new[] { FloorFinish.WhiteOak, FloorFinish.Walnut, FloorFinish.Maple, FloorFinish.Herringbone, FloorFinish.Bamboo })
            {
                var pieces = FloorBoards.Clip(loop, finish, 2, angle).ToArray();
                double area = pieces.Sum(p => Math.Abs(PlanGeometry.Area(p.Polygon)));
                Assert.That(area, Is.EqualTo(PlanGeometry.Area(loop)).Within(1e-7), $"Coverage {finish} {angle}");
                foreach (var piece in pieces)
                {
                    var world = piece.Polygon.Select(p => FloorBoards.FromPattern(p, angle)).ToArray();
                    Assert.That(PlanGeometry.ContainsLoop(loop, world), Is.True, $"Overhang {finish} {angle}");
                    var dimensions = new PlanBounds(piece.Polygon.Select(piece.AlongGrain));
                    var (width, length) = FloorBoards.Dimensions(finish, 2);
                    Assert.That(dimensions.Width, Is.LessThanOrEqualTo(length + 1e-8));
                    Assert.That(dimensions.Depth, Is.LessThanOrEqualTo(width + 1e-8));
                }
                // Pairwise positive-area intersections detect duplicate coverage that a summed area could hide.
                var sample = pieces.Where((p, i) => i % Math.Max(1, pieces.Length / 70) == 0).ToArray();
                for (int i = 0; i < sample.Length; i++)
                for (int j = i + 1; j < sample.Length; j++)
                    Assert.That(PlanGeometry.Overlaps(sample[i].Polygon, sample[j].Polygon), Is.False);
            }
        }

        [Test]
        public void PhysicalRepeatScalesBoardsAndGrainStaysContinuousAcrossClippedTriangles()
        {
            var loop = new[] { new PlanPoint(0, 0), new PlanPoint(4, 0), new PlanPoint(4, 3), new PlanPoint(0, 3) };
            Assert.That(FloorBoards.Dimensions(FloorFinish.WhiteOak, 2).width, Is.EqualTo(.18));
            Assert.That(FloorBoards.Dimensions(FloorFinish.WhiteOak, 1).width, Is.EqualTo(.09));
            var split = FloorBoards.Clip(loop, FloorFinish.Herringbone, 2, 27).GroupBy(p => p.Seed).First(g => g.Count() > 1).ToArray();
            var samePoint = new PlanPoint(.32, .49);
            Assert.That(split[0].AlongGrain(samePoint).X, Is.EqualTo(split[1].AlongGrain(samePoint).X));
            Assert.That(split[0].AlongGrain(samePoint).Z, Is.EqualTo(split[1].AlongGrain(samePoint).Z));
            var adjacent = loop.Select(p => p + new PlanPoint(4.12, 0)).ToArray();
            foreach (var p in FloorBoards.Clip(adjacent, FloorFinish.Walnut, 2, 53))
                Assert.That(PlanGeometry.ContainsLoop(adjacent, p.Polygon.Select(q => FloorBoards.FromPattern(q, 53)).ToArray()), Is.True);
        }
    }
}
