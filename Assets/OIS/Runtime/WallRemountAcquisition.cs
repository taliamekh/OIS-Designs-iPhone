using UnityEngine;

namespace Ois.RoomPreview
{
    // A different visible face must be entered deliberately. Corner jitter and a
    // blocked pose on the current face never select another free wall implicitly.
    internal sealed class WallRemountAcquisition
    {
        int pending = -1;
        Vector2 entered;
        float since;
        internal bool Observe(int current, int target, double along, double length, Vector2 point, float scale, float now)
        {
            if (target < 0 || target == current || along < .08 || length - along < .08)
            { Reset(); return false; }
            if (pending != target)
            { pending = target; entered = point; since = now; return false; }
            return (point - entered).sqrMagnitude >= 36 * scale * scale || now - since >= .045f;
        }
        internal void Reset() => pending = -1;
    }
}
