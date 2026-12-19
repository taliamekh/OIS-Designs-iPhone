using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ois.RoomPreview
{
    // A TMP field remains a display/focus target, but never activates the OS keyboard.
    internal sealed class NumericKeypadBinding : MonoBehaviour, IPointerClickHandler, ISubmitHandler
    {
        Action open;
        TMP_InputField field;
        internal static void Bind(TMP_InputField input, Action show)
        {
            var binding = input.GetComponent<NumericKeypadBinding>() ?? input.gameObject.AddComponent<NumericKeypadBinding>();
            binding.field = input; binding.open = show;
            input.readOnly = true;
            input.shouldHideSoftKeyboard = true;
            input.shouldHideMobileInput = true;
        }
        public void OnPointerClick(PointerEventData data) { if (data.button == PointerEventData.InputButton.Left) Open(); }
        public void OnSubmit(BaseEventData data) => Open();
        void Open() { if (field && field.IsInteractable() && isActiveAndEnabled) open?.Invoke(); }
    }
}
