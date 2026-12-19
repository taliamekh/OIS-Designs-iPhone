using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;

namespace Ois.RoomPreview
{
    internal sealed class RoomJoystick : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        RectTransform area, thumb;
        Camera pressCamera;
        TouchControl touch;
        int touchId;
        int? pointer;
        Vector2 origin;
        bool dragging;
        int releasedDragFrame = -1;
        internal bool SuppressesClick => dragging || releasedDragFrame == Time.frameCount;

        internal Vector2 Direction { get; private set; }

        internal void Configure(RectTransform surface, RectTransform handle)
        {
            area = surface;
            thumb = handle;
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (pointer.HasValue || e.button != PointerEventData.InputButton.Left) return;
            pointer = e.pointerId;
            pressCamera = e.pressEventCamera;
            if (e is ExtendedPointerEventData { device: Touchscreen screen, touchId: not 0 } input)
            {
                touchId = input.touchId;
                foreach (var candidate in screen.touches)
                {
                    // The UI module can dispatch down/up after the entire touch
                    // has ended. Its start still belongs to this same touch ID.
                    if (candidate.touchId.ReadValue() != touchId) continue;
                    touch = candidate;
                    break;
                }
            }
            origin = Local(touch?.startPosition.ReadValue() ?? e.position);
            dragging = false;
            releasedDragFrame = -1;
        }

        public void OnBeginDrag(PointerEventData e) => OnDrag(e);

        public void OnDrag(PointerEventData e)
        {
            if (e.pointerId == pointer && touch == null) Move(e.position);
        }

        void Update()
        {
            // Keep tracking the initiating finger when the UI module does not dispatch touch moves.
            if (touch == null) return;
            if (touch.touchId.ReadValue() != touchId) Cancel();
            else if (touch.press.isPressed) Move(touch.position.ReadValue());
        }

        void Move(Vector2 position)
        {
            var movement = Local(position) - origin;
            if (!dragging && movement.sqrMagnitude < 36) return;
            dragging = true;
            Direction = Vector2.ClampMagnitude(movement / 22f, 1);
            thumb.anchoredPosition = Direction * 16f;
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (e.pointerId == pointer) ResetPointer();
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.pointerId != pointer) return;
            bool canceled = touch != null && (touch.touchId.ReadValue() != touchId ||
                touch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Canceled);
            if (!canceled) Move(touch?.position.ReadValue() ?? e.position);
            ResetPointer(suppressClick: canceled);
        }

        internal void Cancel() => ResetPointer(suppressClick: pointer.HasValue);
        void OnDisable() => ResetPointer();
        void OnApplicationFocus(bool focused)
        {
            if (!focused) Cancel();
        }

        void ResetPointer(bool suppressClick = false)
        {
            if (dragging || suppressClick) releasedDragFrame = Time.frameCount;
            dragging = false;
            pointer = null;
            touch = null;
            Direction = Vector2.zero;
            if (thumb) thumb.anchoredPosition = Vector2.zero;
        }

        Vector2 Local(Vector2 position)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(area, position, pressCamera, out var local);
            return local;
        }
    }
}
