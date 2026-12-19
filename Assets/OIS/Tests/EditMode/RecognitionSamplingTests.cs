using System;
using System.Linq;
using NUnit.Framework;
using Ois.Recognition;

namespace Ois.Rooms.Tests
{
    public sealed class RecognitionSamplingTests
    {
        [Test]
        public void SharedLabelSeedsCountAnExactLineAndWordRectangleOnce()
        {
            var bounds = new PlanTextBounds(60, 80, 100, 22);
            var text = new PlanTextPage(400, 300, new[]
            {
                new PlanTextLine("KITCHEN", new[] { new PlanTextWord("KITCHEN", bounds) })
            });
            Assert.That(PlanRoomLabels.CandidateBounds(text).Count, Is.EqualTo(1));
            var loop = new PlanCoordinate[] { new(20, 20), new(350, 20), new(350, 250), new(20, 250) };
            var matched = PlanRoomLabels.Match(text, new System.Collections.Generic.IReadOnlyList<PlanCoordinate>[] { loop });
            Assert.That(matched.Select(label => label.Name), Is.EqualTo(new[] { "Kitchen" }));
            Assert.That(PlanRoomLabels.CandidateBounds(text)[0].Centre.X, Is.EqualTo(matched[0].Bounds.Centre.X));
        }

        [Test]
        public void SmallStoreAboveEditableMinimumIsNotDiscardedByOldAreaGate()
        {
            const int width = 300, height = 320, left = 80, top = 80, right = 164, bottom = 194;
            var pixels = Enumerable.Repeat((byte)250, width * height).ToArray();
            for (int y = top - 6; y <= bottom + 6; y++)
            for (int x = left - 6; x <= right + 6; x++)
                if (Math.Abs(x - left) <= 6 || Math.Abs(x - right) <= 6 ||
                    Math.Abs(y - top) <= 6 || Math.Abs(y - bottom) <= 6)
                    pixels[y * width + x] = 20;
            var origin = new PlanCoordinate(left, top);
            var result = PlanRecognizer.Propose(pixels, width, height, new PlanCalibration(
                new MeasuredSpan(origin, new PlanCoordinate(right, top), .70),
                origin, new MeasuredSpan(origin, new PlanCoordinate(left, bottom), .95)));
            Assert.That(result.Rooms.Count, Is.EqualTo(1), string.Join(", ", result.Issues));
            Assert.That(result.HasEditableProposal, Is.True);
            var loop = result.Rooms[0].Boundary;
            Assert.That(loop.Max(point => point.X) - loop.Min(point => point.X),
                Is.EqualTo(.70).Within(.02));
            Assert.That(loop.Max(point => point.Y) - loop.Min(point => point.Y),
                Is.EqualTo(.95).Within(.02));
        }

        [TestCase(1536)]
        [TestCase(1700)]
        public void HighResolutionFilledAreasDoNotCreateDiagonalDeskewEvidence(int height)
        {
            // At this resolution the former x = y % stride sampler forms
            // diagonal rows. Broad floor tones amplify that false -45° peak
            // even though every wall below is horizontal or vertical.
            const int width = 2048;
            var pixels = Enumerable.Repeat((byte)250, width * height).ToArray();
            Stroke(180, 160, 1840, 160);
            Stroke(180, 1350, 1840, 1350);
            Stroke(180, 160, 180, 1350);
            Stroke(1840, 160, 1840, 1350);
            Stroke(950, 160, 950, 1350);
            Stroke(950, 760, 1840, 760);
            Fill(260, 250, 830, 1200, 165);
            Fill(1040, 250, 1730, 650, 165);
            Fill(1040, 850, 1730, 1230, 165);
            var origin = new PlanCoordinate(180, 160);
            var calibration = new PlanCalibration(
                new MeasuredSpan(origin, new PlanCoordinate(1840, 160), 10),
                origin, new MeasuredSpan(origin, new PlanCoordinate(180, 1350), 1190.0 / 166));
            var result = PlanRecognizer.Propose(pixels, width, height, calibration);
            Assert.That(result.Scale, Is.EqualTo(ScaleCheck.Verified));
            Assert.That(Math.Abs(result.Frame.SourceAngleDegrees), Is.LessThanOrEqualTo(.4),
                "An acquisition lattice must not supply evidence of rotated walls.");
            Assert.That(result.Rooms.Count, Is.EqualTo(3), string.Join(", ", result.Issues));
            Assert.That(result.HasEditableProposal, Is.True);
            var source = new PlanCoordinate(700, 900);
            Assert.That((result.Frame.MetresToSource(result.Frame.SourceToMetres(source)) - source).Length,
                Is.LessThan(1e-8));

            void Stroke(int x1, int y1, int x2, int y2) =>
                Fill(Math.Min(x1, x2) - 12, Math.Min(y1, y2) - 12,
                    Math.Max(x1, x2) + 12, Math.Max(y1, y2) + 12, 20);
            void Fill(int left, int top, int right, int bottom, byte gray)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) pixels[y * width + x] = gray;
            }
        }
    }
}
