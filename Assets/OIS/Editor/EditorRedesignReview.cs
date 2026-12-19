using System;

namespace Ois.RoomPreview.Editor
{
    // Kept for a clear error from old launch commands; never silently apply the
    // former low-resolution, one-shot desktop profile to a Remote session.
    public static class EditorRedesignReview
    {
        public static void Prepare() => throw new InvalidOperationException(
            "This one-shot review entrypoint is retired. For iPhone13 Remote testing use Tools/Launch-PhoneTesting.cmd (fresh user presence required), or OIS > Phone testing > Prepare saved iPhone13 Remote profile from an idle Editor.");
    }
}
