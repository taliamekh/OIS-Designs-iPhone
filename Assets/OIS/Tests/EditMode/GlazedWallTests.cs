using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Ois.Recognition;

namespace Ois.Rooms.Tests
{
    public sealed class GlazedWallTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void GlazingSupportsShortJambsWithoutClosingAnAdjacentOutline(bool mirror)
        {
            const int width = 400, height = 300;
            var pixels = Enumerable.Repeat((byte)255, width * height).ToArray();
            // Two rooms share a solid partition. Most of the top facade is glass.
            Fill(38, 78, 42, 262);
            Fill(357, 78, 361, 262);
            Fill(38, 258, 361, 262);
            Fill(38, 78, 51, 82);
            Fill(126, 78, 133, 82);
            Fill(234, 78, 264, 82);
            Fill(339, 78, 361, 82);
            Fill(247, 78, 251, 262);
            foreach (int y in new[] { 78, 82 })
            {
                Fill(52, y, 125, y, 162);
                Fill(265, y, 338, y, 162);
            }
            for (int step = 0; step < 43; step++)
            {
                int y = 82 + (int)Math.Round(step * .58);
                Fill(134 + step, y, 134 + step, y, 168);
                Fill(233 - step, y, 233 - step, y, 168);
            }
            Fill(40, 12, 40, 77, 160);
            Fill(40, 12, 359, 12, 160);
            Fill(359, 12, 359, 77, 160);
            var result = PlanRecognizer.Propose(pixels, width, height,
                new PlanCalibration(new MeasuredSpan(new(40, 80), new(40, 260), 3.6), default));
            Assert.That(result.HasEditableProposal, Is.True);
            Assert.That(result.Rooms.Count, Is.EqualTo(2));
            Assert.That(result.Openings.Count(o => o.Kind == ProposedOpeningKind.Window), Is.EqualTo(2));
            var door = result.Openings.Single(o => o.Kind == ProposedOpeningKind.Door);
            Assert.That((door.End - door.Start).Length, Is.EqualTo(2).Within(.04));

            void Fill(int left, int top, int right, int bottom, byte value = 0)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    pixels[y * width + (mirror ? width - 1 - x : x)] = value;
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FixedPanelIsExcludedOnlyWhenThereIsASwingLeaf(bool leaf)
        {
            const int width = 180;
            var pixels = Enumerable.Repeat((byte)255, width * 120).ToArray();
            for (int x = 30; x < 50; x++)
                pixels[40 * width + x] = pixels[43 * width + x] = 155;
            if (leaf)
                for (int step = 0; step < 36; step++)
                    pixels[(38 - (int)Math.Round(.58 * step)) * width + 89 - step] = 158;
            var mask = new RecognitionMask(pixels, width, 120, 50, default, 0);
            var wall = new WallEvidence.Line(true, 40, 4,
                new List<WallEvidence.Interval> { new(5, 29.5), new(89.5, 150) });
            Assert.That(WallEvidence.TrySwingDoor(mask, wall, new(29.5, 89.5), out var door), Is.EqualTo(leaf));
            if (leaf) Assert.That(door.Length, Is.EqualTo(40).Within(1));
        }
    }
}
