using System;
using System.Globalization;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    // Local editing state only. Values returned to callers are canonical metres or degrees.
    internal sealed class NumericEntryState
    {
        readonly double original, minimum, maximum;
        readonly MeasurementUnit unit;
        readonly bool measurement, signed;
        readonly int decimals;
        readonly string initialFirst, initialSecond;
        readonly bool initialNegative;
        string first, second;
        bool replaceFirst = true, replaceSecond = true;
        internal bool InchesSelected { get; private set; }
        internal bool Negative { get; private set; }
        internal bool Imperial => measurement && unit == MeasurementUnit.FeetAndInches;
        internal bool Signed => signed;
        internal string First => first;
        internal string Second => second;
        internal string RangeLabel => Format(minimum) + " – " + Format(maximum);

        internal NumericEntryState(double value, double min, double max, bool isMeasurement,
            MeasurementUnit units = MeasurementUnit.Metres, bool allowNegative = false, int decimalPlaces = 2)
        {
            if (!double.IsFinite(value) || !double.IsFinite(min) || !double.IsFinite(max) || min > max)
                throw new ArgumentOutOfRangeException(nameof(value));
            (original, minimum, maximum, measurement, unit, signed, decimals) =
                (value, min, max, isMeasurement, units, allowNegative, decimalPlaces);
            Negative = value < 0;
            if (Imperial)
            {
                double inches = Math.Round(Math.Abs(value) / .0254, 2);
                int feet = (int)(inches / 12);
                first = feet.ToString(CultureInfo.InvariantCulture);
                second = (inches - feet * 12).ToString("0.##", CultureInfo.InvariantCulture);
            }
            else first = Math.Abs(value).ToString("F" + decimals, CultureInfo.InvariantCulture);
            initialFirst = first; initialSecond = second; initialNegative = Negative;
        }

        internal void SelectInches(bool inches) => InchesSelected = Imperial && inches;

        internal void Key(string key)
        {
            if (key == "±") { if (signed) Negative = !Negative; return; }
            bool inches = InchesSelected;
            string value = inches ? second : first;
            bool replace = inches ? replaceSecond : replaceFirst;
            if (key == "⌫") value = replace ? "" : value.Length > 0 ? value[..^1] : "";
            else if (key == ".")
            {
                if (Imperial && !inches) { SelectInches(true); Key(key); return; }
                if (replace || value.Length == 0) value = "0.";
                else if (!value.Contains(".")) value += ".";
            }
            else if (key.Length == 1 && key[0] >= '0' && key[0] <= '9')
            {
                if (replace || value == "0") value = key;
                else if (value.Length < 14) value += key;
            }
            else return;
            if (inches) { second = value; replaceSecond = false; }
            else { first = value; replaceFirst = false; }
        }

        internal bool TryRead(out double value, out string error)
        {
            value = original;
            error = null;
            // Rounded display is never written back over a precise unchanged value.
            if (first != initialFirst || second != initialSecond || Negative != initialNegative)
            {
                if (!Read(first, out double major) || (Imperial &&
                    (major != Math.Floor(major) || !Read(second, out _))))
                { error = "Enter a number."; return false; }
                if (Imperial)
                {
                    Read(second, out double inches);
                    if (inches >= 12) { error = "Inches must be less than 12."; return false; }
                    value = (major * 12 + inches) * .0254;
                }
                else value = major;
                if (Negative) value = -value;
            }
            if (!double.IsFinite(value) || value < minimum || value > maximum)
            { error = "Enter a value from " + RangeLabel + "."; return false; }
            return true;
        }

        internal string Format(double value) => measurement
            ? (signed ? Measurement.FormatOffset(value, unit) : Measurement.Format(value, unit, decimals))
                + (unit == MeasurementUnit.Metres ? " m" : "")
            : value.ToString(decimals == 0 ? "0" : "0." + new string('#', decimals), CultureInfo.InvariantCulture);

        static bool Read(string text, out double value) => double.TryParse(text,
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }
}
