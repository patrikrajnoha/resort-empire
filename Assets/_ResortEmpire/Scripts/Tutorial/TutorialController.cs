using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.UI;
using UnityEngine;

namespace ResortEmpire.UI
{
    [DisallowMultipleComponent]
    public sealed partial class TutorialController : MonoBehaviour
    {
        private const float TabletIntroDuration = 4.5f;
        private const float TabletCloseDelay = 2.5f;
        private const float TabletCloseDuration = 4.5f;
        private const float WorkerMoveSheetCloseDelay = 1.5f;
        private const float QueueCueDuration = 5f;
        private const float AdviceDuration = 6f;
        private const float LessonSecondsPerMessage = 3f;
        private const float HudHelpDuration = 7f;
        private const float StartCueDuration = 5f;
        private const float IslandTipDuration = 8f;
        private const float SaveRetryDelay = 3f;
        private const int IntroduceBuildingsStep = 1;
        private const int ForecastStep = 2;
        private const int WorkerStep = 3;
        private const int WorkerEffectStep = 4;
        private const int StartWaveStep = 5;
        private const float BuildingShotDuration = 1.55f;
        private const float BuildingShotTransition = .80f;
        private const float OverviewReturnDuration = .85f;

        private static readonly (SummerPose Pose, string Text)[] Introduction =
        {
            (SummerPose.Welcome, "Congratulations on buying the island! I'm Summer, your ship captain. Welcome to your new resort!"),
            (SummerPose.Celebration, "We've got a reception, a restaurant, and a beach bar. Let's give our guests a stay they'll remember and turn this island into a resort empire!"),
            (SummerPose.Guidance, "This tablet helps you prepare for upcoming waves and manage your resort."),
            (SummerPose.Guidance, WorkerPracticeCopy),
            (SummerPose.Guidance, WorkerEffectCopy),
            (SummerPose.Guidance, "Our first guests are ready to board. Tap Start Wave to give me the signal, and I'll bring them ashore.")
        };

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private ResortUiStateCoordinator navigation;
        [SerializeField] private HomeIslandPresenter home;
        [SerializeField] private WaveNeedsPresenter needs;
        [SerializeField] private ResponsiveEdgePanel needsPanel;
        [SerializeField] private BoatArrivalSignal boatArrival;
        [SerializeField] private PauseMenuController pauseMenu;
        [SerializeField] private BuildingInfoPanelPresenter buildingInfo;
        [SerializeField] private TutorialOverlayView overlay;

        private BuildingSelectionController buildingSelection;
        private ResortTouchCameraController tutorialCamera;
        private int buildingTourStep = -1;
        private float buildingTourStepAt;
        private bool buildingTourMovesCamera;
        private string profile;
        private float cueEndsAt;
        private float saveRetryAt;
        private bool tabletIntroFinished;
        private float tabletIntroTimeAfterArrival;
        private float serviceLessonVisibleTime;
        private bool showingTabletIntro;
        private TabletStartupView tabletStartup;
        private float workerMoveSheetCloseAt = -1f;
        private CanvasGroup[] workerMoveBackdropGroups;
        private float[] workerMoveBackdropAlphas;
        private bool forecastCloseExplained;
        private float tabletCloseReadyAt;
        private float tabletCloseEndsAt;
        private bool explainedWorkers;
        private bool explainedSeats;
        private NeedStatusSnapshot? currentAdvice;
        private float adviceEndsAt;
        private RectTransform hudHelpTarget;
        private GamePhase hudHelpPhase;
        private float hudHelpEndsAt;
        private bool needsIntroduction;
        private int introductionStep;
        private bool lastStartHold;
        private bool lastIntroductionFocus;
        private bool startWavePromptShown;
        private float startHandAt;
        private bool introductionVisible;
        private bool showedStartWave;
        private string observedReward;
        private BuildingWaitSnapshot? observedQueue;
        private IslandTutorialTip activeIslandTip;
        private RectTransform islandTipAnchor;
        private float islandTipEndsAt;
        private bool tipShownInAreaPanel;
        private bool IsLastIntroductionStep => introductionStep == Introduction.Length - 1;

        internal bool HoldsStartWave => CanShowIntroduction() &&
            (profile != gameplay.ProfileId || needsIntroduction && !startWavePromptShown);

        internal bool FocusesIntroduction => CanShowIntroduction() && (profile == gameplay.ProfileId
            ? needsIntroduction && introductionStep < ForecastStep : gameplay.Tutorial == TutorialMilestone.Welcome);

        private bool ReducedMotion => needsPanel != null && needsPanel.ReducedMotion;

        private void OnEnable()
        {
            if (home == null) home = FindAnyObjectByType<HomeIslandPresenter>();
            if (buildingSelection == null) buildingSelection = FindAnyObjectByType<BuildingSelectionController>();
            if (navigation != null)
            {
                navigation.WorkerAllocationContextChanged += HideExplanations;
                navigation.WaveForecastOpened += OnWaveForecastOpened;
            }
            if (home != null) home.HudHelpRequested += ShowHudHelp;
            if (boatArrival != null) boatArrival.Arrived += HideHudHelp;
            if (gameplay != null)
            {
                gameplay.StateChanged += OnPhaseChanged;
                gameplay.WorkerAssignmentChanged += OnTutorialWorkerMoved;
            }
            if (buildingInfo != null) buildingInfo.Opened += OnUpgradeDetailsOpened;
            lastStartHold = HoldsStartWave;
            home?.RefreshStartWaveVisibility();
            lastIntroductionFocus = FocusesIntroduction;
            SetIntroductionFocus(lastIntroductionFocus, true);
            RefreshResourceVisibility();
        }

        private void OnDisable()
        {
            if (needs != null) needs.SetTutorialForecastEmphasis(false);
            if (navigation != null)
            {
                navigation.WorkerAllocationContextChanged -= HideExplanations;
                navigation.WaveForecastOpened -= OnWaveForecastOpened;
            }
            if (home != null) home.HudHelpRequested -= ShowHudHelp;
            if (boatArrival != null) boatArrival.Arrived -= HideHudHelp;
            if (gameplay != null)
            {
                gameplay.StateChanged -= OnPhaseChanged;
                gameplay.WorkerAssignmentChanged -= OnTutorialWorkerMoved;
            }
            EndGuidedFocus();
            if (overlay != null) overlay.HideAdvice();
            if (buildingInfo != null) buildingInfo.Opened -= OnUpgradeDetailsOpened;
            if (tabletStartup != null) tabletStartup.Hide();
            SetWorkerMoveBackdrop(false);
            workerMoveSheetCloseAt = -1f;
            ResetTabletCloseHint();
            HideCue();
            HideExplanations();
            if (home != null) home.RefreshStartWaveVisibility();
            SetIntroductionFocus(false, true);
            if (home != null) home.SetTutorialResourcesHidden(false);
        }

        private void LateUpdate() => RefreshResourceVisibility();

        private void RefreshResourceVisibility()
        {
            if (home != null)
                home.SetTutorialResourcesHidden(HoldsStartWave || overlay != null && overlay.ShowsAutomaticAdvice);
        }

        private void Update()
        {
            if (gameplay == null || overlay == null) return;
            if (profile != gameplay.ProfileId)
            {
                profile = gameplay.ProfileId;
                tabletIntroFinished = false;
                serviceLessonVisibleTime = 0f;
                tabletIntroTimeAfterArrival = 0f;
                if (tabletStartup != null) tabletStartup.Hide();
                SetWorkerMoveBackdrop(false);
                workerMoveSheetCloseAt = -1f;
                ResetTabletCloseHint();
                forecastCloseExplained = false;
                explainedWorkers = explainedSeats = showedStartWave = false;
                ResetGuidedLessons();
                observedReward = null;
                observedQueue = null;
                needsIntroduction = gameplay.Tutorial <= TutorialMilestone.ReadyToStart;
                introductionStep = gameplay.Tutorial switch
                {
                    TutorialMilestone.Forecast => ForecastStep,
                    TutorialMilestone.Workers => WorkerStep,
                    TutorialMilestone.ReadyToStart => StartWaveStep,
                    _ => 0
                };
                startWavePromptShown = false;
                startHandAt = 0f;
                saveRetryAt = 0f;
                HideCue();
                overlay.HideAdvice();
                HideExplanations();
            }
            if (profile == null) return;
            RefreshIntroductionGates();

            var now = Time.unscaledTime;
            UpdateGuidedFocus(now);
            if (gameplay.HasPendingTutorialSave && now >= saveRetryAt)
                SaveMilestone(gameplay.Tutorial);
            UpdateWorkerMoveSheet(now);

            var showingForecastLesson = needsPanel != null && needsPanel.isActiveAndEnabled
                && needsPanel.IsForecast && needsPanel.IsOpen && CanShowIntroduction()
                && needsIntroduction && !startWavePromptShown && !ExplanationsBlockedOutsideForecast;
            if (!showingForecastLesson && tabletStartup != null && tabletStartup.gameObject.activeSelf)
                tabletStartup.Hide();
            if (!showingForecastLesson || !needsPanel.IsFullyOpen) ResetTabletCloseHint();
            if (needs != null)
                needs.SetTutorialForecastEmphasis(showingForecastLesson && needsPanel.IsFullyOpen
                    && !ReducedMotion && !forecastCloseExplained
                    && (tabletStartup == null || !tabletStartup.isActiveAndEnabled));

            if (hudHelpTarget != null)
            {
                if (now < hudHelpEndsAt && hudHelpTarget.gameObject.activeInHierarchy
                    && hudHelpPhase == gameplay.CurrentPhase && !ExplanationsBlocked()
                    && (needsPanel == null || !needsPanel.IsOpen)) return;
                HideHudHelp();
            }

            if (showingForecastLesson)
            {
                HideIntroduction();
                if (needsPanel.IsFullyOpen && (tabletStartup == null || !tabletStartup.isActiveAndEnabled))
                    UpdateTabletCloseHint(now);
                if (forecastCloseExplained && needs != null) needs.SetTutorialForecastEmphasis(false);
                return;
            }

            if (needsPanel != null && needsPanel.IsForecast && needsPanel.IsClosing)
            {
                HideIntroduction();
                return;
            }

            if (UpdateIntroduction(now)) return;
            HideIntroduction();

            if (gameplay.CurrentWaveResult is { WaveId: 1 } firstResult && observedReward != firstResult.RewardId)
            {
                observedReward = firstResult.RewardId;
                observedQueue = firstResult.MainQueue;
            }
            if (UpdateGuidedUpgrade(now)) return;
            if (UpdateIslandTips(now)) return;

            if (needs == null || !needs.FirstWaveHintsEnabled
                || needsPanel == null || !needsPanel.isActiveAndEnabled || ExplanationsBlocked()
                || (navigation != null && navigation.IsPreviewOverrideActive))
            {
                HideCue();
                HideAdvice();
                return;
            }

            if (needsPanel.IsOpen)
            {
                HideCue();
                if (!needsPanel.IsFullyOpen)
                {
                    HideAdvice();
                    return;
                }
                tabletIntroFinished = true;
                if (serviceLessonVisibleTime < 2f * LessonSecondsPerMessage)
                {
                    needs.SetServiceLesson(serviceLessonVisibleTime < LessonSecondsPerMessage
                        ? "Served counts completed needs."
                        : "Waiting shows the line. Long lines signal overload.");
                    serviceLessonVisibleTime += Time.unscaledDeltaTime;
                }
                else
                {
                    needs.SetServiceLesson(null);
                    UpdateAdvice(now);
                }
                if (needs.HasTutorialQueueCue && gameplay.Tutorial == TutorialMilestone.ReadyToStart)
                    SaveMilestone(TutorialMilestone.Queues);
                return;
            }

            HideAdvice();
            var tabletTarget = home?.TabletTarget;
            if (!tabletIntroFinished)
            {
                if (overlay.ShowTapCue(tabletTarget, ReducedMotion, cueName: "Tutorial Live Tablet Hand", fromBelow: true))
                {
                    showingTabletIntro = true;
                    overlay.ShowLiveTabletIntroduction(tabletTarget);
                    if (boatArrival == null || boatArrival.HasArrived)
                        tabletIntroTimeAfterArrival += Time.unscaledDeltaTime;
                    if (tabletIntroTimeAfterArrival < TabletIntroDuration) return;
                    tabletIntroFinished = true;
                }
            }

            if (!showingTabletIntro && now < cueEndsAt && needs.HasTutorialQueueCue) return;
            HideCue();

            if (!needs.HasTutorialQueueCue || gameplay.Tutorial != TutorialMilestone.ReadyToStart) return;
            if (!overlay.ShowTabletCue(tabletTarget)) return;

            cueEndsAt = now + QueueCueDuration;
            SaveMilestone(TutorialMilestone.Queues);
        }

        private void OnPhaseChanged(GamePhase previous, GamePhase next)
        {
            HideHudHelp();
            ResetTabletCloseHint();
            if (previous != GamePhase.AWAITING_WAVE) return;
            EndGuidedFocus();
            if (guidedUpgradeBuilding.HasValue) overlay?.HideAdvice();
            guidedUpgradeBuilding = null;
            HideIslandTip();
            HideIntroduction();
            HideCue();
        }

        private bool CanShowIntroduction()
        {
            if (!isActiveAndEnabled || gameplay == null || overlay == null || gameplay.ProfileId == null) return false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!gameplay.DebugTutorialEnabled) return false;
#endif
            return gameplay.CurrentPhase == GamePhase.AWAITING_WAVE && gameplay.CompletedWaves == 0
                && gameplay.Tutorial <= TutorialMilestone.ReadyToStart
                && (navigation == null || !navigation.IsPreviewOverrideActive);
        }

        private bool UpdateIntroduction(float now)
        {
            var target = home?.StartWaveTarget;
            if (!CanShowIntroduction() || target == null)
                return false;

            if (needsIntroduction && introductionStep is WorkerStep or WorkerEffectStep)
                return UpdateWorkerGuide(now, target);
            if (ExplanationsBlocked()) return false;

            if (needsIntroduction)
            {
                var entry = Introduction[introductionStep];
                home.SetTutorialStartWaveHandRoom(IsLastIntroductionStep);
                if (IsLastIntroductionStep && guidedFocusReturning) return true;
                if (!introductionVisible)
                    introductionVisible = overlay.ShowIntroduction(target, entry.Pose, entry.Text,
                        IsLastIntroductionStep ? null : AdvanceIntroduction, ReducedMotion, home.StartWaveRestScale);
                if (buildingSelection == null) buildingSelection = FindAnyObjectByType<BuildingSelectionController>();
                if (introductionVisible && introductionStep == IntroduceBuildingsStep)
                    UpdateBuildingTour(now);
                else
                    StopBuildingTour();
                if (introductionVisible && introductionStep == ForecastStep)
                {
                    overlay.ShowTapCue(home.TabletTarget, ReducedMotion, cueName: "Tutorial Forecast Hand", fromBelow: true);
                    overlay.SetIntroductionNextVisible(overlay.SummerAdviceEntranceFinished);
                }
                if (!IsLastIntroductionStep) return introductionVisible;
                if (!introductionVisible) return true;
                if (!startWavePromptShown)
                {
                    if (!overlay.SummerAdviceEntranceFinished) return true;
                    startWavePromptShown = true;
                    lastStartHold = HoldsStartWave;
                    home.RevealTutorialStartWave(ReducedMotion);
                    startHandAt = now + (ReducedMotion ? 0f : HomeIslandPresenter.StartWaveEntranceDuration);
                }
                home.SetTutorialStartWavePulse(!ReducedMotion);
            }

            if (guidedFocusReturning) return true;
            if (!showedStartWave && now >= startHandAt && overlay.ShowStartWaveCue(target, ReducedMotion, home.StartWaveRestScale))
            {
                showedStartWave = true;
                cueEndsAt = now + StartCueDuration;
            }
            if (now >= cueEndsAt) HideCue();
            home.SetTutorialStartWavePress(overlay.StartWavePress);
            return true;
        }

        private void UpdateBuildingTour(float now)
        {
            var count = TutorialOverlayView.IntroductionBuildings.Length;
            if (buildingTourStep < 0)
            {
                if (tutorialCamera == null) tutorialCamera = FindAnyObjectByType<ResortTouchCameraController>();
                buildingTourMovesCamera = !ReducedMotion && tutorialCamera != null && tutorialCamera.BeginTutorialTour();
                BeginBuildingTourStep(0, now);
                return;
            }
            if (buildingTourStep > count) return;

            var duration = buildingTourStep < count
                ? ReducedMotion ? .75f : BuildingShotDuration
                : buildingTourMovesCamera ? OverviewReturnDuration : 0f;
            if (now - buildingTourStepAt >= duration)
                BeginBuildingTourStep(buildingTourStep + 1, now);
        }

        private void BeginBuildingTourStep(int step, float now)
        {
            buildingTourStep = step;
            buildingTourStepAt = now;
            var buildings = TutorialOverlayView.IntroductionBuildings;
            overlay.SetIntroductionNextAvailable(step > buildings.Length);
            overlay.SetIntroductionArrow(step < buildings.Length ? buildingSelection : null,
                step < buildings.Length ? step : -1, ReducedMotion);
            if (!buildingTourMovesCamera) return;
            if (step < buildings.Length)
            {
                var visual = buildingSelection?.IntroductionBuildingVisual(buildings[step].Id);
                if (visual != null)
                    tutorialCamera.FocusTutorialTour(visual.rectTransform.TransformPoint(visual.rectTransform.rect.center),
                        BuildingShotTransition);
            }
            else if (step == buildings.Length)
                tutorialCamera.ReturnTutorialTour(OverviewReturnDuration);
            else
                tutorialCamera.EndTutorialTour();
        }

        private void StopBuildingTour()
        {
            if (buildingTourStep < 0) return;
            if (buildingTourMovesCamera && tutorialCamera != null) tutorialCamera.EndTutorialTour();
            buildingTourMovesCamera = false;
            buildingTourStep = -1;
            if (overlay != null)
            {
                overlay.SetIntroductionArrow(null, -1, ReducedMotion);
                overlay.SetIntroductionNextAvailable(true);
            }
        }

        private void AdvanceIntroduction()
        {
            if (!CanShowIntroduction() || !introductionVisible || IsLastIntroductionStep || ExplanationsBlocked()) return;
            if (introductionStep == IntroduceBuildingsStep && buildingTourStep <= TutorialOverlayView.IntroductionBuildings.Length)
                return;
            if (introductionStep == ForecastStep && !overlay.SummerAdviceEntranceFinished) return;
            introductionStep++;
            introductionVisible = false;
            HideCue();
            var now = Time.unscaledTime;
            if (introductionStep == ForecastStep)
            {
                RefreshIntroductionGates();
                if (gameplay.Tutorial == TutorialMilestone.Welcome) SaveMilestone(TutorialMilestone.Forecast);
            }
            UpdateIntroduction(now);
        }

        private void OnWaveForecastOpened()
        {
            if (needsIntroduction && introductionStep == ForecastStep)
            {
                HideIntroduction();
                PlayTabletStartup();
                introductionStep = WorkerStep;
            }
            HideCue();
            HideExplanations();
        }

        private void PlayTabletStartup()
        {
            if (!CanShowIntroduction() || gameplay.Tutorial != TutorialMilestone.Forecast
                || gameplay.TutorialTabletStarted || needsPanel == null || needsPanel.VisibleTablet == null) return;

            tabletStartup = needsPanel.VisibleTablet.GetComponentInChildren<TabletStartupView>(true);
            if (tabletStartup == null) return;
            tabletStartup.Play(ReducedMotion);
            HandleTutorialSave(gameplay.TryMarkTutorialTabletStarted());
        }

        private void SetIntroductionFocus(bool focused, bool reduceMotion)
        {
            if (home != null) home.SetIntroductionHudHidden(focused);
            if (overlay != null) overlay.SetIntroductionDim(focused, reduceMotion);
        }

        private void RefreshIntroductionGates()
        {
            var held = HoldsStartWave;
            if (held != lastStartHold)
            {
                lastStartHold = held;
                home?.RefreshStartWaveVisibility();
            }
            var focused = FocusesIntroduction;
            if (focused == lastIntroductionFocus) return;
            lastIntroductionFocus = focused;
            SetIntroductionFocus(focused, ReducedMotion);
        }

        private void UpdateTabletCloseHint(float now)
        {
            if (tabletCloseEndsAt > 0f)
            {
                if (now < tabletCloseEndsAt) return;
                ResetTabletCloseHint();
            }
            if (forecastCloseExplained) return;
            if (tabletCloseReadyAt == 0f) tabletCloseReadyAt = now + TabletCloseDelay;
            if (now < tabletCloseReadyAt) return;

            var target = home?.TabletTarget;
            if (target == null || !target.gameObject.activeInHierarchy) return;
            HideCue();
            HideAdvice();
            overlay.ShowTapCue(target, ReducedMotion, cueName: "Tutorial Close Tablet Hand", fromBelow: true);
            overlay.ShowTabletCloseAdvice(target);
            forecastCloseExplained = true;
            tabletCloseEndsAt = now + TabletCloseDuration;
        }

        private void ResetTabletCloseHint()
        {
            tabletCloseReadyAt = 0f;
            if (tabletCloseEndsAt == 0f) return;
            tabletCloseEndsAt = 0f;
            if (overlay != null) overlay.HideTabletCloseAdvice();
            HideCue();
        }

        private bool UpdateIslandTips(float now)
        {
            if (gameplay.CurrentPhase != GamePhase.AWAITING_WAVE || !UpgradeLessonEnabled()
                || DebugModalState.BlocksInput || (pauseMenu != null && pauseMenu.IsPaused)
                || (navigation != null && (navigation.IsWorkerAllocationOpen || navigation.IsWaveForecastOpen))
                || (buildingInfo != null && buildingInfo.isActiveAndEnabled))
            {
                HideIslandTip();
                return false;
            }

            var areaPanelOpen = navigation != null && navigation.IsAreaUnlockOpen;
            if (activeIslandTip != IslandTutorialTip.None)
            {
                if (now < islandTipEndsAt && islandTipAnchor != null && islandTipAnchor.gameObject.activeInHierarchy
                    && tipShownInAreaPanel == areaPanelOpen) return true;
                HideIslandTip();
            }

            return ShowNewAreaTip(now, areaPanelOpen);
        }

        private BuildingStateSnapshot? UpgradeLocationExample()
        {
            if (buildingSelection == null) buildingSelection = FindAnyObjectByType<BuildingSelectionController>();
            if (observedQueue.HasValue && observedQueue.Value.CapacityWait > observedQueue.Value.UnstaffedWait)
            {
                var suggested = FindBuilding(observedQueue.Value.BuildingId);
                if (suggested?.UpgradeCost != null
                    && buildingSelection != null && buildingSelection.TryGetTutorialTarget(suggested.Value.BuildingId, out _, out _))
                    return suggested;
            }

            BuildingStateSnapshot? fallback = null;
            foreach (var building in gameplay.Buildings)
            {
                if (!building.UpgradeCost.HasValue) continue;
                fallback ??= building;
                if (buildingSelection != null && buildingSelection.TryGetTutorialTarget(building.BuildingId, out _, out _))
                    return building;
            }
            return fallback;
        }

        private bool ShowNewAreaTip(float now, bool areaPanelOpen)
        {
            var panel = areaPanelOpen ? FindAnyObjectByType<AreaUnlockPresenter>() : null;
            var building = areaPanelOpen ? panel?.OfferedBuilding : home?.AvailableArea;
            var tip = building switch
            {
                BuildingId.Pool => IslandTutorialTip.PoolPlot,
                BuildingId.Bungalows => IslandTutorialTip.BungalowsPlot,
                _ => IslandTutorialTip.None
            };
            if (tip == IslandTutorialTip.None || HasSeenTip(tip)) return false;
            var offer = FindBuilding(building.Value);
            if (!offer.HasValue || !offer.Value.IsEligible || offer.Value.IsOwned) return false;
            var anchor = areaPanelOpen ? panel?.UnlockTarget : home?.AreaMarkerTarget;
            var name = ResortUiText.BuildingName(building.Value);
            var affordable = gameplay.Resources.Coins >= offer.Value.PurchaseCost;
            var message = !areaPanelOpen
                ? "You can build " + name + " now. Tap the + on its plot to see the cost."
                : affordable
                    ? "You can build " + name + " now. Tap Unlock or return later using the + on its plot."
                    : name + " is available to build. When you have enough Coins, return using the + on its plot.";
            if (!overlay.ShowAreaUnlockAdvice(anchor, message)) return false;
            if (!areaPanelOpen || affordable) overlay.ShowTapCue(anchor, ReducedMotion);
            BeginIslandTip(tip, anchor, now, areaPanelOpen);
            return true;
        }

        private bool HasSeenTip(IslandTutorialTip tip) => (gameplay.SeenIslandTutorialTips & tip) != 0;

        private void BeginIslandTip(IslandTutorialTip tip, RectTransform anchor, float now, bool areaPanelOpen)
        {
            activeIslandTip = tip;
            islandTipAnchor = anchor;
            islandTipEndsAt = now + IslandTipDuration;
            tipShownInAreaPanel = areaPanelOpen;
            MarkIslandTip(tip, now);
        }

        private void MarkIslandTip(IslandTutorialTip tip, float now)
        {
            var result = gameplay.TryMarkIslandTutorialTip(tip);
            if (result.Succeeded || !gameplay.HasPendingTutorialSave) return;
            saveRetryAt = now + SaveRetryDelay;
            Debug.LogWarning(result.Message, this);
        }

        private void HideIslandTip()
        {
            if (activeIslandTip == IslandTutorialTip.None) return;
            activeIslandTip = IslandTutorialTip.None;
            islandTipAnchor = null;
            if (overlay != null) overlay.HideAdvice();
            HideCue();
        }

        private bool UpgradeLessonEnabled()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!gameplay.DebugTutorialEnabled) return false;
#endif
            return gameplay.Tutorial != TutorialMilestone.Skipped
                && (navigation == null || !navigation.IsPreviewOverrideActive);
        }

        private BuildingStateSnapshot? FindBuilding(BuildingId id)
        {
            foreach (var building in gameplay.Buildings)
                if (building.BuildingId == id) return building;
            return null;
        }

        private void HideIntroduction()
        {
            StopBuildingTour();
            if (home != null)
            {
                home.SetTutorialStartWavePulse(false);
                home.SetTutorialStartWavePress(0f);
                home.SetTutorialStartWaveHandRoom(false);
            }
            if (!introductionVisible) return;
            introductionVisible = false;
            if (overlay != null) overlay.HideAdvice();
        }

        private bool ExplanationsBlocked() => ExplanationsBlockedOutsideForecast
            || (navigation != null && navigation.IsWaveForecastOpen);

        private bool ExplanationsBlockedOutsideForecast => TutorialModalOpen
            || (buildingInfo != null && buildingInfo.isActiveAndEnabled);

        private bool TutorialModalOpen => DebugModalState.BlocksInput
            || (pauseMenu != null && pauseMenu.IsPaused)
            || (navigation != null && (navigation.IsWorkerAllocationOpen || navigation.IsAreaUnlockOpen));

        private void ShowHudHelp(RectTransform target, string message)
        {
            if (gameplay == null || gameplay.ProfileId == null || overlay == null || ExplanationsBlocked()
                || gameplay.CurrentPhase == GamePhase.WAVE_COMPLETE || gameplay.CurrentPhase == GamePhase.UPGRADE) return;
            if (hudHelpTarget == target)
            {
                HideHudHelp();
                return;
            }

            HideCue();
            HideExplanations();
            if (!overlay.ShowHudAdvice(target, message)) return;
            hudHelpTarget = target;
            hudHelpPhase = gameplay.CurrentPhase;
            hudHelpEndsAt = Time.unscaledTime + HudHelpDuration;
        }

        private void HideHudHelp()
        {
            if (hudHelpTarget == null) return;
            hudHelpTarget = null;
            if (overlay != null) overlay.HideAdvice();
        }

        private void HideExplanations()
        {
            HideIslandTip();
            HideIntroduction();
            HideAdvice();
            HideHudHelp();
        }

        private void SetWorkerMoveBackdrop(bool visible)
        {
            if (overlay != null) overlay.SetIntroductionDim(visible || FocusesIntroduction, ReducedMotion);
            if (home == null) return;

            var canvas = home.transform.root;
            var hud = canvas.Find("HUD");
            if (hud == null) return;

            workerMoveBackdropGroups ??= new[]
            {
                hud.GetComponent<CanvasGroup>() ?? hud.gameObject.AddComponent<CanvasGroup>(),
                canvas.Find("GameUI/SafeArea/HomeIslandViewCanvas/LiveWaveIndicator")?.GetComponent<CanvasGroup>()
            };
            workerMoveBackdropAlphas ??= System.Array.ConvertAll(workerMoveBackdropGroups,
                group => group != null ? group.alpha : 1f);

            for (var index = 0; index < workerMoveBackdropGroups.Length; index++)
            {
                var group = workerMoveBackdropGroups[index];
                if (group == null) continue;
                group.alpha = visible ? 0f : workerMoveBackdropAlphas[index];
                group.interactable = !visible;
                group.blocksRaycasts = !visible;
            }
        }

        private void UpdateAdvice(float now)
        {
            var service = needs.TutorialWaitingService;
            if (currentAdvice.HasValue && (!service.HasValue || now >= adviceEndsAt
                || service.Value.NeedType != currentAdvice.Value.NeedType || service.Value.Cause != currentAdvice.Value.Cause))
                HideAdvice();
            if (!service.HasValue) return;

            var missingWorker = service.Value.Cause == NeedQueueCause.MissingWorker;
            if (missingWorker ? explainedWorkers : explainedSeats) return;

            var message = missingWorker
                ? "Tap " + ResortUiText.NeedName(service.Value.NeedType) + " to move a Worker."
                : "Wait for a seat to open at " + ResortUiText.BuildingName(service.Value.BuildingId) + ".";
            if (!overlay.ShowQueueAdvice(needsPanel.VisibleTablet, message)) return;

            if (missingWorker) explainedWorkers = true;
            else explainedSeats = true;
            currentAdvice = service;
            adviceEndsAt = now + AdviceDuration;
        }

        private void HideAdvice()
        {
            if (!currentAdvice.HasValue) return;
            currentAdvice = null;
            if (overlay != null) overlay.HideAdvice();
        }

        private void HideCue()
        {
            showingTabletIntro = false;
            cueEndsAt = 0f;
            if (overlay != null)
            {
                overlay.HideLiveTabletIntroduction();
                overlay.Hide();
            }
        }

        private void SaveMilestone(TutorialMilestone milestone) => HandleTutorialSave(gameplay.TryAdvanceTutorial(milestone));

        private void HandleTutorialSave(ResortGameplayCommandResult result)
        {
            if (result.Succeeded || !gameplay.HasPendingTutorialSave) return;
            saveRetryAt = Time.unscaledTime + SaveRetryDelay;
            Debug.LogWarning(result.Message, this);
        }
    }
}
