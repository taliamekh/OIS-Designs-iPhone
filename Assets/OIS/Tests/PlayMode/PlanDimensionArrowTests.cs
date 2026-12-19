using System.Linq;
using NUnit.Framework;
using Ois.Recognition;

namespace Ois.RoomPreview.Tests
{
    public sealed class PlanDimensionArrowTests
    {
        const int Width = 300, Height = 240;

        static byte[] Chain()
        {
            var pixels = Enumerable.Repeat((byte)255, Width * Height).ToArray();
            void Draw(bool vertical, int first, int last)
            {
                for (int x = first; x <= last; x++)
                {
                    int distance = System.Math.Min(x - first, last - x);
                    int radius = distance > 5 ? 0 : distance / 2;
                    for (int y = 24 - radius; y <= 24 + radius; y++)
                        pixels[vertical ? x * Width + y : y * Width + x] = distance <= 5 ? (byte)0 : (byte)185;
                }
            }
            Draw(false, 40, 184);
            Draw(false, 184, 280);
            Draw(true, 40, 112);
            Draw(true, 112, 232);
            return pixels;
        }

        static PlanTextLine Label(string text, int centre, bool vertical = false)
        {
            var box = vertical ? new PlanTextBounds(10, centre - 10, 7, 20)
                : new PlanTextBounds(centre - 10, 10, 20, 7);
            return new PlanTextLine(text, new[] { new PlanTextWord(text, box) }, vertical ? 90 : 0);
        }

        static PlanDimensions Read(params PlanTextLine[] lines) =>
            PlanDimensions.Find(Chain(), new PlanTextPage(Width, Height, lines), default);

        [Test]
        public void TouchingArrowsKeepLongestPrintedPairAndRotatedLabel()
        {
            var hint = Read(Label("8 ft", 232), Label("6 ft", 76, true),
                Label("12' 0\"", 112), Label("10' 0\"", 172, true), Label("Laundry", 232));
            Assert.That(hint, Is.Not.Null);
            Assert.That(hint.Horizontal.A.X, Is.EqualTo(40.5));
            Assert.That(hint.Horizontal.B.X, Is.EqualTo(184.5));
            Assert.That(hint.Vertical.A.Y, Is.EqualTo(112.5));
            Assert.That(hint.Vertical.B.Y, Is.EqualTo(232.5));
            Assert.That(hint.Horizontal.Metres, Is.EqualTo(3.6576).Within(1e-8));
            Assert.That(hint.Vertical.Metres, Is.EqualTo(3.048).Within(1e-8));
        }

        [Test]
        public void ConflictsAndUnrelatedLabelsCannotEstablishScale()
        {
            var width = Label("12 ft", 112);
            var height = Label("10 ft", 172, true);
            Assert.That(Read(width, height, Label("12.01 ft", 112)), Is.Null);
            Assert.That(Read(width, height, Label("6 ft", 232)), Is.Null);
            Assert.That(Read(width, Label("10", 172, true)), Is.Null);
            Assert.That(Read(width, Label("10 ft", 140, true)), Is.Null);
            Assert.That(Read(width, Label("10' 0\u2022", 172, true)), Is.Null);
            Assert.That(Read(width, Label("8 ft", 232)), Is.Null);
        }
    }
}
