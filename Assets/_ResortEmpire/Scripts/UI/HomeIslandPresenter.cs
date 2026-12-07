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
        public UnityEvent<string> CommandFailed = new UnityEvent<string>();
        internal event Action<RectTransform, string> HudHelpRequested;
        private readonly List<(Button Button, UnityAction ShowHelp)> hudHelpBindings =
            new List<(Button, UnityAction)>();
        private readonly List<(Button Button, UnityAction Open)> buildingMarkerBindings = new();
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
            gameplay.BuildingsChanged += HandleBuildingsChanged;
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

            if (poolWorkerMarker != null)
                poolWorkerMarker.gameObject.SetActive(IsOwned(BuildingId.Pool));
            if (bungalowsWorkerMarker != null)
                bungalowsWorkerMarker.gameObject.SetActive(IsOwned(BuildingId.Bungalows));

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

        private bool IsOwned(BuildingId buildingId)
        {
            foreach (var building in gameplay.Buildings)
                if (building.BuildingId == buildingId) return building.IsOwned;
            return false;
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
