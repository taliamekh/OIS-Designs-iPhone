using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Ois.Recognition;

namespace Ois.Rooms.Tests
{
    public sealed class StructuralWallEvidenceTests
    {
        [Test]
        public void FilledWallCornerPaintRetainsOneMeasuredAxis()
        {
            const int width = 600, height = 480;
            var pixels = Enumerable.Repeat((byte)250, width * height).ToArray();
            // Cross-normal fills stop at their measured end points. The
            // ordinary corner paint changes a run endpoint by half a wall.
            Fill(61, 70, 78, 390);
            Fill(501, 70, 518, 390);
            Fill(70, 61, 510, 78);
            Fill(70, 381, 510, 398);
            var mask = new RecognitionMask(pixels, width, height, 73, CancellationToken.None);
            var lines = WallEvidence.Extract(mask, false, CancellationToken.None);
            Assert.That(lines, Is.Not.Null);
            Assert.That(lines.Count(line => Math.Abs(line.Centre - 69.5) < 2), Is.EqualTo(1));
            Assert.That(lines.Any(line => Math.Abs(line.Centre - 65) < 1 ||
                Math.Abs(line.Centre - 74) < 1), Is.False,
                "Corner paint must not split one filled wall into two thick parallel axes.");

            void Fill(int left, int top, int right, int bottom)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) pixels[y * width + x] = 20;
            }
        }

        [Test]
        public void GrayFurnitureFillDoesNotBecomeStrongDarkWallStock()
        {
            const int width = 900, height = 800;
            var pixels = Enumerable.Repeat((byte)250, width * height).ToArray();
            Fill(70, 70, 830, 90, 20);
            Fill(70, 690, 830, 710, 20);
            Fill(70, 70, 90, 710, 20);
            Fill(810, 70, 830, 710, 20);
            // Gray furnishings must occupy enough area for the ordinary
            // adaptive threshold to include them, as in the source case.
            // A single small gray strip leaves Otsu below150 and never
            // exercises the distinction between normal and dark stock.
            foreach (int left in new[] { 140, 220, 400, 500, 650 })
                Fill(left, 130, left + 30, 650, 150);
            var mask = new RecognitionMask(pixels, width, height, 100, CancellationToken.None);
            var normal = WallEvidence.Extract(mask, false, CancellationToken.None, filledWallStock: true);
            var dark = WallEvidence.Extract(mask, false, CancellationToken.None, filledWallStock: true, strongDark: true);
            Assert.That(normal, Is.Not.Null);
            Assert.That(dark, Is.Not.Null);
            Assert.That(normal.Any(line => Math.Abs(line.Centre - 415) < 4 && line.Extent.Length > 400), Is.True);
            Assert.That(dark.Any(line => Math.Abs(line.Centre - 415) < 4), Is.False);
            Assert.That(dark.Any(line => Math.Abs(line.Centre - 80) < 4 && line.Extent.Length > 500), Is.True,
                "Independent black structural walls must survive in the same raster frame.");

            void Fill(int left, int top, int right, int bottom, byte gray)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) pixels[y * width + x] = gray;
            }
        }

        [Test]
        public void GrowingTeeBranchDoesNotDisappearInsidePerpendicularTrack()
        {
            const int width = 1000, height = 900;
            var pixels = Enumerable.Repeat((byte)250, width * height).ToArray();
            Fill(145, 80, 228, 800);
            // Each wider run overlaps more than half the preceding one. That
            // previously made all rows one excessively thick rejected track.
            Fill(145, 300, 285, 309);
            Fill(145, 310, 404, 327);
            var mask = new RecognitionMask(pixels, width, height, 240, CancellationToken.None);
            var lines = WallEvidence.Extract(mask, true, CancellationToken.None, filledWallStock: true);
            Assert.That(lines, Is.Not.Null);
            Assert.That(lines.Any(line => Math.Abs(line.Centre - 318.5) <= 2 &&
                line.Ink.Any(span => span.Start < 150 && span.End > 400)), Is.True,
                "The genuine horizontal branch must retain its independent axis and jamb endpoint.");

            void Fill(int left, int top, int right, int bottom)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) pixels[y * width + x] = 20;
            }
        }

        [Test]
        public void NearbyFurnitureRailCannotExtrudeAShortWindowJamb()
        {
            const double ppm = 178;
            var jamb = Vertical(336, 15, 98.5, 168.5);
            var wardrobe = Vertical(327.5, 2, 100.5, 663.5);
            var joined = WallEvidence.ReinforceStock(new[] { jamb }, new[] { wardrobe }, ppm).Single();
            Assert.That(joined.Extent.End, Is.LessThanOrEqualTo(jamb.Extent.End + .095 * ppm + 1e-8));
            Assert.That(joined.Ink.Any(span => span.Start <= 600 && span.End >= 600), Is.False,
                "An aligned furniture edge below the jamb is not independently measured wall stock.");
        }

        [Test]
        public void FineRailCanFillAGapBetweenTwoIndependentStockSegments()
        {
            var wall = new WallEvidence.Line(false, 330, 16, new List<WallEvidence.Interval>
            { new(90, 260), new(360, 690) });
            var window = Vertical(335, 2, 190, 440);
            var joined = WallEvidence.ReinforceStock(new[] { wall }, new[] { window }, 150).Single();
            Assert.That(joined.Ink.Any(span => span.Start <= 310 && span.End >= 310), Is.True);
            Assert.That(joined.Centre, Is.EqualTo(wall.Centre),
                "Thin infill supplies support without moving the independent wall axis.");
            Assert.That(joined.Extent.Start, Is.EqualTo(wall.Extent.Start));
            Assert.That(joined.Extent.End, Is.EqualTo(wall.Extent.End));
        }

        [Test]
        public void PerpendicularWallCrossSectionsCannotSeedAnotherLongAxis()
        {
            const int width = 900, height = 800;
            var pixels = Enumerable.Repeat((byte)250, width * height).ToArray();
            Fill(80, 90, 820, 110);
            Fill(80, 590, 820, 610);
            Fill(494, 100, 506, 600);
            // Short protrusions alter the cross section of each horizontal
            // wall at the same X coordinate. They do not form a vertical wall.
            Fill(434, 100, 466, 132);
            Fill(434, 568, 466, 600);
            var mask = new RecognitionMask(pixels, width, height, 100, CancellationToken.None);
            var lines = WallEvidence.Extract(mask, false, CancellationToken.None, filledWallStock: true);
            Assert.That(lines, Is.Not.Null);
            Assert.That(lines.Any(line => Math.Abs(line.Centre - 500) < 4 && line.Extent.Length > 400), Is.True);
            Assert.That(lines.Any(line => Math.Abs(line.Centre - 450) < 12), Is.False,
                "Square wall cross sections need an independent elongated collinear anchor.");

            void Fill(int left, int top, int right, int bottom)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) pixels[y * width + x] = 20;
            }
        }

        static WallEvidence.Line Vertical(double centre, double thickness, double start, double end) =>
            new(false, centre, thickness, new List<WallEvidence.Interval> { new(start, end) });
    }
}
