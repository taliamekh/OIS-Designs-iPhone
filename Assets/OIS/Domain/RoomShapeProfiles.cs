using System;

namespace Ois.Rooms
{
    // Normalized counterclockwise inside-face profiles. Return fresh arrays so
    // drafts and renderers cannot accidentally change a shared template.
    public static class RoomShapeProfiles
    {
        public static PlanPoint[] Rectangle() => new[] {
            new PlanPoint(-.5, -.5), new PlanPoint(.5, -.5), new PlanPoint(.5, .5), new PlanPoint(-.5, .5) };
        public static PlanPoint[] LShape() => new[] {
            new PlanPoint(-.5, -.5), new PlanPoint(.5, -.5), new PlanPoint(.5, 0),
            new PlanPoint(.05, 0), new PlanPoint(.05, .5), new PlanPoint(-.5, .5) };
        public static PlanPoint[] TShape() => new[] {
            new PlanPoint(-.2, -.5), new PlanPoint(.2, -.5), new PlanPoint(.2, .1),
            new PlanPoint(.5, .1), new PlanPoint(.5, .5), new PlanPoint(-.5, .5),
            new PlanPoint(-.5, .1), new PlanPoint(-.2, .1) };
        public static PlanPoint[] UShape() => new[] {
            new PlanPoint(-.5, -.5), new PlanPoint(.5, -.5), new PlanPoint(.5, .5),
            new PlanPoint(.15, .5), new PlanPoint(.15, -.1), new PlanPoint(-.15, -.1),
            new PlanPoint(-.15, .5), new PlanPoint(-.5, .5) };
        public static PlanPoint[] Trapezoid() => new[] {
            new PlanPoint(-.5, -.5), new PlanPoint(.5, -.5), new PlanPoint(.3, .5), new PlanPoint(-.3, .5) };

        public static PlanPoint[] Points(RoomShape shape, double width, double depth)
        {
            // Existing enum values 0..3 are a save contract. New named values are
            // appended at 4..6 by the room/UI integration, never inserted before Drawn.
            var profile = (int)shape switch {
                0 or 1 => Rectangle(), 2 => LShape(), 4 => TShape(), 5 => UShape(), 6 => Trapezoid(),
                _ => throw new ArgumentOutOfRangeException(nameof(shape), "A drawn room needs its saved profile.") };
            for (int i = 0; i < profile.Length; i++) profile[i] = new PlanPoint(profile[i].X * width, profile[i].Z * depth);
            return profile;
        }
    }
}
