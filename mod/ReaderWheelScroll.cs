using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    internal sealed class ReaderWheelScroll : ScrollRect
    {
        private UIDragHandler? Window => GetComponentInParent<UIDragHandler>();
        public override void OnInitializePotentialDrag(PointerEventData eventData) { }
        public override void OnBeginDrag(PointerEventData eventData) => Window?.OnBeginDrag(eventData);
        public override void OnDrag(PointerEventData eventData) => Window?.OnDrag(eventData);
        public override void OnEndDrag(PointerEventData eventData) => Window?.OnEndDrag(eventData);
    }
}