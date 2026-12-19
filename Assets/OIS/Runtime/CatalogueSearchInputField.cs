using TMPro;
using UnityEngine.EventSystems;

namespace Ois.RoomPreview
{
    internal sealed class CatalogueSearchInputField : TMP_InputField
    {
        public override void OnDeselect(BaseEventData data)
        {
            // The UI module deselects before delivering a key's PointerDown.
            // A key on this field's keyboard is still the same text edit.
            var keyboard = GetComponent<FurnitureSearchKeyboard>();
            if (keyboard && keyboard.ContainsPointer(data)) return;
            base.OnDeselect(data);
        }
    }
}
