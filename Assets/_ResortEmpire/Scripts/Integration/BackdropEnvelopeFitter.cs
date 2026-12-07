using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Sizes a centered backdrop RectTransform so it keeps its sprite aspect ratio and still covers
    /// its entire parent even when shifted via <see cref="RectTransform.anchoredPosition"/>.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class BackdropEnvelopeFitter : UIBehaviour
    {
        [Tooltip("Optional aspect override (width / height). Leave <= 0 to read from the attached Image sprite.")]
        [SerializeField] private float aspectRatio;

        private RectTransform cachedRect;
        private Image cachedImage;
        private DrivenRectTransformTracker tracker;
        private Vector2 appliedParentSize;
        private Vector2 appliedPosition;
        private float appliedAspect = -1f;
        private bool delayedDirty;
        private bool updating;

        private RectTransform Rect => cachedRect != null ? cachedRect : (cachedRect = (RectTransform)transform);

        protected override void OnEnable()
        {
            base.OnEnable();
            Apply(true);
        }

        protected override void OnDisable()
        {
            tracker.Clear();
            appliedAspect = -1f;
            base.OnDisable();
        }

        protected override void OnTransformParentChanged()
        {
            base.OnTransformParentChanged();
            Apply(true);
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            if (!updating) Apply(false);
        }

        private void Update()
        {
            if (delayedDirty)
            {
                delayedDirty = false;
                Apply(true);
                return;
            }
            Apply(false);
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            if (aspectRatio < 0f) aspectRatio = 0f;
            delayedDirty = true;
        }
#endif

        /// <summary>Recomputes the backdrop size immediately.</summary>
        public void Refresh() => Apply(true);

        private void Apply(bool force)
        {
            if (!IsActive() || updating) return;
            var rect = Rect;
            var parent = rect.parent as RectTransform;
            if (parent == null) return;

            var parentSize = parent.rect.size;
            if (parentSize.x <= 0f || parentSize.y <= 0f) return;

            var aspect = ResolveAspectRatio();
            if (aspect <= 0f) return;

            var pos = rect.anchoredPosition;
            if (!force && parentSize == appliedParentSize && pos == appliedPosition && Mathf.Approximately(aspect, appliedAspect))
                return;

            updating = true;
            try
            {
                appliedParentSize = parentSize;
                appliedPosition = pos;
                appliedAspect = aspect;

                tracker.Clear();
                tracker.Add(this, rect, DrivenTransformProperties.SizeDeltaX | DrivenTransformProperties.SizeDeltaY);

                var minWidth = parentSize.x + 2f * Mathf.Abs(pos.x);
                var minHeight = parentSize.y + 2f * Mathf.Abs(pos.y);
                var width = Mathf.Max(minWidth, minHeight * aspect);
                var height = width / aspect;

                rect.sizeDelta = new Vector2(width, height);
            }
            finally
            {
                updating = false;
            }
        }

        private float ResolveAspectRatio()
        {
            if (aspectRatio > 0f) return aspectRatio;
            if (cachedImage == null) cachedImage = GetComponent<Image>();
            if (cachedImage != null && cachedImage.sprite != null)
            {
                var spriteRect = cachedImage.sprite.rect;
                if (spriteRect.height > 0f) return spriteRect.width / spriteRect.height;
            }
            return 16f / 9f;
        }
    }
}
