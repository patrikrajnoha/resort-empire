using System;
using System.Collections;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>
    /// Island art for building state: owned buildings show their level art. Eligible but
    /// unpurchased areas remain visually empty; S1's Plus marker is their only entry point.
    /// </summary>
    public sealed class ResortIslandPresenter : MonoBehaviour
    {
        [Serializable]
        private sealed class BuildingVisual
        {
            public BuildingId Building;
            public GameObject Root;
            [Tooltip("The building image and any shadow that copies its silhouette.")]
            public Image[] Images;
            [Tooltip("Level 1 to level 3 art.")]
            public Sprite[] LevelSprites;
            public Sprite PlotSprite;
            [NonSerialized] public int ObservedLevel;
            [NonSerialized] public Coroutine UpgradeEffect;
            [NonSerialized] public TouristEntranceSmoke Smoke;
            [NonSerialized] public RectTransform Progress;
            [NonSerialized] public RectTransform ProgressFill;
            [NonSerialized] public Vector3 RestScale;
        }

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private BuildingVisual[] buildings;
        [SerializeField] private Sprite upgradeSmokeSprite;
        [SerializeField] private ResponsiveEdgePanel tablet;

        private string renderedProfile;
        private const float RevealTime = .32f;
        private const float EffectTime = .88f;

        private void OnEnable()
        {
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplay == null) return;
            gameplay.BuildingsChanged += Render;
            ResortDebugLevelOverride.Changed += HandleDebugLevelChanged;
            Render(gameplay.Buildings);
        }

        // Bootstrap Awake may run after this OnEnable; Start sees the configured runtime.
        private void Start()
        {
            if (gameplay != null) Render(gameplay.Buildings);
        }

        private void OnDisable()
        {
            if (gameplay != null) gameplay.BuildingsChanged -= Render;
            ResortDebugLevelOverride.Changed -= HandleDebugLevelChanged;
            foreach (var visual in buildings ?? Array.Empty<BuildingVisual>())
                StopUpgradeEffect(visual);
            renderedProfile = null;
        }

        private void HandleDebugLevelChanged(int? level)
        {
            if (gameplay != null)
                Render(gameplay.Buildings);
        }

        internal Sprite SpriteFor(BuildingId building, int level)
        {
            var sprites = Find(building)?.LevelSprites;
            return sprites != null && level >= 1 && level <= sprites.Length ? sprites[level - 1] : null;
        }

        private void Render(IReadOnlyList<BuildingStateSnapshot> states)
        {
            var sameProfile = renderedProfile != null && renderedProfile == gameplay.ProfileId;
            renderedProfile = gameplay.ProfileId;
            var debugLevel = ResortDebugLevelOverride.CurrentLevel;
            foreach (var state in states)
            {
                var visual = Find(state.BuildingId);
                if (visual == null) continue;
                var previousLevel = visual.ObservedLevel;
                visual.ObservedLevel = state.Level;
                var sprite = state.IsOwned ? SpriteFor(state.BuildingId, debugLevel ?? state.Level) : null;
                if (visual.Root != null) visual.Root.SetActive(state.IsOwned && sprite != null);
                if (sprite == null) continue;

                if (sameProfile && !debugLevel.HasValue && previousLevel > 0 && state.Level > previousLevel
                    && isActiveAndEnabled && upgradeSmokeSprite != null && !(tablet != null && tablet.ReducedMotion)
                    && visual.Images.Length > 0 && visual.Images[0] != null)
                {
                    StopUpgradeEffect(visual);
                    ApplySprite(visual, SpriteFor(state.BuildingId, previousLevel));
                    visual.UpgradeEffect = StartCoroutine(PlayUpgrade(visual, sprite));
                }
                else if (visual.UpgradeEffect == null || !sameProfile || debugLevel.HasValue || previousLevel != state.Level)
                {
                    StopUpgradeEffect(visual);
                    ApplySprite(visual, sprite);
                }
            }
        }

        private static void ApplySprite(BuildingVisual visual, Sprite sprite)
        {
            foreach (var image in visual.Images)
                if (image != null) image.sprite = sprite;
        }

        private IEnumerator PlayUpgrade(BuildingVisual visual, Sprite upgradedSprite)
        {
            var image = visual.Images[0].rectTransform;
            if (visual.Smoke == null)
                BuildUpgradeEffect(visual, image);
            visual.RestScale = image.localScale;
            visual.Progress.gameObject.SetActive(true);
            visual.ProgressFill.anchorMax = new Vector2(0f, 1f);

            var rect = image.rect;
            var size = Mathf.Min(rect.width, rect.height) / 42f;
            var origin = image.TransformPoint(rect.center);
            visual.Smoke.PlayAt(origin, size, 1.4f);
            visual.Progress.SetAsLastSibling();
            var revealed = false;
            var elapsed = 0f;

            while (elapsed < EffectTime)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                visual.Smoke.Advance(Time.unscaledDeltaTime);
                visual.ProgressFill.anchorMax = new Vector2(Mathf.Clamp01(elapsed / RevealTime), 1f);
                if (elapsed < RevealTime) continue;

                if (!revealed)
                {
                    ApplySprite(visual, upgradedSprite);
                    visual.Smoke.PlayAt(origin + image.TransformVector(Vector3.up * rect.height * .08f), size * .65f);
                    revealed = true;
                }
                var revealProgress = Mathf.Clamp01((elapsed - RevealTime) / (EffectTime - RevealTime));
                image.localScale = visual.RestScale * (1f + .12f * Mathf.Sin(revealProgress * Mathf.PI));
                if (elapsed >= RevealTime + .12f) visual.Progress.gameObject.SetActive(false);
            }

            ClearUpgradeEffect(visual);
        }

        private void BuildUpgradeEffect(BuildingVisual visual, RectTransform image)
        {
            var effect = LearningUi.Rect(image, "Building Upgrade Effect");
            LearningUi.Fill(effect);
            visual.Smoke = effect.gameObject.AddComponent<TouristEntranceSmoke>();
            visual.Smoke.SetSprite(upgradeSmokeSprite);

            var track = LearningUi.Rect(effect, "Upgrade Progress");
            LearningUi.Place(track, new Vector2(.5f, .9f), Vector2.one * .5f, 0f, 0f,
                image.rect.width * .56f, Mathf.Max(4f, image.rect.height * .034f));
            AddEffectImage(track, new Color32(28, 58, 45, 220));
            visual.Progress = track;
            visual.ProgressFill = LearningUi.Rect(track, "Upgrade Progress Fill");
            LearningUi.Fill(visual.ProgressFill, 1f, 1f, 1f, 1f);
            AddEffectImage(visual.ProgressFill, new Color32(255, 219, 136, 255));
        }

        private static void AddEffectImage(RectTransform rect, Color color)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        private void StopUpgradeEffect(BuildingVisual visual)
        {
            if (visual.UpgradeEffect == null) return;
            StopCoroutine(visual.UpgradeEffect);
            ClearUpgradeEffect(visual);
        }

        private static void ClearUpgradeEffect(BuildingVisual visual)
        {
            visual.UpgradeEffect = null;
            visual.Images[0].rectTransform.localScale = visual.RestScale;
            visual.Progress.gameObject.SetActive(false);
            visual.Smoke.Clear();
        }

        private BuildingVisual Find(BuildingId building)
        {
            foreach (var visual in buildings ?? Array.Empty<BuildingVisual>())
                if (visual.Building == building) return visual;
            return null;
        }
    }
}
