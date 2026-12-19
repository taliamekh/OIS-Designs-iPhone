using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Decorates an existing command. It adds no listener and never owns history,
    // native presentation, Glass materials, or the surrounding control opacity.
    [DisallowMultipleComponent]
    internal sealed class CrispHistoryControl : MonoBehaviour
    {
        Button button;
        MeasuredIcon icon;
        Color enabledInk, disabledInk;
        bool wasAvailable;

        internal static CrispHistoryControl Attach(Button existingButton, bool redo, Color enabledInk, Color disabledInk)
        {
            if (!existingButton) return null;
            var control = existingButton.GetComponent<CrispHistoryControl>();
            if (!control) control = existingButton.gameObject.AddComponent<CrispHistoryControl>();
            control.Configure(existingButton, redo, enabledInk, disabledInk);
            return control;
        }

        void Configure(Button existingButton, bool redo, Color enabled, Color disabled)
        {
            button = existingButton; enabledInk = enabled; disabledInk = disabled;
            if (!icon)
            {
                foreach (var candidate in button.GetComponentsInChildren<MeasuredIcon>(true))
                    if (candidate.Shape is MeasuredIcon.Kind.Undo or MeasuredIcon.Kind.Redo)
                    { icon = candidate; break; }
            }
            if (!icon)
            {
                var child = new GameObject("History vector", typeof(RectTransform));
                child.transform.SetParent(button.transform, false);
                icon = child.AddComponent<MeasuredIcon>();
            }
            var rect = icon.rectTransform;
            rect.SetParent(button.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.one * 26;
            rect.SetAsLastSibling(); // Foreground geometry is drawn after Glass.
            icon.Shape = redo ? MeasuredIcon.Kind.Redo : MeasuredIcon.Kind.Undo;
            icon.raycastTarget = false;
            Refresh();
        }

        internal void SetAvailable(bool available)
        {
            if (!button) return;
            button.interactable = available;
            Refresh();
        }

        void LateUpdate()
        {
            if (button && icon && wasAvailable != button.IsInteractable()) Refresh();
        }

        void Refresh()
        {
            if (!button || !icon) return;
            wasAvailable = button.IsInteractable();
            icon.color = wasAvailable ? enabledInk : disabledInk;
        }
    }
}
