using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>
    /// S1 binding: resources, wave status and forecast, Start Wave, and the building and plot
    /// markers that open S3 and S9. Purchase entry points are hidden outside AWAITING_WAVE.
    /// </summary>
    public sealed class HomeIslandPresenter : MonoBehaviour
    {
        [Serializable]
        private sealed class PlotMarkerTarget
        {
            public BuildingId Building;
            public Transform Plot;
            [NonSerialized] public Button Button;
        }

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private ResortUiStateCoordinator navigation;
        [SerializeField] private BuildingInfoPanelPresenter buildingInfo;
        [SerializeField] private TextMeshProUGUI coinsText;
        [SerializeField] private TextMeshProUGUI energyText;
        [SerializeField] private TextMeshProUGUI resortValueText;
        [SerializeField] private TextMeshProUGUI statusText;
        [SerializeField] private Button startWaveButton;
        [SerializeField] private TextMeshProUGUI startWaveText;
        [Tooltip("VIP visits are MVP-only and stay hidden in the Prototype.")]
        [SerializeField] private GameObject vipEntry;
        [SerializeField] private Button[] buildingMarkers;
        [Tooltip("Pool Worker marker; shown only after Pool ownership is confirmed.")]
        [SerializeField] private Button poolWorkerMarker;
        [Tooltip("Bungalows Worker marker; shown only after Bungalows ownership is confirmed.")]
        [SerializeField] private Button bungalowsWorkerMarker;
        [SerializeField] private Button unlockAreaButton;
        [SerializeField] private WorldAnchoredUiMarker unlockAreaMarker;
        [SerializeField] private PlotMarkerTarget[] plots;
        [SerializeField, Min(.01f)] private float indicatorDetailsZoomSize = 4.2f;
        public UnityEvent<string> CommandFailed = new UnityEvent<string>();
        internal event Action<RectTransform, string> HudHelpRequested;
        private readonly List<(Button Button, UnityAction ShowHelp)> hudHelpBindings =
            new List<(Button, UnityAction)>();
        private readonly List<(Button Button, UnityAction Open)> buildingMarkerBindings = new();
        private readonly Dictionary<BuildingId, BuildingIndicator> buildingIndicators = new();
        private WaveNeedsPresenter waveNeeds;
        private ResortIslandPresenter islandArt;
        private bool buildingMarkersHidden;

        private enum MarkerStatus { Inactive, Normal, Full, Bottleneck, Recovering }

        private sealed class BuildingIndicator
        {
            public Button Button;
            public WorldAnchoredUiMarker Anchor;
            public TextMeshProUGUI Label;
            public BuildingIndicatorGradient Face;
            public Outline Rim;
            public GameObject WorkerBadgeFootprint;
            public RectTransform WorkerBadge;
            public BuildingIndicatorGradient WorkerFace;
            public TextMeshProUGUI WorkerCount;
            public RectTransform WorkerFeedback;
            public CanvasGroup WorkerFeedbackCanvas;
            public TextMeshProUGUI WorkerFeedbackText;
            public bool WorkerFeedbackPending;
            public bool WorkerFeedbackAdded;
            public float WorkerFeedbackAt = float.NegativeInfinity;
            public int Workers = -1;
            public int Occupied = -1;
            public int Capacity = -1;
            public MarkerStatus Status;
            public Color TintFrom;
            public Color TintTo;
            public Color CurrentTint;
            public float TintChangedAt;
            public bool HasTint;
            public float WorkerPulseAt = float.NegativeInfinity;
            public float WorkerPulseFrom = 1f;
        }

        private static readonly Color32 ServiceGreen = new(167, 224, 193, 255);
        private static readonly Color32 ServiceYellow = new(251, 216, 141, 255);
        private static readonly Color32 ServiceRed = new(241, 161, 151, 255);
        private static readonly Color32 ServiceBlue = new(155, 215, 229, 255);
        private static readonly Color32 ServiceGray = new(193, 201, 202, 255);
        private static readonly Color32 ServiceIdle = new(255, 231, 184, 255);
        private static readonly Color32 MarkerRim = new(111, 63, 31, 255);
        private static readonly Color32 WarningRim = new(140, 37, 28, 255);
        private const float WarningPulsePeriod = 1f;
        private const float WarningPulseAmplitude = .12f;
        private const float WorkerFeedbackDuration = .75f;
        private bool ReduceIndicatorMotion => liveTablet != null && liveTablet.ReducedMotion;
        private BuildingSelectionController buildingSelection;
        internal const float StartWaveEntranceDuration = .42f;
        private TutorialController tutorial;
        private bool hasWaveAction;
        private CanvasGroup waveButtonAppearance;
        private Vector3 waveButtonRestScale;
        private float waveButtonEntranceAt = -1f;
        private float waveButtonPulseAt = -1f;
        private float waveButtonPress;
        private bool startWaveHandRoom;
        private float startWaveOriginalY;
        private CanvasGroup introductionHud;
        private GameObject resourcesBar;
        private float nextLiveStatusRefresh;
        private BoatArrivalSignal boatArrival;
        private ResponsiveEdgePanel liveTablet;
        private PauseMenuController pauseMenu;
        private Vector3 liveButtonRestScale;
        private float livePulseElapsed;
        private int livePulseWaveId;
        private bool livePulseStarted;
        private bool liveTabletOpenedThisWave;
        private bool StartWaveLocked => tutorial != null && tutorial.HoldsStartWave;

        public RectTransform TabletTarget => statusText == null ? null : statusText.rectTransform.parent as RectTransform;
        internal RectTransform CoinsIconTarget => coinsText == null ? null
            : coinsText.transform.parent?.Find("CoinStackIcon") as RectTransform;
        public RectTransform StartWaveTarget => startWaveButton == null ? null : (RectTransform)startWaveButton.transform;
        internal Vector3 StartWaveRestScale => waveButtonPulseAt >= 0f || waveButtonEntranceAt >= 0f
            ? waveButtonRestScale : StartWaveTarget != null ? StartWaveTarget.localScale : Vector3.one;
        internal RectTransform AreaMarkerTarget
        {
            get
            {
                foreach (var plot in plots ?? Array.Empty<PlotMarkerTarget>())
                    if (plot != null && plot.Building == AvailableArea)
                        return plot.Button?.transform as RectTransform;
                return null;
            }
        }
        private BuildingId? availableArea;
        internal BuildingId? AvailableArea => navigation != null && navigation.IsAreaRevealPlaying ? null : availableArea;

        public RectTransform WorkerMarker(BuildingId building)
        {
            if (building == BuildingId.Pool) return poolWorkerMarker?.transform as RectTransform;
            if (building == BuildingId.Bungalows) return bungalowsWorkerMarker?.transform as RectTransform;
            // The three starting markers are serialized in BuildingId order.
            var index = (int)building;
            var marker = index >= 0 && buildingMarkers != null && index < buildingMarkers.Length
                ? buildingMarkers[index] : null;
            return marker == null ? null : (RectTransform)marker.transform;
        }

        private void OnEnable()
        {
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (navigation == null) navigation = FindAnyObjectByType<ResortUiStateCoordinator>();
            if (buildingInfo == null) buildingInfo = FindAnyObjectByType<BuildingInfoPanelPresenter>(FindObjectsInactive.Include);
            boatArrival = FindAnyObjectByType<BoatArrivalSignal>(FindObjectsInactive.Include);
            liveTablet = FindAnyObjectByType<ResponsiveEdgePanel>(FindObjectsInactive.Include);
            pauseMenu = FindAnyObjectByType<PauseMenuController>(FindObjectsInactive.Include);
            if (TabletTarget != null) liveButtonRestScale = TabletTarget.localScale;
            if (boatArrival != null) boatArrival.Arrived += OnBoatArrived;
            if (liveTablet != null) liveTablet.Opening += OnLiveTabletOpening;
            if (vipEntry != null) vipEntry.SetActive(false);
            if (gameplay == null) return;
            tutorial = gameplay.GetComponent<TutorialController>();
            BindHudHelp();
            gameplay.StateChanged += HandleStateChanged;
            gameplay.ResourcesChanged += HandleResourcesChanged;
            gameplay.TransactionCommitted += HandleTransactionCommitted;
            gameplay.BuildingsChanged += HandleBuildingsChanged;
            gameplay.WorkerAssignmentChanged += HandleWorkerAssignmentChanged;
            gameplay.WaveResultReady += HandleWaveResultReady;
            if (buildingInfo != null)
            {
                buildingInfo.Opened += HandleBuildingInfoOpened;
                buildingInfo.Closed += RefreshStartWaveVisibility;
            }
            if (startWaveButton != null) startWaveButton.onClick.AddListener(StartWave);
            islandArt = FindAnyObjectByType<ResortIslandPresenter>(FindObjectsInactive.Include);
            if (islandArt != null) islandArt.ConstructionVisibilityChanged += RefreshBuildingIndicators;
            BindBuildingMarker(WorkerMarker(BuildingId.Reception)?.GetComponent<Button>(), BuildingId.Reception);
            BindBuildingMarker(WorkerMarker(BuildingId.Restaurant)?.GetComponent<Button>(), BuildingId.Restaurant);
            BindBuildingMarker(WorkerMarker(BuildingId.BeachBar)?.GetComponent<Button>(), BuildingId.BeachBar);
            BindBuildingMarker(poolWorkerMarker, BuildingId.Pool);
            BindBuildingMarker(bungalowsWorkerMarker, BuildingId.Bungalows);
            InitializeBuildingIndicators();
            InitializePlotMarkers();
            Refresh();
            UpdateLiveButtonPulse();
        }

        // Bootstrap Awake may run after this OnEnable; Start sees the configured runtime.
        private void Start() => Refresh();

        private void OnDisable()
        {
            if (waveNeeds != null) waveNeeds.IslandWaveProgressChanged -= RefreshBuildingIndicators;
            if (islandArt != null) islandArt.ConstructionVisibilityChanged -= RefreshBuildingIndicators;
            if (boatArrival != null) boatArrival.Arrived -= OnBoatArrived;
            if (liveTablet != null) liveTablet.Opening -= OnLiveTabletOpening;
            ResetLiveButtonScale();
            SetIntroductionHudHidden(false);
            SetTutorialResourcesHidden(false);
            SetTutorialStartWavePulse(false);
            SetTutorialStartWaveHandRoom(false);
            EndWaveButtonEntrance();
            if (gameplay == null) return;
            foreach (var binding in hudHelpBindings)
                if (binding.Button != null) binding.Button.onClick.RemoveListener(binding.ShowHelp);
            hudHelpBindings.Clear();
            gameplay.StateChanged -= HandleStateChanged;
            gameplay.ResourcesChanged -= HandleResourcesChanged;
            gameplay.TransactionCommitted -= HandleTransactionCommitted;
            gameplay.BuildingsChanged -= HandleBuildingsChanged;
            gameplay.WorkerAssignmentChanged -= HandleWorkerAssignmentChanged;
            gameplay.WaveResultReady -= HandleWaveResultReady;
            if (buildingInfo != null)
            {
                buildingInfo.Opened -= HandleBuildingInfoOpened;
                buildingInfo.Closed -= RefreshStartWaveVisibility;
            }
            if (startWaveButton != null) startWaveButton.onClick.RemoveListener(StartWave);
            foreach (var binding in buildingMarkerBindings)
                if (binding.Button != null) binding.Button.onClick.RemoveListener(binding.Open);
            buildingMarkerBindings.Clear();
        }

        private void HandleStateChanged(GamePhase previous, GamePhase next)
        {
            Refresh();
            UpdateLiveButtonPulse();
        }
        private void HandleResourcesChanged(ResourceSnapshot resources) => Refresh();

        private void HandleTransactionCommitted(ProgressionTransaction transaction)
        {
            if (ReduceIndicatorMotion || transaction.After.Coins >= transaction.Before.Coins
                || !transaction.BuildingId.HasValue
                || transaction.Kind is not (ProgressionTransactionKind.BuildingPurchased
                    or ProgressionTransactionKind.BuildingUpgraded)) return;

            var wallet = CoinsIconTarget;
            var destination = islandArt?.CoinSpendTarget(transaction.BuildingId.Value);
            if (wallet != null)
                CoinSpendAnimation.Play(wallet.GetComponent<Image>(), wallet, destination);
        }
        private void HandleBuildingsChanged(IReadOnlyList<BuildingStateSnapshot> buildings) => Refresh();
        private void HandleWorkerAssignmentChanged(WorkerAssignmentChange change)
        {
            RefreshBuildingIndicators();
            if (buildingIndicators.TryGetValue(change.SourceBuildingId, out var source))
                QueueWorkerFeedback(source, false);
            if (!buildingIndicators.TryGetValue(change.DestinationBuildingId, out var destination)) return;
            QueueWorkerFeedback(destination, true);
            if (ReduceIndicatorMotion) return;
            destination.WorkerPulseFrom = destination.WorkerBadge.localScale.x;
            destination.WorkerPulseAt = Time.unscaledTime;
        }

        private void QueueWorkerFeedback(BuildingIndicator view, bool added)
        {
            view.WorkerFeedbackAdded = added;
            view.WorkerFeedbackPending = navigation != null && navigation.IsWorkerAllocationOpen;
            if (view.WorkerFeedbackPending) view.WorkerFeedback.gameObject.SetActive(false);
            else StartWorkerFeedback(view, Time.unscaledTime, ReduceIndicatorMotion);
        }

        private static void StartWorkerFeedback(BuildingIndicator view, float now, bool reducedMotion)
        {
            view.WorkerFeedbackPending = false;
            view.WorkerFeedbackAt = now;
            view.WorkerFeedbackText.text = view.WorkerFeedbackAdded ? "+1" : "-1";
            view.WorkerFeedbackText.color = view.WorkerFeedbackAdded ? LearningUi.Lagoon : WarningRim;
            view.WorkerFeedback.gameObject.SetActive(true);
            AnimateWorkerFeedback(view, now, reducedMotion);
        }
        private void HandleWaveResultReady(WaveResult result) => Refresh();
        private void HandleBuildingInfoOpened(BuildingId _) => RefreshStartWaveVisibility();

        private void Refresh()
        {
            if (gameplay == null) return;
            var resources = gameplay.Resources;
            SetText(coinsText, ResortUiText.Number(resources.Coins));
            SetText(energyText, ResortUiText.Number(resources.Energy));
            var reputation = ResortUiText.Number(resources.Reputation);
            var milestone = gameplay.NextReputationMilestone;
            if (milestone.HasValue) reputation += " / " + ResortUiText.Number(milestone.Value.Threshold);
            SetText(resortValueText, "Resort Value: " + ResortUiText.Number(resources.ResortValue)
                + "\n<size=85%>Reputation: " + reputation + "</size>");

            var phase = gameplay.CurrentPhase;
            var forecast = gameplay.NextWaveForecast;
            var awaitingResume = gameplay.IsAwaitingWaveResume;
            SetText(statusText, awaitingResume ? "WAVE SAVED" : StatusFor(phase, forecast));
            hasWaveAction = gameplay.IsConfigured &&
                (awaitingResume || phase == GamePhase.AWAITING_WAVE && forecast.HasWave);
            RefreshStartWaveVisibility();
            RefreshWaveStartAvailability();
            if (awaitingResume) SetText(startWaveText, "RESUME WAVE");
            else if (forecast.HasWave) SetText(startWaveText, "START WAVE " + forecast.WaveId);

            RefreshBuildingIndicators();
            RefreshPlotMarkers(phase);
        }

        private void BindHudHelp()
        {
            BindHudHelp(coinsText?.transform.parent as RectTransform, () => "Coins pay for building upgrades and new areas.");
            BindHudHelp(energyText?.transform.parent as RectTransform, () => "Spend Energy to briefly speed up one building during a wave.");
            BindHudHelp(resortValueText?.transform.parent as RectTransform, ExplainProgression);
            BindHudHelp(TabletTarget, ExplainWaveStatus, () => navigation != null && navigation.ToggleWaveTablet(TabletTarget));
            BindHudHelp(vipEntry?.transform as RectTransform, () => "VIP visits are planned for a later version.");
        }

        private string ExplainProgression()
        {
            const string explanation = "Resort Value measures resort progress. Reputation unlocks content eligibility.";
            var milestone = gameplay.NextReputationMilestone;
            if (!milestone.HasValue) return explanation;
            var label = string.IsNullOrWhiteSpace(milestone.Value.Label) ? milestone.Value.Id : milestone.Value.Label;
            return explanation + "\nNext milestone: " + label + " at " + ResortUiText.Number(milestone.Value.Threshold) + " Reputation.";
        }

        private void BindHudHelp(RectTransform target, Func<string> explanation, Func<bool> openWindow = null)
        {
            if (target == null || !target.TryGetComponent<Image>(out var background)) return;
            if (!target.TryGetComponent<Button>(out var button))
            {
                button = target.gameObject.AddComponent<Button>();
                button.targetGraphic = background;
            }
            background.raycastTarget = true;
            UnityAction showHelp = () =>
            {
                if (openWindow?.Invoke() != true)
                    HudHelpRequested?.Invoke(target, explanation());
            };
            button.onClick.AddListener(showHelp);
            hudHelpBindings.Add((button, showHelp));
        }

        private string ExplainWaveStatus()
        {
            if (gameplay.IsAwaitingWaveResume) return "Your wave is saved. Tap Resume Wave to keep serving guests.";
            switch (gameplay.CurrentPhase)
            {
                case GamePhase.AWAITING_WAVE:
                    var forecast = gameplay.NextWaveForecast;
                    return forecast.HasWave
                        ? ResortUiText.Number(forecast.DemandTotal) + " service needs are expected in the next wave."
                        : "You've finished all the guest waves.";
                case GamePhase.WAVE_INCOMING:
                    return "The boat is bringing guests. Open the tablet to follow their needs.";
                case GamePhase.WAVE_ACTIVE:
                    return "A wave is in progress. Open the tablet to see what guests still need.";
                default:
                    return "This label shows the current status of your guest wave.";
            }
        }

        private string StatusFor(GamePhase phase, WaveForecast forecast)
        {
            if (!gameplay.IsConfigured) return "NOT READY";
            switch (phase)
            {
                case GamePhase.AWAITING_WAVE:
                    // The wave number lives on the Start button; the pill only fits the forecast.
                    return forecast.HasWave ? "NEXT: " + ResortUiText.Number(forecast.DemandTotal) + " NEEDS"
                        : "ALL " + gameplay.TotalWaves + " WAVES DONE";
                case GamePhase.WAVE_INCOMING:
                case GamePhase.WAVE_ACTIVE:
                case GamePhase.WAVE_PAUSED:
                case GamePhase.WAVE_RESOLVING:
                    return LiveStatus();
                case GamePhase.WAVE_COMPLETE: return "WAVE COMPLETE";
                case GamePhase.UPGRADE: return "TIME TO UPGRADE";
                default: return "WAVE IN PROGRESS";
            }
        }

        private string LiveStatus()
        {
            var (served, total) = gameplay.ReadWaveServiceProgress();
            return total <= 0 ? "LIVE"
                : "LIVE: " + ResortUiText.Number(served) + "/" + ResortUiText.Number(total) + " SERVED";
        }

        private void InitializePlotMarkers()
        {
            if (unlockAreaButton == null || unlockAreaMarker == null) return;
            var useOriginal = true;
            foreach (var plot in plots ?? Array.Empty<PlotMarkerTarget>())
            {
                if (plot == null || plot.Plot == null) continue;
                if (plot.Button == null)
                {
                    plot.Button = useOriginal ? unlockAreaButton : Instantiate(unlockAreaButton, unlockAreaButton.transform.parent);
                    plot.Button.name = plot.Building + " Purchase Marker";
                    TryStyleMarker(plot.Button, true, out _, out _, out _);
                    var marker = plot.Button.GetComponent<WorldAnchoredUiMarker>();
                    marker.Configure(plot.Plot, unlockAreaMarker.worldCamera, unlockAreaMarker.targetCanvas, unlockAreaMarker.worldOffset);
                    plot.Button.onClick.AddListener(() =>
                    {
                        if (isActiveAndEnabled) navigation?.OpenAreaUnlock(plot.Building);
                    });
                }
                useOriginal = false;
            }
        }

        internal void SetBuildingMarkersHidden(bool hidden)
        {
            if (buildingMarkersHidden == hidden) return;
            buildingMarkersHidden = hidden;
            if (gameplay == null) return;
            RefreshPlotMarkers(gameplay.CurrentPhase);
            RefreshBuildingIndicators();
        }

        private void RefreshPlotMarkers(GamePhase phase)
        {
            availableArea = null;
            foreach (var plot in plots ?? Array.Empty<PlotMarkerTarget>())
            {
                if (plot?.Button == null) continue;
                var show = false;
                if (phase == GamePhase.AWAITING_WAVE)
                {
                    foreach (var building in gameplay.Buildings)
                        if (building.BuildingId == plot.Building && building.IsEligible && !building.IsOwned)
                        {
                            show = true;
                            break;
                        }
                }
                plot.Button.gameObject.SetActive(show && !buildingMarkersHidden);
                if (show) availableArea ??= plot.Building;
            }
        }

        private void InitializeBuildingIndicators()
        {
            waveNeeds = FindAnyObjectByType<WaveNeedsPresenter>(FindObjectsInactive.Include);
            if (waveNeeds != null) waveNeeds.IslandWaveProgressChanged += RefreshBuildingIndicators;
            foreach (BuildingId building in Enum.GetValues(typeof(BuildingId)))
            {
                var marker = WorkerMarker(building);
                if (marker == null || buildingIndicators.ContainsKey(building)) continue;
                var button = marker.GetComponent<Button>();
                if (!TryStyleMarker(button, false, out var label, out var face, out var rim)) continue;

                var footprint = LearningUi.Rect(marker, "Worker Badge Footprint");
                LearningUi.Place(footprint, Vector2.one, Vector2.one * .5f, -8f, -8f, 60f, 60f);
                footprint.gameObject.SetActive(false);
                var badge = LearningUi.Rect(footprint, "Worker Badge");
                LearningUi.Place(badge, Vector2.one * .5f, Vector2.one * .5f, 0f, 0f, 42f, 42f);
                var badgeImage = badge.gameObject.AddComponent<Image>();
                badgeImage.sprite = face.GetComponent<Image>().sprite;
                badgeImage.preserveAspect = true;
                badgeImage.raycastTarget = false;
                ConfigureMarkerRim(badgeImage, 2f);
                var workerFace = badge.gameObject.AddComponent<BuildingIndicatorGradient>();
                var count = LearningUi.Rect(badge, "Building Worker Count").gameObject.AddComponent<TextMeshProUGUI>();
                count.font = label.font;
                count.fontStyle = label.fontStyle;
                ConfigureMarkerText(count, 20f, 2f);

                var feedback = LearningUi.Rect(marker, "Worker Assignment Feedback");
                LearningUi.Place(feedback, Vector2.one * .5f, Vector2.one * .5f, 0f, 62f, 72f, 44f);
                var feedbackCanvas = feedback.gameObject.AddComponent<CanvasGroup>();
                feedbackCanvas.blocksRaycasts = false;
                feedbackCanvas.interactable = false;
                var feedbackText = LearningUi.Rect(feedback, "Worker Assignment Text").gameObject.AddComponent<TextMeshProUGUI>();
                feedbackText.font = label.font;
                feedbackText.fontStyle = label.fontStyle;
                ConfigureMarkerText(feedbackText, 32f, 0f);
                var feedbackShadow = feedbackText.gameObject.AddComponent<Shadow>();
                feedbackShadow.effectColor = LearningUi.Cream;
                feedbackShadow.effectDistance = new Vector2(2f, -2f);
                feedback.gameObject.SetActive(false);

                buildingIndicators.Add(building, new BuildingIndicator
                {
                    Button = button, Anchor = marker.GetComponent<WorldAnchoredUiMarker>(),
                    Label = label, Face = face, Rim = rim,
                    WorkerBadgeFootprint = footprint.gameObject, WorkerBadge = badge,
                    WorkerFace = workerFace, WorkerCount = count,
                    WorkerFeedback = feedback, WorkerFeedbackCanvas = feedbackCanvas,
                    WorkerFeedbackText = feedbackText
                });
            }
        }

        private static bool TryStyleMarker(Button button, bool isPurchase, out TextMeshProUGUI label,
            out BuildingIndicatorGradient gradient, out Outline rim)
        {
            label = button != null ? button.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            gradient = null;
            rim = null;
            if (label == null || button.targetGraphic is not Image face) return false;

            var marker = (RectTransform)button.transform;
            marker.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 78f);
            marker.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 78f);
            marker.parent.SetAsFirstSibling();
            ConfigureMarkerText(label, isPurchase ? 39f : 27f, 8f);
            if (!isPurchase) face = CreateBuildingMarkerFace(button, face);
            rim = ConfigureMarkerRim(face, 2.5f);
            gradient = face.GetComponent<BuildingIndicatorGradient>();
            if (gradient == null) gradient = face.gameObject.AddComponent<BuildingIndicatorGradient>();
            SetMarkerFace(gradient, ServiceIdle);
            return true;
        }

        private static Image CreateBuildingMarkerFace(Button button, Image hitArea)
        {
            // Keep the hit area, occupancy label, and worker badge fixed while the face pulses.
            var rect = LearningUi.Rect(button.transform, "Building Marker Face");
            LearningUi.Fill(rect);
            rect.SetAsFirstSibling();
            var face = rect.gameObject.AddComponent<Image>();
            face.sprite = hitArea.sprite;
            face.type = hitArea.type;
            face.preserveAspect = hitArea.preserveAspect;
            face.color = hitArea.color;
            face.raycastTarget = false;
            hitArea.color = Color.clear;
            button.targetGraphic = face;
            return face;
        }

        private static Outline ConfigureMarkerRim(Image face, float width)
        {
            var rim = face.GetComponent<Outline>();
            if (rim == null) rim = face.gameObject.AddComponent<Outline>();
            rim.effectColor = MarkerRim;
            rim.effectDistance = new Vector2(width, -width);
            return rim;
        }

        private static void ConfigureMarkerText(TextMeshProUGUI label, float size, float inset)
        {
            LearningUi.Fill(label.rectTransform, inset, inset, inset, inset);
            label.enableAutoSizing = false;
            label.fontSize = size;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.alignment = TextAlignmentOptions.Center;
            label.color = LearningUi.Ink;
            label.raycastTarget = false;
        }

        private static void SetMarkerFace(BuildingIndicatorGradient gradient, Color tint) =>
            gradient.SetColors(Color.Lerp(Color.white, tint, .28f), tint);

        private void LateUpdate()
        {
            foreach (var view in buildingIndicators.Values)
                RefreshWorkerBadgeVisibility(view);
        }

        private void RefreshWorkerBadgeVisibility(BuildingIndicator view)
        {
            var camera = view.Anchor != null ? view.Anchor.worldCamera : null;
            var show = view.Button.isActiveAndEnabled && camera != null && camera.orthographic
                && camera.orthographicSize <= indicatorDetailsZoomSize;
            if (view.WorkerBadgeFootprint.activeSelf != show)
                view.WorkerBadgeFootprint.SetActive(show);
        }

        private void RefreshBuildingIndicators()
        {
            var waveInProgress = IsLiveWavePhase();
            var live = waveInProgress && !gameplay.IsAwaitingWaveResume;
            var snapshot = live ? waveNeeds?.IslandWaveProgress : null;
            var needs = snapshot?.WaveId == gameplay.CurrentWaveId ? snapshot.Needs : null;
            // A restored wave has occupied seats even before the live tablet can be opened.
            var serviceFlows = waveInProgress && needs == null ? gameplay.ReadWaveOccupancy() : null;
            var assignments = gameplay.CurrentWorkerAssignments;
            var now = Time.unscaledTime;
            foreach (var building in gameplay.Buildings)
            {
                if (!buildingIndicators.TryGetValue(building.BuildingId, out var view)) continue;
                var visible = building.IsOwned && !(islandArt != null && islandArt.IsUnderConstruction(building.BuildingId));
                view.Button.gameObject.SetActive(visible && !buildingMarkersHidden);
                RefreshWorkerBadgeVisibility(view);
                if (!visible)
                {
                    view.HasTint = false;
                    view.WorkerPulseAt = float.NegativeInfinity;
                    view.WorkerFeedbackPending = false;
                    view.WorkerFeedbackAt = float.NegativeInfinity;
                    view.WorkerFeedback.gameObject.SetActive(false);
                    view.WorkerBadge.localScale = Vector3.one;
                    view.Face.transform.localScale = Vector3.one;
                    continue;
                }

                var workers = 0;
                foreach (var assignment in assignments)
                    if (assignment.BuildingId == building.BuildingId) workers++;

                NeedStatusSnapshot? need = null;
                if (needs != null)
                    foreach (var service in needs)
                        if (service.BuildingId == building.BuildingId) { need = service; break; }

                var capacity = need?.Capacity ?? building.Capacity;
                var occupied = need?.InService ?? 0;
                if (serviceFlows != null)
                    foreach (var flow in serviceFlows)
                    {
                        if (flow.Building != building.BuildingId) continue;
                        occupied = flow.Occupied;
                        capacity = flow.Capacity;
                        break;
                    }
                if (view.Workers != workers)
                {
                    view.WorkerCount.SetText("{0}", workers);
                    view.Workers = workers;
                }
                if (view.Occupied != occupied || view.Capacity != capacity)
                {
                    view.Label.SetText("{0}/{1}", occupied, capacity);
                    view.Occupied = occupied;
                    view.Capacity = capacity;
                }

                var status = MarkerStatusFor(live, need?.Status, workers, occupied, capacity, need?.Waiting ?? 0);
                var tint = status == MarkerStatus.Inactive && workers == 0 ? (Color)ServiceGray : ServiceTint(status);
                if (!view.HasTint || status != view.Status || view.TintTo != tint)
                {
                    var snap = !view.HasTint || view.Status == MarkerStatus.Bottleneck;
                    view.TintFrom = snap ? tint : view.CurrentTint;
                    view.TintTo = tint;
                    view.TintChangedAt = now;
                    view.Status = status;
                    view.HasTint = true;
                }
                AnimateBuildingIndicator(view, now, ReduceIndicatorMotion);
            }
        }

        private static void AnimateBuildingIndicator(BuildingIndicator view, float now, bool reducedMotion)
        {
            var blend = reducedMotion ? 1f : Mathf.Clamp01((now - view.TintChangedAt) / .3f);
            view.CurrentTint = Color.Lerp(view.TintFrom, view.TintTo, Mathf.SmoothStep(0f, 1f, blend));
            SetMarkerFace(view.Face, view.CurrentTint);
            SetMarkerFace(view.WorkerFace, view.Workers == 0 ? ServiceGray : view.CurrentTint);

            var warning = view.Status == MarkerStatus.Bottleneck;
            Color rim = warning ? WarningRim : MarkerRim;
            var width = warning ? 3f : 2.5f;
            if (view.Rim.effectColor != rim) view.Rim.effectColor = rim;
            var distance = new Vector2(width, -width);
            if (view.Rim.effectDistance != distance) view.Rim.effectDistance = distance;

            var scale = 1f;
            if (warning && !reducedMotion)
            {
                var cycle = (now - view.TintChangedAt) * (2f * Mathf.PI / WarningPulsePeriod);
                scale += WarningPulseAmplitude * (.5f - .5f * Mathf.Cos(cycle));
            }
            view.Face.transform.localScale = Vector3.one * scale;

            var workerScale = reducedMotion ? 1f : WorkerPulseScale(now - view.WorkerPulseAt, view.WorkerPulseFrom);
            view.WorkerBadge.localScale = Vector3.one * workerScale;
        }

        private static void AnimateWorkerFeedback(BuildingIndicator view, float now, bool reducedMotion)
        {
            if (!view.WorkerFeedback.gameObject.activeSelf) return;
            var elapsed = now - view.WorkerFeedbackAt;
            if (elapsed >= WorkerFeedbackDuration)
            {
                view.WorkerFeedback.gameObject.SetActive(false);
                return;
            }
            var progress = Mathf.Clamp01(elapsed / WorkerFeedbackDuration);
            var rise = reducedMotion ? 0f : Mathf.SmoothStep(0f, 22f, progress);
            view.WorkerFeedback.anchoredPosition = new Vector2(0f, 62f + rise);
            view.WorkerFeedbackCanvas.alpha = Mathf.Min(1f, (1f - progress) * 2f);
            view.WorkerFeedback.localScale = Vector3.one;
        }

        private static float WorkerPulseScale(float elapsed, float from)
        {
            const float rise = .10f;
            const float duration = .42f;
            const float peak = 1.28f;
            return elapsed < rise
                ? Mathf.SmoothStep(from, peak, elapsed / rise)
                : Mathf.SmoothStep(peak, 1f, (elapsed - rise) / (duration - rise));
        }

        private static MarkerStatus MarkerStatusFor(bool live, NeedServiceStatus? status, int workers,
            int occupied, int capacity, int waiting)
        {
            if (live && status == NeedServiceStatus.BOTTLENECK) return MarkerStatus.Bottleneck;
            if (live && status == NeedServiceStatus.RECOVERING) return MarkerStatus.Recovering;
            if (workers == 0 || !live || !status.HasValue || status == NeedServiceStatus.SATISFIED)
                return MarkerStatus.Inactive;
            return capacity > 0 && occupied >= capacity && waiting == 0 ? MarkerStatus.Full : MarkerStatus.Normal;
        }

        private static Color ServiceTint(MarkerStatus status) => status switch
        {
            MarkerStatus.Bottleneck => ServiceRed,
            MarkerStatus.Recovering => ServiceBlue,
            MarkerStatus.Full => ServiceYellow,
            MarkerStatus.Normal => ServiceGreen,
            _ => ServiceIdle
        };

        private void StartWave()
        {
            // Also guard programmatic onClick invocations while the modal owns input.
            if (StartWaveLocked || buildingInfo != null && buildingInfo.isActiveAndEnabled
                || navigation != null && (navigation.IsAreaUnlockOpen || navigation.IsWaveForecastOpen)) return;
            var command = gameplay.IsAwaitingWaveResume ? gameplay.TryResumeWave() : gameplay.TryStartWave();
            if (command.Succeeded) return;
            Debug.LogWarning(command.Message);
            CommandFailed.Invoke(command.Message);
        }

        public void RefreshWaveStartAvailability()
        {
            if (navigation == null) navigation = FindAnyObjectByType<ResortUiStateCoordinator>();
            if (startWaveButton != null)
                startWaveButton.interactable = navigation == null || !navigation.IsAreaUnlockOpen;
        }

        internal void RefreshStartWaveVisibility()
        {
            if (startWaveButton == null) return;
            var show = hasWaveAction && !StartWaveLocked && (buildingInfo == null || !buildingInfo.isActiveAndEnabled);
            if (!show)
            {
                SetTutorialStartWavePulse(false);
                EndWaveButtonEntrance();
            }
            if (startWaveButton.gameObject.activeSelf != show)
                startWaveButton.gameObject.SetActive(show);
        }

        internal void SetIntroductionHudHidden(bool hidden)
        {
            if (introductionHud == null)
            {
                if (!hidden) return;
                introductionHud = gameObject.AddComponent<CanvasGroup>();
            }
            introductionHud.alpha = hidden ? 0f : 1f;
            introductionHud.interactable = !hidden;
            introductionHud.blocksRaycasts = !hidden;
        }

        internal void SetTutorialResourcesHidden(bool hidden)
        {
            if (resourcesBar == null && coinsText != null)
            {
                var bar = coinsText.transform.parent?.parent;
                if (bar != null && bar.name == "ResourcesBar") resourcesBar = bar.gameObject;
            }

            if (resourcesBar != null && resourcesBar.activeSelf == hidden)
                resourcesBar.SetActive(!hidden);
        }

        internal void RevealTutorialStartWave(bool reduceMotion)
        {
            RefreshStartWaveVisibility();
            if (reduceMotion || startWaveButton == null || !startWaveButton.gameObject.activeInHierarchy) return;
            if (waveButtonAppearance == null && !startWaveButton.TryGetComponent(out waveButtonAppearance))
                waveButtonAppearance = startWaveButton.gameObject.AddComponent<CanvasGroup>();
            waveButtonRestScale = StartWaveTarget.localScale;
            waveButtonEntranceAt = Time.unscaledTime;
            Update();
        }

        internal void SetTutorialStartWaveHandRoom(bool enabled)
        {
            var target = StartWaveTarget;
            if (target == null || startWaveHandRoom == enabled) return;
            startWaveHandRoom = enabled;
            var position = target.anchoredPosition;
            if (enabled)
            {
                startWaveOriginalY = position.y;
                var artworkInset = target.rect.height * TutorialOverlayView.StartWaveArtworkBottom;
                position.y = Mathf.Max(position.y, TutorialOverlayView.StartWaveHandHeight + 40f - artworkInset);
            }
            else position.y = startWaveOriginalY;
            target.anchoredPosition = position;
        }

        internal void SetTutorialStartWavePulse(bool enabled)
        {
            if (enabled == (waveButtonPulseAt >= 0f)) return;
            if (enabled)
            {
                if (StartWaveTarget == null || !StartWaveTarget.gameObject.activeInHierarchy) return;
                if (waveButtonEntranceAt < 0f) waveButtonRestScale = StartWaveTarget.localScale;
                waveButtonPulseAt = Time.unscaledTime;
            }
            else
            {
                waveButtonPulseAt = -1f;
                if (waveButtonEntranceAt < 0f && StartWaveTarget != null)
                    StartWaveTarget.localScale = waveButtonRestScale;
            }
        }

        internal void SetTutorialStartWavePress(float amount) => waveButtonPress = amount;

        private void Update()
        {
            UpdateLiveButtonPulse();
            var now = Time.unscaledTime;
            var reducedMotion = ReduceIndicatorMotion;
            foreach (var view in buildingIndicators.Values)
            {
                if (!view.Button.isActiveAndEnabled) continue;
                if (view.HasTint) AnimateBuildingIndicator(view, now, reducedMotion);
                if (view.WorkerFeedbackPending && (navigation == null || !navigation.IsWorkerAllocationOpen))
                    StartWorkerFeedback(view, now, reducedMotion);
                AnimateWorkerFeedback(view, now, reducedMotion);
            }
            if (gameplay != null && !gameplay.IsAwaitingWaveResume && Time.unscaledTime >= nextLiveStatusRefresh
                && gameplay.CurrentPhase is GamePhase.WAVE_INCOMING or GamePhase.WAVE_ACTIVE or GamePhase.WAVE_RESOLVING)
            {
                nextLiveStatusRefresh = Time.unscaledTime + .25f;
                SetText(statusText, LiveStatus());
            }

            if (waveButtonEntranceAt < 0f)
            {
                if (waveButtonPulseAt < 0f) return;
                var elapsed = Time.unscaledTime - (waveButtonPulseAt + StartWaveEntranceDuration);
                var cycle = Mathf.Max(0f, elapsed) * (2f * Mathf.PI / 1.35f);
                var pulse = 1f + .055f * (1f - Mathf.Cos(cycle)) * .5f;
                StartWaveTarget.localScale = waveButtonRestScale * Mathf.Lerp(pulse, .96f, waveButtonPress);
                return;
            }
            var time = Mathf.Clamp01((Time.unscaledTime - waveButtonEntranceAt) / StartWaveEntranceDuration);
            if (time >= 1f)
            {
                EndWaveButtonEntrance();
                return;
            }
            waveButtonAppearance.alpha = Mathf.SmoothStep(0f, 1f, time * 1.7f);
            var scale = time < .66f
                ? Mathf.SmoothStep(.84f, 1.045f, time / .66f)
                : Mathf.SmoothStep(1.045f, 1f, (time - .66f) / .34f);
            StartWaveTarget.localScale = waveButtonRestScale * scale;
        }

        private void OnBoatArrived() => UpdateLiveButtonPulse();

        private void OnLiveTabletOpening()
        {
            if (liveTablet == null || liveTablet.IsForecast || navigation != null && navigation.IsPreviewOverrideActive
                || !IsLiveWavePhase()) return;
            var waveId = gameplay.CurrentWaveId;
            if (waveId == 0) return;
            if (livePulseWaveId != waveId) ResetLiveButtonPulse();
            livePulseWaveId = waveId;
            liveTabletOpenedThisWave = true;
            ResetLiveButtonScale();
        }

        private bool IsLiveWavePhase() => gameplay != null && gameplay.CurrentPhase is
            GamePhase.WAVE_INCOMING or GamePhase.WAVE_ACTIVE or GamePhase.WAVE_PAUSED or GamePhase.WAVE_RESOLVING;

        private void UpdateLiveButtonPulse()
        {
            var target = TabletTarget;
            if (target == null || gameplay == null) return;
            if (!IsLiveWavePhase())
            {
                if (livePulseWaveId != 0) ResetLiveButtonPulse();
                return;
            }

            var waveId = gameplay.CurrentWaveId;
            if (waveId == 0) return;
            if (livePulseWaveId != waveId)
            {
                ResetLiveButtonPulse();
                livePulseWaveId = waveId;
            }

            if (liveTablet != null && liveTablet.IsOpen && !liveTablet.IsForecast
                && (navigation == null || !navigation.IsPreviewOverrideActive))
                liveTabletOpenedThisWave = true;
            if (!livePulseStarted && !liveTabletOpenedThisWave && boatArrival != null && boatArrival.HasArrived)
            {
                livePulseStarted = true;
                livePulseElapsed = 0f;
            }

            if (!livePulseStarted || liveTabletOpenedThisWave || gameplay.CurrentPhase == GamePhase.WAVE_PAUSED
                || pauseMenu != null && pauseMenu.IsPaused || liveTablet != null && liveTablet.ReducedMotion
                || navigation != null && navigation.IsPreviewOverrideActive || DebugModalState.BlocksInput)
            {
                ResetLiveButtonScale();
                return;
            }

            livePulseElapsed += Time.unscaledDeltaTime;
            var cycle = livePulseElapsed * (2f * Mathf.PI / 1.35f);
            target.localScale = liveButtonRestScale * (1f + .08f * (.5f - .5f * Mathf.Cos(cycle)));
        }

        private void ResetLiveButtonPulse()
        {
            livePulseWaveId = 0;
            livePulseStarted = false;
            liveTabletOpenedThisWave = false;
            livePulseElapsed = 0f;
            ResetLiveButtonScale();
        }

        private void ResetLiveButtonScale()
        {
            if (TabletTarget != null) TabletTarget.localScale = liveButtonRestScale;
        }

        private void EndWaveButtonEntrance()
        {
            if (waveButtonEntranceAt < 0f) return;
            waveButtonEntranceAt = -1f;
            if (waveButtonAppearance != null) waveButtonAppearance.alpha = 1f;
            if (StartWaveTarget != null) StartWaveTarget.localScale = waveButtonRestScale;
        }

        private void BindBuildingMarker(Button marker, BuildingId building)
        {
            if (marker == null) return;
            UnityAction open = () => OpenBuildingMarker(building);
            marker.onClick.AddListener(open);
            buildingMarkerBindings.Add((marker, open));
        }

        private void OpenBuildingMarker(BuildingId building)
        {
            if (buildingSelection == null) buildingSelection = FindAnyObjectByType<BuildingSelectionController>();
            buildingSelection?.TapBuilding(building);
        }

        private static void SetText(TextMeshProUGUI label, string value)
        {
            if (label != null) label.text = value;
        }
    }
}
