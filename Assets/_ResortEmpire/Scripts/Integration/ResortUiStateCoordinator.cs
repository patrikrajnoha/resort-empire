using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections;

namespace ResortEmpire.Gameplay.Integration
{
    public interface IAreaUnlockSelection
    {
        void SelectArea(BuildingId building);
    }

    public interface IAreaRevealPresentation
    {
        bool IsPlotRevealPlaying { get; }
        bool TryPlayPlotReveal(BuildingId building, System.Action onComplete);
        void CancelPlotReveal();
    }

    /// <summary>
    /// Phase-driven window navigation for the Prototype loop: S2 during a wave, S4 for an
    /// unclaimed result, S5 after claiming. S3 and S9 are player-opened modals that close
    /// when the phase no longer allows them. It never creates result data or runs commands.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ResortUiStateCoordinator : MonoBehaviour
    {
        [SerializeField]
        private ResortGameplayBootstrap gameplayBootstrap;

        [SerializeField]
        private GameObject homeIslandView;

        [SerializeField]
        private GameObject waveNeedsPanel;

        [SerializeField]
        private GameObject waveCompleteWindow;

        [SerializeField]
        private GameObject upgradeSuggestionWindow;

        [SerializeField]
        private GameObject workerAllocationWindow;

        [SerializeField]
        private GameObject areaUnlockWindow;

        [SerializeField]
        private GameObject islandArt;

        private readonly HashSet<BuildingId> announcedAreas = new HashSet<BuildingId>();
        private readonly List<CanvasGroupState> overlayUiCanvasGroups = new List<CanvasGroupState>();
        private IResortGameplayUiFacade gameplayFacade;
        private IAreaRevealPresentation islandPresenter;
        private bool subscribed;
        private bool overlayUiHidden;
        private int previewOverrideDepth;
        private bool liveTabletWasOpenBeforePreview;
        private float nextResultContinueAttempt;

        public bool IsPreviewOverrideActive => previewOverrideDepth > 0;
        public bool IsAreaUnlockOpen => areaUnlockWindow != null && areaUnlockWindow.activeInHierarchy;
        public bool IsAreaRevealPlaying => islandPresenter != null && islandPresenter.IsPlotRevealPlaying;
        public bool IsWaveForecastOpen => waveNeedsEdgePanel != null && waveNeedsEdgePanel.isActiveAndEnabled
            && waveNeedsEdgePanel.IsForecast && (waveNeedsEdgePanel.IsOpen || waveNeedsEdgePanel.IsClosing);
        public event System.Action WaveForecastOpened;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal bool IsDebugHotkeyBlocked => IsPreviewOverrideActive || IsAreaRevealPlaying || IsAreaUnlockOpen || IsWorkerAllocationOpen || IsWaveForecastOpen
            || (waveCompleteWindow != null && waveCompleteWindow.activeInHierarchy)
            || (upgradeSuggestionWindow != null && upgradeSuggestionWindow.activeInHierarchy);
#endif
        /// <summary>Fixed move destination for S3. Null lets S3 use the single vacant building.</summary>
        public BuildingId? WorkerAllocationTarget { get; private set; }
        /// <summary>The service S3 was opened for, if any. It may already be staffed.</summary>
        public BuildingId? WorkerAllocationFocus { get; private set; }
        /// <summary>True while S3 is showing; S2 stays active underneath and is visible again once S3 closes.</summary>
        public bool IsWorkerAllocationOpen => workerAllocationWindow != null && workerAllocationWindow.activeInHierarchy;
        public bool IsUpgradeSuggestionOpen => upgradeSuggestionWindow != null && upgradeSuggestionWindow.activeInHierarchy;
        public event System.Action WorkerAllocationContextChanged;

        [Header("Wave Needs Collapse")]
        [SerializeField] private ResponsiveEdgePanel waveNeedsEdgePanel;
        [SerializeField] private RectTransform waveNeedsSlidingPanel;
        [SerializeField] private RectTransform waveNeedsToggleGraphic;
        [SerializeField] private GameObject waveNeedsIslandDim;
        [SerializeField] private float slideDuration = 0.25f;

        private Vector2 waveNeedsOpenPosition;
        private Quaternion toggleOpenRotation;
        private bool originalDimActive;
        private bool waveNeedsCollapsed;
        private bool wasWaveVisible;
        private Coroutine slideCoroutine;

        private readonly struct CanvasGroupState
        {
            public readonly CanvasGroup Group;
            public readonly float Alpha;
            public readonly bool Interactable;
            public readonly bool BlocksRaycasts;

            public CanvasGroupState(CanvasGroup group)
            {
                Group = group;
                Alpha = group.alpha;
                Interactable = group.interactable;
                BlocksRaycasts = group.blocksRaycasts;
            }
        }

        /// <summary>
        /// Temporarily suppresses normal state-driven visibility while a presentation-only
        /// debug preview owns the visible windows.
        /// </summary>
        public void BeginPreviewOverride()
        {
            if (previewOverrideDepth == 0)
            {
                if (islandPresenter != null) islandPresenter.CancelPlotReveal();
                liveTabletWasOpenBeforePreview = waveNeedsEdgePanel != null && !waveNeedsEdgePanel.IsForecast
                    && waveNeedsEdgePanel.IsOpen;
                SetOverlayUiHidden(false);
            }
            HideForecast();
            previewOverrideDepth++;
        }

        /// <summary>
        /// Releases the debug preview ownership and reapplies the canonical gameplay state.
        /// </summary>
        public void EndPreviewOverride()
        {
            if (previewOverrideDepth == 0)
                return;

            previewOverrideDepth--;
            if (previewOverrideDepth == 0)
            {
                SynchronizeImmediately();
                if (waveNeedsEdgePanel != null && waveNeedsEdgePanel.isActiveAndEnabled && CanShowLiveTablet(CurrentPhase))
                    waveNeedsEdgePanel.SetOpen(liveTabletWasOpenBeforePreview, true);
            }
        }

        /// <summary>Opens the forecast for a wave that can still be prepared on the island.</summary>
        public bool OpenWaveForecast()
        {
            if (!CanInteractWithWaveTablet || !CanShowWaveForecast(CurrentPhase) || !gameplayFacade.NextWaveForecast.HasWave)
                return false;

            if (!waveNeedsEdgePanel.IsOpen || !IsWaveForecastOpen)
            {
                SetActive(waveNeedsPanel, true);
                waveNeedsEdgePanel.SetForecastMode(true);
                waveNeedsEdgePanel.SetOpen(true, false);
                WaveForecastOpened?.Invoke();
            }
            return true;
        }

        /// <summary>Opens or closes the tablet from its HUD indicator.</summary>
        public bool ToggleWaveTablet(RectTransform hudIndicator)
        {
            if (!CanInteractWithWaveTablet) return false;
            if (CurrentPhase == GamePhase.AWAITING_WAVE)
            {
                if (IsWaveForecastOpen && waveNeedsEdgePanel.IsOpen)
                    return waveNeedsEdgePanel.HandleBackNavigation();

                waveNeedsEdgePanel.ReserveHudIndicator(hudIndicator);
                return OpenWaveForecast();
            }

            if (!waveNeedsEdgePanel.isActiveAndEnabled || waveNeedsEdgePanel.IsForecast
                || !CanShowLiveTablet(CurrentPhase)) return false;
            waveNeedsEdgePanel.ReserveHudIndicator(hudIndicator);
            waveNeedsEdgePanel.Toggle();
            return true;
        }

        private bool CanInteractWithWaveTablet => waveNeedsPanel != null && waveNeedsEdgePanel != null
            && !IsPreviewOverrideActive && !IsAreaRevealPlaying && !IsAreaUnlockOpen
            && !IsWorkerAllocationOpen && !DebugModalState.BlocksInput;

        private bool CanShowWaveForecast(GamePhase phase) =>
            gameplayFacade != null && phase == GamePhase.AWAITING_WAVE && !gameplayBootstrap.IsAwaitingWaveResume;

        private bool CanShowLiveTablet(GamePhase phase) =>
            gameplayBootstrap?.IsAwaitingWaveResume != true && phase is
                GamePhase.WAVE_INCOMING or GamePhase.WAVE_ACTIVE or GamePhase.WAVE_PAUSED or GamePhase.WAVE_RESOLVING;

        /// <summary>Opens S3 when Workers may be viewed: between waves or while a wave runs.</summary>
        public bool OpenWorkerAllocation()
        {
            return OpenWorkerAllocationFor(null, null);
        }

        /// <summary>Opens S3 for an owned building, whether it is vacant or staffed.</summary>
        public bool OpenWorkerAllocation(BuildingId buildingId)
        {
            return OpenWorkerAllocationForService(buildingId);
        }

        /// <summary>
        /// S2 need-card entry point: opens S3 for the building that serves <paramref name="need"/>
        /// (Rooms → Reception, Food → Restaurant, Drinks → Beach Bar, Relax → Pool,
        /// Ocean View → Bungalows). Unpurchased services are rejected and S3 stays closed.
        /// </summary>
        public bool OpenWorkerAllocationForNeed(NeedType need)
        {
            return System.Enum.IsDefined(typeof(NeedType), need)
                && OpenWorkerAllocationForService(BuildingNeedMapping.GetBuildingId(need));
        }

        /// <summary>S3's move rule for the current target and focus, read from live gameplay state.</summary>
        public WorkerAllocationContext CaptureWorkerAllocationContext()
        {
            return gameplayFacade == null
                ? WorkerAllocationContext.Resolve(new BuildingId[0], new BuildingId[0], WorkerAllocationTarget, WorkerAllocationFocus, CurrentPhase)
                : WorkerAllocationContext.Capture(gameplayFacade, WorkerAllocationTarget, WorkerAllocationFocus);
        }

        /// <summary>
        /// Opens S3 for one service. A vacant service becomes the fixed destination; a staffed
        /// one stays the focus while its Worker can still be moved away.
        /// </summary>
        public bool OpenWorkerAllocationForService(BuildingId buildingId)
        {
            if (!IsOwned(buildingId))
                return false;

            var isStaffed = false;
            foreach (var worker in gameplayFacade.CurrentWorkerAssignments)
                isStaffed |= worker.BuildingId == buildingId;
            return OpenWorkerAllocationFor(isStaffed ? (BuildingId?)null : buildingId, buildingId);
        }

        private bool IsOwned(BuildingId buildingId)
        {
            if (gameplayFacade == null) return false;
            foreach (var building in gameplayFacade.Buildings)
                if (building.BuildingId == buildingId && building.IsOwned)
                    return true;
            return false;
        }

        private bool OpenWorkerAllocationFor(BuildingId? target, BuildingId? focus)
        {
            if (IsPreviewOverrideActive || workerAllocationWindow == null || !AllowsWorkerAllocation(CurrentPhase))
                return false;

            WorkerAllocationTarget = target;
            WorkerAllocationFocus = focus;
            workerAllocationWindow.SetActive(true);
            WorkerAllocationContextChanged?.Invoke();
            return true;
        }

        /// <summary>Opens S9 between waves when an eligible building is not yet owned.</summary>
        public bool OpenAreaUnlock(BuildingId? target = null)
        {
            var area = FindEligibleArea(target);
            if (IsPreviewOverrideActive || IsAreaRevealPlaying || areaUnlockWindow == null || CurrentPhase != GamePhase.AWAITING_WAVE
                || !area.HasValue)
                return false;
            if (areaUnlockWindow.TryGetComponent<IAreaUnlockSelection>(out var presenter))
                presenter.SelectArea(area.Value);

            HideForecast();
            announcedAreas.Add(area.Value);
            areaUnlockWindow.SetActive(true);
            return true;
        }

        private GamePhase CurrentPhase => gameplayFacade == null ? GamePhase.AWAITING_WAVE : gameplayFacade.CurrentPhase;

        private void Awake()
        {
            ResolveSceneReferences();

            // Keep the presentation-only panel hidden during the initial frame. The panel is
            // activated by ApplyPhase only after the gameplay phase says that a wave exists.
            SetActive(waveNeedsPanel, false);

            if (waveNeedsSlidingPanel != null)
                waveNeedsOpenPosition = waveNeedsSlidingPanel.anchoredPosition;

            if (waveNeedsToggleGraphic != null)
                toggleOpenRotation = waveNeedsToggleGraphic.localRotation;

            if (waveNeedsIslandDim != null)
                originalDimActive = waveNeedsIslandDim.activeSelf;
        }

        private void OnEnable()
        {
            if (waveNeedsEdgePanel != null) waveNeedsEdgePanel.OpenStateChanged += OnTabletOpenStateChanged;
            BindToGameplay();
            SynchronizeImmediately();
        }

        private void Start()
        {
            BindToGameplay();
            SynchronizeImmediately();
        }

        private void Update()
        {
            if (IsPreviewOverrideActive || gameplayBootstrap == null || CurrentPhase != GamePhase.UPGRADE || gameplayBootstrap.PendingUpgradeOffer.HasValue
                || Time.unscaledTime < nextResultContinueAttempt) return;

            // The phase event is raised inside the reward transaction. Continue after it commits.
            SetActive(upgradeSuggestionWindow, false);
            nextResultContinueAttempt = Time.unscaledTime + 1f;
            var result = gameplayBootstrap.TryContinueAfterResults();
            if (!result.Succeeded) Debug.LogWarning(result.Message, this);
        }

        private void OnDisable()
        {
            if (waveNeedsEdgePanel != null) waveNeedsEdgePanel.OpenStateChanged -= OnTabletOpenStateChanged;
            if (islandPresenter != null) islandPresenter.CancelPlotReveal();
            SetOverlayUiHidden(false);
            HideForecast();
            UnbindFromGameplay();
        }

        private void OnDestroy()
        {
            UnbindFromGameplay();
        }

        private void ResolveSceneReferences()
        {
            if (gameplayBootstrap == null)
                gameplayBootstrap = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (islandPresenter == null && islandArt != null)
                islandArt.TryGetComponent(out islandPresenter);
            if (homeIslandView == null)
                homeIslandView = FindSceneObject("GameUI/SafeArea/HomeIslandViewCanvas/HomeIslandView");
            if (waveNeedsPanel == null)
                waveNeedsPanel = FindSceneObject("GameUI/SafeArea/HomeIslandViewCanvas/WaveNeedsPanel");
            if (waveNeedsEdgePanel == null && waveNeedsPanel != null)
                waveNeedsEdgePanel = waveNeedsPanel.GetComponent<ResponsiveEdgePanel>();
            if (upgradeSuggestionWindow == null)
                upgradeSuggestionWindow = FindSceneObject("GameUI/SafeArea/HomeIslandViewCanvas/UpgradeSuggestionPanel");
            if (areaUnlockWindow == null)
                areaUnlockWindow = FindSceneObject("GameUI/SafeArea/HomeIslandViewCanvas/AreaUnlockPanel");
            if (waveCompleteWindow == null)
                waveCompleteWindow = FindSceneObject("WaveCompleteCanvas/WaveComplete");
            if (workerAllocationWindow == null)
                workerAllocationWindow = FindSceneObject("AssignStaffRestaurantCanvas/AssignStaffRestaurant");
        }

        private void BindToGameplay()
        {
            if (subscribed)
                return;
            if (gameplayBootstrap == null)
                gameplayBootstrap = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplayBootstrap == null)
                return;

            gameplayFacade = gameplayBootstrap;
            gameplayFacade.StateChanged += HandleStateChanged;
            gameplayFacade.WaveResultReady += HandleWaveResultReady;
            subscribed = true;
        }

        private void UnbindFromGameplay()
        {
            if (!subscribed || gameplayFacade == null)
                return;

            gameplayFacade.StateChanged -= HandleStateChanged;
            gameplayFacade.WaveResultReady -= HandleWaveResultReady;
            gameplayFacade = null;
            subscribed = false;
        }

        private void SynchronizeImmediately()
        {
            ResolveSceneReferences();
            ApplyPhase(CurrentPhase);
        }

        private void HandleStateChanged(GamePhase previousState, GamePhase nextState)
        {
            ApplyPhase(nextState);
        }

        // The raw WAVE_COMPLETE transition happens before the result is calculated.
        private void HandleWaveResultReady(WaveResult result)
        {
            ApplyPhase(CurrentPhase);
        }

        private void ApplyPhase(GamePhase phase)
        {
            if (IsPreviewOverrideActive)
                return;

            if (homeIslandView != null)
                homeIslandView.SetActive(true);

            ApplyTabletPhase(phase, CanShowLiveTablet(phase));

            var showWaveComplete = phase == GamePhase.WAVE_COMPLETE
                && gameplayFacade != null && gameplayFacade.CurrentWaveResult != null;
            SetActive(waveCompleteWindow, showWaveComplete);
            if (phase != GamePhase.AWAITING_WAVE && islandPresenter != null) islandPresenter.CancelPlotReveal();
            SetOverlayUiHidden(showWaveComplete || IsAreaRevealPlaying);
            SetActive(upgradeSuggestionWindow, phase == GamePhase.UPGRADE && gameplayBootstrap?.PendingUpgradeOffer.HasValue == true);
            if (phase != GamePhase.UPGRADE) nextResultContinueAttempt = 0f;
            if (!AllowsWorkerAllocation(phase))
                SetActive(workerAllocationWindow, false);

            if (phase != GamePhase.AWAITING_WAVE)
            {
                SetActive(areaUnlockWindow, false);
                return;
            }

            // A newly eligible area is announced once per session; Later keeps the plot purchasable.
            if (!IsAreaRevealPlaying && !IsAreaUnlockOpen && gameplayFacade != null)
            {
                foreach (var building in gameplayFacade.Buildings)
                {
                    if (!building.IsEligible || building.IsOwned || announcedAreas.Contains(building.BuildingId))
                        continue;
                    if (islandPresenter != null && islandPresenter.TryPlayPlotReveal(building.BuildingId, OnPlotRevealFinished))
                        SetOverlayUiHidden(true);
                    else
                        OpenAreaUnlock(building.BuildingId);
                    break;
                }
            }
        }

        private void OnPlotRevealFinished() => ApplyPhase(CurrentPhase);

        private void ApplyTabletPhase(GamePhase phase, bool showLive)
        {
            if (waveNeedsEdgePanel != null && waveNeedsEdgePanel.IsForecast)
            {
                if (CanShowWaveForecast(phase) && gameplayFacade.NextWaveForecast.HasWave && IsWaveForecastOpen)
                    return;
                if (showLive && IsWaveForecastOpen)
                {
                    if (waveNeedsEdgePanel.IsOpen) waveNeedsEdgePanel.SetOpen(false, false);
                    return;
                }
                HideForecast();
            }

            if (showLive && !wasWaveVisible) ResetWaveNeedsCollapse();
            wasWaveVisible = showLive;
            SetActive(waveNeedsPanel, showLive);
        }

        private void OnTabletOpenStateChanged(bool open)
        {
            if (!open && waveNeedsEdgePanel.IsForecast && !IsPreviewOverrideActive)
                ApplyPhase(CurrentPhase);
        }

        private void HideForecast()
        {
            if (waveNeedsEdgePanel == null || !waveNeedsEdgePanel.IsForecast) return;
            SetActive(waveNeedsPanel, false);
            waveNeedsEdgePanel.SetForecastMode(false);
        }

        private BuildingId? FindEligibleArea(BuildingId? target)
        {
            if (gameplayFacade == null)
                return null;

            foreach (var building in gameplayFacade.Buildings)
            {
                if (building.IsEligible && !building.IsOwned
                    && (!target.HasValue || building.BuildingId == target.Value))
                    return building.BuildingId;
            }
            return null;
        }

        private static bool AllowsWorkerAllocation(GamePhase phase)
        {
            return phase == GamePhase.AWAITING_WAVE
                || phase == GamePhase.WAVE_INCOMING
                || phase == GamePhase.WAVE_ACTIVE
                || phase == GamePhase.WAVE_PAUSED;
        }

        private static void SetActive(GameObject target, bool active)
        {
            if (target != null && target.activeSelf != active)
                target.SetActive(active);
        }

        private void SetOverlayUiHidden(bool hidden)
        {
            if (hidden == overlayUiHidden)
                return;

            if (hidden)
            {
                overlayUiCanvasGroups.Clear();
                var scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                var developerCanvasHost = FindSceneObject(DebugModePanel.CanvasHostName);
#endif
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var canvas in root.GetComponentsInChildren<Canvas>(true))
                    {
                        if (canvas.renderMode == RenderMode.WorldSpace || IsWaveCompleteCanvas(canvas.transform))
                            continue;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        if (canvas.GetComponentInParent<DebugModePanel>(true) != null)
                            continue;

                        if (canvas.gameObject == developerCanvasHost)
                        {
                            // Keep the host available even when Developer Mode installs after scene setup.
                            // Child canvases are handled independently by this loop.
                            foreach (Transform child in canvas.transform)
                            {
                                if (!IsWaveCompleteCanvas(child) && !child.TryGetComponent<Canvas>(out _))
                                    HideOverlayUi(child.gameObject);
                            }
                            continue;
                        }
#endif

                        HideOverlayUi(canvas.gameObject);
                    }
                }
                overlayUiHidden = true;
                return;
            }

            foreach (var state in overlayUiCanvasGroups)
            {
                if (state.Group == null)
                    continue;
                state.Group.alpha = state.Alpha;
                state.Group.interactable = state.Interactable;
                state.Group.blocksRaycasts = state.BlocksRaycasts;
            }
            overlayUiCanvasGroups.Clear();
            overlayUiHidden = false;
        }

        private void HideOverlayUi(GameObject target)
        {
            if (!target.TryGetComponent<CanvasGroup>(out var group))
                group = target.AddComponent<CanvasGroup>();

            overlayUiCanvasGroups.Add(new CanvasGroupState(group));
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        private bool IsWaveCompleteCanvas(Transform target)
        {
            if (waveCompleteWindow == null)
                return false;

            var resultCanvas = waveCompleteWindow.GetComponentInParent<Canvas>();
            return resultCanvas != null && (target == resultCanvas.transform || target.IsChildOf(resultCanvas.transform));
        }

        private static GameObject FindSceneObject(string path)
        {
            var parts = path.Split('/');
            var scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != parts[0])
                    continue;

                var current = root.transform;
                for (var index = 1; index < parts.Length && current != null; index++)
                    current = current.Find(parts[index]);
                return current == null ? null : current.gameObject;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == path)
                    return root;
            }

            return null;
        }

        public void ToggleWaveNeedsPanel()
        {
            if (waveNeedsEdgePanel != null)
            {
                if (IsPreviewOverrideActive || waveNeedsPanel == null || !waveNeedsPanel.activeInHierarchy)
                    return;
                waveNeedsEdgePanel.Toggle();
                return;
            }

            if (IsPreviewOverrideActive ||
                waveNeedsPanel == null ||
                !waveNeedsPanel.activeInHierarchy ||
                waveNeedsSlidingPanel == null)
                return;

            waveNeedsCollapsed = !waveNeedsCollapsed;

            if (slideCoroutine != null)
                StopCoroutine(slideCoroutine);

            float offset = waveNeedsCollapsed
                ? -waveNeedsSlidingPanel.rect.width
                : 0f;

            Vector2 targetPosition =
                waveNeedsOpenPosition + new Vector2(offset, 0f);

            Quaternion targetRotation = toggleOpenRotation *
                Quaternion.Euler(0f, waveNeedsCollapsed ? 180f : 0f, 0f);

            if (waveNeedsIslandDim != null)
                waveNeedsIslandDim.SetActive(!waveNeedsCollapsed && originalDimActive);

            slideCoroutine = StartCoroutine(
                AnimateWaveNeeds(targetPosition, targetRotation)
            );
        }

        private IEnumerator AnimateWaveNeeds(
            Vector2 targetPosition,
            Quaternion targetRotation)
        {
            Vector2 startPosition = waveNeedsSlidingPanel.anchoredPosition;

            Quaternion startRotation = waveNeedsToggleGraphic != null
                ? waveNeedsToggleGraphic.localRotation
                : Quaternion.identity;

            float elapsed = 0f;
            float duration = Mathf.Max(0.01f, slideDuration);

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;

                float t = Mathf.Clamp01(elapsed / duration);
                t = t * t * (3f - 2f * t);

                waveNeedsSlidingPanel.anchoredPosition =
                    Vector2.Lerp(startPosition, targetPosition, t);

                if (waveNeedsToggleGraphic != null)
                    waveNeedsToggleGraphic.localRotation =
                        Quaternion.Slerp(startRotation, targetRotation, t);

                yield return null;
            }

            waveNeedsSlidingPanel.anchoredPosition = targetPosition;

            if (waveNeedsToggleGraphic != null)
                waveNeedsToggleGraphic.localRotation = targetRotation;

            slideCoroutine = null;
        }

        private void ResetWaveNeedsCollapse()
        {
            if (waveNeedsEdgePanel != null)
            {
                waveNeedsEdgePanel.CloseImmediate();
                return;
            }

            if (slideCoroutine != null)
            {
                StopCoroutine(slideCoroutine);
                slideCoroutine = null;
            }

            waveNeedsCollapsed = false;

            if (waveNeedsSlidingPanel != null)
                waveNeedsSlidingPanel.anchoredPosition = waveNeedsOpenPosition;

            if (waveNeedsToggleGraphic != null)
                waveNeedsToggleGraphic.localRotation = toggleOpenRotation;

            if (waveNeedsIslandDim != null)
                waveNeedsIslandDim.SetActive(originalDimActive);
        }

    }
}
