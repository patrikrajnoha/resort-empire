using System.Collections.Generic;
using ResortEmpire.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>Places the popup in HUD space using the island buildings' live screen bounds.</summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
    public sealed class BuildingInfoPanelPlacement : MonoBehaviour
    {
        private enum Side { Right, Left, Above, Below }

        private const float Gap = 32f;
        private const float EntranceDuration = .17f;
        private const float SwitchDuration = .2f;
        private static readonly float[] Scales = { 1f, .9f, .8f, .7f, .6f };
        private static readonly float[] Offsets = { 0f, .22f, -.22f, .44f, -.44f };

        [SerializeField] private BuildingSelectionController selection;
        [SerializeField] private RectTransform pointer;
        [SerializeField] private RectTransform[] protectedHud;

        private readonly List<Rect> neighbors = new List<Rect>(5);
        private readonly List<Rect> hud = new List<Rect>(8);
        private readonly Vector3[] corners = new Vector3[4];
        private RectTransform panel;
        private RectTransform parent;
        private Canvas canvas;
        private CanvasGroup visibility;
        private BuildingId? building;
        private Side currentSide;
        private bool placed;
        private bool reducedMotion;
        private bool switching;
        private Vector2 switchStart;
        private float transitionStart;

        private void Awake()
        {
            panel = (RectTransform)transform;
            parent = (RectTransform)panel.parent;
            canvas = GetComponentInParent<Canvas>().rootCanvas;
            visibility = GetComponent<CanvasGroup>();
        }

        internal void Follow(BuildingId target, bool isSwitch, bool reduceMotion)
        {
            building = target;
            reducedMotion = reduceMotion;
            switching = isSwitch && placed;
            switchStart = panel.anchoredPosition + parent.rect.center;
            transitionStart = Time.unscaledTime;
            UpdatePlacement();
        }

        private void OnDisable()
        {
            building = null;
            placed = false;
        }

        private void LateUpdate()
        {
            if (building.HasValue) UpdatePlacement();
        }

        private void UpdatePlacement()
        {
            var artwork = selection.IntroductionBuildingVisual(building.Value);
            var camera = EventCamera(canvas);
            var viewport = Screen.safeArea;
            if (viewport.width <= 0f || viewport.height <= 0f)
                viewport = new Rect(0f, 0f, Screen.width, Screen.height);

            if (artwork == null || !TryBounds(artwork.rectTransform, artwork, camera, out var selected)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, viewport.min, camera, out var min)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, viewport.max, camera, out var max))
            {
                Hide();
                return;
            }

            var safe = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            if (!safe.Overlaps(selected))
            {
                Hide();
                return;
            }

            hud.Clear();
            foreach (var item in protectedHud)
                if (item != null && item.gameObject.activeInHierarchy && TryBounds(item, null, camera, out var bounds))
                    hud.Add(Expand(bounds, 12f));

            neighbors.Clear();
            foreach (var target in selection.Targets)
            {
                if (target == null || target.Building == building) continue;
                var visual = selection.IntroductionBuildingVisual(target.Building);
                if (visual != null && TryBounds(visual.rectTransform, visual, camera, out var bounds))
                    neighbors.Add(Expand(bounds, 10f));
            }

            var visibleBuilding = Rect.MinMaxRect(Mathf.Max(selected.xMin, safe.xMin), Mathf.Max(selected.yMin, safe.yMin),
                Mathf.Min(selected.xMax, safe.xMax), Mathf.Min(selected.yMax, safe.yMax));
            if (!FindPlacement(Expand(safe, -17f), visibleBuilding, selected, out var destination, out var scale, out var side))
            {
                Hide();
                return;
            }

            var elapsed = Time.unscaledTime - transitionStart;
            var move = reducedMotion || !switching ? 1f : Mathf.Clamp01(elapsed / SwitchDuration);
            var entrance = reducedMotion || switching ? 1f : Mathf.Clamp01(elapsed / EntranceDuration);
            var eased = 1f - (1f - move) * (1f - move) * (1f - move);
            var position = Vector2.Lerp(switchStart, destination, eased);
            var size = panel.rect.size * scale;

            // Keep the card off the building and HUD even during a switch across the island.
            var alpha = entrance;
            if (move < 1f && (IsBlocked(CardRect(position, size), Expand(selected, 6f))
                               || NeighborhoodOverlap(CardRect(position, size)) > size.x * size.y * .08f))
            {
                position = destination;
                alpha *= eased;
            }

            placed = true;
            currentSide = side;
            panel.anchoredPosition = position - parent.rect.center;
            panel.localScale = Vector3.one * (scale * Mathf.Lerp(.94f, 1f, entrance));
            visibility.alpha = alpha;
            visibility.blocksRaycasts = true;
            visibility.interactable = move >= 1f && entrance >= 1f;
            PointAtBuilding(side, (visibleBuilding.center - position) / scale);
        }

        private void Hide()
        {
            placed = false;
            visibility.alpha = 0f;
            visibility.interactable = false;
            visibility.blocksRaycasts = false;
        }

        private bool FindPlacement(Rect safe, Rect visibleBuilding, Rect selected,
            out Vector2 position, out float scale, out Side side)
        {
            position = default;
            scale = 1f;
            side = Side.Right;
            var best = float.PositiveInfinity;
            selected = Expand(selected, 6f);

            foreach (var candidateScale in Scales)
            {
                var size = panel.rect.size * candidateScale;
                var half = size * .5f;
                if (safe.width < size.x || safe.height < size.y) continue;

                for (var index = 0; index < 4; index++)
                {
                    var direction = (Side)index;
                    var horizontal = direction == Side.Right || direction == Side.Left;
                    var pivot = visibleBuilding.center;
                    switch (direction)
                    {
                        case Side.Right: pivot.x = selected.xMax + half.x + Gap; break;
                        case Side.Left: pivot.x = selected.xMin - half.x - Gap; break;
                        case Side.Above: pivot.y = selected.yMax + half.y + Gap; break;
                        case Side.Below: pivot.y = selected.yMin - half.y - Gap; break;
                    }

                    foreach (var offset in Offsets)
                    {
                        var center = pivot + (horizontal ? Vector2.up * offset * size.y : Vector2.right * offset * size.x);
                        center.x = Mathf.Clamp(center.x, safe.xMin + half.x, safe.xMax - half.x);
                        center.y = Mathf.Clamp(center.y, safe.yMin + half.y, safe.yMax - half.y);
                        var card = CardRect(center, size);
                        if (IsBlocked(card, selected) || !IsBeside(card, selected, direction)) continue;

                        var overlap = NeighborhoodOverlap(card) / (size.x * size.y);
                        var score = overlap * 1500f + (1f - candidateScale) * 260f
                            + Mathf.Abs(offset) * 36f + (center - pivot).magnitude * .1f;
                        if (!horizontal) score += direction == Side.Above ? 22f : 48f;
                        if (placed && currentSide != direction) score += 12f;
                        if (score >= best) continue;
                        best = score;
                        position = center;
                        scale = candidateScale;
                        side = direction;
                    }
                }
            }

            return best < float.PositiveInfinity;
        }

        private static bool IsBeside(Rect card, Rect anchor, Side side)
        {
            switch (side)
            {
                case Side.Right: return card.xMin >= anchor.xMax;
                case Side.Left: return card.xMax <= anchor.xMin;
                case Side.Above: return card.yMin >= anchor.yMax;
                default: return card.yMax <= anchor.yMin;
            }
        }

        private bool IsBlocked(Rect card, Rect selected)
        {
            if (card.Overlaps(selected)) return true;
            foreach (var obstacle in hud)
                if (card.Overlaps(obstacle)) return true;
            return false;
        }

        private float NeighborhoodOverlap(Rect card)
        {
            var total = 0f;
            foreach (var other in neighbors)
            {
                var width = Mathf.Min(card.xMax, other.xMax) - Mathf.Max(card.xMin, other.xMin);
                var height = Mathf.Min(card.yMax, other.yMax) - Mathf.Max(card.yMin, other.yMin);
                total += Mathf.Max(0f, width) * Mathf.Max(0f, height);
            }
            return total;
        }

        private void PointAtBuilding(Side side, Vector2 target)
        {
            var edge = panel.rect.size * .5f;
            var offset = pointer.rect.width * .5f - 8f;
            var cornerClearance = 34f + pointer.rect.height * .5f;
            var x = Mathf.Clamp(target.x, -edge.x + cornerClearance, edge.x - cornerClearance);
            var y = Mathf.Clamp(target.y, -edge.y + cornerClearance, edge.y - cornerClearance);
            switch (side)
            {
                case Side.Right: pointer.anchoredPosition = new Vector2(-edge.x - offset, y); RotatePointer(0f); break;
                case Side.Left: pointer.anchoredPosition = new Vector2(edge.x + offset, y); RotatePointer(180f); break;
                case Side.Above: pointer.anchoredPosition = new Vector2(x, -edge.y - offset); RotatePointer(90f); break;
                case Side.Below: pointer.anchoredPosition = new Vector2(x, edge.y + offset); RotatePointer(-90f); break;
            }
        }

        private void RotatePointer(float angle) => pointer.localRotation = Quaternion.Euler(0f, 0f, angle);

        private bool TryBounds(RectTransform source, Image image, Camera popupCamera, out Rect bounds)
        {
            var sourceCanvas = source.GetComponentInParent<Canvas>()?.rootCanvas;
            var sourceCamera = EventCamera(sourceCanvas);
            var rect = source.rect;
            if (image != null && image.preserveAspect && image.sprite != null)
            {
                var sprite = image.sprite.rect.size;
                var fit = Mathf.Min(rect.width / sprite.x, rect.height / sprite.y);
                rect = CardRect(rect.center, sprite * fit);
            }

            corners[0] = source.TransformPoint(rect.min);
            corners[1] = source.TransformPoint(new Vector2(rect.xMin, rect.yMax));
            corners[2] = source.TransformPoint(rect.max);
            corners[3] = source.TransformPoint(new Vector2(rect.xMax, rect.yMin));
            var min = Vector2.one * float.PositiveInfinity;
            var max = Vector2.one * float.NegativeInfinity;
            foreach (var corner in corners)
            {
                var screen = RectTransformUtility.WorldToScreenPoint(sourceCamera, corner);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, popupCamera, out var point))
                {
                    bounds = default;
                    return false;
                }
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return bounds.width > 0f && bounds.height > 0f;
        }

        private static Camera EventCamera(Canvas canvas) =>
            canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? Camera.main;

        private static Rect CardRect(Vector2 center, Vector2 size) => new Rect(center - size * .5f, size);

        private static Rect Expand(Rect rect, float padding) => Rect.MinMaxRect(
            rect.xMin - padding, rect.yMin - padding, rect.xMax + padding, rect.yMax + padding);
    }
}
