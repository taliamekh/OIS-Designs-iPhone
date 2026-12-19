using System;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        internal Sprite PresentationPill => floatingPill;
        internal bool PresentationInEditor => InEditor;

        // Core owns the addition transaction and the decision to expose this
        // action. Presentation does not remove records, call Undo or navigate.
        Button OpeningCancelAction(RectTransform host, float y, Action cancel,
            float a = 0, float b = 1, int inset = 9) =>
            ActionAt(host, "Cancel", y, cancel, a, b, inset: inset, id: "Cancel opening addition");
    }
}
