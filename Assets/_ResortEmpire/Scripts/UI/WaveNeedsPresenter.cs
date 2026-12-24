using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>
    /// S2 binding: one card per owned need, stacked in a stable 3 -> 4 -> 5 order. Each card shows
    /// its service, served/total, the waiting queue and the Worker or seat limit behind it. Status is
    /// spelled out, never colour-only. Numeric satisfaction is never shown during a wave. Tapping a
    /// card opens S3 for that service; S2 stays active underneath, so closing S3 returns here.
    /// </summary>
    public sealed class WaveNeedsPresenter : MonoBehaviour
    {
        [Serializable]
        private sealed class NeedCard
        {
            public NeedType Need;
            public RectTransform Root;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Service;
            public TextMeshProUGUI Status;
            public TextMeshProUGUI Count;
            public Image ProgressFill;
            [Tooltip("Waiting queue and the Worker or seat limit.")]
            [FormerlySerializedAs("Warning")]
            public TextMeshProUGUI Detail;
            public Image StatusIndicator;
            public Button Button;
            public UnityEngine.UI.Button SpeedUpButton;
            public TextMeshProUGUI SpeedUpLabel;
            public TextMeshProUGUI BoostTimer;
            [NonSerialized] public UnityAction SpeedUp;
            [NonSerialized] public UnityAction Open;
            [NonSerialized] public string BoostFailure;
            [NonSerialized] public Image Background;
            [NonSerialized] public Color BackgroundColor;
            [NonSerialized] public GameObject StatusRow;
            [NonSerialized] public GameObject ActionSlot;
            [NonSerialized] public Vector3 RestScale;
        }

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private ResortUiStateCoordinator navigation;
        [SerializeField] private ScrollRect needsScroll;
        [SerializeField] private TextMeshProUGUI heading;
        [SerializeField] private TextMeshProUGUI waveStatus;
        [SerializeField] private TextMeshProUGUI guests;
        [SerializeField] private Image guestProgressFill;
        [SerializeField] private RectTransform guestQuote;
        [SerializeField] private TextMeshProUGUI guestQuoteText;
        [SerializeField] private NeedCard[] cards;
        [SerializeField] private float refreshInterval = 0.1f;

        [Header("Progress colors")]
        [SerializeField] private Color completeColor = new Color32(17, 116, 89, 255);
        [SerializeField] private Color waitingColor = new Color32(151, 79, 16, 255);
        [SerializeField] private Color bottleneckColor = new Color32(165, 48, 56, 255);
        [SerializeField] private Color activeColor = new Color32(19, 101, 132, 255);
        [SerializeField] private Color forecastBarColor = new Color32(19, 101, 132, 255);
        [SerializeField] private Color waitingCardTint = new Color32(255, 246, 224, 255);
        [SerializeField] private Color bottleneckCardTint = new Color32(255, 233, 229, 255);

        [Header("Bottleneck detection")]
        [SerializeField] private WaveNeedStatusSettings statusSettings = new WaveNeedStatusSettings();

        [Header("Bottleneck alert")]
        private ResponsiveEdgePanel tabletMotion;
        [SerializeField, Min(0.1f)] private float wobbleDuration = 0.55f;
        [SerializeField, Range(0f, 5f)] private float wobbleAngle = 2f;
        [SerializeField, Min(0f)] private float alertCooldown = 5f;
        [SerializeField] private bool vibrateOnBottleneck = true;

        private readonly HashSet<NeedType> bottleneckNeeds = new HashSet<NeedType>();
        private int alertWaveId = -1;
        private string observedProfileId;
        private float nextAlertTime;
        private bool tutorialForecastEmphasis;
        private float tutorialForecastEmphasisStartedAt;
        private const float ForecastCardInterval = 0.72f;
        private const float ForecastCardPulseDuration = 0.58f;
        private const float ForecastCardScale = 0.055f;

        [Header("Feedback toast")]
        [Tooltip("Short contextual messages. Never blocks taps; holds while S3 covers the panel.")]
        [SerializeField] private CanvasGroup feedbackToast;
        [SerializeField] private TextMeshProUGUI feedbackText;
        [SerializeField] private float feedbackDuration = 3.5f;
        [SerializeField] private float feedbackFade = 0.25f;
        [Tooltip("A lower-priority message may replace a higher one only after this many seconds.")]
        [SerializeField] private float feedbackMinimumTime = 1.5f;

        [Header("Sudden Rush")]
        [SerializeField] private RectTransform rushNotification;
        [SerializeField] private TextMeshProUGUI rushTitle;
        [SerializeField] private TextMeshProUGUI rushDescription;
        [SerializeField] private TextMeshProUGUI rushFeedback;
        [SerializeField] private TextMeshProUGUI rushBoostLabel;
        [SerializeField] private UnityEngine.UI.Button moveWorkerButton;
        [SerializeField] private UnityEngine.UI.Button energyBoostButton;
        [SerializeField] private UnityEngine.UI.Button ignoreRushButton;

        private WaveNeedStatusTracker tracker;
        internal WaveProgressSnapshot IslandWaveProgress { get; private set; }
        internal event Action IslandWaveProgressChanged;

        private void PublishIslandWaveProgress(WaveProgressSnapshot snapshot)
        {
            if (IslandWaveProgress == null && snapshot == null) return;
            IslandWaveProgress = snapshot;
            IslandWaveProgressChanged?.Invoke();
        }
        internal bool HasTutorialQueueCue { get; private set; }
        internal bool IsLive => tabletMotion == null || !tabletMotion.IsForecast;
        internal NeedStatusSnapshot? TutorialWaitingService { get; private set; }
        internal bool FirstWaveHintsEnabled
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (gameplay == null || !gameplay.DebugTutorialEnabled) return false;
#endif
                return IsLive && gameplay != null && (gameplay.CurrentPhase == GamePhase.WAVE_INCOMING
                    || gameplay.CurrentPhase == GamePhase.WAVE_ACTIVE)
                    && gameplay.CompletedWaves == 0 && gameplay.Tutorial < TutorialMilestone.Completed;
            }
        }
        private string serviceLesson;
        private float nextRefresh;
        private string rushActionMessage;
        private bool scrollToTop;
        private float feedbackRemaining;
        private float feedbackShown;
        private NeedFeedbackKind feedbackKind;
        private EnergyVideoOverlay energyVideo;
        private Guid energyVideoAttempt;
        private string energyVideoError;

        private WaveNeedStatusTracker Tracker
        {
            get
            {
                if (tracker != null) return tracker;
                try { tracker = new WaveNeedStatusTracker(statusSettings); }
                catch (ArgumentOutOfRangeException exception)
                {
                    Debug.LogError("Invalid S2 bottleneck settings; using defaults. " + exception.Message, this);
                    tracker = new WaveNeedStatusTracker();
                }
                return tracker;
            }
        }

        private void OnEnable()
        {
            if (tabletMotion == null) tabletMotion = GetComponent<ResponsiveEdgePanel>();
            scrollToTop = true;
            HideFeedback();
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (navigation == null) navigation = FindAnyObjectByType<ResortUiStateCoordinator>();
            foreach (var card in cards)
            {
                if (card.Root != null) card.RestScale = card.Root.localScale;
                if (card.Status != null) card.StatusRow = card.Status.transform.parent.gameObject;
                if (card.Background == null && card.Root != null && card.Root.TryGetComponent<Image>(out var background))
                {
                    card.Background = background;
                    card.BackgroundColor = background.color;
                }
                if (card.Button != null)
                {
                    card.Open = () => OpenWorkerAllocation(card);
                    card.Button.onClick.AddListener(card.Open);
                }
                if (card.SpeedUpButton == null) continue;
                card.ActionSlot = card.SpeedUpButton.transform.parent.gameObject;
                card.BoostFailure = null;
                card.SpeedUp = () => UseEnergyForCard(card);
                card.SpeedUpButton.onClick.AddListener(card.SpeedUp);
            }
            if (moveWorkerButton != null) moveWorkerButton.onClick.AddListener(MoveWorkerToRush);
            if (energyBoostButton != null) energyBoostButton.onClick.AddListener(UseEnergyForRush);
            if (ignoreRushButton != null) ignoreRushButton.onClick.AddListener(IgnoreRush);
            if (gameplay == null) return;
            gameplay.StateChanged += HandleStateChanged;
            gameplay.WorkerAssignmentChanged += HandleWorkerAssignmentChanged;
            gameplay.BuildingsChanged += HandleBuildingsChanged;
            if (tabletMotion != null) tabletMotion.ModeChanged += HandleModeChanged;
            Refresh();
        }

        private void OnDisable()
        {
            SetTutorialForecastEmphasis(false);
            CloseEnergyVideo();
            PublishIslandWaveProgress(null);
            serviceLesson = null;
            HasTutorialQueueCue = false;
            TutorialWaitingService = null;
            foreach (var card in cards)
            {
                if (card.Background != null) card.Background.color = card.BackgroundColor;
                if (card.Button != null && card.Open != null) card.Button.onClick.RemoveListener(card.Open);
                if (card.SpeedUpButton != null && card.SpeedUp != null) card.SpeedUpButton.onClick.RemoveListener(card.SpeedUp);
            }
            if (moveWorkerButton != null) moveWorkerButton.onClick.RemoveListener(MoveWorkerToRush);
            if (energyBoostButton != null) energyBoostButton.onClick.RemoveListener(UseEnergyForRush);
            if (ignoreRushButton != null) ignoreRushButton.onClick.RemoveListener(IgnoreRush);
            if (gameplay == null) return;
            gameplay.StateChanged -= HandleStateChanged;
            gameplay.WorkerAssignmentChanged -= HandleWorkerAssignmentChanged;
            gameplay.BuildingsChanged -= HandleBuildingsChanged;
            if (tabletMotion != null) tabletMotion.ModeChanged -= HandleModeChanged;
        }

        private void OnDestroy() => energyVideo?.Destroy();

        private void Update()
        {
            UpdateTutorialForecastEmphasis();
            UpdateEnergyVideo();
            UpdateFeedback();
            if (Time.unscaledTime < nextRefresh) return;
            Refresh();
        }

        private void HandleStateChanged(GamePhase previous, GamePhase next) => Refresh();
        private void HandleWorkerAssignmentChanged(WorkerAssignmentChange change) => Refresh();
        private void HandleBuildingsChanged(IReadOnlyList<BuildingStateSnapshot> buildings)
        {
            if (!IsLive) Refresh();
        }

        private void HandleModeChanged()
        {
            if (IsLive) SetTutorialForecastEmphasis(false);
            if (!IsLive) CloseEnergyVideo();
            scrollToTop = true;
            HideFeedback();
            Refresh();
        }

        private void Refresh()
        {
            nextRefresh = Time.unscaledTime + refreshInterval;
            var profileId = gameplay != null ? gameplay.ProfileId : null;
            if (observedProfileId != profileId)
            {
                // A preset can replay the same wave number on a fresh progression profile.
                observedProfileId = profileId;
                tracker?.Reset();
                bottleneckNeeds.Clear();
                alertWaveId = -1;
                nextAlertTime = 0f;
                serviceLesson = null;
                foreach (var card in cards) card.BoostFailure = null;
                HideFeedback();
            }
            if (!IsLive)
            {
                PublishIslandWaveProgress(null);
                if (gameplay != null && gameplay.CurrentPhase == GamePhase.AWAITING_WAVE)
                    RefreshForecast(gameplay.NextWaveForecast);
                return;
            }

            var wave = Tracker.Capture(gameplay);
            PublishIslandWaveProgress(wave);
            if (wave == null)
            {
                HasTutorialQueueCue = false;
                TutorialWaitingService = null;
                bottleneckNeeds.Clear();
                alertWaveId = -1;
                ResetScrollIfRequested();
                return;
            }

            SetText(heading, "WAVE " + wave.WaveId + " PROGRESS");
            SetText(waveStatus, StatusFor(gameplay.CurrentPhase, wave.ArrivalsClosed));
            SetText(guests, "SERVED " + wave.Served + "/" + wave.Total);
            SetLiveSummaryVisibility(true);
            SetProgress(guestProgressFill, wave.Served, wave.Total);

            var showHints = FirstWaveHintsEnabled;
            NeedStatusSnapshot? waitingService = null;
            NeedStatusSnapshot? worst = null;
            RefreshRushNotification();
            foreach (var card in cards)
            {
                var status = Find(wave, card.Need);
                card.Root.gameObject.SetActive(status.HasValue);
                if (!status.HasValue) continue;

                var need = status.Value;
                var color = ColorFor(need);
                if (card.StatusRow != null) card.StatusRow.SetActive(true);
                if (card.Background != null)
                {
                    var tint = need.Status == NeedServiceStatus.BOTTLENECK && need.Waiting > 0 ? bottleneckCardTint
                        : need.Waiting > 0 ? waitingCardTint : Color.white;
                    card.Background.color = card.BackgroundColor * tint;
                }
                SetText(card.Name, ResortUiText.NeedName(need.NeedType));
                SetText(card.Service, ResortUiText.BuildingName(need.BuildingId));
                SetText(card.Count, need.Served + "/" + need.Total);
                SetText(card.Status, CardStatusFor(need));
                SetText(card.Detail, DetailFor(need, showHints && card.Button != null));
                if (card.Status != null) card.Status.color = color;
                if (card.StatusIndicator != null) card.StatusIndicator.color = color;
                if (card.Count != null) card.Count.color = color;
                if (card.ProgressFill != null) card.ProgressFill.color = color;
                SetProgress(card.ProgressFill, need.Served, need.Total);
                RefreshBoost(card, need);
                if (IsWorse(need, worst)) worst = need;
                if (showHints && need.Waiting > 0
                    && (!waitingService.HasValue || (waitingService.Value.IsStaffed && !need.IsStaffed)))
                    waitingService = need;
            }

            TutorialWaitingService = waitingService;
            var tutorialQueueCause = waitingService?.Cause ?? NeedQueueCause.None;
            HasTutorialQueueCue = tutorialQueueCause == NeedQueueCause.MissingWorker
                || (showHints && worst.HasValue && worst.Value.Status == NeedServiceStatus.BOTTLENECK
                    && worst.Value.Waiting > 0);
            RefreshBottleneckAlert(wave, showHints);
            SetFooter(FooterFor(worst, showHints, tutorialQueueCause));
            ShowFeedback(wave.Feedback, showHints);
            ResetScrollIfRequested();
        }

        private void RefreshForecast(WaveForecast forecast)
        {
            if (!forecast.HasWave) return;

            HasTutorialQueueCue = false;
            TutorialWaitingService = null;
            SetText(heading, "WAVE " + forecast.WaveId + " FORECAST");
            SetText(guests, "EXPECTED GUESTS  " + ResortUiText.Number(forecast.GuestCount)
                + "  \u2022  EXPECTED NEEDS  " + ResortUiText.Number(forecast.DemandTotal));
            SetLiveSummaryVisibility(false);
            SetFooter("Review your Workers before starting the wave.");
            if (rushNotification != null) rushNotification.gameObject.SetActive(false);

            // Every service uses the same scale: the largest expected demand in this wave.
            var maxDemand = 0;
            foreach (var service in forecast.Demand)
                maxDemand = Mathf.Max(maxDemand, service.DemandTotal);

            foreach (var card in cards)
            {
                var demand = FindForecast(forecast, card.Need);
                card.Root.gameObject.SetActive(demand.HasValue);
                if (!demand.HasValue) continue;

                var service = demand.Value;
                if (card.StatusRow != null) card.StatusRow.SetActive(false);
                if (card.ActionSlot != null) card.ActionSlot.SetActive(false);
                if (card.Background != null) card.Background.color = card.BackgroundColor;
                SetText(card.Name, ResortUiText.NeedName(service.NeedType));
                SetText(card.Service, ResortUiText.BuildingName(service.BuildingId));
                SetText(card.Count, ResortUiText.Number(service.DemandTotal));
                var workers = 0;
                foreach (var assignment in gameplay.CurrentWorkerAssignments)
                    if (assignment.BuildingId == service.BuildingId) workers++;
                SetText(card.Detail, workers + (workers == 1 ? " Worker assigned" : " Workers assigned"));
                if (card.Count != null) card.Count.color = forecastBarColor;
                if (card.ProgressFill != null) card.ProgressFill.color = forecastBarColor;
                SetProgress(card.ProgressFill, service.DemandTotal, maxDemand);
            }
            ResetScrollIfRequested();
        }

        internal void SetTutorialForecastEmphasis(bool enabled)
        {
            enabled &= isActiveAndEnabled && !IsLive;
            if (tutorialForecastEmphasis == enabled) return;
            tutorialForecastEmphasis = enabled;
            if (enabled)
            {
                tutorialForecastEmphasisStartedAt = Time.unscaledTime;
                return;
            }
            foreach (var card in cards)
                if (card?.Root != null) card.Root.localScale = card.RestScale;
        }

        private void UpdateTutorialForecastEmphasis()
        {
            if (!tutorialForecastEmphasis) return;
            if (IsLive)
            {
                SetTutorialForecastEmphasis(false);
                return;
            }

            var visibleCount = 0;
            foreach (var card in cards)
                if (card?.Root != null && card.Root.gameObject.activeSelf) visibleCount++;
            if (visibleCount == 0) return;

            var elapsed = Time.unscaledTime - tutorialForecastEmphasisStartedAt;
            var index = Mathf.FloorToInt(elapsed / ForecastCardInterval) % visibleCount;
            var phase = elapsed % ForecastCardInterval;
            var pulse = phase < ForecastCardPulseDuration
                ? Mathf.Sin(Mathf.PI * phase / ForecastCardPulseDuration) : 0f;
            var visibleIndex = 0;
            foreach (var card in cards)
            {
                if (card?.Root == null) continue;
                var active = card.Root.gameObject.activeSelf;
                card.Root.localScale = card.RestScale * (1f + (active && visibleIndex == index ? ForecastCardScale * pulse : 0f));
                if (active) visibleIndex++;
            }
        }

        private static WaveForecastDemand? FindForecast(WaveForecast forecast, NeedType need)
        {
            foreach (var service in forecast.Demand)
                if (service.NeedType == need) return service;
            return null;
        }

        private void SetLiveSummaryVisibility(bool live)
        {
            if (guestProgressFill != null) guestProgressFill.transform.parent.gameObject.SetActive(live);
            if (waveStatus != null) waveStatus.transform.parent.gameObject.SetActive(live);
        }

        private void RefreshBottleneckAlert(WaveProgressSnapshot wave, bool showHints)
        {
            if (alertWaveId != wave.WaveId)
            {
                alertWaveId = wave.WaveId;
                bottleneckNeeds.Clear();
                nextAlertTime = 0f;
            }
            if (gameplay.CurrentPhase != GamePhase.WAVE_ACTIVE)
            {
                return;
            }

            var enteredBottleneck = false;
            foreach (var need in wave.Needs)
            {
                if (need.Status == NeedServiceStatus.BOTTLENECK)
                    enteredBottleneck |= bottleneckNeeds.Add(need.NeedType);
                else
                    bottleneckNeeds.Remove(need.NeedType);
            }
            if (showHints || !enteredBottleneck || Time.unscaledTime < nextAlertTime) return;
            nextAlertTime = Time.unscaledTime + alertCooldown;
            tabletMotion?.PlayAttentionCue(wobbleDuration, wobbleAngle, vibrateOnBottleneck);
        }

        private static void SetProgress(Image fill, int served, int total)
        {
            if (fill == null) return;

            var amount = total > 0 ? Mathf.Clamp01((float)served / total) : 0f;
            var rect = fill.rectTransform;
            if (rect.anchorMax.x != amount)
                rect.anchorMax = new Vector2(amount, 1f);
            fill.enabled = amount > 0f;
        }

        private void ResetScrollIfRequested()
        {
            if (!scrollToTop || needsScroll == null || !needsScroll.isActiveAndEnabled || needsScroll.content == null) return;
            scrollToTop = false;
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(needsScroll.content);
            needsScroll.StopMovement();
            needsScroll.verticalNormalizedPosition = 1f;
        }

        private void RefreshBoost(NeedCard card, NeedStatusSnapshot need)
        {
            if (card.SpeedUpButton == null || card.BoostTimer == null) return;
            var remaining = gameplay.EnergyBoostRemaining(need.BuildingId);
            var canOffer = remaining <= 0d && gameplay.EnergyBoostCost > 0 && gameplay.CurrentPhase == GamePhase.WAVE_ACTIVE
                && need.Served < need.Total && !gameplay.HasUsedEnergyBoost(need.BuildingId);
            if (card.ActionSlot != null) card.ActionSlot.SetActive(canOffer || remaining > 0d);
            card.BoostTimer.transform.parent.gameObject.SetActive(remaining > 0d);
            if (remaining > 0d) SetText(card.BoostTimer, "Boost active\n" + Math.Ceiling(remaining) + "s");
            card.SpeedUpButton.gameObject.SetActive(canOffer);
            if (!canOffer) return;

            var cost = gameplay.EnergyBoostCost;
            var availability = gameplay.GetEnergyBoostAvailability(need.BuildingId);
            var canEarnEnergy = !availability.Succeeded && gameplay.CanEarnEnergyForBoost(need.BuildingId);
            card.SpeedUpButton.interactable = availability.Succeeded || canEarnEnergy;
            SetText(card.SpeedUpLabel, availability.Succeeded
                ? card.BoostFailure ?? ("Boost\n" + cost + " Energy")
                : canEarnEnergy ? "Earn\nEnergy" : "Need " + cost + "\nEnergy");
        }

        private void UseEnergyForCard(NeedCard card)
        {
            if (gameplay == null) return;
            var building = BuildingNeedMapping.GetBuildingId(card.Need);
            if (!gameplay.GetEnergyBoostAvailability(building).Succeeded)
            {
                if (gameplay.CanEarnEnergyForBoost(building)) OpenEnergyVideo(building);
                return;
            }

            var result = gameplay.TryUseEnergyBoost(building);
            card.BoostFailure = result.Status == ResortGameplayCommandStatus.Unavailable ? "Save failed\nRetry" : null;
            Refresh();
        }

        private void OpenEnergyVideo(BuildingId building)
        {
            if (energyVideoAttempt != Guid.Empty) return;
            if (energyVideo == null)
            {
                var canvas = GetComponentInParent<Canvas>()?.rootCanvas;
                var ui = FindAnyObjectByType<LearningUi>(FindObjectsInactive.Include);
                if (canvas == null || ui == null) return;
                var home = FindAnyObjectByType<HomeIslandPresenter>(FindObjectsInactive.Include);
                energyVideo = new EnergyVideoOverlay(canvas, ui, home, ClaimEnergyVideo, CloseEnergyVideo);
            }

            var result = gameplay.TryStartEnergyVideo(building, out energyVideoAttempt);
            if (result.Succeeded)
                energyVideo.Show(gameplay.OptionalEnergyReward, gameplay.OptionalEnergyVideoSeconds);
        }

        private void UpdateEnergyVideo()
        {
            if (energyVideoAttempt == Guid.Empty) return;
            var remaining = gameplay != null ? gameplay.EnergyVideoRemaining(energyVideoAttempt) : null;
            if (!remaining.HasValue || Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                CloseEnergyVideo();
                return;
            }
            energyVideo.Refresh(remaining.Value, gameplay.OptionalEnergyVideoSeconds, energyVideoError);
        }

        private void ClaimEnergyVideo()
        {
            if (energyVideoAttempt == Guid.Empty || gameplay == null) return;
            var result = gameplay.TryClaimEnergyVideo(energyVideoAttempt);
            if (result.Succeeded)
            {
                CloseEnergyVideo();
                Refresh();
            }
            else energyVideoError = result.Status == ResortGameplayCommandStatus.Unavailable
                ? "Couldn't save the reward. Try again."
                : result.Message;
        }

        private void CloseEnergyVideo()
        {
            if (energyVideoAttempt != Guid.Empty && gameplay != null)
                gameplay.CancelEnergyVideo(energyVideoAttempt);
            energyVideoAttempt = Guid.Empty;
            energyVideoError = null;
            energyVideo?.Hide();
        }

        private static NeedStatusSnapshot? Find(WaveProgressSnapshot wave, NeedType need)
        {
            foreach (var status in wave.Needs)
                if (status.NeedType == need) return status;
            return null;
        }

        private static string StatusFor(GamePhase phase, bool arrivalsClosed)
        {
            switch (phase)
            {
                case GamePhase.WAVE_INCOMING: return "ARRIVING";
                case GamePhase.WAVE_PAUSED: return "PAUSED";
                case GamePhase.WAVE_COMPLETE: return "COMPLETE";
                default: return arrivalsClosed ? "FINAL SERVICE" : "IN PROGRESS";
            }
        }

        private Color ColorFor(NeedStatusSnapshot need)
        {
            if (need.Total <= 0) return activeColor;
            if (need.Status == NeedServiceStatus.BOTTLENECK) return bottleneckColor;
            if (need.Status == NeedServiceStatus.SATISFIED) return completeColor;
            return need.Status == NeedServiceStatus.RECOVERING || need.Waiting > 0 || IsSlowService(need)
                ? waitingColor : activeColor;
        }

        private static bool IsSlowService(NeedStatusSnapshot need) =>
            !need.IsStaffed && need.InService > 0 && need.Waiting == 0;

        private static string CardStatusFor(NeedStatusSnapshot need)
        {
            if (need.Total <= 0) return "NO DEMAND";
            switch (need.Status)
            {
                case NeedServiceStatus.SATISFIED: return "COMPLETE";
                case NeedServiceStatus.BOTTLENECK: return "BOTTLENECK";
                case NeedServiceStatus.RECOVERING: return "RECOVERING";
                default: return need.Waiting > 0 ? "WAITING" : IsSlowService(need) ? "SLOW SERVICE" : "ON TRACK";
            }
        }

        private static string DetailFor(NeedStatusSnapshot need, bool showHint)
        {
            var staffing = need.AssignedWorkers == 1 ? "Worker on duty"
                : need.AssignedWorkers > 1 ? $"{need.AssignedWorkers} Workers on duty" : "No worker";
            if (need.Waiting <= 0) return staffing;

            if (showHint && need.Cause == NeedQueueCause.MissingWorker)
                staffing = "Tap to move a Worker";
            else if (need.Cause == NeedQueueCause.ServiceCapacity && (showHint || need.Status == NeedServiceStatus.BOTTLENECK))
                return need.Waiting + " waiting · Seats full " + need.InService + "/" + need.Capacity + "\n" + staffing;
            return need.Waiting + " waiting · " + staffing;
        }

        private static bool IsWorse(NeedStatusSnapshot candidate, NeedStatusSnapshot? current)
        {
            if (!current.HasValue) return true;
            return Rank(candidate.Status) > Rank(current.Value.Status)
                || (Rank(candidate.Status) == Rank(current.Value.Status) && candidate.Waiting > current.Value.Waiting);
        }

        private static int Rank(NeedServiceStatus status) =>
            status == NeedServiceStatus.BOTTLENECK ? 2 : status == NeedServiceStatus.RECOVERING ? 1 : 0;

        internal void SetServiceLesson(string message)
        {
            if (serviceLesson == message) return;
            serviceLesson = message;
            if (message != null) SetFooter(message);
        }

        private string FooterFor(NeedStatusSnapshot? worst, bool showHints, NeedQueueCause tutorialQueueCause)
        {
            if (showHints && serviceLesson != null) return serviceLesson;
            if (tutorialQueueCause == NeedQueueCause.MissingWorker)
                return "Workers speed up service.";
            if (tutorialQueueCause == NeedQueueCause.ServiceCapacity && worst?.Status != NeedServiceStatus.RECOVERING)
                return "Guests wait until a seat opens.";
            return string.Empty;
        }

        private void SetFooter(string message)
        {
            SetText(guestQuoteText, message);
            UpdateFooterVisibility();
        }

        private void UpdateFooterVisibility()
        {
            if (guestQuote == null) return;
            var showingFeedback = feedbackToast != null && feedbackToast.gameObject.activeSelf;
            var showingHint = !showingFeedback && guestQuoteText != null && !string.IsNullOrEmpty(guestQuoteText.text);
            guestQuote.gameObject.SetActive(showingHint);
            guestQuote.parent.gameObject.SetActive(showingHint || showingFeedback);
        }

        private void ShowFeedback(IReadOnlyList<NeedFeedback> feedback, bool showHints)
        {
            if (feedback.Count == 0 || feedbackToast == null || feedbackText == null) return;
            // During onboarding the bottleneck explanation lives in the service row.
            var index = 0;
            if (showHints)
            {
                while (index < feedback.Count && feedback[index].Kind >= NeedFeedbackKind.BottleneckCapacity)
                    index++;
                if (index == feedback.Count) return;
            }
            var lead = feedback[index];
            // A routine message must not immediately hide a fresh warning.
            if (feedbackRemaining > 0f && lead.Kind < feedbackKind && feedbackShown < feedbackMinimumTime) return;

            var message = MessageFor(lead);
            // A Worker move helps one building and slows another: show both halves together.
            if (index + 1 < feedback.Count) message += "\n" + MessageFor(feedback[index + 1]);
            feedbackText.text = message;
            feedbackKind = lead.Kind;
            feedbackRemaining = feedbackDuration;
            feedbackShown = 0f;
            if (!feedbackToast.gameObject.activeSelf) feedbackToast.gameObject.SetActive(true);
            UpdateFooterVisibility();
        }

        private void UpdateFeedback()
        {
            if (feedbackToast == null || feedbackRemaining <= 0f) return;
            // S3 covers the panel; hold the message so it is still there when the player returns.
            if (navigation == null || !navigation.IsWorkerAllocationOpen)
            {
                feedbackRemaining -= Time.unscaledDeltaTime;
                feedbackShown += Time.unscaledDeltaTime;
            }
            if (feedbackRemaining <= 0f)
            {
                HideFeedback();
                return;
            }
            var fade = Mathf.Max(0.01f, feedbackFade);
            feedbackToast.alpha = Mathf.Clamp01(Mathf.Min(feedbackShown, feedbackRemaining) / fade);
        }

        private void HideFeedback()
        {
            feedbackRemaining = 0f;
            if (feedbackToast != null)
            {
                feedbackToast.alpha = 0f;
                feedbackToast.blocksRaycasts = false;
                feedbackToast.interactable = false;
                feedbackToast.gameObject.SetActive(false);
            }
            UpdateFooterVisibility();
        }

        private static string MessageFor(NeedFeedback feedback)
        {
            var building = ResortUiText.BuildingName(feedback.BuildingId);
            var need = ResortUiText.NeedName(feedback.NeedType);
            switch (feedback.Kind)
            {
                case NeedFeedbackKind.BottleneckMissingWorker:
                    return building + " queue keeps growing: no Worker. Tap " + need + " to send one.";
                case NeedFeedbackKind.BottleneckCapacity:
                    return building + " seats are full. Use Energy now or upgrade after the wave.";
                case NeedFeedbackKind.RecoveringAfterWorker:
                    return "Worker arrived! " + building + " is recovering.";
                case NeedFeedbackKind.WorkerRemoved:
                    return building + " has no Worker now and serves slower.";
                case NeedFeedbackKind.Recovering:
                    return building + " queue is shrinking.";
                case NeedFeedbackKind.BackToNormal:
                    return building + " is back to normal.";
                case NeedFeedbackKind.WorkerAssigned:
                    return building + " has a Worker: full speed.";
                case NeedFeedbackKind.ArrivalsEnded:
                    return "All guests have arrived. Clear the remaining queues.";
                default:
                    return need + " fully served at " + building + ".";
            }
        }

        private void OpenWorkerAllocation(NeedCard card)
        {
            if (navigation != null) navigation.OpenWorkerAllocationForNeed(card.Need);
        }

        private void RefreshRushNotification()
        {
            if (rushNotification == null) return;
            var rush = gameplay == null ? default : gameplay.CurrentSuddenRush;
            if (rush.IsVisible && !rushNotification.gameObject.activeSelf)
                scrollToTop = true;
            rushNotification.gameObject.SetActive(rush.IsVisible);
            if (!rush.IsVisible)
            {
                rushActionMessage = null;
                return;
            }

            SetText(rushTitle, ResortUiText.BuildingName(rush.BuildingId) + " rush");
            var requests = rush.DemandUnits == 1 ? " extra request" : " extra requests";
            SetText(rushDescription, rush.DemandUnits + requests + " over " + rush.Duration.ToString("0.#") + "s");

            var availability = gameplay.GetEnergyBoostAvailability(rush.BuildingId);
            var used = gameplay.HasUsedEnergyBoost(rush.BuildingId);
            var cost = gameplay.EnergyBoostCost;
            var needsEnergy = !availability.Succeeded && gameplay.Resources.Energy < cost;
            if (energyBoostButton != null)
            {
                energyBoostButton.gameObject.SetActive(!used);
                var canEarnEnergy = needsEnergy && gameplay.CanEarnEnergyForBoost(rush.BuildingId);
                energyBoostButton.interactable = availability.Succeeded || canEarnEnergy;
                SetText(rushBoostLabel, canEarnEnergy ? "Earn Energy" : (needsEnergy ? "Need " : "Boost · ") + cost + " Energy");
            }
            if (moveWorkerButton != null) moveWorkerButton.interactable = navigation != null;
            var feedback = rushActionMessage;
            if (feedback == null && !used && !needsEnergy && !availability.Succeeded)
                feedback = availability.Message;
            if (rushFeedback != null)
            {
                SetText(rushFeedback, feedback ?? string.Empty);
                rushFeedback.gameObject.SetActive(!string.IsNullOrEmpty(feedback));
            }
        }

        private void MoveWorkerToRush()
        {
            var rush = gameplay == null ? default : gameplay.CurrentSuddenRush;
            if (!rush.IsVisible || navigation == null) return;
            if (navigation.OpenWorkerAllocation(rush.BuildingId))
                gameplay.TryDismissSuddenRush(rush.EventId);
            Refresh();
        }

        private void UseEnergyForRush()
        {
            var rush = gameplay == null ? default : gameplay.CurrentSuddenRush;
            if (!rush.IsVisible) return;
            if (gameplay.CanEarnEnergyForBoost(rush.BuildingId))
            {
                OpenEnergyVideo(rush.BuildingId);
                return;
            }
            var result = gameplay.TryUseEnergyBoost(rush.BuildingId, rush.EventId);
            if (!result.Succeeded) rushActionMessage = result.Message;
            Refresh();
        }

        private void IgnoreRush()
        {
            var rush = gameplay == null ? default : gameplay.CurrentSuddenRush;
            if (rush.IsVisible) gameplay.TryDismissSuddenRush(rush.EventId);
            Refresh();
        }

        private static void SetText(TextMeshProUGUI label, string value)
        {
            if (label != null && label.text != value) label.text = value;
        }
    }
}
