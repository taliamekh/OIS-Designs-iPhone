using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ois.RoomPreview
{
    internal sealed class FurnitureHandleDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal Action<PointerEventData> Begin, Dragged, End;
        public void OnBeginDrag(PointerEventData data) => Begin?.Invoke(data);
        public void OnDrag(PointerEventData data) => Dragged?.Invoke(data);
        public void OnEndDrag(PointerEventData data) => End?.Invoke(data);
    }
}
