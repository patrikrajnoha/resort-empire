using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Synchronized mode: each visual assigned to a service or line represents one live need.
    /// A wave can have more needs than the visitor schedule, queue art or seats can represent.
    /// The simulation always owns the full counts and service timing.
    /// </summary>
    public sealed partial class TouristVisualSpawner
    {
        [Header("Service synchronization")]
        [SerializeField, Tooltip("Show one tourist per guest in service at each building, driven by the wave simulation. "
            + "When off, tourists follow the ambient destination loop.")]
        private bool synchronizeWithService;

        [SerializeField, Range(3, 20), Tooltip("Most tourists on the island at once in synchronized mode.")]
        private int synchronizedTouristLimit = 12;

        [SerializeField, Range(0, 6), Tooltip("Occupants shown for buildings whose guests are hidden inside (Reception, Bungalows, "
            + "or a Restaurant without dining seats).")]
        private int hiddenOccupantLimit = 2;

        [SerializeField, Min(0.05f), Tooltip("Seconds between reads of the wave's service data.")]
        private float synchronizationInterval = 0.25f;

        // Room for dissatisfied guests leaving after a wave, on top of the occupancy limit.
        private const int DepartureHeadroom = 12;

        private readonly Dictionary<GameObject, ITouristPoseView> poseViews = new Dictionary<GameObject, ITouristPoseView>();
        private bool presentingWave;
        private float synchronizationRemaining;
        private int nextSpawnSlot;
        private int synchronizedSpriteCursor;

        /// <summary>True while tourist visuals are on the island for the current wave, including guests leaving after it.</summary>
        public bool IsPresentingWave => synchronizeWithService ? presentingWave : ActiveTouristCount > 0;

        /// <summary>Whether tourists follow live service data. Set in the scene; exposed for tests and tools.</summary>
        public bool SynchronizeWithService
        {
            get => synchronizeWithService;
            set
            {
                if (synchronizeWithService == value)
                    return;
                DeactivateTourists();
                synchronizeWithService = value;
                SynchronizeImmediately();
            }
        }

        /// <summary>Tourists currently occupying or heading to <paramref name="buildingId"/> (not leaving).</summary>
        public int GetOccupantCount(BuildingId buildingId)
        {
            var count = 0;
            foreach (var routine in touristRoutines)
            {
                if (IsOccupant(routine) && routine.AssignedBuilding == buildingId
                    && (routine.TouristId == 0 || routine.AtDestination && routine.VisitPhase == TouristVisitPhase.InService))
                    count++;
            }

            return count;
        }

        /// <summary>Bar guests actually visible on stools, excluding walkers and the queue.</summary>
        public int VisibleBarSeatCount
        {
            get
            {
                var count = 0;
                foreach (var routine in touristRoutines)
                {
                    if (routine == null || routine.Completed || routine.Leaving || routine.WaitingForService
                        || routine.AssignedBuilding != BuildingId.BeachBar || !routine.AtDestination
                        || routine.BarSeatIndex < 0 || routine.Tourist == null || !routine.Tourist.activeInHierarchy)
                        continue;
                    count++;
                }

                return count;
            }
        }

        public bool HasVisibleRestaurantSeats => restaurantStairRoutes != null
            && restaurantStairRoutes.DiningSeatCount > 0;

        public int VisibleRestaurantSeatCount => restaurantStairRoutes == null
            ? 0 : restaurantStairRoutes.VisibleDinerCount;

        /// <summary>Tourists walking back to the pier.</summary>
        public int LeavingTouristCount
        {
            get
            {
                var count = 0;
                foreach (var routine in touristRoutines)
                {
                    if (routine.Synchronized && !routine.Completed && routine.Leaving)
                        count++;
                }

                return count;
            }
        }

        /// <summary>
        /// Sends one dissatisfied guest from <paramref name="buildingId"/> back to the pier after
        /// <paramref name="delay"/> seconds. Presentation only: the guest is not part of any queue or
        /// score. Returns the tourist's RectTransform so feedback (a sad bubble) can follow it.
        /// </summary>
        public bool TrySendDissatisfiedGuest(BuildingId buildingId, float delay, out RectTransform tourist)
        {
            tourist = null;
            if (!synchronizeWithService || !presentingWave)
                return false;

            if (gameplayFacade?.CurrentWaveSnapshot?.VisualGuestCount > 0)
            {
                foreach (var departure in touristRoutines)
                {
                    if (!departure.Leaving || departure.Completed || departure.DepartureFeedbackAssigned
                        || departure.AssignedBuilding != buildingId || !departure.Tourist.activeSelf)
                        continue;

                    departure.DepartureFeedbackAssigned = true;
                    tourist = (RectTransform)departure.Tourist.transform;
                    return true;
                }

                return false;
            }

            var destination = ToDestinationIndex(buildingId);
            // Departures are a short, capped farewell: they may exceed the occupancy limit while the
            // last served guests are still walking out, so the final results are shown in full.
            if (!IsBuildingShown(destination) || !TryAcquireTourist(out var visual, DepartureHeadroom))
                return false;

            var waveId = gameplayFacade?.CurrentWaveResult?.WaveId ?? gameplayFacade?.CurrentWaveSnapshot?.WaveId ?? 0;
            var routine = CreateSynchronizedRoutine(visual, buildingId, waveId);
            var start = GetExitPosition(destination);
            routine.Leaving = true;
            routine.RoutineIndex = PierDestination;
            if (!PrepareRoutine(routine, start, Mathf.Max(0f, delay)))
            {
                SetTouristActive(visual, false);
                return false;
            }

            if (delay > 0f)
            {
                routine.HiddenUntilStart = true;
                SetTouristActive(visual, false);
            }

            touristRoutines.Add(routine);
            ActiveTouristCount = CountActiveSynchronizedRoutines();
            tourist = (RectTransform)visual.transform;
            return true;
        }

        private void HandleNeedCompleted(NeedCompletionRecord record)
        {
            if (!synchronizeWithService || !presentingWave) return;
            foreach (var guest in touristRoutines)
            {
                if (guest.NeedUnitId != record.NeedUnitId || guest.Completed || guest.Leaving) continue;
                if (guest.TouristId != 0)
                    FinishIndividualService(guest);
                else
                    BeginLeaving(guest);
                break;
            }
            synchronizationRemaining = 0f;
        }

        private void SynchronizePresentation(GamePhase phase)
        {
            switch (phase)
            {
                case GamePhase.WAVE_INCOMING:
                case GamePhase.WAVE_ACTIVE:
                case GamePhase.WAVE_PAUSED:
                case GamePhase.WAVE_RESOLVING:
                    // Guests come ashore with the boat. A paused or restored wave waits for it too.
                    if (boatArrivalSignal == null || boatArrivalSignal.HasArrived)
                        BeginPresentation();
                    break;
                case GamePhase.WAVE_COMPLETE:
                    // Keep presenting: remaining and dissatisfied guests walk back to the pier.
                    break;
                default:
                    DeactivateTourists();
                    break;
            }
        }

        private void BeginPresentation()
        {
            if (presentingWave)
                return;

            if (touristContainer == null || touristPrefab == null || spawnPoint == null
                || receptionPoint == null || receptionExitPoint == null
                || barSeatPoint == null || restaurantPoint == null || islandBase == null)
            {
                Debug.LogWarning("Tourist visuals cannot spawn because island navigation references are missing.", this);
                return;
            }

            if (!EnsureNavigationMap("Tourist visuals cannot spawn"))
                return;

            touristRoutines.Clear();
            ActiveTouristCount = 0;
            synchronizationRemaining = 0f;
            synchronizedSpriteCursor = 0;
            presentingWave = true;
        }

        private void StepSynchronized(float deltaTime)
        {
            if (!presentingWave || gameplayFacade == null || gameplayFacade.CurrentPhase == GamePhase.WAVE_PAUSED)
                return;

            nextBoardingDelay = Mathf.Max(0f, nextBoardingDelay - deltaTime);
            synchronizationRemaining -= deltaTime;
            if (synchronizationRemaining > 0f)
                return;

            synchronizationRemaining = synchronizationInterval;
            SynchronizeOccupancy();
        }

        private void SynchronizeOccupancy()
        {
            var snapshot = gameplayBootstrap?.ReadTouristWaveSnapshot();
            if (snapshot != null && snapshot.WaveId > 0)
                ReconcileVisitors(snapshot);
        }

        private TouristRoutineState CreateSynchronizedRoutine(GameObject visual, BuildingId buildingId, int waveId)
        {
            if (visual.TryGetComponent<CanvasGroup>(out var visibility))
                visibility.alpha = 1f;
            visual.transform.SetParent(touristContainer, false);
            var rectTransform = (RectTransform)visual.transform;
            rectTransform.localScale = Vector3.one * WalkingTouristScale;
            rectTransform.localRotation = Quaternion.identity;
            var image = visual.GetComponent<Image>();
            var sprite = GetTouristSprite(waveId, synchronizedSpriteCursor++);
            if (image != null && sprite != null)
                image.sprite = sprite;

            visual.transform.SetAsLastSibling();
            return new TouristRoutineState
            {
                Tourist = visual,
                ActivityView = visual.GetComponent<TouristActivityView>(),
                Synchronized = true,
                AssignedBuilding = buildingId,
                SpawnSlot = nextSpawnSlot
            };
        }

        /// <summary>Route covering only the last steps into the building, for guests who come from its queue or are restored there.</summary>
        private bool PrepareDoorstepRoutine(TouristRoutineState routine)
        {
            var destination = routine.RoutineIndex;
            routine.Route.Clear();
            routine.RestaurantStairs.Clear();
            routine.StairStartIndex = 0;
            routine.StairEndIndex = 0;
            routine.PortalEntryRouteIndex = -1;
            routine.PortalExitRouteIndex = -1;
            routine.HideFromStartUntilPortalExit = false;
            routine.Activity = GetActivity(destination);
            routine.WaitingForBarSeat = false;

            switch (destination)
            {
                case 1:
                    if (!TryReserveBarSeat(routine))
                        return false;
                    var seat = GetBarSeatPosition(routine.BarSeatIndex);
                    routine.Route.Add(GetBarApproachPosition(seat));
                    routine.Route.Add(seat);
                    break;
                case 2:
                    if (LoadRestaurantStairs(routine))
                    {
                        routine.Route.Add(GetPointPosition(restaurantPoint));
                        routine.StairStartIndex = routine.Route.Count;
                        routine.Route.AddRange(routine.RestaurantStairs);
                        routine.StairEndIndex = routine.Route.Count;
                    }
                    else if (restaurantEntryPoint != null)
                    {
                        routine.Route.Add(GetPointPosition(restaurantEntryPoint));
                    }
                    else
                    {
                        return false;
                    }

                    break;
                default:
                    var entry = GetEntryPoint(destination);
                    if (entry == null)
                        return false;
                    routine.Route.Add(GetPointPosition(entry));
                    break;
            }

            routine.RouteIndex = 0;
            routine.AtDestination = false;
            routine.Completed = false;
            routine.DwellRemaining = 0f;
            routine.TalkingAnimationTime = 0f;
            routine.PathPosition = routine.Route[0];
            routine.StartDelayRemaining = 0f;
            routine.PortalDelayRemaining = 0f;
            routine.Tourist.transform.SetAsLastSibling();
            SetWalkingTouristScale(routine.Tourist);
            SetTouristPosition(routine);
            SetTouristActive(routine.Tourist, true);
            return true;
        }

        /// <summary>Seats or hides a restored guest at once, with no walk and no entrance puff.</summary>
        private void PlaceAtDestinationImmediately(TouristRoutineState routine)
        {
            routine.RouteIndex = routine.Route.Count;
            routine.PathPosition = routine.Route[routine.Route.Count - 1];
            var visible = routine.Activity != TouristActivity.HideInside;
            SetTouristActive(routine.Tourist, visible);
            SetTouristPosition(routine);
            EnterDestination(routine);
        }

        private void BeginLeaving(TouristRoutineState routine)
        {
            var wasInService = routine.AtDestination && !routine.WaitingForService && !routine.Disembarking;
            var leavingBarSeat = wasInService && routine.RoutineIndex == 1
                && routine.Tourist.transform.parent == barSeatOverlay;
            var departurePosition = wasInService ? GetDeparturePosition(routine) : routine.PathPosition;
            var navigationDeparturePosition = departurePosition;
            var leavingRestaurantStairs = wasInService && routine.RoutineIndex == 2 && routine.RestaurantStairs.Count > 0;
            if (leavingRestaurantStairs)
                navigationDeparturePosition = GetPointPosition(restaurantPoint);
            if (leavingBarSeat)
                navigationDeparturePosition = GetBarApproachPosition(departurePosition);

            routine.ActivityView?.AdvanceDrink(false, 0f, 0f);
            ReleaseBarSeat(routine);
            if (routine.RoutineIndex == 2 && restaurantStairRoutes != null)
                restaurantStairRoutes.ReleaseDiner(routine.Tourist);
            routine.PoolSeat = null;
            routine.NeedUnitId = 0;
            routine.WaitingForService = false;
            routine.Disembarking = false;
            routine.Tourist.transform.SetParent(touristContainer, false);
            routine.Leaving = true;
            routine.RoutineIndex = PierDestination;
            if (!PrepareRoutine(routine, departurePosition, 0f, navigationDeparturePosition, leavingRestaurantStairs))
            {
                SetTouristActive(routine.Tourist, false);
                CompleteRoutine(routine);
            }
            else if (leavingBarSeat)
                KeepBarExitInFrontOfBar(routine);
        }

        private void RemoveFinishedSynchronizedRoutines()
        {
            for (var index = touristRoutines.Count - 1; index >= 0; index--)
            {
                var routine = touristRoutines[index];
                if (routine != null && routine.Synchronized && routine.Completed)
                    touristRoutines.RemoveAt(index);
            }

            ActiveTouristCount = CountActiveSynchronizedRoutines();
        }

        private bool TryAcquireTourist(out GameObject visual, int extraHeadroom)
        {
            visual = null;
            var limit = synchronizedTouristLimit + Mathf.Max(0, extraHeadroom);
            if (CountActiveSynchronizedRoutines() >= limit)
                return false;

            EnsurePool(Mathf.Min(limit, touristRoutines.Count + 1));
            foreach (var candidate in pooledTourists)
            {
                if (candidate == null || IsTouristInUse(candidate))
                    continue;
                visual = candidate;
                return true;
            }

            return false;
        }

        private bool IsTouristInUse(GameObject visual)
        {
            foreach (var routine in touristRoutines)
            {
                if (routine.Tourist == visual && !routine.Completed)
                    return true;
            }

            return false;
        }

        private int CountActiveSynchronizedRoutines()
        {
            var count = 0;
            foreach (var routine in touristRoutines)
            {
                if (routine != null && routine.Synchronized && !routine.Completed)
                    count++;
            }

            return count;
        }

        private static bool IsOccupant(TouristRoutineState routine)
        {
            return routine != null && routine.Synchronized && !routine.Completed && !routine.WaitingForService
                && !routine.Leaving && routine.NeedUnitId != 0;
        }

        private int GetVisualCapacity(int destination)
        {
            switch (destination)
            {
                case 1:
                    return GetBarSeatCapacity();
                case 2:
                    var tables = restaurantStairRoutes == null ? 0 : restaurantStairRoutes.DiningSeatCount;
                    return tables > 0 ? tables : hiddenOccupantLimit;
                case PoolDestination:
                    return CountPoolLoungers();
                default:
                    return hiddenOccupantLimit;
            }
        }

        private int CountPoolLoungers()
        {
            var levelIndex = GetBuildingLevel(BuildingId.Pool) - 1;
            if (poolSeatLayouts == null || levelIndex < 0 || levelIndex >= poolSeatLayouts.Length)
                return 0;

            var layout = poolSeatLayouts[levelIndex];
            if (layout == null || !layout.gameObject.activeInHierarchy)
                return 0;

            var count = 0;
            for (var index = 0; index < layout.childCount; index++)
            {
                if (layout.GetChild(index).gameObject.activeInHierarchy)
                    count++;
            }

            return count;
        }

        private bool IsBuildingShown(int destination)
        {
            if (IsPurchasedDestination(destination))
                return GetEntryPoint(destination) != null && IsDestinationAvailable(destination);
            return destination >= 0 && destination < DestinationCount;
        }

        private Vector2 GetExitPosition(int destination)
        {
            switch (destination)
            {
                case 0: return GetPointPosition(receptionExitPoint);
                case 1: return GetPointPosition(barSeatPoint);
                case 2: return GetPointPosition(restaurantPoint);
                default:
                    var entry = GetEntryPoint(destination);
                    return entry != null ? GetPointPosition(entry) : GetSpawnPointPosition();
            }
        }

        private static int ToDestinationIndex(BuildingId buildingId)
        {
            switch (buildingId)
            {
                case BuildingId.Reception: return 0;
                case BuildingId.BeachBar: return 1;
                case BuildingId.Restaurant: return 2;
                case BuildingId.Pool: return PoolDestination;
                default: return BungalowsDestination;
            }
        }

        private void SetPose(TouristRoutineState routine, TouristPose pose)
        {
            if (routine.Pose == pose || routine.Tourist == null)
                return;

            routine.Pose = pose;
            if (!poseViews.TryGetValue(routine.Tourist, out var view))
            {
                view = routine.Tourist.GetComponent<ITouristPoseView>();
                poseViews.Add(routine.Tourist, view);
            }

            view?.SetPose(pose);
        }
    }
}
