using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>Keeps the rush notification full-width and fits two cards where they remain readable.</summary>
    public sealed class WaveNeedsCardLayout : LayoutGroup
    {
        [SerializeField] private RectTransform fullWidthItem;
        [SerializeField, Min(1f)] private float minimumCardWidth = 320f;
        [SerializeField, Min(0f)] private float spacing = 8f;

        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            SetLayoutInputForAxis(padding.horizontal, padding.horizontal, -1f, 0);
        }

        public override void CalculateLayoutInputVertical()
        {
            var height = LayoutRows(1, false);
            SetLayoutInputForAxis(height, height, -1f, 1);
        }

        public override void SetLayoutHorizontal() => LayoutRows(0, true);
        public override void SetLayoutVertical() => LayoutRows(1, true);

        private float LayoutRows(int axis, bool apply)
        {
            var availableWidth = Mathf.Max(1f, rectTransform.rect.width - padding.horizontal);
            var twoColumns = availableWidth >= minimumCardWidth * 2f + spacing;
            var cardWidth = twoColumns ? (availableWidth - spacing) * 0.5f : availableWidth;
            var top = (float)padding.top;
            for (var index = 0; index < rectChildren.Count;)
            {
                var first = rectChildren[index++];
                var fullWidth = first == fullWidthItem;
                RectTransform second = null;
                if (twoColumns && !fullWidth && index < rectChildren.Count && rectChildren[index] != fullWidthItem)
                    second = rectChildren[index++];

                if (axis == 0)
                {
                    SetChildAlongAxis(first, 0, padding.left, fullWidth ? availableWidth : cardWidth);
                    if (second != null)
                        SetChildAlongAxis(second, 0, padding.left + cardWidth + spacing, cardWidth);
                    continue;
                }

                var height = LayoutUtility.GetPreferredHeight(first);
                if (second != null)
                    height = Mathf.Max(height, LayoutUtility.GetPreferredHeight(second));

                if (apply)
                {
                    SetChildAlongAxis(first, 1, top, height);
                    if (second != null) SetChildAlongAxis(second, 1, top, height);
                }
                top += height + spacing;
            }

            return top + padding.bottom - (rectChildren.Count > 0 ? spacing : 0f);
        }
    }
}
