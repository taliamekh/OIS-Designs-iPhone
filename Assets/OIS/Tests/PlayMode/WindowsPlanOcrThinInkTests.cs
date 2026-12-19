#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Linq;
using System.Threading;
using NUnit.Framework;

namespace Ois.RoomPreview.Tests
{
    public sealed class WindowsPlanOcrThinInkTests
    {
        [Test]
        public void RemovesOneAndTwoPixelArcsAndRetainsThickerGlyphCoreWithoutMovingTheRaster()
        {
            const int width = 15, height = 11;
            var source = Enumerable.Repeat((byte)255, width * height).ToArray();
            for (int y = 0; y < height; y++)
            {
                source[y * width + 1] = 0;
                source[y * width + 4] = source[y * width + 5] = 0;
            }
            for (int y = 3; y <= 7; y++)
                for (int x = 9; x <= 12; x++) source[y * width + x] = 20;
            var original = (byte[])source.Clone();
            var filtered = WindowsPlanOcr.SuppressThinInk3x3(source, width, height, CancellationToken.None);
            Assert.That(source, Is.EqualTo(original), "Filtering must not modify the original OCR/geometry pixels.");
            Assert.That(filtered.Length, Is.EqualTo(width * height));
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    Assert.That(filtered[y * width + x], Is.EqualTo(x >= 10 && x <= 11 && y >= 4 && y <= 6 ? 20 : 255),
                        $"Unexpected source-frame pixel at {x},{y}.");
        }

        [Test]
        public void GrayscaleMaximumIncludesDiagonalNeighboursAndClampsAtImageEdges()
        {
            byte[] source = { 0, 1, 2, 3, 4, 5, 6, 7, 8 };
            byte[] expected = { 4, 5, 5, 7, 8, 8, 7, 8, 8 };
            Assert.That(WindowsPlanOcr.SuppressThinInk3x3(source, 3, 3, CancellationToken.None), Is.EqualTo(expected));
            Assert.That(WindowsPlanOcr.SuppressThinInk3x3(new byte[] { 42 }, 1, 1, CancellationToken.None),
                Is.EqualTo(new byte[] { 42 }));
        }

        [Test]
        public void FilteringHonoursCancellationAndTheBoundedPixelContract()
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => WindowsPlanOcr.SuppressThinInk3x3(new byte[9], 3, 3, cancelled.Token));
            Assert.Throws<ArgumentException>(() => WindowsPlanOcr.SuppressThinInk3x3(new byte[1], 2, 2, CancellationToken.None));
            Assert.Throws<ArgumentException>(() => WindowsPlanOcr.SuppressThinInk3x3(new byte[2049], 2049, 1, CancellationToken.None));
        }
    }
}
#endif
