using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class NumericKeypadTests
    {
        [Test]
        public void UnchangedRoundedDisplayRetainsCanonicalValue()
        {
            const double canonical = 1.23456789123;
            foreach (var unit in new[] { MeasurementUnit.Metres, MeasurementUnit.FeetAndInches })
            {
                var entry = new NumericEntryState(canonical, .01, 100, true, unit);
                Assert.That(entry.TryRead(out double value, out _), Is.True);
                Assert.That(value, Is.EqualTo(canonical));
            }
        }

        [Test]
        public void FeetAndInchesHaveExplicitComponentsAndCanonicalMetres()
        {
            var entry = new NumericEntryState(1, .01, 100, true, MeasurementUnit.FeetAndInches);
            entry.Key("5"); entry.SelectInches(true); entry.Key("7"); entry.Key("."); entry.Key("5");
            Assert.That(entry.TryRead(out double value, out _), Is.True);
            Assert.That(value, Is.EqualTo((5 * 12 + 7.5) * .0254).Within(1e-12));
            entry.Key("⌫");
            Assert.That(entry.TryRead(out value, out _), Is.True);
            Assert.That(value, Is.EqualTo((5 * 12 + 7) * .0254).Within(1e-12));
        }

        [Test]
        public void InvalidInchesAndRangesCannotCommit()
        {
            var imperial = new NumericEntryState(1, 0, 100, true, MeasurementUnit.FeetAndInches);
            imperial.SelectInches(true); imperial.Key("1"); imperial.Key("2");
            Assert.That(imperial.TryRead(out _, out string error), Is.False);
            StringAssert.Contains("less than 12", error);
            var length = new NumericEntryState(1, .01, 2, true);
            length.Key("0");
            Assert.That(length.TryRead(out _, out _), Is.False);
            length.Key("⌫"); length.Key("3");
            Assert.That(length.TryRead(out _, out _), Is.False);
        }

        [Test]
        public void SignedOffsetsAndAnglesUseSameValidatedEditingState()
        {
            var offset = new NumericEntryState(1, -10, 10, true, allowNegative: true);
            offset.Key("2"); offset.Key("."); offset.Key("5"); offset.Key("±");
            Assert.That(offset.TryRead(out double value, out _), Is.True);
            Assert.That(value, Is.EqualTo(-2.5));
            var angle = new NumericEntryState(0, 0, 360, false, decimalPlaces: 1);
            angle.Key("3"); angle.Key("6"); angle.Key("1");
            Assert.That(angle.TryRead(out _, out _), Is.False);
            angle.Key("⌫"); angle.Key("0");
            Assert.That(angle.TryRead(out value, out _), Is.True);
            Assert.That(value, Is.EqualTo(360));
        }
    }
}
