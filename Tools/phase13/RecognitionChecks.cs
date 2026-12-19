using System;
using System.Linq;
using System.Threading;
using Ois.Recognition;

internal static class RecognitionChecks
{
    public static void Run()
    {
        const int width = 440, height = 335;
        var pixels = Enumerable.Repeat((byte)246, width * height).ToArray();
        Stroke(55, 43, 375, 43, 7);
        Stroke(55, 290, 375, 290, 7);
        Stroke(55, 43, 55, 290, 7);
        Stroke(375, 43, 375, 290, 7);
        Stroke(223, 43, 223, 135, 7);
        Stroke(223, 172, 223, 290, 7);
        Stroke(224, 136, 258, 136, 1); // An open leaf at the upper jamb.
        Stroke(223, 201, 375, 201, 7);
        var truthOrigin = new PlanCoordinate(55, 43);
        var primary = new MeasuredSpan(truthOrigin, new PlanCoordinate(375, 43), 8);
        var check = new MeasuredSpan(truthOrigin, new PlanCoordinate(55, 290), 6.175);
        var calibration = new PlanCalibration(primary, truthOrigin, check);
        var plan = PlanRecognizer.Propose(pixels, width, height, calibration);
        Require(plan.Rooms.Count == 3 && plan.Walls.Count == 10,
            $"Three editable rooms and ten wall segments expected, got {plan.Rooms.Count} rooms and {plan.Walls.Count} segments ({string.Join(", ", plan.Issues)}).");
        Require(plan.Openings.Count == 1 && plan.Openings[0].Kind == ProposedOpeningKind.Door, "Door leaf should identify the measured gap.");
        Require(plan.Scale == ScaleCheck.Verified && plan.HasEditableProposal, "Verified scale should permit review for editing.");
        var roundTrip = plan.Frame.MetresToSource(plan.Frame.SourceToMetres(new PlanCoordinate(275, 195)));
        Require((roundTrip - new PlanCoordinate(275, 195)).Length < 1e-8, "The overlay transform must round trip.");

        var unreliable = PlanRecognizer.Propose(pixels, width, height, new PlanCalibration(primary, truthOrigin,
            new MeasuredSpan(check.Start, check.End, 6.9)));
        Require(unreliable.Scale == ScaleCheck.Mismatch && !unreliable.HasEditableProposal, "Invalid independent scale must block apply.");
        var repeated = PlanRecognizer.Propose(pixels, width, height, new PlanCalibration(primary, truthOrigin,
            new MeasuredSpan(primary.End, primary.Start, primary.Metres)));
        Require(repeated.Scale == ScaleCheck.Unverified, "Repeating calibration in reverse is not an independent check.");
        var uncalibrated = PlanRecognizer.Propose(pixels, width, height, default);
        Require(uncalibrated.Scale == ScaleCheck.Missing && uncalibrated.Rooms.Count == 0, "Recognition must not invent scale.");
        var blank = PlanRecognizer.Propose(new byte[width * height], width, height, calibration);
        Require(blank.Rooms.Count == 0, "Blank sheets need trace fallback.");
        Throws<OperationCanceledException>(() => PlanRecognizer.Propose(pixels, width, height, calibration, new CancellationToken(true)));
        Throws<ArgumentException>(() => PlanRecognizer.Propose(new byte[12], width, height, calibration));
        Throws<ArgumentOutOfRangeException>(() => PlanRecognizer.Propose(pixels, 2049, height, calibration));
        OpeningBudget();

        void Stroke(int x, int y, int endX, int endY, int thickness)
        {
            for (int row = Math.Min(y, endY) - thickness / 2; row <= Math.Max(y, endY) + thickness / 2; row++)
            for (int column = Math.Min(x, endX) - thickness / 2; column <= Math.Max(x, endX) + thickness / 2; column++)
                pixels[row * width + column] = 36;
        }
    }

    static void OpeningBudget()
    {
        const int size = 960, first = 26, last = 934;
        var pixels = Enumerable.Repeat((byte)246, size * size).ToArray();
        for (int along = first; along <= last; along++)
        {
            // Leave more than 128 realistic-width gaps on four long walls.
            if (along + 18 < last && (along - first) % 26 >= 12) continue;
            for (int offset = -2; offset <= 2; offset++)
            {
                pixels[(first + offset) * size + along] = 33;
                pixels[(last + offset) * size + along] = 33;
                pixels[along * size + first + offset] = 33;
                pixels[along * size + last + offset] = 33;
            }
        }
        var origin = new PlanCoordinate(first, first);
        double metres = (last - first) / 20.0;
        var result = PlanRecognizer.Propose(pixels, size, size, new PlanCalibration(
            new MeasuredSpan(origin, new PlanCoordinate(last, first), metres), origin,
            new MeasuredSpan(origin, new PlanCoordinate(first, last), metres)));
        Require(result.Issues.Contains(RecognitionIssue.ExcessLinework) && !result.HasEditableProposal &&
            result.Openings.Count == 0, "Opening overflow must be reported without returning a partial floor.");
    }

    static void Require(bool check, string diagnostic)
    {
        if (!check) throw new InvalidOperationException(diagnostic);
    }

    static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
