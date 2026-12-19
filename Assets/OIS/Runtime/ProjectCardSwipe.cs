using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Owns only the gesture. Project identity and deletion stay with the card's owner.
    [DisallowMultipleComponent]
    internal sealed class ProjectCardSwipe : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        const float DirectionThreshold = 12f;
        const float HorizontalRatio = 1.15f;
        enum DragDirection { Undecided, Horizontal, Vertical }

        RectTransform movingContent, viewport, deleteTarget;
        ScrollRect parentScroll;
        ProjectSwipeGroup group;
        Canvas canvas;
        float closedX, offset, revealWidth = 88f, startOffset;
        Vector2 startPoint;
        Camera eventCamera;
        DragDirection direction;
        PointerEventData pointerData;
        int pointerId, downFrame = -1;
        bool tracking, scrollStarted, closeOnTap;

        internal bool IsRevealed => offset > .01f;
        internal bool SuppressClick { get; private set; }

        internal void Configure(RectTransform movingContent, RectTransform viewport, RectTransform deleteTarget,
            ScrollRect parentScroll, ProjectSwipeGroup group, float revealWidth = 88f)
        {
            StopScroll();
            Close();
            this.movingContent = movingContent;
            this.viewport = viewport;
            this.deleteTarget = deleteTarget;
            this.parentScroll = parentScroll;
            this.group = group;
            this.revealWidth = Mathf.Max(1f, revealWidth);
            canvas = viewport ? viewport.GetComponentInParent<Canvas>() : null;
            closedX = movingContent ? movingContent.anchoredPosition.x : 0f;
            tracking = false;
            SuppressClick = false;
            ApplyOffset(0f);
        }

        public void OnPointerDown(PointerEventData data)
        {
            if (!Ready(data)) return;
            // A forwarded name-field event and the card must not restart the same press.
            if (tracking && pointerId == data.pointerId && downFrame == Time.frameCount) return;
            if (tracking && pointerId != data.pointerId) return;
            StopScroll();
            group?.CloseOutside(data.position, data.pressEventCamera);
            pointerId = data.pointerId;
            downFrame = Time.frameCount;
            pointerData = data;
            eventCamera = data.pressEventCamera;
            startPoint = LocalPoint(data.position);
            startOffset = offset;
            direction = DragDirection.Undecided;
            closeOnTap = IsRevealed;
            SuppressClick = closeOnTap;
            tracking = true;
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (!Owns(data)) return;
            if (direction == DragDirection.Undecided && closeOnTap) Close();
            tracking = false;
            // SuppressClick deliberately survives release and the following click callback.
        }

        public void OnInitializePotentialDrag(PointerEventData data)
        {
            if (!Ready(data)) return;
            if (!tracking) OnPointerDown(data);
            if (!Owns(data)) return;
            // The threshold below uses the stationary viewport's logical coordinates.
            data.useDragThreshold = false;
            if (parentScroll) parentScroll.OnInitializePotentialDrag(data);
        }

        public void OnBeginDrag(PointerEventData data)
        {
            if (!Owns(data)) return;
            UpdateDrag(data);
        }

        public void OnDrag(PointerEventData data)
        {
            if (!Owns(data)) return;
            UpdateDrag(data);
        }

        public void OnEndDrag(PointerEventData data)
        {
            // The UI module delivers pointer-up before end-drag.
            if (!Ready(data) || pointerId != data.pointerId) return;
            if (direction == DragDirection.Horizontal)
            {
                if (offset >= revealWidth * .5f)
                {
                    group?.Reveal(this);
                    ApplyOffset(revealWidth);
                }
                else Close();
            }
            else if (direction == DragDirection.Vertical) StopScroll();
            tracking = false;
            direction = DragDirection.Undecided;
        }

        void UpdateDrag(PointerEventData data)
        {
            pointerData = data;
            var delta = LocalPoint(data.position) - startPoint;
            if (direction == DragDirection.Undecided)
            {
                float x = Mathf.Abs(delta.x), y = Mathf.Abs(delta.y);
                if (Mathf.Max(x, y) < DirectionThreshold) return;
                direction = x > y * HorizontalRatio ? DragDirection.Horizontal : DragDirection.Vertical;
                SuppressClick = true;
                data.eligibleForClick = false;
                closeOnTap = false;
                if (direction == DragDirection.Horizontal) group?.Reveal(this);
                else
                {
                    Close();
                    if (parentScroll)
                    {
                        // Start at the original press so the scroll does not lose its first movement.
                        var current = data.position;
                        data.position = data.pressPosition;
                        try { parentScroll.OnBeginDrag(data); scrollStarted = true; }
                        finally { data.position = current; }
                    }
                }
            }
            if (direction == DragDirection.Horizontal) ApplyOffset(Mathf.Clamp(startOffset + delta.x, 0f, revealWidth));
            else if (scrollStarted && parentScroll) parentScroll.OnDrag(data);
        }

        bool Ready(PointerEventData data) => isActiveAndEnabled && movingContent && viewport &&
            data != null && data.button == PointerEventData.InputButton.Left;

        bool Owns(PointerEventData data) => Ready(data) && tracking && pointerId == data.pointerId;

        Vector2 LocalPoint(Vector2 screenPoint)
        {
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, screenPoint, eventCamera, out var local)
                ? local : screenPoint / (canvas ? Mathf.Max(.001f, canvas.rootCanvas.scaleFactor) : 1f);
        }

        internal bool ContainsScreenPoint(Vector2 position, Camera pointerCamera = null)
        {
            if (!viewport || !isActiveAndEnabled) return false;
            var camera = canvas
                ? (canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera)
                : pointerCamera;
            return RectTransformUtility.RectangleContainsScreenPoint(viewport, position, camera);
        }

        internal void Close()
        {
            ApplyOffset(0f);
            if (group) group.Release(this);
        }

        internal void CancelGesture()
        {
            StopScroll(); tracking = false; direction = DragDirection.Undecided;
            SuppressClick = true;
            Close();
        }

        void ApplyOffset(float value)
        {
            offset = value;
            if (movingContent)
            {
                var position = movingContent.anchoredPosition;
                position.x = closedX + value;
                movingContent.anchoredPosition = position;
            }
            if (deleteTarget) deleteTarget.gameObject.SetActive(value > .01f);
        }

        void StopScroll()
        {
            if (scrollStarted && parentScroll && pointerData != null) parentScroll.OnEndDrag(pointerData);
            scrollStarted = false;
        }

        void OnDisable()
        {
            StopScroll();
            tracking = false;
            Close();
        }
    }

    // Page-owned state: no static reference survives a rebuilt Projects page.
    [DisallowMultipleComponent]
    internal sealed class ProjectSwipeGroup : MonoBehaviour
    {
        ProjectCardSwipe revealed;

        internal void Reveal(ProjectCardSwipe card)
        {
            if (revealed == card) return;
            if (revealed) revealed.CancelGesture();
            revealed = card;
        }

        internal void Release(ProjectCardSwipe card)
        {
            if (revealed == card) revealed = null;
        }

        internal void CloseOutside(Vector2 position, Camera pointerCamera = null)
        {
            if (revealed && !revealed.ContainsScreenPoint(position, pointerCamera)) revealed.CancelGesture();
        }

        void Update()
        {
            if (!revealed) return;
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame) CloseOutside(mouse.position.ReadValue());
            var screen = Touchscreen.current;
            if (screen == null || !revealed) return;
            foreach (var touch in screen.touches)
                if (touch.press.wasPressedThisFrame) CloseOutside(touch.position.ReadValue());
        }

        void OnDisable()
        {
            if (revealed) revealed.CancelGesture();
            revealed = null;
        }
    }
}
