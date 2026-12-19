#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using NUnit.Framework;
using Ois.Recognition;

namespace Ois.RoomPreview.Tests
{
    public sealed class WindowsPlanOcrBoundsTests
    {
        [TestCase(0, 20, 30, 60, 10)]
        [TestCase(1, 60, 20, 10, 60)]
        [TestCase(2, 120, 60, 60, 10)]
        [TestCase(3, 30, 120, 10, 60)]
        public void QuarterTurnsRestoreTheSameOriginalPixelWord(int turn, double x, double y, double width, double height)
        {
            // A 200x100 sampled tile represents source window [300,400,700,600].
            // The authored source word occupies [340,460,460,480], regardless of
            // the reading orientation sent to Windows OCR.
            var actual = WindowsPlanOcr.RestoreBounds(new PlanTextBounds(x, y, width, height),
                0, turn, 200, 100, new PlanTextBounds(300, 400, 400, 200));
            AssertBounds(actual, 340, 460, 120, 20);
        }

        [Test]
        public void TextAngleIsRestoredBeforeTileScaleAndOffset()
        {
            // Windows' 90-degree text frame moves this word rectangle around the
            // image centre. Restoring the reported angle must yield the same source
            // word as the quarter-turn cases, without changing its room location.
            var actual = WindowsPlanOcr.RestoreBounds(new PlanTextBounds(80, 70, 10, 60),
                90, 0, 200, 100, new PlanTextBounds(300, 400, 400, 200));
            AssertBounds(actual, 340, 460, 120, 20);
        }

        [Test]
        public void EdgeClippingStaysWithinItsActualSourceWindow()
        {
            var actual = WindowsPlanOcr.RestoreBounds(new PlanTextBounds(-10, -5, 30, 15),
                0, 0, 200, 100, new PlanTextBounds(300, 400, 400, 200));
            AssertBounds(actual, 300, 400, 40, 20);
        }

        static void AssertBounds(PlanTextBounds actual, double left, double top, double width, double height)
        {
            Assert.That(actual.Left, Is.EqualTo(left).Within(.00001));
            Assert.That(actual.Top, Is.EqualTo(top).Within(.00001));
            Assert.That(actual.Width, Is.EqualTo(width).Within(.00001));
            Assert.That(actual.Height, Is.EqualTo(height).Within(.00001));
        }
    }
}
#endif
