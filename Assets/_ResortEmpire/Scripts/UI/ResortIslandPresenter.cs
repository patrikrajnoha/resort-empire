using System;
using System.Collections;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>
    /// Island art for building state, including unpurchased construction plots.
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
            [NonSerialized] public RectTransform ProgressShadow;
            [NonSerialized] public RectTransform ProgressFill;
            [NonSerialized] public Image Hammer;
            [NonSerialized] public Image ImpactSpark;
            [NonSerialized] public Image CompletionGlow;
            [NonSerialized] public Image CompletionSpark;
            [NonSerialized] public Vector3 RestScale;
            [NonSerialized] public RectTransform LockedDecorations;
            [NonSerialized] public TextMeshProUGUI UnlockNumber;
        }

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private BuildingVisual[] buildings;
        [SerializeField] private Sprite upgradeSmokeSprite;
        [SerializeField] private Sprite upgradeProgressTrackSprite;
        [SerializeField] private Sprite upgradeProgressFillSprite;
        [SerializeField] private Sprite upgradeHammerSprite;
        [SerializeField] private Sprite upgradeSparkSprite;
        [SerializeField] private ResponsiveEdgePanel tablet;
        [SerializeField] private Sprite lockedPlotRoundSprite;
        [SerializeField] private TMP_FontAsset lockedPlotFont;

        private string renderedProfile;
        private static Sprite glowSprite;
        private static Sprite thoughtCloudSprite;
        private const float RevealTime = 1.75f;
        private const float EffectTime = 2.2f;
        private const float SmokeInterval = .27f;
        private const float HammerInterval = .38f;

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
                var sprite = state.IsOwned ? SpriteFor(state.BuildingId, debugLevel ?? state.Level) : visual.PlotSprite;
                if (visual.Root != null) visual.Root.SetActive(sprite != null);
                UpdateLockedPlot(visual, !state.IsOwned && !state.IsEligible, state.UnlockWave);
                if (sprite == null) continue;

                if (sameProfile && !debugLevel.HasValue && previousLevel > 0 && state.Level > previousLevel
                    && isActiveAndEnabled && upgradeSmokeSprite != null && !(tablet != null && tablet.ReducedMotion)
                    && visual.Images.Length > 0 && visual.Images[0] != null)
                {
                    StopUpgradeEffect(visual);
                    ApplySprite(visual, sprite);
                    visual.UpgradeEffect = StartCoroutine(PlayUpgrade(visual));
                }
                else if (visual.UpgradeEffect == null || !sameProfile || debugLevel.HasValue || previousLevel != state.Level)
                {
                    StopUpgradeEffect(visual);
                    ApplySprite(visual, sprite);
                }
            }
        }

        private void UpdateLockedPlot(BuildingVisual visual, bool locked, int unlockWave)
        {
            if (visual.PlotSprite == null || visual.Images == null || visual.Images.Length == 0 || visual.Images[0] == null) return;
            if (visual.LockedDecorations == null && locked)
            {
                var parent = visual.Images[0].rectTransform;
                var root = LearningUi.Rect(parent, "Locked Plot Decorations");
                LearningUi.Fill(root);
                var group = root.gameObject.AddComponent<CanvasGroup>();
                group.interactable = false;
                group.blocksRaycasts = false;
                visual.LockedDecorations = root;

                var size = parent.rect.width / 260f;
                var center = Vector2.one * .5f;
                var thought = LearningUi.Rect(root, "Locked Plot Thought Cloud");
                LearningUi.Place(thought, new Vector2(.5f, .87f), center, 0, 0, 80 * size, 74 * size);
                var cloud = GetThoughtCloudSprite();
                Decoration(thought, "Cloud Shadow", cloud, new Color32(36, 57, 55, 55), center,
                    0, -3 * size, 80 * size, 74 * size);
                var face = Decoration(thought, "White Thought Cloud", cloud, Color.white, center,
                    0, 0, 80 * size, 74 * size);

                var amber = new Color32(177, 97, 34, 255);
                var gold = new Color32(255, 192, 65, 255);
                var lightGold = new Color32(255, 225, 133, 255);
                var steel = new Color32(102, 125, 146, 255);
                var silver = new Color32(221, 235, 243, 255);
                var lockIcon = LearningUi.Rect(face, "Closed Lock");
                LearningUi.Place(lockIcon, center, center, 0, 9 * size, 47 * size, 47 * size);
                lockIcon.localScale = Vector3.one * .9f;
                Decoration(lockIcon, "Shackle Outline", lockedPlotRoundSprite, steel, center,
                    0, 8 * size, 28 * size, 25 * size);
                Decoration(lockIcon, "Shackle", lockedPlotRoundSprite, silver, center,
                    0, 9 * size, 23 * size, 21 * size);
                Decoration(lockIcon, "Shackle Opening", lockedPlotRoundSprite, Color.white, center,
                    0, 7 * size, 15 * size, 17 * size);
                Decoration(lockIcon, "Lock Body Shadow", lockedPlotRoundSprite, amber, center,
                    0, -9 * size, 44 * size, 31 * size);
                var body = Decoration(lockIcon, "Lock Body", lockedPlotRoundSprite, gold, center,
                    0, -7 * size, 42 * size, 28 * size);
                Decoration(body, "Lock Shine", lockedPlotRoundSprite, lightGold, center,
                    0, 10 * size, 29 * size, 3 * size);
                visual.UnlockNumber = PlotText(body, "Unlock Number", 25 * size, -1 * size);
            }
            if (locked && visual.UnlockNumber != null) visual.UnlockNumber.SetText("{0}", unlockWave);
            if (visual.LockedDecorations != null) visual.LockedDecorations.gameObject.SetActive(locked);
        }

        private static RectTransform Decoration(Transform parent, string name, Sprite sprite, Color color,
            Vector2 anchor, float x, float y, float width, float height)
        {
            var rect = LearningUi.Rect(parent, name);
            LearningUi.Place(rect, anchor, Vector2.one * .5f, x, y, width, height);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        private static Sprite GetThoughtCloudSprite()
        {
            if (thoughtCloudSprite != null) return thoughtCloudSprite;
            const int width = 160;
            const int height = 148;
            // Overlapping ellipses make the cloud silhouette. The last two shapes are the thought dots.
            var lobes = new[]
            {
                new Vector4(39, 43, 35, 23), new Vector4(20, 44, 18, 19),
                new Vector4(37, 51, 22, 21), new Vector4(57, 47, 21, 21),
                new Vector4(44, 13, 4.7f, 4.7f), new Vector4(37, 4.2f, 3.15f, 3.15f)
            };
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var coverage = 0f;
                foreach (var lobe in lobes)
                {
                    var dx = ((x + .5f) * .5f - lobe.x) / lobe.z;
                    var dy = ((y + .5f) * .5f - lobe.y) / lobe.w;
                    var distance = (1f - Mathf.Sqrt(dx * dx + dy * dy)) * Mathf.Min(lobe.z, lobe.w);
                    coverage = Mathf.Max(coverage, Mathf.Clamp01(.5f + 2f * distance));
                }
                pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "Locked Plot Thought Cloud", hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            thoughtCloudSprite = Sprite.Create(texture, new Rect(0, 0, width, height), Vector2.one * .5f,
                100f, 0, SpriteMeshType.FullRect);
            thoughtCloudSprite.name = texture.name;
            thoughtCloudSprite.hideFlags = HideFlags.DontSave;
            return thoughtCloudSprite;
        }

        private TextMeshProUGUI PlotText(RectTransform parent, string name, float size, float y)
        {
            var rect = LearningUi.Rect(parent, name);
            LearningUi.Place(rect, Vector2.one * .5f, Vector2.one * .5f, 0, y, parent.rect.width * .84f, size * 1.25f);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (lockedPlotFont != null) text.font = lockedPlotFont;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.fontSize = size;
            text.color = LearningUi.Ink;
            text.raycastTarget = false;
            return text;
        }

        private static void ApplySprite(BuildingVisual visual, Sprite sprite)
        {
            foreach (var image in visual.Images)
                if (image != null) image.sprite = sprite;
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
                if (elapsed < RevealTime) continue;

                if (!revealed)
                {
                    visual.Smoke.Clear();
                    visual.Hammer.gameObject.SetActive(false);
                    visual.ImpactSpark.gameObject.SetActive(false);
                    visual.CompletionGlow.gameObject.SetActive(true);
                    visual.CompletionSpark.gameObject.SetActive(upgradeSparkSprite != null);
                    revealed = true;
                }
                var revealProgress = Mathf.Clamp01((elapsed - RevealTime) / (EffectTime - RevealTime));
                image.localScale = visual.RestScale * (1f + .12f * Mathf.Sin(revealProgress * Mathf.PI));
                visual.CompletionGlow.color = new Color(1f, .82f, .36f,
                    .82f * Mathf.Sin(revealProgress * Mathf.PI));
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
            if (visual.UpgradeEffect == null) return;
            StopCoroutine(visual.UpgradeEffect);
            ClearUpgradeEffect(visual);
        }

        private static void ClearUpgradeEffect(BuildingVisual visual)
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
        }

        private BuildingVisual Find(BuildingId building)
        {
            foreach (var visual in buildings ?? Array.Empty<BuildingVisual>())
                if (visual.Building == building) return visual;
            return null;
        }
    }
}
