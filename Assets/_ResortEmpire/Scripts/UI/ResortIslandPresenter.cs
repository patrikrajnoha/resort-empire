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
    /// Island art for building state, including unpurchased construction plots.
    /// </summary>
    public sealed class ResortIslandPresenter : MonoBehaviour, IAreaRevealPresentation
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
            [NonSerialized] public bool WasEligible;
            [NonSerialized] public Sprite PendingSprite;
            [NonSerialized] public Sprite TargetSprite;
            [NonSerialized] public bool PlotRevealPending;
            [NonSerialized] public Coroutine UpgradeEffect;
            [NonSerialized] public bool HideMarkerUntilReveal;
            [NonSerialized] public TouristEntranceSmoke Smoke;
            [NonSerialized] public RectTransform Progress;
            [NonSerialized] public RectTransform ProgressShadow;
            [NonSerialized] public RectTransform ProgressFill;
            [NonSerialized] public Image Hammer;
            [NonSerialized] public Image ImpactSpark;
            [NonSerialized] public Image CompletionGlow;
            [NonSerialized] public Image CompletionSpark;
            [NonSerialized] public Vector3 RestScale;
        }

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private BuildingVisual[] buildings;
        [SerializeField] private Sprite upgradeSmokeSprite;
        [SerializeField] private Sprite upgradeProgressTrackSprite;
        [SerializeField] private Sprite upgradeProgressFillSprite;
        [SerializeField] private Sprite upgradeHammerSprite;
        [SerializeField] private Sprite upgradeSparkSprite;
        [SerializeField] private ResponsiveEdgePanel tablet;
        internal event Action ConstructionVisibilityChanged;

        internal bool IsUnderConstruction(BuildingId building) => Find(building)?.HideMarkerUntilReveal == true;

        private int? renderedProgressionRevision;
        private ResortTouchCameraController resortCamera;
        private BuildingVisual revealingPlot;
        private Coroutine plotReveal;
        private TouristEntranceSmoke plotSmoke;
        private static Sprite glowSprite;
        private const float PlotZoomInTime = .42f;
        private const float PlotSmokeTime = .95f;
        private const float PlotZoomOutTime = .48f;
        private const float ArtworkRevealTime = .7f;
        private const float RevealTime = 1.45f;
        private const float EffectTime = 1.95f;
        private const float SmokeInterval = .27f;
        private const float HammerInterval = .38f;

        private void OnEnable()
        {
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplay == null) return;
            gameplay.BuildingsChanged += Render;
            gameplay.TransactionCommitted += HandleTransactionCommitted;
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
            if (gameplay != null)
            {
                gameplay.BuildingsChanged -= Render;
                gameplay.TransactionCommitted -= HandleTransactionCommitted;
            }
            ResortDebugLevelOverride.Changed -= HandleDebugLevelChanged;
            CancelPlotReveal();
            foreach (var visual in buildings ?? Array.Empty<BuildingVisual>())
                StopUpgradeEffect(visual);
            renderedProgressionRevision = null;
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
            var sameProgression = renderedProgressionRevision == gameplay.ProgressionRevision;
            renderedProgressionRevision = gameplay.ProgressionRevision;
            if (!sameProgression) CancelPlotReveal();
            var debugLevel = ResortDebugLevelOverride.CurrentLevel;
            foreach (var state in states)
            {
                var visual = Find(state.BuildingId);
                if (visual == null) continue;
                var previousLevel = visual.ObservedLevel;
                visual.ObservedLevel = state.Level;
                if (!state.IsEligible || state.IsOwned)
                {
                    if (revealingPlot == visual) CancelPlotReveal();
                    visual.PlotRevealPending = false;
                }
                else if (!sameProgression)
                {
                    // A save on the unlocking wave's result still has the reveal ahead of it.
                    visual.PlotRevealPending = visual.PlotSprite != null && gameplay.CurrentWaveResult?.WaveId == state.UnlockWave;
                }
                else if (!visual.WasEligible && visual.PlotSprite != null)
                {
                    visual.PlotRevealPending = true;
                }
                visual.WasEligible = state.IsEligible;
                if (revealingPlot == visual) continue;

                var sprite = state.IsOwned ? SpriteFor(state.BuildingId, debugLevel ?? state.Level)
                    : state.IsEligible && !visual.PlotRevealPending ? visual.PlotSprite : null;
                if (visual.Root != null) visual.Root.SetActive(sprite != null);
                if (sprite == null)
                {
                    StopUpgradeEffect(visual);
                    continue;
                }

                // Commit publishes the building snapshot before its transaction. Keep the
                // displayed art for the rest of this frame until the transaction arrives.
                if (sameProgression && !debugLevel.HasValue && state.Level > previousLevel && CanPlayBuildingEffect(visual))
                {
                    StopUpgradeEffect(visual);
                    visual.PendingSprite = sprite;
                }
                else if (!sameProgression || debugLevel.HasValue || previousLevel != state.Level)
                {
                    StopUpgradeEffect(visual);
                    visual.PendingSprite = null;
                    ApplySprite(visual, sprite);
                }
                else if (visual.UpgradeEffect == null && visual.PendingSprite == null)
                    ApplySprite(visual, sprite);
            }
        }

        private void LateUpdate()
        {
            // Non-transactional state changes (including debug/load paths) still render.
            foreach (var visual in buildings ?? Array.Empty<BuildingVisual>())
            {
                if (visual.UpgradeEffect != null && tablet != null && tablet.ReducedMotion)
                    StopUpgradeEffect(visual);
                if (visual.PendingSprite == null) continue;
                ApplySprite(visual, visual.PendingSprite);
                visual.PendingSprite = null;
            }
        }

        internal RectTransform CoinSpendTarget(BuildingId building)
        {
            var images = Find(building)?.Images;
            return images != null && images.Length > 0 ? images[0]?.rectTransform : null;
        }

        private void HandleTransactionCommitted(ProgressionTransaction transaction)
        {
            if ((transaction.Kind != ProgressionTransactionKind.BuildingPurchased
                 && transaction.Kind != ProgressionTransactionKind.BuildingUpgraded)
                || !transaction.BuildingId.HasValue) return;
            var visual = Find(transaction.BuildingId.Value);
            if (visual == null || visual.PendingSprite == null) return;
            var target = visual.PendingSprite;
            visual.PendingSprite = null;
            if (!CanPlayBuildingEffect(visual) || ResortDebugLevelOverride.CurrentLevel.HasValue)
            {
                ApplySprite(visual, target);
                return;
            }
            visual.TargetSprite = target;
            visual.HideMarkerUntilReveal = transaction.Kind == ProgressionTransactionKind.BuildingPurchased;
            if (visual.HideMarkerUntilReveal && visual.PlotSprite != null)
                ApplySprite(visual, visual.PlotSprite);
            visual.UpgradeEffect = StartCoroutine(PlayUpgrade(visual));
            if (visual.HideMarkerUntilReveal)
                ConstructionVisibilityChanged?.Invoke();
        }

        private bool CanPlayBuildingEffect(BuildingVisual visual) =>
            isActiveAndEnabled && upgradeSmokeSprite != null && !(tablet != null && tablet.ReducedMotion)
            && visual.Images != null && visual.Images.Length > 0 && visual.Images[0] != null;

        private static void ApplySprite(BuildingVisual visual, Sprite sprite)
        {
            foreach (var image in visual.Images)
                if (image != null) image.sprite = sprite;
        }

        public bool IsPlotRevealPlaying => revealingPlot != null;

        public bool TryPlayPlotReveal(BuildingId building, Action onComplete)
        {
            var visual = Find(building);
            if (!isActiveAndEnabled || visual == null || !visual.PlotRevealPending) return false;
            if (resortCamera == null) resortCamera = FindAnyObjectByType<ResortTouchCameraController>();
            var image = visual.Images != null && visual.Images.Length > 0 ? visual.Images[0]?.rectTransform : null;
            if (visual.Root == null || image == null || upgradeSmokeSprite == null || (tablet != null && tablet.ReducedMotion)
                || resortCamera == null || !resortCamera.BeginAreaReveal(image.TransformPoint(image.rect.center), PlotZoomInTime))
            {
                visual.PlotRevealPending = false;
                Render(gameplay.Buildings);
                return false;
            }

            revealingPlot = visual;
            plotReveal = StartCoroutine(PlayPlotReveal(visual, image, onComplete));
            return true;
        }

        private IEnumerator PlayPlotReveal(BuildingVisual visual, RectTransform image, Action onComplete)
        {
            yield return new WaitForSecondsRealtime(PlotZoomInTime);
            ApplySprite(visual, visual.PlotSprite);
            SetPlotImagesVisible(visual, false);
            visual.Root.SetActive(true);

            var effect = LearningUi.Rect(image, "Plot Reveal Smoke");
            LearningUi.Fill(effect);
            plotSmoke = effect.gameObject.AddComponent<TouristEntranceSmoke>();
            plotSmoke.SetSprite(upgradeSmokeSprite);
            var bounds = image.rect;
            var size = Mathf.Min(bounds.width, bounds.height) / 31f;
            var center = bounds.center;
            plotSmoke.PlayAt(image.TransformPoint(center), size, 1.8f);
            plotSmoke.PlayAt(image.TransformPoint(center + new Vector2(-.2f * bounds.width, -.12f * bounds.height)),
                size, 1.4f);
            plotSmoke.PlayAt(image.TransformPoint(center + new Vector2(.2f * bounds.width, -.08f * bounds.height)),
                size, 1.6f);

            var elapsed = 0f;
            var revealed = false;
            while (elapsed < PlotSmokeTime)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                plotSmoke.Advance(Time.unscaledDeltaTime);
                if (!revealed && elapsed >= .34f)
                {
                    SetPlotImagesVisible(visual, true);
                    revealed = true;
                }
            }

            resortCamera.ReturnFromAreaReveal(PlotZoomOutTime);
            yield return new WaitForSecondsRealtime(PlotZoomOutTime);
            FinishPlotReveal();
            onComplete?.Invoke();
        }

        public void CancelPlotReveal()
        {
            if (plotReveal == null) return;
            StopCoroutine(plotReveal);
            FinishPlotReveal();
        }

        private void FinishPlotReveal()
        {
            var visual = revealingPlot;
            plotReveal = null;
            revealingPlot = null;
            if (resortCamera != null) resortCamera.EndAreaReveal();
            if (plotSmoke != null)
            {
                plotSmoke.gameObject.SetActive(false);
                Destroy(plotSmoke.gameObject);
                plotSmoke = null;
            }
            visual.PlotRevealPending = false;
            ApplySprite(visual, visual.PlotSprite);
            SetPlotImagesVisible(visual, true);
            visual.Root.SetActive(true);
        }

        private static void SetPlotImagesVisible(BuildingVisual visual, bool visible)
        {
            foreach (var image in visual.Images)
                if (image != null) image.enabled = visible;
        }

        private IEnumerator PlayUpgrade(BuildingVisual visual)
        {
            var image = visual.Images[0].rectTransform;
            if (visual.Smoke == null)
                BuildUpgradeEffect(visual, image);
            visual.RestScale = image.localScale;
            visual.Progress.gameObject.SetActive(true);
            visual.ProgressShadow.gameObject.SetActive(true);
            visual.ProgressFill.sizeDelta = new Vector2(0f, visual.ProgressFill.sizeDelta.y);
            visual.Hammer.gameObject.SetActive(upgradeHammerSprite != null);
            visual.ImpactSpark.gameObject.SetActive(false);
            visual.CompletionGlow.gameObject.SetActive(false);
            visual.CompletionSpark.gameObject.SetActive(false);

            var rect = image.rect;
            var size = Mathf.Min(rect.width, rect.height) / 42f;
            var origin = image.TransformPoint(rect.center);
            visual.Smoke.PlayAt(origin, size, 1.4f);
            visual.Smoke.PlayAt(image.TransformPoint(rect.center + Vector2.down * rect.height * .28f),
                size * 1.15f, 1.8f);
            visual.Progress.SetAsLastSibling();
            var revealed = false;
            var elapsed = 0f;
            var nextSmoke = SmokeInterval;
            var nextHammerHit = .3f;
            var lastHammerHit = float.NegativeInfinity;

            while (elapsed < EffectTime)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                visual.Smoke.Advance(Time.unscaledDeltaTime);
                visual.ProgressFill.sizeDelta = new Vector2(
                    (visual.Progress.rect.width - 8f) * Mathf.Clamp01(elapsed / RevealTime),
                    visual.ProgressFill.sizeDelta.y);
                if (elapsed < RevealTime && visual.Hammer.gameObject.activeSelf)
                {
                    var swing = Mathf.Repeat(elapsed - .1f, HammerInterval) / HammerInterval;
                    var angle = swing < .53f
                        ? Mathf.Lerp(18f, -28f, Mathf.SmoothStep(0f, 1f, swing / .53f))
                        : Mathf.Lerp(-28f, 18f, Mathf.SmoothStep(0f, 1f, (swing - .53f) / .47f));
                    visual.Hammer.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
                    visual.Hammer.transform.SetAsLastSibling();
                    if (elapsed >= nextHammerHit)
                    {
                        lastHammerHit = elapsed;
                        nextHammerHit += HammerInterval;
                        visual.ImpactSpark.gameObject.SetActive(upgradeSparkSprite != null);
                    }
                    if (visual.ImpactSpark.gameObject.activeSelf)
                    {
                        var impact = Mathf.Clamp01((elapsed - lastHammerHit) / .22f);
                        visual.ImpactSpark.color = new Color(1f, 1f, 1f, Mathf.Sin(impact * Mathf.PI));
                        visual.ImpactSpark.rectTransform.localScale = Vector3.one * Mathf.Lerp(.55f, 1.3f, impact);
                        visual.ImpactSpark.transform.SetAsLastSibling();
                        if (impact >= 1f) visual.ImpactSpark.gameObject.SetActive(false);
                    }
                }
                if (elapsed < RevealTime && elapsed >= nextSmoke)
                {
                    var side = Mathf.RoundToInt(nextSmoke / SmokeInterval) % 2 == 0 ? -1f : 1f;
                    var smokeOrigin = image.TransformPoint(rect.center + new Vector2(side * rect.width * .2f,
                        rect.height * (side > 0f ? .08f : -.06f)));
                    visual.Smoke.PlayAt(smokeOrigin, size * 1.1f, 2f);
                    if (side < 0f)
                        visual.Smoke.PlayAt(image.TransformPoint(rect.center + Vector2.down * rect.height * .28f),
                            size * 1.15f, 2f);
                    visual.Progress.SetAsLastSibling();
                    nextSmoke += SmokeInterval;
                }
                // Switch all silhouettes together after the smoke has built up.
                if (elapsed >= ArtworkRevealTime)
                    RevealBuildingArtwork(visual);
                if (elapsed < RevealTime) continue;

                if (!revealed)
                {
                    visual.Hammer.gameObject.SetActive(false);
                    visual.ImpactSpark.gameObject.SetActive(false);
                    visual.CompletionGlow.gameObject.SetActive(true);
                    visual.CompletionSpark.gameObject.SetActive(upgradeSparkSprite != null);
                    revealed = true;
                }
                var revealProgress = Mathf.Clamp01((elapsed - RevealTime) / (EffectTime - RevealTime));
                image.localScale = visual.RestScale * (1f + .045f * Mathf.Sin(revealProgress * Mathf.PI));
                visual.CompletionGlow.color = new Color(1f, .82f, .36f,
                    .4f * Mathf.Sin(revealProgress * Mathf.PI));
                visual.CompletionGlow.rectTransform.localScale = Vector3.one * Mathf.Lerp(.65f, 1.3f, revealProgress);
                visual.CompletionGlow.transform.SetAsLastSibling();
                if (visual.CompletionSpark.gameObject.activeSelf)
                {
                    visual.CompletionSpark.color = new Color(1f, 1f, 1f,
                        .9f * Mathf.Sin(revealProgress * Mathf.PI));
                    visual.CompletionSpark.rectTransform.localScale = Vector3.one * Mathf.Lerp(.65f, 1.5f, revealProgress);
                    visual.CompletionSpark.transform.SetAsLastSibling();
                }
                if (elapsed >= RevealTime + .12f)
                {
                    visual.Progress.gameObject.SetActive(false);
                    visual.ProgressShadow.gameObject.SetActive(false);
                }
            }

            ClearUpgradeEffect(visual);
        }

        private void BuildUpgradeEffect(BuildingVisual visual, RectTransform image)
        {
            var effect = LearningUi.Rect(image, "Building Upgrade Effect");
            LearningUi.Fill(effect);
            visual.Smoke = effect.gameObject.AddComponent<TouristEntranceSmoke>();
            visual.Smoke.SetSprite(upgradeSmokeSprite);

            var barWidth = image.rect.width * .58f;
            var barHeight = Mathf.Max(20f, image.rect.height * .075f);
            var shadow = LearningUi.Rect(effect, "Upgrade Progress Shadow");
            LearningUi.Place(shadow, new Vector2(.5f, .9f), Vector2.one * .5f,
                0f, -3f, barWidth, barHeight);
            var shadowImage = shadow.gameObject.AddComponent<Image>();
            shadowImage.sprite = upgradeProgressTrackSprite;
            shadowImage.color = new Color32(79, 45, 25, 90);
            shadowImage.raycastTarget = false;
            visual.ProgressShadow = shadow;

            var track = LearningUi.Rect(effect, "Upgrade Progress");
            LearningUi.Place(track, new Vector2(.5f, .9f), Vector2.one * .5f,
                0f, 0f, barWidth, barHeight);
            var trackImage = track.gameObject.AddComponent<Image>();
            trackImage.sprite = upgradeProgressTrackSprite;
            trackImage.raycastTarget = false;
            visual.Progress = track;
            visual.ProgressFill = LearningUi.Rect(track, "Upgrade Progress Fill");
            LearningUi.Place(visual.ProgressFill, new Vector2(0f, .5f), new Vector2(0f, .5f),
                4f, 0f, 0f, barHeight - 8f);
            var fillImage = visual.ProgressFill.gameObject.AddComponent<Image>();
            fillImage.sprite = upgradeProgressFillSprite;
            fillImage.raycastTarget = false;

            visual.Hammer = EffectImage(effect, "Upgrade Hammer", upgradeHammerSprite,
                new Vector2(.31f, .57f), new Vector2(.27f, .18f),
                image.rect.width * .28f, image.rect.width * .19f);
            visual.ImpactSpark = EffectImage(effect, "Upgrade Hammer Spark", upgradeSparkSprite,
                new Vector2(.48f, .58f), Vector2.one * .5f,
                image.rect.width * .12f, image.rect.width * .12f);
            visual.CompletionGlow = EffectImage(effect, "Upgrade Completion Glow", GlowSprite(),
                Vector2.one * .5f, Vector2.one * .5f,
                image.rect.width * .95f, image.rect.height * .95f);
            visual.CompletionSpark = EffectImage(effect, "Upgrade Completion Spark", upgradeSparkSprite,
                new Vector2(.69f, .67f), Vector2.one * .5f,
                image.rect.width * .18f, image.rect.width * .18f);
        }

        private static Image EffectImage(RectTransform parent, string name, Sprite sprite,
            Vector2 anchor, Vector2 pivot, float width, float height)
        {
            var rect = LearningUi.Rect(parent, name);
            LearningUi.Place(rect, anchor, pivot, 0f, 0f, width, height);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            rect.gameObject.SetActive(false);
            return image;
        }

        private static Sprite GlowSprite()
        {
            if (glowSprite != null) return glowSprite;
            const int diameter = 64;
            var texture = new Texture2D(diameter, diameter, TextureFormat.RGBA32, false)
                { name = "Upgrade Soft Glow", hideFlags = HideFlags.DontSave, filterMode = FilterMode.Bilinear };
            var pixels = new Color32[diameter * diameter];
            for (var y = 0; y < diameter; y++)
            for (var x = 0; x < diameter; x++)
            {
                var radius = new Vector2((x + .5f) / diameter * 2f - 1f,
                    (y + .5f) / diameter * 2f - 1f).magnitude;
                var alpha = Mathf.Pow(Mathf.Clamp01(1f - radius), 1.4f);
                pixels[y * diameter + x] = new Color32(255, 242, 170, (byte)(alpha * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            glowSprite = Sprite.Create(texture, new Rect(0f, 0f, diameter, diameter), Vector2.one * .5f, diameter);
            glowSprite.name = "Upgrade Soft Glow";
            glowSprite.hideFlags = HideFlags.DontSave;
            return glowSprite;
        }

        private void StopUpgradeEffect(BuildingVisual visual)
        {
            if (visual.UpgradeEffect != null)
            {
                StopCoroutine(visual.UpgradeEffect);
                ClearUpgradeEffect(visual);
            }
            if (visual.PendingSprite != null)
            {
                ApplySprite(visual, visual.PendingSprite);
                visual.PendingSprite = null;
            }
        }

        private void ClearUpgradeEffect(BuildingVisual visual)
        {
            visual.UpgradeEffect = null;
            visual.Images[0].rectTransform.localScale = visual.RestScale;
            visual.Progress.gameObject.SetActive(false);
            visual.ProgressShadow.gameObject.SetActive(false);
            visual.Hammer.gameObject.SetActive(false);
            visual.ImpactSpark.gameObject.SetActive(false);
            visual.CompletionGlow.gameObject.SetActive(false);
            visual.CompletionSpark.gameObject.SetActive(false);
            visual.Smoke.Clear();
            RevealBuildingArtwork(visual);
        }

        private void RevealBuildingArtwork(BuildingVisual visual)
        {
            if (visual.TargetSprite == null) return;
            ApplySprite(visual, visual.TargetSprite);
            visual.TargetSprite = null;
            if (!visual.HideMarkerUntilReveal) return;
            visual.HideMarkerUntilReveal = false;
            ConstructionVisibilityChanged?.Invoke();
        }

        private BuildingVisual Find(BuildingId building)
        {
            foreach (var visual in buildings ?? Array.Empty<BuildingVisual>())
                if (visual.Building == building) return visual;
            return null;
        }
    }
}
