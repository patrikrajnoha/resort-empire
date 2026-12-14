using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>A purchase click must finish the same undragged press on the same offer.</summary>
    public sealed class BuildingUpgradeButton : Button, IBeginDragHandler, IDragHandler
    {
        private int? armedPointer;

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
            armedPointer = !armedPointer.HasValue && IsInteractable() && eventData.button == PointerEventData.InputButton.Left
                ? eventData.pointerId : null;
        }

        public override void OnPointerClick(PointerEventData eventData)
        {
            if (armedPointer != eventData.pointerId || eventData.dragging) return;
            CancelPress();
            base.OnPointerClick(eventData);
        }

        public void OnBeginDrag(PointerEventData eventData) => CancelPress();
        public void OnDrag(PointerEventData eventData) { }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            CancelPress();
        }

        protected override void OnDisable()
        {
            CancelPress();
            base.OnDisable();
        }

        internal void CancelPress() => armedPointer = null;
    }
}
