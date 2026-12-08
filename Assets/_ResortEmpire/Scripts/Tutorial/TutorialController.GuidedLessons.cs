using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.UI
{
    public sealed partial class TutorialController
    {
        private const string WorkerPracticeCopy = "Tap a staffed building to move its Worker to a vacant building.";
        private const string WorkerEffectCopy = "Moving Workers changes how quickly your buildings serve guests.";
        private const string UpgradeGuideCopy =
            "Great job completing your first wave! Double-tap a building to see how you can upgrade it.";
        private const float WorkerEffectDuration = 3f;

        private BuildingId? guidedWorkerSource;
        private string guidedWorkerInstruction;
        private float workerEffectVisibleTime;
        [SerializeField] private WorkerAllocationPresenter workerAllocation;
        private BuildingId? guidedUpgradeBuilding;
        private bool guidedFocusActive;
        private bool guidedFocusReturning;
        private float guidedFocusEndsAt;

        private bool GuidedLessonsObscured => DebugModalState.BlocksInput || (pauseMenu != null && pauseMenu.IsPaused)
            || (navigation != null && (navigation.IsAreaUnlockOpen
                || (navigation.IsWaveForecastOpen && !navigation.IsWorkerAllocationOpen)));

        internal bool AllowsBuildingDoubleTap(BuildingId building)
        {
            if (gameplay == null || !isActiveAndEnabled
                || gameplay.Tutorial == TutorialMilestone.Skipped
                || HasSeenTip(IslandTutorialTip.UpgradeLocation) || gameplay.CompletedWaves > 1)
                return true;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!gameplay.DebugTutorialEnabled)
                return true;
#endif

            return gameplay.CurrentPhase == GamePhase.AWAITING_WAVE && guidedUpgradeBuilding == building
                && overlay != null && overlay.ShowsBuildingDoubleTap;
        }

        private bool UpdateWorkerGuide(float now, RectTransform startTarget)
        {
            if (GuidedLessonsObscured || (buildingInfo != null && buildingInfo.isActiveAndEnabled))
            {
                HideIntroduction();
                HideCue();
                return true;
            }

            if (introductionStep == WorkerEffectStep)
            {
                if (navigation != null && navigation.IsWorkerAllocationOpen) return true;
                if (overlay.ShowSummerLesson(startTarget, WorkerEffectCopy, null, ReducedMotion))
                {
                    introductionVisible = true;
                    workerEffectVisibleTime += Time.unscaledDeltaTime;
                }
                if (workerEffectVisibleTime >= WorkerEffectDuration) FinishWorkerGuide();
                return true;
            }

            if (navigation == null)
            {
                FinishWorkerGuide();
                return true;
            }
            if (navigation.IsWorkerAllocationOpen)
            {
                SetWorkerMoveBackdrop(true);
                HideIntroduction();
                if (workerAllocation == null) workerAllocation = FindAnyObjectByType<WorkerAllocationPresenter>();
                var focus = navigation.WorkerAllocationFocus ?? guidedWorkerSource;
                var move = focus.HasValue ? workerAllocation?.MoveTargetFor(focus.Value) : null;
                move ??= workerAllocation?.MoveTarget;
                if (move == null || !overlay.ShowTapCue(move, ReducedMotion,
                    new Vector2(move.rect.center.x, move.rect.yMax), "Tutorial Move Worker Hand"))
                    HideCue();
                return true;
            }

            SetWorkerMoveBackdrop(false);

            if (!guidedWorkerSource.HasValue)
            {
                var context = WorkerAllocationContext.Capture(gameplay, null, null);
                guidedWorkerSource = ChooseWorkerSource(context);
                if (!guidedWorkerSource.HasValue)
                {
                    FinishWorkerGuide();
                    return true;
                }
                var sourceName = ResortUiText.BuildingName(guidedWorkerSource.Value);
                var destinationName = ResortUiText.BuildingName(context.Destination.Value);
                guidedWorkerInstruction = $"Tap {sourceName} to move its Worker to {destinationName}.";
                FocusGuidedBuilding(guidedWorkerSource.Value, now);
            }

            if (guidedFocusActive && now < guidedFocusEndsAt) return true;
            introductionVisible = overlay.ShowSummerLesson(startTarget, guidedWorkerInstruction, FinishWorkerGuide, ReducedMotion,
                nextLabel: "Skip");
            PointAtBuilding(guidedWorkerSource.Value, "Tutorial Worker Building Hand");
            return true;
        }

        private BuildingId? ChooseWorkerSource(WorkerAllocationContext context)
        {
            if (buildingSelection == null) return null;
            var forecast = gameplay.NextWaveForecast;
            if (!context.Destination.HasValue || !forecast.HasWave) return null;

            float bestDemand = DemandPerSeat(forecast, context.Destination.Value);
            BuildingId? choice = null;
            var tied = 0;
            foreach (var building in context.OwnedBuildings)
            {
                if (!context.CanMoveFrom(building) || buildingSelection.IntroductionBuildingVisual(building) == null)
                    continue;

                var demand = DemandPerSeat(forecast, building);
                if (demand > bestDemand) continue;
                if (demand < bestDemand)
                {
                    bestDemand = demand;
                    tied = 0;
                }
                if (Random.Range(0, ++tied) == 0) choice = building;
            }
            return choice;
        }

        private float DemandPerSeat(WaveForecast forecast, BuildingId building)
        {
            var capacity = FindBuilding(building)?.Capacity ?? 0;
            foreach (var demand in forecast.Demand)
                if (demand.BuildingId == building) return demand.DemandTotal / (float)Mathf.Max(1, capacity);
            return 0f;
        }

        private void OnTutorialWorkerMoved(WorkerAssignmentChange _)
        {
            if (!needsIntroduction || introductionStep != WorkerStep || !CanShowIntroduction()) return;
            introductionStep = WorkerEffectStep;
            workerEffectVisibleTime = 0f;
            HideCue();
            if (navigation != null && navigation.IsWorkerAllocationOpen)
                workerMoveSheetCloseAt = Time.unscaledTime + WorkerMoveSheetCloseDelay;
        }

        private void UpdateWorkerMoveSheet(float now)
        {
            if (workerMoveSheetCloseAt < 0f) return;

            var sheetOpen = navigation != null && navigation.IsWorkerAllocationOpen;
            if (sheetOpen && now < workerMoveSheetCloseAt) return;

            workerMoveSheetCloseAt = -1f;
            SetWorkerMoveBackdrop(false);
            if (!sheetOpen) return;

            if (workerAllocation == null) workerAllocation = FindAnyObjectByType<WorkerAllocationPresenter>();
            if (workerAllocation != null && workerAllocation.TryGetComponent<ResortWindowView>(out var window))
                window.Close();
        }

        private void FinishWorkerGuide()
        {
            introductionStep = StartWaveStep;
            guidedWorkerSource = null;
            HideIntroduction();
            HideCue();
            ReturnFromGuidedFocus(Time.unscaledTime);
        }

        private bool UpdateGuidedUpgrade(float now)
        {
            if (gameplay.CurrentPhase != GamePhase.AWAITING_WAVE || gameplay.CompletedWaves != 1
                || !UpgradeLessonEnabled())
            {
                if (guidedUpgradeBuilding.HasValue) FinishGuidedUpgrade();
                return false;
            }
            if (guidedFocusReturning) return true;

            if (buildingInfo != null && buildingInfo.isActiveAndEnabled)
            {
                if (!guidedUpgradeBuilding.HasValue) return false;
                overlay.HideAdvice();
                HideCue();
                return true;
            }

            if (HasSeenTip(IslandTutorialTip.UpgradeLocation))
            {
                if (!guidedUpgradeBuilding.HasValue) return false;
                FinishGuidedUpgrade();
                return true;
            }

            var startTarget = home?.StartWaveTarget;
            if (startTarget == null) return false;
            var obscured = GuidedLessonsObscured || (navigation != null && navigation.IsWorkerAllocationOpen);
            if (obscured)
            {
                if (!guidedUpgradeBuilding.HasValue) return false;
                overlay.HideAdvice();
                HideCue();
                return true;
            }

            if (!guidedUpgradeBuilding.HasValue)
            {
                var example = UpgradeLocationExample();
                if (!example.HasValue) return false;
                guidedUpgradeBuilding = example.Value.BuildingId;
                FocusGuidedBuilding(guidedUpgradeBuilding.Value, now);
            }
            if (guidedFocusActive && now < guidedFocusEndsAt) return true;
            overlay.ShowSummerLesson(startTarget, UpgradeGuideCopy, null, ReducedMotion, upgrade: true);
            PointAtBuilding(guidedUpgradeBuilding.Value, "Tutorial Building Hand", doubleTap: true);
            return true;
        }

        private void OnUpgradeDetailsOpened(BuildingId building)
        {
            if (gameplay == null || gameplay.CurrentPhase != GamePhase.AWAITING_WAVE || gameplay.CompletedWaves != 1
                || !UpgradeLessonEnabled() || HasSeenTip(IslandTutorialTip.UpgradeLocation)
                || FindBuilding(building)?.UpgradeCost == null) return;

            MarkIslandTip(IslandTutorialTip.UpgradeLocation, Time.unscaledTime);
            overlay?.HideAdvice();
            HideCue();
        }

        private void FinishGuidedUpgrade()
        {
            guidedUpgradeBuilding = null;
            overlay.HideAdvice();
            HideCue();
            ReturnFromGuidedFocus(Time.unscaledTime);
        }

        private void PointAtBuilding(BuildingId building, string handName, bool doubleTap = false)
        {
            if (buildingSelection != null && buildingSelection.TryGetTutorialTarget(building, out var target, out var point)
                && overlay.ShowTapCue(target, ReducedMotion, point, handName, doubleTap)) return;

            var marker = home?.WorkerMarker(building);
            if (marker != null && Screen.safeArea.Contains(RectTransformUtility.WorldToScreenPoint(null, marker.position))
                && overlay.ShowTapCue(marker, ReducedMotion, cueName: handName, doubleTap: doubleTap)) return;
            HideCue();
        }

        private void FocusGuidedBuilding(BuildingId building, float now)
        {
            var visual = buildingSelection?.IntroductionBuildingVisual(building);
            if (ReducedMotion || visual == null) return;
            if (tutorialCamera == null) tutorialCamera = FindAnyObjectByType<ResortTouchCameraController>();
            if (tutorialCamera == null || !tutorialCamera.BeginTutorialTour()) return;
            guidedFocusActive = true;
            guidedFocusReturning = false;
            guidedFocusEndsAt = now + BuildingShotTransition;
            var rect = visual.rectTransform;
            tutorialCamera.FocusTutorialTour(rect.TransformPoint(rect.rect.center), BuildingShotTransition);
        }

        private void ReturnFromGuidedFocus(float now)
        {
            if (!guidedFocusActive) return;
            if (ReducedMotion)
            {
                EndGuidedFocus();
                return;
            }
            guidedFocusReturning = true;
            guidedFocusEndsAt = now + OverviewReturnDuration;
            tutorialCamera.ReturnTutorialTour(OverviewReturnDuration);
        }

        private void UpdateGuidedFocus(float now)
        {
            if (!guidedFocusActive) return;
            if (gameplay.CurrentPhase != GamePhase.AWAITING_WAVE || !UpgradeLessonEnabled() || ReducedMotion)
            {
                EndGuidedFocus();
                return;
            }
            if (guidedFocusEndsAt <= 0f || now < guidedFocusEndsAt) return;
            if (guidedFocusReturning)
            {
                EndGuidedFocus();
                return;
            }
            tutorialCamera.ReleaseTutorialFocus();
            guidedFocusEndsAt = 0f;
        }

        private void EndGuidedFocus()
        {
            if (guidedFocusActive && tutorialCamera != null) tutorialCamera.EndTutorialTour();
            guidedFocusActive = guidedFocusReturning = false;
            guidedFocusEndsAt = 0f;
        }

        private void ResetGuidedLessons()
        {
            EndGuidedFocus();
            guidedWorkerSource = null;
            guidedUpgradeBuilding = null;
        }
    }
}
