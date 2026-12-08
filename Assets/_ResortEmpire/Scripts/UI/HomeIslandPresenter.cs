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
        [SerializeField] private Sprite indicatorWorkerIcon;
        [SerializeField] private Sprite indicatorCapacityIcon;
        [SerializeField] private Sprite indicatorQueueIcon;
        [SerializeField] private Sprite indicatorVacancyIcon;
        [SerializeField] private Sprite indicatorCapacityWarningIcon;
        [SerializeField] private Sprite indicatorRecoveryIcon;
        [SerializeField] private Button unlockAreaButton;
        [SerializeField] private WorldAnchoredUiMarker unlockAreaMarker;
        [SerializeField] private PlotMarkerTarget[] plots;
        public UnityEvent<string> CommandFailed = new UnityEvent<string>();
        internal event Action<RectTransform, string> HudHelpRequested;
        private readonly List<(Button Button, UnityAction ShowHelp)> hudHelpBindings =
            new List<(Button, UnityAction)>();
        private readonly List<(Button Button, UnityAction Open)> buildingMarkerBindings = new();
        private readonly Dictionary<BuildingId, BuildingIndicator> buildingIndicators = new();
        private readonly List<WorldAnchoredUiMarker> positionedIndicators = new();
        private readonly List<Rect> positionedIndicatorBounds = new();
        private readonly List<RectTransform> indicatorObstacles = new();
        private int tabletObstacleIndex;
        private WaveNeedsPresenter waveNeeds;
        private float nextIndicatorRefresh;

        private sealed class BuildingIndicator
        {
            public Button Button;
            public TextMeshProUGUI Label;
            public string Letter;
            public BuildingIndicatorGradient Face;
            public BuildingIndicatorGradient Detail;
            public bool IdleAutoSize;
            public float IdleFontSize;
            public float IdleMinSize;
            public float IdleMaxSize;
            public Image WorkerIcon;
            public Image VacancyIcon;
            public TextMeshProUGUI WorkerCount;
            public Image ServiceIcon;
            public Image CapacityWarning;
            public Image Recovery;
            public TextMeshProUGUI Service;
            public int Workers = -1;
            public int Occupied = -1;
            public int Capacity = -1;
            public int Waiting = -1;
            public bool CapacityBottleneck;
            public bool Recovering;
            public Color TintFrom;
            public Color TintTo;
            public Color CurrentTint;
            public float TintChangedAt;
            public bool HasTint;
            public float OccupancyChangedAt = float.NegativeInfinity;
            public float StaffingChangedAt = float.NegativeInfinity;
            public float DetailChangedAt = float.NegativeInfinity;
        }

        private const float IndicatorColorDuration = .38f;
        private const float IndicatorTextDuration = .24f;
        private const float IndicatorScale = 1.12f;
        private static readonly Color32 ServiceGreen = new(155, 214, 186, 255);
        private static readonly Color32 ServiceYellow = new(239, 209, 137, 255);
        private static readonly Color32 ServiceRed = new(237, 167, 162, 255);
        private static readonly Color32 ServiceOrange = new(240, 191, 142, 255);
        private static readonly Color32 ServiceGray = new(197, 209, 213, 255);
        private static readonly Color32 ServiceIdle = new(255, 231, 184, 255);
        private static readonly Color32 WorkerVacantInk = new(74, 91, 101, 255);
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
        private float nextLiveStatusRefresh;
        private BoatArrivalSignal boatArrival;
        private TouristVisualSpawner touristSpawner;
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
        internal BuildingId? AvailableArea { get; private set; }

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
            touristSpawner = FindAnyObjectByType<TouristVisualSpawner>(FindObjectsInactive.Include);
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
            gameplay.BuildingsChanged += HandleBuildingsChanged;
            gameplay.WorkerAssignmentChanged += HandleWorkerAssignmentChanged;
            gameplay.WaveResultReady += HandleWaveResultReady;
            if (buildingInfo != null)
            {
                buildingInfo.Opened += HandleBuildingInfoOpened;
                buildingInfo.Closed += RefreshStartWaveVisibility;
            }
            if (startWaveButton != null) startWaveButton.onClick.AddListener(StartWave);
            InitializePlotMarkers();
            BindBuildingMarker(WorkerMarker(BuildingId.Reception)?.GetComponent<Button>(), BuildingId.Reception);
            BindBuildingMarker(WorkerMarker(BuildingId.Restaurant)?.GetComponent<Button>(), BuildingId.Restaurant);
            BindBuildingMarker(WorkerMarker(BuildingId.BeachBar)?.GetComponent<Button>(), BuildingId.BeachBar);
            BindBuildingMarker(poolWorkerMarker, BuildingId.Pool);
            BindBuildingMarker(bungalowsWorkerMarker, BuildingId.Bungalows);
            InitializeBuildingIndicators();
            Refresh();
            UpdateLiveButtonPulse();
        }

        // Bootstrap Awake may run after this OnEnable; Start sees the configured runtime.
        private void Start() => Refresh();

        private void OnDisable()
        {
            if (boatArrival != null) boatArrival.Arrived -= OnBoatArrived;
            if (liveTablet != null) liveTablet.Opening -= OnLiveTabletOpening;
            ResetLiveButtonScale();
            SetIntroductionHudHidden(false);
            SetTutorialStartWavePulse(false);
            SetTutorialStartWaveHandRoom(false);
            EndWaveButtonEntrance();
            if (gameplay == null) return;
            foreach (var binding in hudHelpBindings)
                if (binding.Button != null) binding.Button.onClick.RemoveListener(binding.ShowHelp);
            hudHelpBindings.Clear();
            gameplay.StateChanged -= HandleStateChanged;
            gameplay.ResourcesChanged -= HandleResourcesChanged;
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
        private void HandleBuildingsChanged(IReadOnlyList<BuildingStateSnapshot> buildings) => Refresh();
        private void HandleWorkerAssignmentChanged(WorkerAssignmentChange change) => RefreshBuildingIndicators();
        private void HandleWaveResultReady(WaveResult result) => Refresh();
        private void HandleBuildingInfoOpened(BuildingId _) => RefreshStartWaveVisibility();

        private void Refresh()
        {
            if (gameplay == null) return;
            var resources = gameplay.Resources;
            SetText(coinsText, ResortUiText.Number(resources.Coins));
            SetText(energyText, ResortUiText.Number(resources.Energy));
            SetText(resortValueText, "Resort Value: " + ResortUiText.Number(resources.ResortValue));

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
            BindHudHelp(resortValueText?.transform.parent as RectTransform, () => "Resort Value measures your progress. It grows when you claim wave rewards.");
            BindHudHelp(TabletTarget, ExplainWaveStatus, () => navigation != null && navigation.ToggleWaveTablet(TabletTarget));
            BindHudHelp(vipEntry?.transform as RectTransform, () => "VIP visits are planned for a later version.");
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

        private void RefreshPlotMarkers(GamePhase phase)
        {
            AvailableArea = null;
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
                plot.Button.gameObject.SetActive(show);
                if (show) AvailableArea ??= plot.Building;
            }
        }

        private void InitializeBuildingIndicators()
        {
            waveNeeds = FindAnyObjectByType<WaveNeedsPresenter>(FindObjectsInactive.Include);
            ResolveIndicatorArtwork();
            var menu = FindAnyObjectByType<ReturnToMainMenuButton>(FindObjectsInactive.Include);
            indicatorObstacles.Clear();
            indicatorObstacles.AddRange(new[]
            {
                coinsText?.transform.parent as RectTransform,
                energyText?.transform.parent as RectTransform,
                resortValueText?.transform.parent as RectTransform,
                TabletTarget,
                StartWaveTarget,
                menu?.transform as RectTransform
            });
            tabletObstacleIndex = indicatorObstacles.Count;
            indicatorObstacles.Add(null);
            foreach (var plot in plots ?? Array.Empty<PlotMarkerTarget>())
                if (plot?.Button != null)
                    indicatorObstacles.Add(plot.Button.transform as RectTransform);
            var skin = FindAnyObjectByType<LearningUi>(FindObjectsInactive.Include);
            foreach (var id in Enum.GetValues(typeof(BuildingId)))
            {
                var building = (BuildingId)id;
                var marker = WorkerMarker(building);
                if (marker == null || buildingIndicators.ContainsKey(building)) continue;
                var button = marker.GetComponent<Button>();
                var label = marker.GetComponentInChildren<TextMeshProUGUI>(true);
                var face = button?.targetGraphic as Image;
                if (face == null) face = marker.GetComponent<Image>();
                if (button == null || label == null || face == null) continue;

                // Middle is the shared marker group. Top and Bottom draw after it on the existing HUD canvas.
                marker.parent.SetAsFirstSibling();
                marker.localScale *= IndicatorScale;
                var detail = skin != null ? skin.Surface(marker, "Building Service Detail", Color.white)
                    : LearningUi.Rect(marker, "Building Service Detail").gameObject.AddComponent<Image>();
                detail.raycastTarget = false;
                LearningUi.Place(detail.rectTransform, new Vector2(.5f, 0f), new Vector2(.5f, 1f), 0, 3, 116, 35);
                var rim = detail.gameObject.AddComponent<Outline>();
                rim.effectColor = new Color32(98, 62, 33, 155);
                rim.effectDistance = new Vector2(1f, -1.5f);

                var middleLeft = new Vector2(0f, .5f);
                var workerIcon = CreateIndicatorIcon(detail.transform, "Worker Icon", indicatorWorkerIcon,
                    middleLeft, 21, 0, 31);
                var vacancy = CreateIndicatorIcon(detail.transform, "Missing Worker Icon", indicatorVacancyIcon,
                    middleLeft, 32, -8, 15);
                vacancy.canvasRenderer.SetAlpha(0f);
                var count = CreateIndicatorLabel(detail.transform, label, "Building Worker Count", 22);
                LearningUi.Place(count.rectTransform, middleLeft, middleLeft, 39, 0, 19, 30);
                var serviceIcon = CreateIndicatorIcon(detail.transform, "Service Metric Icon", indicatorCapacityIcon,
                    middleLeft, 75, 0, 30);
                var service = CreateIndicatorLabel(detail.transform, label, "Building Service Count", 22);
                LearningUi.Fill(service.rectTransform, 91, 0, 3, 0);
                service.enableAutoSizing = true;
                service.fontSizeMin = 16f;
                service.fontSizeMax = 22f;
                var capacityWarning = CreateIndicatorIcon(marker, "Capacity Bottleneck Icon",
                    indicatorCapacityWarningIcon, new Vector2(.78f, .8f), 0, 0, 23);
                capacityWarning.canvasRenderer.SetAlpha(0f);
                var recovery = CreateIndicatorIcon(marker, "Queue Recovering Icon",
                    indicatorRecoveryIcon, new Vector2(.78f, .8f), 0, 0, 21);
                recovery.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -90f);
                recovery.color = LearningUi.Lagoon;
                recovery.canvasRenderer.SetAlpha(0f);

                buildingIndicators.Add(building, new BuildingIndicator
                {
                    Button = button, Label = label, Letter = label.text,
                    Face = face.gameObject.AddComponent<BuildingIndicatorGradient>(),
                    Detail = detail.gameObject.AddComponent<BuildingIndicatorGradient>(),
                    IdleAutoSize = label.enableAutoSizing, IdleFontSize = label.fontSize,
                    IdleMinSize = label.fontSizeMin, IdleMaxSize = label.fontSizeMax,
                    WorkerIcon = workerIcon, VacancyIcon = vacancy, WorkerCount = count,
                    ServiceIcon = serviceIcon, CapacityWarning = capacityWarning, Recovery = recovery, Service = service
                });
                label.raycastTarget = false;
                if (marker.TryGetComponent<WorldAnchoredUiMarker>(out var anchored))
                {
                    anchored.UseGroupedPlacement(detail.rectTransform);
                    positionedIndicators.Add(anchored);
                }
            }
        }

        private void ResolveIndicatorArtwork()
        {
            // These panels also provide the icon artwork when an already loaded scene has no new bindings yet.
            if (indicatorWorkerIcon == null) indicatorWorkerIcon = FindPanelIcon(buildingInfo, "Workers Icon");
            if (indicatorCapacityIcon == null) indicatorCapacityIcon = FindPanelIcon(buildingInfo, "CapacityIcon");
            if (indicatorQueueIcon == null)
                indicatorQueueIcon = FindPanelIcon(FindAnyObjectByType<WaveResultsPresenter>(FindObjectsInactive.Include), "WarningIcon");
            if (indicatorVacancyIcon == null)
                indicatorVacancyIcon = FindPanelIcon(FindAnyObjectByType<WorkerAllocationPresenter>(FindObjectsInactive.Include), "CloseButton");
            if (indicatorRecoveryIcon == null) indicatorRecoveryIcon = FindPanelIcon(buildingInfo, "CapacityArrow");
        }

        private static Sprite FindPanelIcon(Component panel, string iconName)
        {
            if (panel == null) return null;
            foreach (var image in panel.GetComponentsInChildren<Image>(true))
                if (image.name == iconName && image.sprite != null)
                    return image.sprite;
            return null;
        }

        private static Image CreateIndicatorIcon(Transform parent, string name, Sprite sprite,
            Vector2 anchor, float x, float y, float size)
        {
            var rect = LearningUi.Rect(parent, name);
            LearningUi.Place(rect, anchor, Vector2.one * .5f, x, y, size, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.enabled = sprite != null;
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI CreateIndicatorLabel(Transform parent, TextMeshProUGUI source, string name, float size)
        {
            var text = LearningUi.Rect(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = source.font;
            text.fontSize = size;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.alignment = TextAlignmentOptions.Center;
            text.color = LearningUi.Ink;
            text.raycastTarget = false;
            return text;
        }

        private void RefreshBuildingIndicators()
        {
            nextIndicatorRefresh = Time.unscaledTime + .2f;
            var live = IsLiveWavePhase() && !gameplay.IsAwaitingWaveResume;
            var snapshot = live ? waveNeeds?.IslandWaveProgress : null;
            foreach (var building in gameplay.Buildings)
            {
                if (!buildingIndicators.TryGetValue(building.BuildingId, out var view)) continue;
                view.Button.gameObject.SetActive(building.IsOwned);
                if (!building.IsOwned)
                {
                    view.HasTint = false;
                    continue;
                }

                var workers = 0;
                foreach (var assignment in gameplay.CurrentWorkerAssignments)
                    if (assignment.BuildingId == building.BuildingId) workers++;

                NeedStatusSnapshot? need = null;
                if (snapshot != null && snapshot.WaveId == gameplay.CurrentWaveId)
                    foreach (var service in snapshot.Needs)
                        if (service.BuildingId == building.BuildingId) { need = service; break; }

                var capacity = need?.Capacity ?? building.Capacity;
                var occupied = live ? need?.InService ?? -2 : -1;
                if (live && building.BuildingId == BuildingId.BeachBar && occupied >= 0
                    && touristSpawner != null && touristSpawner.SynchronizeWithService)
                    occupied = Mathf.Min(occupied, touristSpawner.VisibleBarSeatCount);
                if (live && building.BuildingId == BuildingId.Restaurant && occupied >= 0
                    && touristSpawner != null && touristSpawner.SynchronizeWithService
                    && touristSpawner.HasVisibleRestaurantSeats)
                    occupied = Mathf.Min(occupied, touristSpawner.VisibleRestaurantSeatCount);
                var waiting = need?.Waiting ?? -1;
                var tint = ServiceTint(live, need?.Status, workers, waiting);
                var now = Time.unscaledTime;
                var immediate = !view.HasTint || ReduceIndicatorMotion;
                if (immediate || (view.Workers == 0) != (workers == 0))
                    UpdateIndicatorBadge(view.VacancyIcon, workers == 0, immediate);
                if (view.Workers != workers)
                {
                    view.WorkerCount.SetText("{0}", workers);
                    if (view.HasTint) view.StaffingChangedAt = now;
                    view.Workers = workers;
                }
                var capacityBottleneck = need?.Status == NeedServiceStatus.BOTTLENECK && workers > 0;
                if (immediate || capacityBottleneck != view.CapacityBottleneck)
                {
                    view.CapacityBottleneck = capacityBottleneck;
                    UpdateIndicatorBadge(view.CapacityWarning, capacityBottleneck, immediate);
                }
                var recovering = need?.Status == NeedServiceStatus.RECOVERING;
                if (immediate || recovering != view.Recovering)
                {
                    view.Recovering = recovering;
                    UpdateIndicatorBadge(view.Recovery, recovering, immediate);
                }
                if (view.Occupied != occupied || view.Capacity != capacity)
                {
                    if (live && occupied >= 0) view.Label.SetText("{0}/{1}", occupied, capacity);
                    else if (live) view.Label.SetText("-/{0}", capacity);
                    else view.Label.text = view.Letter;
                    view.Label.enableAutoSizing = live || view.IdleAutoSize;
                    view.Label.fontSizeMin = live ? 16f : view.IdleMinSize;
                    view.Label.fontSizeMax = live ? 27f : view.IdleMaxSize;
                    view.Label.fontSize = live ? 27f : view.IdleFontSize;
                    if (view.HasTint) view.OccupancyChangedAt = now;
                    view.Occupied = occupied;
                }
                var serviceArt = live ? indicatorQueueIcon : indicatorCapacityIcon;
                if (view.ServiceIcon.sprite != serviceArt || view.Waiting != waiting || view.Capacity != capacity)
                {
                    view.ServiceIcon.sprite = serviceArt;
                    view.ServiceIcon.enabled = serviceArt != null;
                    if (!live) view.Service.SetText("{0}", capacity);
                    else if (waiting < 0) view.Service.text = "–";
                    else view.Service.SetText("{0}", waiting);
                    if (view.HasTint) view.DetailChangedAt = now;
                    view.Waiting = waiting;
                    view.Capacity = capacity;
                }
                if (!view.HasTint || view.TintTo != tint)
                {
                    view.TintFrom = view.HasTint ? view.CurrentTint : tint;
                    view.TintTo = tint;
                    view.TintChangedAt = now;
                    view.HasTint = true;
                }
                AnimateBuildingIndicator(view, now, ReduceIndicatorMotion);
            }
        }

        private static void UpdateIndicatorBadge(Image badge, bool visible, bool immediate)
        {
            var alpha = visible ? 1f : 0f;
            if (immediate) badge.canvasRenderer.SetAlpha(alpha);
            else badge.CrossFadeAlpha(alpha, IndicatorColorDuration, true);
        }

        private void LateUpdate()
        {
            if (positionedIndicators.Count == 0) return;
            indicatorObstacles[tabletObstacleIndex] = liveTablet != null ? liveTablet.VisibleTablet : null;
            positionedIndicatorBounds.Clear();
            foreach (var marker in positionedIndicators)
                if (marker != null)
                    marker.PlaceInGroup(indicatorObstacles, positionedIndicatorBounds);
        }

        private static void AnimateBuildingIndicator(BuildingIndicator view, float now, bool reducedMotion)
        {
            var blend = reducedMotion ? 1f : Mathf.Clamp01((now - view.TintChangedAt) / IndicatorColorDuration);
            view.CurrentTint = Color.Lerp(view.TintFrom, view.TintTo, Mathf.SmoothStep(0f, 1f, blend));
            view.Face.SetColors(Color.Lerp(Color.white, view.CurrentTint, .18f), view.CurrentTint);
            view.Detail.SetColors(Color.white, Color.Lerp(LearningUi.Cream, view.CurrentTint, .45f));

            view.Label.color = IndicatorTextColor(LearningUi.Ink, view.OccupancyChangedAt, now, reducedMotion);
            Color workerInk = view.Workers == 0 ? (Color)WorkerVacantInk : LearningUi.Ink;
            var workerColor = IndicatorTextColor(workerInk, view.StaffingChangedAt, now, reducedMotion);
            view.WorkerCount.color = workerColor;
            // Preserve the supplied icon artwork and animate only its opacity.
            view.WorkerIcon.color = new Color(1f, 1f, 1f, workerColor.a);
            view.Service.color = IndicatorTextColor(LearningUi.Ink, view.DetailChangedAt, now, reducedMotion);
        }

        private static Color IndicatorTextColor(Color ink, float changedAt, float now, bool reducedMotion)
        {
            var blend = reducedMotion ? 1f : Mathf.Clamp01((now - changedAt) / IndicatorTextDuration);
            // The new reading is always present. Its brief dim uses a smooth envelope instead of a hard fade-in.
            ink.a = 1f - .1f * Mathf.Sin(Mathf.PI * blend);
            return ink;
        }

        private static Color ServiceTint(bool live, NeedServiceStatus? status, int workers, int waiting)
        {
            if (!live) return workers == 0 ? ServiceGray : ServiceIdle;
            if (!status.HasValue || status == NeedServiceStatus.SATISFIED) return ServiceGray;
            if (status == NeedServiceStatus.BOTTLENECK) return ServiceRed;
            if (status == NeedServiceStatus.RECOVERING) return ServiceOrange;
            if (workers == 0) return ServiceGray;
            return waiting > 0 ? ServiceYellow : ServiceGreen;
        }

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
            if (gameplay != null && IsLiveWavePhase() && Time.unscaledTime >= nextIndicatorRefresh)
                RefreshBuildingIndicators();
            var now = Time.unscaledTime;
            var reducedMotion = ReduceIndicatorMotion;
            foreach (var view in buildingIndicators.Values)
                if (view.HasTint && view.Button.isActiveAndEnabled)
                    AnimateBuildingIndicator(view, now, reducedMotion);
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
