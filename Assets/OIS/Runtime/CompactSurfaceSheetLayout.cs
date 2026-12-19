using UnityEngine;

namespace Ois.RoomPreview
{
    internal static class CompactSurfaceSheetLayout
    {
        // Includes the gutter in the 40% budget. Header and actions remain full
        // size; a clipped ScrollRect, never a shortened library, owns overflow.
        internal static float Height(float usableHeight, float bottomGutter = 8) =>
            Mathf.Max(1, Mathf.Min(292, usableHeight * .40f - bottomGutter));
    }
}
