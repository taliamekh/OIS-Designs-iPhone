using System;

namespace Ois.Rooms
{
    public static class OpeningCasing
    {
        // Metres: X is the distance outward from the clear opening, Z is
        // projection toward the room. All styles share the reserved frame extent.
        public static PlanPoint[] Section(OpeningCasingStyle style) => style switch {
            OpeningCasingStyle.None => Array.Empty<PlanPoint>(),
            OpeningCasingStyle.Flat => new[] { new PlanPoint(0, 0), new PlanPoint(WallOpening.FrameExtent, 0),
                new PlanPoint(WallOpening.FrameExtent, .012), new PlanPoint(0, .012) },
            OpeningCasingStyle.Bevel => new[] { new PlanPoint(0, 0), new PlanPoint(WallOpening.FrameExtent, 0),
                new PlanPoint(WallOpening.FrameExtent, .004), new PlanPoint(.012, .016), new PlanPoint(0, .016) },
            _ => throw new ArgumentOutOfRangeException(nameof(style)) };
    }
}
