using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Synchronized mode: tourists mirror the wave simulation instead of following an ambient loop.
    /// Each building shows one tourist per guest it is actually serving (up to what its art can
    /// seat); a tourist arrives when service starts and walks back to the pier when it ends. After
    /// the wave the remaining guests leave and dissatisfied guests can be sent home on request.
    /// Everything is read from snapshots, so pausing, resuming or restoring a saved wave rebuilds
    /// the same picture without duplicates. Nothing here changes gameplay state.
    /// </summary>
    public sealed partial class TouristVisualSpawner
    {
        private static readonly BuildingId[] SynchronizedBuildings =
        {
            BuildingId.Reception,
            BuildingId.Restaurant,
            BuildingId.BeachBar,
            BuildingId.Pool,
            BuildingId.Bungalows
        };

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

        [SerializeField, Min(0f), Tooltip("A guest whose service ended before they arrived still visits this long before leaving.")]
        private float minimumVisitSeconds = 1.2f;

        // Room for dissatisfied guests leaving after a wave, on top of the occupancy limit.
        private const int DepartureHeadroom = 12;

        private readonly TouristOccupancyDirector occupancyDirector = new TouristOccupancyDirector();
        private readonly List<BuildingServiceState> serviceStates = new List<BuildingServiceState>(5);
        private readonly List<OccupancyDispatch> dispatches = new List<OccupancyDispatch>();
        private readonly List<BuildingId> releases = new List<BuildingId>();
        private readonly Dictionary<GameObject, ITouristPoseView> poseViews = new Dictionary<GameObject, ITouristPoseView>();
        private readonly Dictionary<BuildingId, int> completedServices = new Dictionary<BuildingId, int>();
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
                if (IsOccupant(routine) && routine.AssignedBuilding == buildingId)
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

            if (scriptedWaveId > 0 || gameplayFacade?.CurrentWaveSnapshot?.VisualGuestCount > 0)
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
            if (!synchronizeWithService || !presentingWave)
                return;

            completedServices.TryGetValue(record.BuildingId, out var count);
            completedServices[record.BuildingId] = count + 1;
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
            occupancyDirector.Reset();
            completedServices.Clear();
            ActiveTouristCount = 0;
            synchronizationRemaining = 0f;
            synchronizedSpriteCursor = 0;
            presentingWave = true;
        }

        private void StepSynchronized(float deltaTime)
        {
            if (!presentingWave || gameplayFacade == null || gameplayFacade.CurrentPhase == GamePhase.WAVE_PAUSED)
                return;

            synchronizationRemaining -= deltaTime;
            if (synchronizationRemaining > 0f)
                return;

            synchronizationRemaining = synchronizationInterval;
            SynchronizeOccupancy();
        }

        private void SynchronizeOccupancy()
        {
            var snapshot = gameplayFacade.CurrentWaveSnapshot;
            var waveId = snapshot == null ? 0 : snapshot.WaveId;
            serviceStates.Clear();
            foreach (var buildingId in SynchronizedBuildings)
            {
                var destination = ToDestinationIndex(buildingId);
                var inService = 0;
                var waiting = 0;
                var hasNeed = false;
                if (snapshot != null)
                {
                    foreach (var need in snapshot.Needs)
                    {
                        if (need.BuildingId != buildingId)
                            continue;
                        inService = need.ActiveServiceCount;
                        waiting = need.WaitingQueueLength;
                        hasNeed = true;
                        break;
                    }
                }

                serviceStates.Add(new BuildingServiceState(
                    buildingId,
                    inService,
                    waiting,
                    GetVisualCapacity(destination),
                    hasNeed && IsBuildingShown(destination)));
            }

            // Each finished service sends one occupant home first. When the next waiting guest is
            // admitted in the same interval the count is unchanged, but the turnover stays visible.
            foreach (var pair in completedServices)
            {
                for (var count = 0; count < pair.Value; count++)
                    ReleaseOccupant(pair.Key);
            }

            completedServices.Clear();
            if (snapshot != null && snapshot.VisualGuestCount > 0)
            {
                SynchronizeScriptedVisitors(snapshot);
                return;
            }

            if (snapshot != null)
                SynchronizeFallbackQueues(snapshot);

            dispatches.Clear();
            releases.Clear();
            var free = Mathf.Max(0, synchronizedTouristLimit - CountActiveSynchronizedRoutines());
            occupancyDirector.Plan(waveId, serviceStates, GetOccupantCount, free, dispatches, releases);

            foreach (var buildingId in releases)
                ReleaseOccupant(buildingId);

            for (var index = 0; index < dispatches.Count; index++)
                Dispatch(dispatches[index], index, waveId);

            ActiveTouristCount = CountActiveSynchronizedRoutines();
        }

        private void SynchronizeFallbackQueues(WaveSnapshot snapshot)
        {
            foreach (var building in serviceStates)
            {
                var waiting = CountScriptedQueue(building.BuildingId);
                foreach (var guest in touristRoutines)
                {
                    if (waiting <= building.Waiting)
                        break;
                    if (guest.Completed || !guest.WaitingForService || guest.AssignedBuilding != building.BuildingId)
                        continue;

                    // A queued need was admitted or finished. Keep the same character
                    // if there is a service place; otherwise send it back to the pier.
                    if (GetOccupantCount(building.BuildingId) < building.Target
                        && TryAdmitScriptedGuest(guest))
                    {
                        waiting--;
                        continue;
                    }

                    LeaveScriptedQueue(guest);
                    waiting--;
                }

                while (waiting < building.Waiting && CountActiveSynchronizedRoutines() < synchronizedTouristLimit)
                {
                    if (!TryGetScriptedQueuePosition(snapshot, building.BuildingId, waiting, out var slot)
                        || !TryAcquireTourist(out var visual, 0))
                        break;

                    var guest = CreateSynchronizedRoutine(visual, building.BuildingId, snapshot.WaveId);
                    guest.RoutineIndex = ToDestinationIndex(building.BuildingId);
                    if (!PrepareScriptedQueueRoute(guest, GetBoatBoardingPosition(), slot, true))
                    {
                        SetTouristActive(visual, false);
                        break;
                    }

                    touristRoutines.Add(guest);
                    waiting++;
                }
            }
        }

        private void Dispatch(OccupancyDispatch dispatch, int orderInBatch, int waveId)
        {
            var destination = ToDestinationIndex(dispatch.BuildingId);
            if (!TryAcquireTourist(out var visual, 0))
                return;

            var routine = CreateSynchronizedRoutine(visual, dispatch.BuildingId, waveId);
            routine.RoutineIndex = destination;
            var origin = dispatch.Origin;
            // Guests inside Reception or Bungalows are hidden anyway: the queue visuals already show
            // the waiting guest walking in, so a second figure at the door would only duplicate it.
            if (origin == TouristOrigin.Queue && GetActivity(destination) == TouristActivity.HideInside)
                origin = TouristOrigin.InPlace;

            bool prepared;
            if (origin == TouristOrigin.Pier)
            {
                routine.SpawnSlot = nextSpawnSlot++;
                var start = GetBoatBoardingPosition();
                prepared = PrepareRoutine(routine, start, orderInBatch * 0.35f, GetSpawnPointPosition());
            }
            else
            {
                prepared = PrepareDoorstepRoutine(routine);
            }

            if (!prepared)
            {
                ReleaseBarSeat(routine);
                SetTouristActive(visual, false);
                return;
            }

            touristRoutines.Add(routine);
            if (origin == TouristOrigin.InPlace)
                PlaceAtDestinationImmediately(routine);
        }

        private TouristRoutineState CreateSynchronizedRoutine(GameObject visual, BuildingId buildingId, int waveId)
        {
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
                AssignedAt = Time.unscaledTime,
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

        private void ReleaseOccupant(BuildingId buildingId)
        {
            // Prefer the guest who has been there longest; otherwise turn back the latest one en route.
            TouristRoutineState seated = null;
            TouristRoutineState enRoute = null;
            foreach (var routine in touristRoutines)
            {
                if (!IsOccupant(routine) || routine.AssignedBuilding != buildingId)
                    continue;

                if (routine.AtDestination)
                {
                    if (seated == null || routine.AssignedAt < seated.AssignedAt)
                        seated = routine;
                }
                else if (enRoute == null || routine.AssignedAt > enRoute.AssignedAt)
                {
                    enRoute = routine;
                }
            }

            if (seated != null)
                BeginLeaving(seated);
            else if (enRoute != null)
                enRoute.ReleaseOnArrival = true;
        }

        private void BeginLeaving(TouristRoutineState routine)
        {
            var leavingBarSeat = routine.RoutineIndex == 1 && routine.Tourist.transform.parent == barSeatOverlay;
            var departurePosition = GetDeparturePosition(routine);
            var navigationDeparturePosition = departurePosition;
            var leavingRestaurantStairs = routine.RoutineIndex == 2 && routine.RestaurantStairs.Count > 0;
            if (leavingRestaurantStairs)
                navigationDeparturePosition = GetPointPosition(restaurantPoint);
            if (routine.RoutineIndex == 1 && barSeatPoint != null)
                navigationDeparturePosition = GetBarApproachPosition(departurePosition);

            ReleaseBarSeat(routine);
            if (routine.RoutineIndex == 2 && restaurantStairRoutes != null)
                restaurantStairRoutes.ReleaseDiner(routine.Tourist);
            routine.PoolSeat = null;
            routine.Tourist.transform.SetParent(touristContainer, false);
            routine.Leaving = true;
            routine.ReleaseOnArrival = false;
            routine.RoutineIndex = PierDestination;
            if (!PrepareRoutine(routine, departurePosition, 0f, navigationDeparturePosition, leavingRestaurantStairs))
            {
                SetTouristActive(routine.Tourist, false);
                CompleteRoutine(routine);
            }
            else if (leavingBarSeat)
                KeepBarExitInFrontOfBar(routine);
        }

        private float GetSynchronizedDwell(TouristRoutineState routine)
        {
            return routine.ReleaseOnArrival ? minimumVisitSeconds : float.PositiveInfinity;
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
                && !routine.Leaving && !routine.ReleaseOnArrival;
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
