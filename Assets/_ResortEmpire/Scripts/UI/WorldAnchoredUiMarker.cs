using System.Collections.Generic;
using UnityEngine;

namespace ResortEmpire.UI
{
    /// <summary>
    /// Keeps a screen-space UI element aligned with a world-space target as the camera moves.
    /// The marker remains a normal UI control, so its Button and visual hierarchy are preserved.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class WorldAnchoredUiMarker : MonoBehaviour
    {
        [SerializeField] public Transform worldTarget;
        [SerializeField] public Camera worldCamera;
        [SerializeField] public Canvas targetCanvas;
        [SerializeField] public Vector3 worldOffset;
        [SerializeField] public bool hideWhenBehindCamera = true;

        private RectTransform markerRect;
        private RectTransform parentRect;
        private CanvasGroup canvasGroup;
        private RectTransform detail;
        private Vector3[] corners;
        private readonly List<Rect> blockers = new();
        private bool placedByGroup;

        internal void UseGroupedPlacement(RectTransform detailRect)
        {
            detail = detailRect;
            placedByGroup = true;
        }

        private void Awake()
        {
            ResolveReferences();
        }

        private void OnEnable()
        {
            RefreshPosition();
        }

        private void LateUpdate()
        {
            if (!placedByGroup) RefreshPosition();
        }

        public void RefreshNow()
        {
            RefreshPosition();
        }

        public void Configure(Transform target, Camera camera, Canvas canvas, Vector3 offset)
        {
            worldTarget = target;
            worldCamera = camera;
            targetCanvas = canvas;
            worldOffset = offset;
            ResolveReferences();
            RefreshPosition();
        }

        private void ResolveReferences()
        {
            if (markerRect == null)
                markerRect = GetComponent<RectTransform>();
            if (parentRect == null)
                parentRect = markerRect == null ? null : markerRect.parent as RectTransform;
            if (targetCanvas == null)
                targetCanvas = GetComponentInParent<Canvas>(true);
            if (worldCamera == null)
                worldCamera = targetCanvas == null ? Camera.main : targetCanvas.worldCamera;
            if (canvasGroup == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
                if (canvasGroup == null)
                    canvasGroup = gameObject.AddComponent<CanvasGroup>();
            }
        }

        private void RefreshPosition()
        {
            if (TryGetAnchor(out var localPoint))
            {
                markerRect.localPosition = new Vector3(localPoint.x, localPoint.y, markerRect.localPosition.z);
                SetVisible(true);
            }
        }

        private bool TryGetAnchor(out Vector2 localPoint)
        {
            localPoint = default;
            ResolveReferences();
            if (worldTarget == null || worldCamera == null || targetCanvas == null || parentRect == null)
            {
                SetVisible(false);
                return false;
            }

            var screenPoint = worldCamera.WorldToScreenPoint(worldTarget.position + worldOffset);
            if (hideWhenBehindCamera && screenPoint.z <= 0f)
            {
                SetVisible(false);
                return false;
            }

            var eventCamera = targetCanvas.renderMode == RenderMode.ScreenSpaceOverlay
                ? null
                : targetCanvas.worldCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parentRect,
                    screenPoint,
                    eventCamera,
                    out localPoint))
            {
                SetVisible(false);
                return false;
            }
            return true;
        }

        internal void PlaceInGroup(IReadOnlyList<RectTransform> controls, List<Rect> neighbors)
        {
            if (!isActiveAndEnabled || !TryGetAnchor(out var anchor)) return;
            var footprint = BoundsInParent(markerRect);
            if (detail != null && detail.gameObject.activeInHierarchy)
            {
                var label = BoundsInParent(detail);
                footprint = Rect.MinMaxRect(Mathf.Min(footprint.xMin, label.xMin), Mathf.Min(footprint.yMin, label.yMin),
                    Mathf.Max(footprint.xMax, label.xMax), Mathf.Max(footprint.yMax, label.yMax));
            }
            footprint.position += anchor - markerRect.anchoredPosition;
            blockers.Clear();
            for (var i = 0; i < controls.Count; i++)
            {
                var control = controls[i];
                if (control == null || !control.gameObject.activeInHierarchy) continue;
                blockers.Add(BoundsInParent(control));
            }
            var visible = TryPlace(footprint, parentRect.rect, blockers, neighbors, out var offset);
            markerRect.anchoredPosition = anchor + offset;
            if (visible)
            {
                footprint.position += offset;
                neighbors.Add(footprint);
            }
            SetVisible(visible);
        }

        private static bool TryPlace(Rect home, Rect safeArea, IReadOnlyList<Rect> controls,
            IReadOnlyList<Rect> neighbors, out Vector2 offset)
        {
            offset = Vector2.zero;
            // A marker that has panned fully offscreen should leave with its building.
            if (!safeArea.Overlaps(home)) return false;
            var bestCrowding = float.PositiveInfinity;
            var bestDistance = float.PositiveInfinity;
            const int rings = 4;
            const int directions = 16;
            for (var ring = 0; ring <= rings; ring++)
            for (var direction = 0; direction < (ring == 0 ? 1 : directions); direction++)
            {
                var angle = direction * (2f * Mathf.PI / directions);
                var shift = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * (ring * 26f);
                var candidate = home;
                candidate.position += shift;
                if (!safeArea.Contains(candidate.min) || candidate.xMax > safeArea.xMax || candidate.yMax > safeArea.yMax
                    || OverlapArea(candidate, controls, 4f) > 0f)
                    continue;

                var crowding = OverlapArea(candidate, neighbors, 5f);
                var distance = shift.sqrMagnitude;
                // Translating the same footprint can round its area by a fraction of a Canvas unit.
                const float areaTolerance = .05f;
                if (crowding > bestCrowding + areaTolerance
                    || (Mathf.Abs(crowding - bestCrowding) <= areaTolerance && distance >= bestDistance))
                    continue;
                bestCrowding = crowding;
                bestDistance = distance;
                offset = shift;
                // The rings are evaluated from nearest to farthest. A clear position needs no fallback.
                if (crowding == 0f) return true;
            }
            return !float.IsPositiveInfinity(bestCrowding);
        }

        private static float OverlapArea(Rect candidate, IReadOnlyList<Rect> obstacles, float gap)
        {
            var overlap = 0f;
            for (var i = 0; i < obstacles.Count; i++)
            {
                var other = obstacles[i];
                var width = Mathf.Min(candidate.xMax, other.xMax + gap) - Mathf.Max(candidate.xMin, other.xMin - gap);
                var height = Mathf.Min(candidate.yMax, other.yMax + gap) - Mathf.Max(candidate.yMin, other.yMin - gap);
                if (width > 0f && height > 0f) overlap += width * height;
            }
            return overlap;
        }

        private Rect BoundsInParent(RectTransform rect)
        {
            rect.GetWorldCorners(corners ??= new Vector3[4]);
            var min = (Vector2)parentRect.InverseTransformPoint(corners[0]);
            var max = min;
            for (var i = 1; i < corners.Length; i++)
            {
                var point = (Vector2)parentRect.InverseTransformPoint(corners[i]);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private void SetVisible(bool visible)
        {
            if (canvasGroup == null)
                return;

            canvasGroup.alpha = visible ? 1f : 0f;
            canvasGroup.interactable = visible;
            canvasGroup.blocksRaycasts = visible;
        }
    }
}
