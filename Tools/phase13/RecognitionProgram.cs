using System;

internal static class RecognitionProgram
{
    static void Main(string[] arguments)
    {
        RecognitionChecks.Run();
        LevelOrderingChecks.Run();
        RecognitionFloorChecks.Run();
        Console.WriteLine("Recognition source checks passed.");
        if (arguments.Length == 1) FixtureRecognitionChecks.Run(arguments[0]);
#if NATIVE_PREVIEW_CHECKS
        if (arguments.Length == 2)
        {
            string captures = NativePreviewCapture.Run(arguments[0], arguments[1]).GetAwaiter().GetResult();
            FixtureRecognitionChecks.Run(captures);
        }
#endif
    }
}
