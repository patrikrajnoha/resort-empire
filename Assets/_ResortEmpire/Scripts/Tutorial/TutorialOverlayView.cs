using System;
using ResortEmpire.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ResortEmpire.UI.LearningUi;

namespace ResortEmpire.UI
{
    public sealed class TutorialOverlayView : MonoBehaviour
    {
        private const float Width = 232f;
        private const float Height = 60f;
        private const float Gap = 8f;
        private const float HandSize = 118f;
        internal const float StartWaveHandHeight = 144f;
        // The Start Wave bitmap has transparent space below the centre of its visible bevel.
        internal const float StartWaveArtworkBottom = .214f;
        private const float HandAnimationPeriod = 1.5f;
        private const float AdviceWidth = 384f;
        private const float AdviceHeight = 108f;
        private const float WelcomeEntrance = .60f;
        private const float SummerDialogueEntrance = .28f;

        private LearningUi ui;
        private RectTransform cue;
        private Image rio;
        private Image hand;
        private TextMeshProUGUI label;
        private RectTransform handle;
        private bool pointingToStart;
        private bool showingTap;
        private bool showingDoubleTap;
        internal bool ShowsBuildingDoubleTap => showingDoubleTap && hand != null
            && hand.gameObject.activeInHierarchy && hand.name == "Tutorial Building Hand";
        private bool tapFromBelow;
        private Vector2 tapPoint;
        private bool reducedMotion;
        private float handStartedAt;
        private RectTransform advice;
        private RectTransform adviceTarget;
        private TextMeshProUGUI adviceLabel;
        private Image advicePortrait;
        private CanvasGroup adviceOpacity;
        private Button introductionNext;
        private Action onIntroductionNext;
        private TMPro.TextMeshProUGUI introductionNextLabel;
        private float introductionAnimationAt;
        private float introductionAnimationDuration;
        private bool fullWelcomeEntrance;
        private Vector3 startWaveLayoutScale = Vector3.one;
        internal static readonly (BuildingId Id, float Roof)[] IntroductionBuildings =
            { (BuildingId.Reception, .91f), (BuildingId.Restaurant, .84f), (BuildingId.BeachBar, .89f) };
        private readonly Image[] introductionArrows = new Image[IntroductionBuildings.Length];
        private BuildingSelectionController introductionArrowSource;
        private int introductionArrowIndex = -1;
        private bool introductionArrowReducedMotion;
        private float introductionArrowTime;
        private Image introductionDim;
        private float introductionDimTarget;
        private enum AdvicePlacement { Tablet, LiveTabletIntroduction, TabletClose, Hud, Introduction, Upgrade, AreaUnlock, SummerWorker, SummerUpgrade }
        private AdvicePlacement advicePlacement;

        internal bool ShowsAutomaticAdvice => advice != null && advice.gameObject.activeInHierarchy
            && advicePlacement is not (AdvicePlacement.Hud or AdvicePlacement.Introduction);

        internal bool SummerAdviceEntranceFinished => Time.unscaledTime >= introductionAnimationAt + introductionAnimationDuration;

        internal bool ShowTabletCue(RectTransform target)
        {
            if (target == null || !target.gameObject.activeInHierarchy) return false;
            if (cue == null) Build();
            handle = target;
            pointingToStart = showingTap = false;
            hand.gameObject.SetActive(false);
            label.text = "Tap LIVE";
            LayoutTabletCue();
            cue.gameObject.SetActive(true);
            return true;
        }

        internal bool ShowStartWaveCue(RectTransform target, bool reduceMotion, Vector3 restingScale)
        {
            if (target == null || !target.gameObject.activeInHierarchy) return false;
            if (cue == null) Build();
            handle = target;
            pointingToStart = true;
            startWaveLayoutScale = restingScale;
            showingTap = false;
            reducedMotion = reduceMotion;
            cue.gameObject.SetActive(false);
            hand.name = "Start Wave Hand";
            hand.sprite = ui.SwipeHand;
            hand.rectTransform.localRotation = Quaternion.identity;
            handStartedAt = Time.unscaledTime;
            LayoutStartWaveHand();
            hand.gameObject.SetActive(true);
            return true;
        }

        internal bool ShowUpgradeButtonCue(RectTransform target, bool reduceMotion)
        {
            if (target == null) return false;
            var rect = target.rect;
            return ShowTapCue(target, reduceMotion, new Vector2(rect.center.x, rect.yMax), "Tutorial Upgrade Hand");
        }

        internal bool ShowTapCue(RectTransform target, bool reduceMotion, Vector2? localPoint = null,
            string cueName = "Tutorial Building Hand", bool doubleTap = false, bool fromBelow = false)
        {
            if (target == null || !target.gameObject.activeInHierarchy) return false;
            if (cue == null) Build();
            var point = localPoint ?? target.rect.center;
            if (handle == target && showingTap && hand.gameObject.activeSelf && hand.name == cueName && tapPoint == point
                && reducedMotion == reduceMotion && showingDoubleTap == doubleTap && tapFromBelow == fromBelow) return true;
            handle = target;
            pointingToStart = false;
            showingTap = true;
            showingDoubleTap = doubleTap;
            tapFromBelow = fromBelow;
            tapPoint = point;
            reducedMotion = reduceMotion;
            cue.gameObject.SetActive(false);
            hand.name = cueName;
            hand.sprite = ui.SwipeHand;
            hand.rectTransform.localRotation = Quaternion.Euler(0f, 0f, fromBelow ? 0f : 180f);
            hand.color = Color.white;
            handStartedAt = Time.unscaledTime;
            LayoutTapHand();
            hand.gameObject.SetActive(true);
            return true;
        }

        internal void Hide()
        {
            handle = null;
            if (cue != null && cue.gameObject.activeSelf) cue.gameObject.SetActive(false);
            if (hand != null && hand.gameObject.activeSelf) hand.gameObject.SetActive(false);
        }

        internal bool ShowQueueAdvice(RectTransform target, string message) => ShowAdvice(target, message, AdvicePlacement.Tablet);

        internal bool ShowLiveTabletIntroduction(RectTransform target) => ShowAdvice(target,
            "Tap LIVE to see how well your resort is serving guests.", AdvicePlacement.LiveTabletIntroduction);

        internal void HideLiveTabletIntroduction()
        {
            if (advicePlacement == AdvicePlacement.LiveTabletIntroduction) HideAdvice();
        }

        internal bool ShowTabletCloseAdvice(RectTransform target) => ShowAdvice(target,
            "Tap NEXT again to hide the tablet.", AdvicePlacement.TabletClose);

        internal void HideTabletCloseAdvice()
        {
            if (advicePlacement == AdvicePlacement.TabletClose) HideAdvice();
        }

        internal bool ShowHudAdvice(RectTransform target, string message) => ShowAdvice(target, message, AdvicePlacement.Hud);

        internal bool ShowUpgradeAdvice(RectTransform target, string message) => ShowAdvice(target, message, AdvicePlacement.Upgrade);

        internal bool ShowAreaUnlockAdvice(RectTransform target, string message) => ShowAdvice(target, message, AdvicePlacement.AreaUnlock);

        internal void SetIntroductionArrow(BuildingSelectionController source, int index, bool reduceMotion)
        {
            if (introductionArrowSource == source && introductionArrowIndex == index
                && introductionArrowReducedMotion == reduceMotion) return;
            introductionArrowSource = source;
            introductionArrowIndex = index;
            introductionArrowReducedMotion = reduceMotion;
            introductionArrowTime = Time.unscaledTime;
            foreach (var arrow in introductionArrows)
                if (arrow != null) arrow.gameObject.SetActive(false);
            if (source != null && index >= 0) LayoutIntroductionArrow();
        }

        private void LayoutIntroductionArrow()
        {
            ui ??= GetComponent<LearningUi>();
            var area = ui.SafeArea;
            var index = introductionArrowIndex;
            var (id, roofHeight) = IntroductionBuildings[index];
            var visual = introductionArrowSource.IntroductionBuildingVisual(id);
            var sprite = ui.IntroductionArrow(index);
            var arrow = introductionArrows[index];
            if (visual == null || sprite == null)
            {
                if (arrow != null) arrow.gameObject.SetActive(false);
                return;
            }

            var frame = visual.rectTransform.rect;
            var height = visual.preserveAspect
                ? Mathf.Min(frame.height, frame.width * visual.sprite.rect.height / visual.sprite.rect.width)
                : frame.height;
            var roof = InSafeArea(visual.rectTransform, new Vector2(frame.center.x, frame.center.y + height * (roofHeight - .5f)));
            if (!area.rect.Contains(roof))
            {
                if (arrow != null) arrow.gameObject.SetActive(false);
                return;
            }

            if (arrow == null)
            {
                arrow = introductionArrows[index] = ui.Icon(area, "Summer Arrow " + id);
                arrow.sprite = sprite;
                arrow.rectTransform.SetAsFirstSibling();
            }
            var cycle = (Time.unscaledTime - introductionArrowTime) * 2f * Mathf.PI / 1.3f;
            var pulse = introductionArrowReducedMotion ? 0f : .5f - .5f * Mathf.Cos(cycle);
            var arrowHeight = 66f + 8f * pulse;
            var arrowWidth = arrowHeight * sprite.rect.width / sprite.rect.height;
            PlaceInSafeArea(arrow.rectTransform, area, roof + Vector2.up * (12f + 9f * pulse + arrowHeight * .5f),
                arrowWidth, arrowHeight);
            arrow.gameObject.SetActive(true);
        }

        internal void SetIntroductionNextAvailable(bool available)
        {
            if (introductionNext != null) introductionNext.interactable = available;
        }

        internal void SetIntroductionNextVisible(bool visible)
        {
            if (introductionNext != null)
                introductionNext.gameObject.SetActive(visible && onIntroductionNext != null);
        }

        private float StartWavePush
        {
            get
            {
                if (reducedMotion || !pointingToStart || handle == null) return 0f;
                var t = Mathf.Repeat(Time.unscaledTime - handStartedAt, HandAnimationPeriod) / HandAnimationPeriod;
                var approach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, .38f, t));
                var release = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(.53f, .80f, t));
                return approach * release;
            }
        }

        internal float StartWavePress => Mathf.InverseLerp(.8f, 1f, StartWavePush);

        internal void SetIntroductionDim(bool show, bool reduceMotion)
        {
            introductionDimTarget = show ? .26f : 0f;
            if (introductionDim == null)
            {
                if (!show) return;
                ui = GetComponent<LearningUi>();
                var background = Rect(ui.SafeArea.parent, "Summer Island Dim");
                background.SetAsFirstSibling();
                Fill(background);
                introductionDim = background.gameObject.AddComponent<Image>();
                introductionDim.raycastTarget = false;
                introductionDim.color = new Color(.025f, .10f, .12f, 0f);
            }
            if (show) introductionDim.gameObject.SetActive(true);
            if (reduceMotion) ApplyIntroductionDim(introductionDimTarget);
        }

        private void ApplyIntroductionDim(float alpha)
        {
            var color = introductionDim.color;
            color.a = alpha;
            introductionDim.color = color;
            if (alpha == 0f && introductionDimTarget == 0f) introductionDim.gameObject.SetActive(false);
        }

        internal bool ShowSummerLesson(RectTransform target, string message, Action next, bool reduceMotion,
            bool upgrade = false, string nextLabel = "Continue") =>
            ShowAdvice(target, message, upgrade ? AdvicePlacement.SummerUpgrade : AdvicePlacement.SummerWorker,
                SummerPose.Guidance, next, reduceMotion, nextLabel);

        internal bool ShowIntroduction(RectTransform target, SummerPose pose, string message, Action next, bool reduceMotion, Vector3 restingScale)
        {
            startWaveLayoutScale = restingScale;
            return ShowAdvice(target, message, AdvicePlacement.Introduction, pose, next, reduceMotion);
        }

        private static bool CanAnchorAdvice(RectTransform target, AdvicePlacement placement) =>
            target != null && (target.gameObject.activeInHierarchy ||
                (IsSummerAdvice(placement) && target.parent != null && target.parent.gameObject.activeInHierarchy));

        private bool ShowAdvice(RectTransform target, string message, AdvicePlacement placement,
            SummerPose pose = SummerPose.Welcome, Action next = null, bool reduceMotion = false, string nextLabel = "Next")
        {
            if (!CanAnchorAdvice(target, placement)) return false;
            if (advice == null) BuildAdvice();
            if (adviceTarget == target && advicePlacement == placement && adviceLabel.text == message
                && advice.gameObject.activeSelf) return true;
            adviceOpacity.alpha = 1f;
            advicePlacement = placement;
            advice.name = placement switch
            {
                AdvicePlacement.Introduction => "Captain Summer Introduction",
                AdvicePlacement.Hud => "Rio HUD Advice",
                AdvicePlacement.LiveTabletIntroduction => "Rio Tablet Introduction",
                AdvicePlacement.TabletClose => "Rio Close Tablet Advice",
                AdvicePlacement.Upgrade => "Rio Upgrade Advice",
                AdvicePlacement.AreaUnlock => "Rio Plot Advice",
                AdvicePlacement.SummerWorker => "Summer Worker Advice",
                AdvicePlacement.SummerUpgrade => "Summer Upgrade Advice",
                _ => "Rio Queue Advice"
            };
            adviceTarget = target;
            var introduction = IsSummerAdvice(placement);
            if (introduction)
            {
                fullWelcomeEntrance = placement == AdvicePlacement.Introduction && pose == SummerPose.Welcome;
                introductionAnimationAt = reduceMotion ? float.NegativeInfinity : Time.unscaledTime;
                introductionAnimationDuration = fullWelcomeEntrance ? WelcomeEntrance : SummerDialogueEntrance;
                ui.SetSummer(advicePortrait, pose);
            }
            else ui.SetRio(advicePortrait);
            onIntroductionNext = next;
            introductionNext.gameObject.SetActive(next != null);
            introductionNextLabel.text = nextLabel;
            adviceOpacity.interactable = next != null;
            adviceOpacity.blocksRaycasts = next != null;
            advicePortrait.name = introduction ? "Summer" : "Rio";
            var portraitSize = introduction ? 144f : 78f;
            Place(advicePortrait.rectTransform, new Vector2(0, .5f), new Vector2(0, .5f), 8f, 0f, portraitSize, portraitSize);
            Fill(adviceLabel.rectTransform, portraitSize + 12f, 10f, next != null ? 182f : 18f, 10f);
            adviceLabel.text = message;
            LayoutAdvice();
            advice.gameObject.SetActive(true);
            return true;
        }

        private static bool IsSummerAdvice(AdvicePlacement placement) =>
            placement is AdvicePlacement.Introduction or AdvicePlacement.SummerWorker or AdvicePlacement.SummerUpgrade;

        internal void HideAdvice()
        {
            adviceTarget = null;
            onIntroductionNext = null;
            if (advice != null && advice.gameObject.activeSelf) advice.gameObject.SetActive(false);
        }

        private void BuildAdvice()
        {
            ui = GetComponent<LearningUi>();
            advice = Rect(ui.SafeArea, "Rio Advice");
            advice.gameObject.SetActive(false);
            adviceOpacity = advice.gameObject.AddComponent<CanvasGroup>();
            adviceOpacity.interactable = false;
            adviceOpacity.blocksRaycasts = false;
            var background = ui.PopupBackground;
            Fill(ui.Surface(advice, "Shadow", ShadowTint, background).rectTransform, 0, -4, 0, 4);
            Fill(ui.Surface(advice, "Background", background != null ? Color.white : Cream, background).rectTransform);
            advicePortrait = ui.Icon(advice, "Speaker");
            adviceLabel = ui.Label(advice, "Rio Instruction", "", 29f, Ink, true);
            adviceLabel.textWrappingMode = TextWrappingModes.Normal;
            adviceLabel.enableAutoSizing = true;
            adviceLabel.fontSizeMin = 22f;
            adviceLabel.fontSizeMax = 29f;
            introductionNext = ui.Action(advice, "Summer Next Button", "Next", () => onIntroductionNext?.Invoke(),
                primary: true, artwork: ui.PopupButton);
            Place((RectTransform)introductionNext.transform, new Vector2(1f, .5f), new Vector2(1f, .5f), -18f, 0f, 144f, 92f);
            introductionNextLabel = introductionNext.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
            introductionNextLabel.enableAutoSizing = true;
            introductionNextLabel.fontSizeMin = 22f;
            introductionNextLabel.fontSizeMax = 30f;
            introductionNext.gameObject.SetActive(false);
        }

        private void LayoutAdvice()
        {
            var area = ui.SafeArea;
            if (advicePlacement == AdvicePlacement.Introduction)
            {
                const float height = 162f;
                var introWidth = Mathf.Min(890f, area.rect.width - 2f * Gap);
                var buttonTop = InSafeArea(adviceTarget, new Vector2(adviceTarget.rect.center.x, adviceTarget.rect.yMax), startWaveLayoutScale);
                var bottomCenter = new Vector2(area.rect.center.x, buttonTop.y + 20f + height * .5f);
                PlaceInSafeArea(advice, area, bottomCenter, introWidth, height);
                var drop = fullWelcomeEntrance ? advice.anchoredPosition.y + height * .5f - area.rect.yMin + Gap : 34f;
                AnimateSummerAdvice(-drop);
                return;
            }
            if (advicePlacement is AdvicePlacement.SummerWorker or AdvicePlacement.SummerUpgrade)
            {
                const float height = 148f;
                var topCenter = new Vector2(area.rect.center.x, area.rect.yMax - height * .5f - Gap);
                PlaceInSafeArea(advice, area, topCenter, Mathf.Min(890f, area.rect.width - 2f * Gap), height);
                AnimateSummerAdvice(28f);
                return;
            }
            if (advicePlacement is AdvicePlacement.Hud or AdvicePlacement.LiveTabletIntroduction or AdvicePlacement.TabletClose)
            {
                var topCenter = new Vector2(area.rect.center.x, area.rect.yMax - AdviceHeight * .5f - 44f);
                var maxWidth = advicePlacement == AdvicePlacement.Hud ? 480f : 510f;
                PlaceInSafeArea(advice, area, topCenter, Mathf.Min(maxWidth, area.rect.width - 2f * Gap), AdviceHeight);
                return;
            }
            if (advicePlacement is AdvicePlacement.Upgrade or AdvicePlacement.AreaUnlock)
            {
                var edge = InSafeArea(adviceTarget, new Vector2(adviceTarget.rect.center.x, adviceTarget.rect.yMin));
                var below = edge - Vector2.up * (AdviceHeight * .5f + 18f);
                if (below.y - AdviceHeight * .5f < area.rect.yMin + Gap)
                {
                    var top = InSafeArea(adviceTarget, new Vector2(adviceTarget.rect.center.x, adviceTarget.rect.yMax));
                    below = top + Vector2.up * (AdviceHeight * .5f + 18f);
                }
                PlaceInSafeArea(advice, area, below, Mathf.Min(510f, area.rect.width - Gap * 2f), AdviceHeight);
                return;
            }
            var rect = adviceTarget.rect;
            var left = (Vector2)area.InverseTransformPoint(adviceTarget.TransformPoint(new Vector2(rect.xMin, rect.center.y)));
            var right = (Vector2)area.InverseTransformPoint(adviceTarget.TransformPoint(new Vector2(rect.xMax, rect.center.y)));
            var leftRoom = left.x - area.rect.xMin;
            var rightRoom = area.rect.xMax - right.x;
            var width = Mathf.Clamp(Mathf.Max(leftRoom, rightRoom) - Gap * 2f, 246f, AdviceWidth);
            var offset = Vector2.right * (width * .5f + Gap);
            var position = leftRoom >= rightRoom ? left - offset : right + offset;
            PlaceInSafeArea(advice, area, position, width, AdviceHeight);
        }

        private void AnimateSummerAdvice(float startingOffset)
        {
            var elapsed = Mathf.Clamp01((Time.unscaledTime - introductionAnimationAt) / introductionAnimationDuration);
            var remaining = 1f - elapsed;
            advice.anchoredPosition += Vector2.up * (startingOffset * remaining * remaining * remaining);
            adviceOpacity.alpha = Mathf.Clamp01(elapsed * (fullWelcomeEntrance ? 2f : 1.5f));
            adviceOpacity.blocksRaycasts = onIntroductionNext != null && elapsed >= .7f;
        }

        private void Build()
        {
            ui = GetComponent<LearningUi>();
            cue = Rect(ui.SafeArea, "Wave Needs Hint");
            cue.gameObject.SetActive(false);
            Fill(ui.Surface(cue, "Shadow", ShadowTint).rectTransform, 0, -3, 0, 3);
            Fill(ui.Surface(cue, "Background", Cream).rectTransform);
            rio = ui.Icon(cue, "Rio");
            ui.SetRio(rio);
            Place(rio.rectTransform, new Vector2(0, .5f), new Vector2(0, .5f), 8, 1, 52, 52);
            label = ui.Label(cue, "Hint", "", 27f, Ink, true);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            Fill(label.rectTransform, 67f, 0f, 12f, 0f);
            hand = ui.Icon(ui.SafeArea, "Tutorial Hand");
            hand.sprite = ui.SwipeHand;
            hand.gameObject.SetActive(false);
        }

        private void LateUpdate()
        {
            if (introductionArrowSource != null && introductionArrowIndex >= 0) LayoutIntroductionArrow();
            if (introductionDim != null && introductionDim.gameObject.activeSelf)
                ApplyIntroductionDim(Mathf.MoveTowards(introductionDim.color.a, introductionDimTarget, Time.unscaledDeltaTime));
            if (handle != null)
            {
                if (!handle.gameObject.activeInHierarchy) Hide();
                else if (pointingToStart) LayoutStartWaveHand();
                else if (showingTap) LayoutTapHand();
                else LayoutTabletCue();
            }
            if (adviceTarget != null)
            {
                if (CanAnchorAdvice(adviceTarget, advicePlacement)) LayoutAdvice();
                else HideAdvice();
            }
        }

        private void LayoutTabletCue()
        {
            var area = ui.SafeArea;
            var edge = InSafeArea(handle, new Vector2(handle.rect.center.x, handle.rect.yMin));
            PlaceInSafeArea(cue, area, edge - Vector2.up * (Height * .5f + Gap), Width, Height);
        }

        private void LayoutStartWaveHand()
        {
            var area = ui.SafeArea;
            var frame = handle.rect;
            var touch = InSafeArea(handle, new Vector2(frame.center.x,
                Mathf.Lerp(frame.yMin, frame.yMax, StartWaveArtworkBottom)), startWaveLayoutScale);
            var sprite = hand.sprite;
            if (sprite == null) return;
            // Use the opaque fingertip in the original swipe sprite, including its transparent padding.
            var tip = new Vector2(.474f, .923f);
            var contact = reducedMotion ? 4f : Mathf.Lerp(-24f, 9f, StartWavePush);
            var height = Mathf.Clamp((touch.y - 24f - area.rect.yMin - Gap) / tip.y, 1f, StartWaveHandHeight);
            var width = height * sprite.rect.width / sprite.rect.height;
            hand.color = Color.white;
            Place(hand.rectTransform, area.pivot, tip, touch.x, touch.y + contact, width, height);
        }

        private void LayoutTapHand()
        {
            var area = ui.SafeArea;
            var touch = InSafeArea(handle, tapPoint);
            const float tapInterval = .24f;
            var elapsed = Mathf.Repeat(Time.unscaledTime - handStartedAt, HandAnimationPeriod);
            var t = showingDoubleTap
                ? (elapsed < 2f * tapInterval ? Mathf.Repeat(elapsed, tapInterval) / tapInterval : 0f)
                : elapsed / HandAnimationPeriod;
            var lift = reducedMotion ? 0f : 18f * (1f + Mathf.Cos(t * 2f * Mathf.PI));
            var awayFromTarget = tapFromBelow ? Vector2.down : Vector2.up;
            PlaceInSafeArea(hand.rectTransform, area, touch + awayFromTarget * (HandSize * .34f + lift), HandSize, HandSize);
        }

        private Vector2 InSafeArea(RectTransform target, Vector2 point, Vector3? localScale = null)
        {
            var canvas = target.GetComponentInParent<Canvas>()?.rootCanvas;
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera != null ? canvas.worldCamera : Camera.main
                : null;
            var world = localScale.HasValue && target.parent != null
                ? target.parent.TransformPoint(target.localPosition + target.localRotation * Vector3.Scale(localScale.Value, point))
                : target.TransformPoint(point);
            var screenPoint = RectTransformUtility.WorldToScreenPoint(camera, world);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(ui.SafeArea, screenPoint, null, out var localPoint);
            return localPoint;
        }

        private static void PlaceInSafeArea(RectTransform target, RectTransform area, Vector2 position, float width, float height)
        {
            var bounds = area.rect;
            position.x = Mathf.Clamp(position.x, bounds.xMin + width * .5f + Gap, bounds.xMax - width * .5f - Gap);
            position.y = Mathf.Clamp(position.y, bounds.yMin + height * .5f + Gap, bounds.yMax - height * .5f - Gap);
            Place(target, area.pivot, Vector2.one * .5f, position.x, position.y, width, height);
        }
    }
}
