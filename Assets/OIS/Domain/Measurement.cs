using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ois.Rooms
{
    public enum MeasurementUnit { Metres, FeetAndInches }

    public static class Measurement
    {
        const double MetresPerInch = .0254;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static readonly Regex Imperial = new(@"^\s*(\d+)\s*['′]\s*(?:(\d+(?:[.,]\d+)?)\s*[""″]?)?\s*$");
        static readonly Regex Decimal = new(@"^\s*(?:\d+(?:[.,]\d+)?|[.,]\d+)\s*$");

        public static string Format(double metres, MeasurementUnit unit, int decimalPlaces = 2)
        {
            if (unit == MeasurementUnit.Metres) return metres.ToString("F" + decimalPlaces, Invariant);
            double inches = Math.Round(metres / MetresPerInch, 2);
            int feet = (int)(inches / 12);
            return $"{feet}' {(inches - feet * 12).ToString("0.##", Invariant)}\"";
        }

        public static string Label(double metres, MeasurementUnit unit) =>
            Format(metres, unit) + (unit == MeasurementUnit.Metres ? " m" : "");

        public static string FormatOffset(double metres, MeasurementUnit unit) =>
            (metres < 0 ? "-" : "") + Format(Math.Abs(metres), unit);

        public static bool ReadOffset(string text, double original, MeasurementUnit unit, out double metres)
        {
            text = text.Trim().Replace('−', '-');
            metres = original;
            if (text == FormatOffset(original, unit)) return true;
            bool negative = text.StartsWith("-", StringComparison.Ordinal);
            if (negative || text.StartsWith("+", StringComparison.Ordinal)) text = text[1..];
            if (!Read(text, 0, unit, out metres)) return false;
            if (negative) metres = -metres;
            return true;
        }

        // A displayed and reapplied value must keep the exact canonical double.
        public static bool Read(string text, double original, MeasurementUnit unit, out double metres, int decimalPlaces = 2)
        {
            text = text.Trim();
            metres = original;
            if (text == Format(original, unit, decimalPlaces)) return true;
            var match = Imperial.Match(text);
            if (unit == MeasurementUnit.FeetAndInches && match.Success &&
                TryDecimal(match.Groups[1].Value, out double feet))
            {
                double inches = 0;
                if (match.Groups[2].Success &&
                    (!TryDecimal(match.Groups[2].Value, out inches) || inches >= 12)) return false;
                metres = (feet * 12 + inches) * MetresPerInch;
                return true;
            }
            if (!Decimal.IsMatch(text) || !TryDecimal(text, out double entered)) return false;
            metres = unit == MeasurementUnit.Metres ? entered : entered * 12 * MetresPerInch;
            return true;
        }

        static bool TryDecimal(string text, out double result) =>
            double.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, Invariant, out result) &&
            !double.IsInfinity(result);
    }
}
