using System.Collections.Generic;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class TouristVisualSpawner
    {
        [SerializeField] private bool individualTouristLifecycle;

        private readonly Dictionary<int, TouristRoutineState> individualRoutines = new Dictionary<int, TouristRoutineState>();
        private readonly List<TouristVisitSnapshot> visits = new List<TouristVisitSnapshot>();
        private WaveManager individualWave;
        private int individualWaveId;
        private float nextLanding;
        private WaveSnapshot queueLayoutSnapshot;
        private float queueSnapshotRemaining;
        private double patienceGrace;
        private readonly List<Vector2> poolDeck = new List<Vector2>();

        internal bool DrivesIndividualTourists => isActiveAndEnabled && synchronizeWithService && individualTouristLifecycle;
        internal bool UsesIndividualTourists => gameplayBootstrap?.TouristWave?.HasIndividualTourists == true;

        internal void StepManualWave(float deltaTime)
        {
            boatArrivalSignal?.StepManually(deltaTime);
            StepIndividualTourists(deltaTime);
        }

        internal int GetIndividualQueueCount(BuildingId building)
        {
            var count = 0;
            foreach (var tourist in individualRoutines.Values)
                if (tourist.AssignedBuilding == building && tourist.VisitPhase == TouristVisitPhase.Waiting
                    && tourist.WaitingForService && tourist.Tourist.activeInHierarchy)
                    count++;
            return count;
        }

        internal void CollectWalkableQueuePositions(float spacing, List<Vector2> positions)
        {
            positions.Clear();
            if (!EnsureNavigationMap("Tourist queues cannot be extended"))
                return;
            var bounds = islandBase.rect;
            var localStep = islandBase.InverseTransformVector(touristContainer.TransformVector(Vector2.right * spacing)).magnitude;
            if (localStep <= 0f)
                return;
            for (var y = bounds.yMin + localStep * 0.5f; y < bounds.yMax; y += localStep)
            for (var x = bounds.xMin + localStep * 0.5f; x < bounds.xMax; x += localStep)
            {
                var point = new Vector2(x, y);
                if (navigationMap.IsWalkable(point))
                    positions.Add(touristContainer.InverseTransformPoint(islandBase.TransformPoint(point)));
            }
        }

        private readonly List<Vector2> queuePathProbe = new List<Vector2>();

        internal bool IsQueuePositionReachable(Vector2 position)
        {
            var from = islandBase.InverseTransformPoint(touristContainer.TransformPoint(GetSpawnPointPosition()));
            var target = islandBase.InverseTransformPoint(touristContainer.TransformPoint(position));
            return navigationMap.IsWalkable(target) && navigationMap.TryFindPath(from, target, queuePathProbe);
        }

        internal bool CanApproachAuthoredQueueHead(Vector2 position)
        {
            if (!EnsureNavigationMap("Tourist queues cannot be placed"))
                return false;
            var from = islandBase.InverseTransformPoint(touristContainer.TransformPoint(GetSpawnPointPosition()));
            var target = islandBase.InverseTransformPoint(touristContainer.TransformPoint(position));
            if (!TryFindWalkableRoute(from, target, queuePathProbe) || queuePathProbe.Count == 0)
                return false;
            var reached = (Vector2)touristContainer.InverseTransformPoint(
                islandBase.TransformPoint(queuePathProbe[queuePathProbe.Count - 1]));
            return (reached - position).sqrMagnitude <= 30f * 30f;
        }

        private bool StepIndividualTourists(float deltaTime)
        {
            if (!UsesIndividualTourists)
                return false;
            var wave = gameplayBootstrap.TouristWave;
            if (wave.CurrentPhase != GamePhase.WAVE_ACTIVE && wave.CurrentPhase != GamePhase.WAVE_PAUSED)
                return true;
            if (boatArrivalSignal == null || !boatArrivalSignal.HasArrived)
                return true;
            if (individualWave != wave || individualWaveId != wave.CurrentWaveId)
            {
                if (individualWave != null)
                {
                    DeactivateTourists();
                    StopCapturingIndividualPaths();
                }
                individualWave = wave;
                individualWave.CapturingTouristPaths += CaptureIndividualPaths;
                individualWaveId = wave.CurrentWaveId;
                individualRoutines.Clear();
                queueLayoutSnapshot = null;
                nextLanding = 0f;
                patienceGrace = gameplayBootstrap.ProgressionConfiguration?.PatienceGrace ?? 10d;
            }
            BeginPresentation();
            if (!presentingWave)
                return true;

            var moving = wave.CurrentPhase == GamePhase.WAVE_ACTIVE && gameplayBootstrap.CanAnimateTourists;
            queueSnapshotRemaining -= deltaTime;
            if (queueLayoutSnapshot == null || queueSnapshotRemaining <= 0f)
            {
                queueLayoutSnapshot = wave.CaptureSnapshot(includeCompletionRecords: false);
                queueSnapshotRemaining = synchronizationInterval;
            }
            if (moving)
            {
                nextLanding -= deltaTime;
                if (nextLanding <= 0f && wave.TryDisembarkTourist(true, out _))
                {
                    // Keep a gap when several first visits release together or the gangway was busy.
                    var spacing = queueLayoutSnapshot.ArrivalDuration / Mathf.Max(1, queueLayoutSnapshot.VisualGuestCount - 1);
                    nextLanding = Mathf.Max(0.4f, (float)(spacing * 0.5d));
                }
            }
            wave.ReadTouristVisits(visits);
            foreach (var visit in visits)
            {
                var existing = individualRoutines.TryGetValue(visit.State.Id, out var routine);
                if (!existing)
                    routine = CreateIndividualRoutine(visit, wave.CurrentWaveId);
                if (moving)
                    routine.RouteRetryRemaining -= deltaTime;
                if (moving || !existing)
                    RouteIndividual(routine, visit, restoring: !existing && visit.State.HasPosition);
            }
            ActiveTouristCount = individualRoutines.Count;
            if (!moving)
                return true;

            AdvanceTourists(deltaTime);
            foreach (var visit in visits)
            {
                if (!individualRoutines.TryGetValue(visit.State.Id, out var routine))
                    continue;
                if (routine.Completed)
                {
                    individualRoutines.Remove(visit.State.Id);
                    continue;
                }
                UpdateIndividualPosition(wave, routine, visit);
            }
            return true;
        }

        private TouristRoutineState CreateIndividualRoutine(TouristVisitSnapshot visit, int waveId)
        {
            var id = visit.State.Id;
            EnsurePool(individualRoutines.Count + 1);
            var visual = pooledTourists.Find(candidate => candidate != null && !IsTouristInUse(candidate));
            var routine = CreateSynchronizedRoutine(visual, visit.Building, waveId);
            var sprite = GetTouristSprite(waveId, id - 1);
            if (sprite != null)
                visual.GetComponent<UnityEngine.UI.Image>().sprite = sprite;
            routine.TouristId = id;
            routine.PreferredSeat = visit.State.Seat;
            routine.SpawnSlot = id - 1;
            routine.PathPosition = visit.State.HasPosition
                ? new Vector2(visit.State.X, visit.State.Y) : GetBoatBoardingPosition();
            touristRoutines.Add(routine);
            individualRoutines.Add(id, routine);
            return routine;
        }

        private void RouteIndividual(TouristRoutineState routine, TouristVisitSnapshot visit, bool restoring)
        {
            var phase = visit.State.Phase;
            if (routine.LeavingBuilding || routine.PortalExitRouteIndex >= 0
                && routine.RouteIndex == routine.PortalExitRouteIndex && !routine.AtDestination)
                return;
            if ((routine.RouteReady || routine.RouteRetryRemaining > 0f)
                && routine.VisitPhase == phase && routine.NeedUnitId == visit.NeedUnitId
                && routine.AssignedBuilding == visit.Building && routine.QueueRank == visit.QueueRank)
                return;
            var continuingApproach = routine.RouteReady && phase == TouristVisitPhase.Traveling
                && routine.VisitPhase == phase && routine.AssignedBuilding == visit.Building
                && routine.QueueRank == visit.QueueRank;
            routine.RouteRetryRemaining = 0f;

            if (routine.NeedUnitId != visit.NeedUnitId)
            {
                routine.WaitingFeedbackShown = false;
                routine.UnhappyFeedbackShown = false;
            }
            routine.VisitPhase = phase;
            routine.QueueRank = visit.QueueRank;
            routine.NeedUnitId = visit.NeedUnitId;
            if (continuingApproach)
                return;
            routine.AssignedBuilding = visit.Building;
            routine.RoutineIndex = ToDestinationIndex(visit.Building);
            routine.WaitingForService = phase == TouristVisitPhase.Waiting || phase == TouristVisitPhase.Traveling;
            routine.Disembarking = false;
            routine.Leaving = phase == TouristVisitPhase.Departing;

            if (restoring && visit.State.LeavingBuilding)
            {
                // A checkpoint can occur between service completion and reaching the aisle.
                // Continue exiting from that actual position using the building's exit route.
                routine.AssignedBuilding = visit.State.LastBuilding;
                routine.RoutineIndex = ToDestinationIndex(visit.State.LastBuilding);
                var start = routine.PathPosition;
                var leave = routine.Leaving;
                if (visit.State.Path.Points?.Length > 0)
                {
                    routine.RoutineIndex = PierDestination;
                    routine.Disembarking = true;
                    routine.LeavingBuilding = true;
                    RestoreIndividualPath(routine, start, visit.State.Path);
                }
                else
                {
                    if (routine.RoutineIndex == 2)
                        LoadRestaurantStairs(routine);
                    PrepareIndividualExit(routine, start, continueVisit: !leave);
                }
                return;
            }
            var savedPosition = routine.PathPosition;
            switch (phase)
            {
                case TouristVisitPhase.Disembarking:
                    SetIndividualLandingRoute(routine);
                    break;
                case TouristVisitPhase.BetweenVisits:
                    routine.Disembarking = true;
                    routine.AtDestination = true;
                    SetPose(routine, TouristPose.Idle);
                    SetTouristActive(routine.Tourist, true);
                    routine.RouteReady = true;
                    break;
                case TouristVisitPhase.Traveling:
                case TouristVisitPhase.Waiting:
                    SetIndividualQueueRoute(routine, visit, restoring);
                    break;
                case TouristVisitPhase.Admitted:
                    routine.RouteReady = PrepareIndividualSeatRoute(routine, placeImmediately: false);
                    break;
                case TouristVisitPhase.InService:
                    routine.RouteReady = PrepareIndividualSeatRoute(routine, placeImmediately: true);
                    break;
                case TouristVisitPhase.Departing:
                    SetIndividualDepartureRoute(routine, visit.State.LongestWait);
                    break;
            }
            var path = visit.State.Path;
            if (restoring && phase != TouristVisitPhase.InService && path.Phase == phase
                && path.QueueRank == visit.QueueRank && path.Points?.Length > 0)
                RestoreIndividualPath(routine, savedPosition, path);
        }

        private void SetIndividualLandingRoute(TouristRoutineState routine)
        {
            routine.Disembarking = true;
            routine.Route.Clear();
            routine.Route.Add(GetSpawnPointPosition());
            routine.RouteIndex = 0;
            routine.AtDestination = false;
            routine.RouteReady = true;
            SetTouristPosition(routine);
            SetTouristActive(routine.Tourist, true);
        }

        private void SetIndividualQueueRoute(TouristRoutineState routine, TouristVisitSnapshot visit, bool restoring)
        {
            if (!TryGetScriptedQueuePosition(queueLayoutSnapshot, visit.Building, visit.QueueRank, out var slot))
            {
                routine.RouteReady = false;
                routine.RouteRetryRemaining = 0.5f;
                return;
            }
            if (!restoring && routine.AtDestination && (routine.PathPosition - slot).sqrMagnitude <= 1f)
            {
                routine.RouteReady = true;
                return;
            }
            if (restoring && visit.State.Phase == TouristVisitPhase.Waiting)
            {
                routine.Route.Clear();
                routine.Route.Add(slot);
                routine.PathPosition = slot;
                routine.AtDestination = true;
                routine.RouteReady = true;
                SetTouristPosition(routine);
                SetTouristActive(routine.Tourist, true);
                SetPose(routine, TouristPose.Idle);
                return;
            }
            var linePlace = new LiveNeed(visit.Building, 0, visit.QueueRank, slot);
            var start = routine.PathPosition;
            routine.RouteReady = PrepareQueuePlace(routine, start, linePlace, layout: queueLayoutSnapshot)
                || PrepareQueueRouteViaLanding(routine, start, linePlace);
            if (!routine.RouteReady)
                routine.RouteRetryRemaining = 0.5f;
        }

        private bool PrepareQueueRouteViaLanding(TouristRoutineState routine, Vector2 start, LiveNeed place)
        {
            // Some entrance thresholds are beside two disconnected walkable
            // patches. Reuse the boat approach when a direct visit cannot be
            // connected to the line from that threshold.
            var landing = GetSpawnPointPosition();
            var from = islandBase.InverseTransformPoint(touristContainer.TransformPoint(start));
            var via = islandBase.InverseTransformPoint(touristContainer.TransformPoint(landing));
            if (!TryFindWalkableRoute(from, via, queuePathProbe)
                || !PrepareQueuePlace(routine, landing, place, layout: queueLayoutSnapshot))
                return false;
            for (var index = queuePathProbe.Count - 1; index >= 0; index--)
                routine.Route.Insert(0, touristContainer.InverseTransformPoint(islandBase.TransformPoint(queuePathProbe[index])));
            if (routine.PortalEntryRouteIndex >= 0)
                routine.PortalEntryRouteIndex += queuePathProbe.Count;
            if (routine.PortalExitRouteIndex >= 0)
                routine.PortalExitRouteIndex += queuePathProbe.Count;
            routine.PathPosition = start;
            SetTouristPosition(routine);
            return true;
        }

        private bool PrepareIndividualSeatRoute(TouristRoutineState routine, bool placeImmediately)
        {
            var start = routine.PathPosition;
            var onBarDeck = routine.RoutineIndex == 1;
            var ready = placeImmediately || onBarDeck
                ? PrepareDoorstepRoutine(routine)
                : PrepareRoutine(routine, start, 0f);
            if (!ready || routine.WaitingForBarSeat)
                return false;
            if (onBarDeck && !placeImmediately)
            {
                // The authored queue front and stools share the bar's deck,
                // which is cut out of the island navigation mask. Follow the
                // aisle in front of the stools before approaching the reserved one.
                var aisle = routine.Route[0];
                routine.Route.Insert(0, new Vector2(start.x, aisle.y));
                routine.PathPosition = start;
                SetTouristPosition(routine);
            }
            if (routine.Activity == TouristActivity.RelaxInPool)
            {
                if (!ReservePoolSeat(routine))
                    return false;
                GetPoolDeckRoute(routine.PoolSeat);
                routine.Route.AddRange(poolDeck);
            }
            if (placeImmediately)
                PlaceAtDestinationImmediately(routine);
            return true;
        }

        private void FinishIndividualService(TouristRoutineState routine)
        {
            var departurePosition = GetDeparturePosition(routine);
            var lounger = routine.PoolSeat;
            routine.ActivityView?.AdvanceDrink(false, 0f, 0f);
            ReleaseBarSeat(routine);
            if (routine.RoutineIndex == 2 && restaurantStairRoutes != null)
                restaurantStairRoutes.ReleaseDiner(routine.Tourist);
            routine.PoolSeat = null;
            routine.PreferredSeat = -1;
            routine.NeedUnitId = 0;
            routine.WaitingForService = false;
            // Use the normal exit, including stairs and the stool aisle, before
            // planning another destination from the shared walkable path.
            PrepareIndividualExit(routine, departurePosition, continueVisit: true, lounger);
        }

        private void PrepareIndividualExit(TouristRoutineState routine, Vector2 start,
            bool continueVisit, RectTransform lounger = null)
        {
            var fromRestaurant = routine.RoutineIndex == 2 && routine.RestaurantStairs.Count > 0;
            var fromBar = routine.RoutineIndex == 1;
            // Reception guests come back out of the front door and down its steps
            // to the authored front marker before joining the shared paths.
            var receptionDoor = routine.RoutineIndex == 0 ? GetReceptionEntryPoint() : null;
            var fromReception = receptionDoor != null && receptionPoint != null
                && (start - GetPointPosition(receptionDoor)).sqrMagnitude <= 4f;
            var aisle = fromRestaurant ? GetPointPosition(restaurantPoint)
                : fromBar ? GetBarApproachPosition(start)
                : fromReception ? GetPointPosition(receptionPoint)
                : routine.RoutineIndex == PoolDestination ? GetPointPosition(poolEntrancePoint) : start;
            routine.LeavingReceptionFrontDoor = fromReception;
            routine.RoutineIndex = PierDestination;
            routine.Disembarking = continueVisit;
            routine.Leaving = !continueVisit;
            routine.LeavingBuilding = continueVisit;
            routine.RouteReady = PrepareRoutine(routine, start, 0f, aisle, fromRestaurant);
            if (!routine.RouteReady)
            {
                routine.LeavingBuilding = false;
                return;
            }
            if (fromBar)
                KeepBarExitInFrontOfBar(routine);
            var deckSteps = 0;
            if (lounger != null && routine.Route.Count >= 2)
            {
                GetPoolDeckRoute(lounger);
                poolDeck.RemoveAt(poolDeck.Count - 1);
                poolDeck.Reverse();
                routine.Route.InsertRange(1, poolDeck);
                deckSteps = poolDeck.Count;
                if (routine.PortalEntryRouteIndex >= 0)
                    routine.PortalEntryRouteIndex += deckSteps;
                if (routine.PortalExitRouteIndex >= 0)
                    routine.PortalExitRouteIndex += deckSteps;
            }
            if (continueVisit && routine.PortalExitRouteIndex < 0)
            {
                var throughExit = Mathf.Min(routine.Route.Count, Mathf.Max(2 + deckSteps, routine.StairEndIndex + 1));
                // A short exit is safe only when its final waypoint connects to
                // the shared approach. Portal exits retain the complete walk to
                // the landing, where every queue has a proven route.
                var end = islandBase.InverseTransformPoint(touristContainer.TransformPoint(routine.Route[throughExit - 1]));
                var landing = islandBase.InverseTransformPoint(touristContainer.TransformPoint(GetSpawnPointPosition()));
                if (TryFindWalkableRoute(end, landing, queuePathProbe))
                    routine.Route.RemoveRange(throughExit, routine.Route.Count - throughExit);
            }
        }

        private void GetPoolDeckRoute(RectTransform lounger)
        {
            poolDeck.Clear();
            var artwork = (RectTransform)lounger.parent.parent.parent;
            var target = Rect.PointToNormalized(artwork.rect, artwork.InverseTransformPoint(lounger.position));
            var level = GetBuildingLevel(BuildingId.Pool);
            var leftDeck = level == 1 || level == 2 && lounger.GetSiblingIndex() < 2
                || level == 3 && lounger.GetSiblingIndex() == 0;
            if (leftDeck)
            {
                AddPoolDeckPoint(artwork, 0.09f, 0.26f);
                AddPoolDeckPoint(artwork, 0.11f, target.y - 0.02f);
                if (level == 1)
                {
                    // The level-one loungers are across the pool from the gate.
                    // Follow the left edge and the timber deck alongside them.
                    AddPoolDeckPoint(artwork, 0.29f, 0.52f);
                    AddPoolDeckPoint(artwork, target.x - 0.05f, target.y - 0.03f);
                }
            }
            else
            {
                AddPoolDeckPoint(artwork, 0.23f, 0.20f);
                AddPoolDeckPoint(artwork, target.x, Mathf.Min(0.20f, target.y - 0.06f));
            }
            poolDeck.Add(touristContainer.InverseTransformPoint(lounger.position));
        }

        private void AddPoolDeckPoint(RectTransform artwork, float x, float y)
        {
            var point = Rect.NormalizedToPoint(artwork.rect, new Vector2(x, y));
            poolDeck.Add(touristContainer.InverseTransformPoint(artwork.TransformPoint(point)));
        }

        private void SetIndividualDepartureRoute(TouristRoutineState routine, double longestWait)
        {
            routine.RoutineIndex = PierDestination;
            routine.RouteReady = PrepareRoutine(routine, routine.PathPosition, 0f);
            if (routine.RouteReady)
                routine.Route.Add(GetBoatBoardingPosition());
            if (routine.RouteReady && longestWait > patienceGrace && !routine.DepartureFeedbackAssigned)
            {
                queueVisualizer ??= GetComponent<GuestQueueVisualizer>();
                queueVisualizer?.ShowTouristFeedback(GuestBubbleKind.Unhappy, (RectTransform)routine.Tourist.transform, departure: true);
                routine.DepartureFeedbackAssigned = true;
            }
        }

        private void UpdateIndividualPosition(WaveManager wave, TouristRoutineState routine, TouristVisitSnapshot visit)
        {
            if (routine.LeavingBuilding && routine.AtDestination)
            {
                routine.LeavingBuilding = false;
                routine.RouteReady = false;
                routine.RouteRetryRemaining = 0f;
            }
            var position = routine.PathPosition;
            if (routine.VisitPhase == TouristVisitPhase.InService)
                position = GetDeparturePosition(routine);
            var seat = routine.PoolSeat != null ? routine.PoolSeat.GetSiblingIndex()
                : routine.RoutineIndex == 2 && restaurantStairRoutes != null
                    ? restaurantStairRoutes.GetDinerSeat(routine.Tourist) : routine.BarSeatIndex;
            wave.RecordTouristPosition(routine.TouristId, position.x, position.y, routine.LeavingBuilding, seat);
            if (!routine.AtDestination || !routine.RouteReady || routine.LeavingBuilding)
                return;

            switch (visit.State.Phase)
            {
                case TouristVisitPhase.Disembarking:
                    wave.TryReachIsland(routine.TouristId);
                    break;
                case TouristVisitPhase.Traveling:
                    if (wave.TryJoinTouristQueue(routine.TouristId))
                        routine.VisitPhase = TouristVisitPhase.Waiting;
                    break;
                case TouristVisitPhase.Waiting:
                    ShowIndividualWaitingFeedback(routine, visit.WaitingSeconds);
                    if (visit.QueueRank == 0 && wave.CanAdmitTourist(routine.TouristId))
                    {
                        // Prepare the actual seat approach before taking the guest
                        // out of the line. A failed route leaves the queue intact.
                        if (!PrepareIndividualSeatRoute(routine, placeImmediately: false))
                            break;
                        if (wave.TryAdmitTourist(routine.TouristId))
                        {
                            routine.ActivityView?.AdvanceDrink(false, 0f, 0f);
                            routine.WaitingForService = false;
                            routine.VisitPhase = TouristVisitPhase.Admitted;
                            routine.QueueRank = -1;
                        }
                    }
                    break;
                case TouristVisitPhase.Admitted:
                    if (wave.TrySeatTourist(routine.TouristId))
                        routine.VisitPhase = TouristVisitPhase.InService;
                    break;
            }
        }

        private void ShowIndividualWaitingFeedback(TouristRoutineState routine, double wait)
        {
            queueVisualizer ??= GetComponent<GuestQueueVisualizer>();
            var target = (RectTransform)routine.Tourist.transform;
            if (!routine.UnhappyFeedbackShown && wait > patienceGrace)
            {
                queueVisualizer?.ShowTouristFeedback(GuestBubbleKind.Unhappy, target);
                routine.UnhappyFeedbackShown = true;
            }
            else if (!routine.WaitingFeedbackShown && wait >= 1.5d && wait <= patienceGrace)
            {
                queueVisualizer?.ShowTouristFeedback(GuestBubbleKind.Waiting, target);
                routine.WaitingFeedbackShown = true;
            }
        }

        private float SpaceIndividualWalk(TouristRoutineState routine, float distance)
        {
            if (routine.RouteIndex >= routine.Route.Count)
                return distance;
            var waypoint = routine.Route[routine.RouteIndex];
            var toWaypoint = waypoint - routine.PathPosition;
            var direction = toWaypoint.normalized;
            var remainingSquared = toWaypoint.sqrMagnitude;
            if (direction.sqrMagnitude < 0.1f)
                return distance;
            const float separation = 18f;
            foreach (var other in touristRoutines)
            {
                if (other == routine || other.TouristId == 0 || other.AtDestination || other.Completed
                    || !other.Tourist.activeSelf || other.RouteIndex >= other.Route.Count
                    || (other.Route[other.RouteIndex] - waypoint).sqrMagnitude > 1f
                    || (other.PathPosition - waypoint).sqrMagnitude >= remainingSquared - 1f)
                    continue;
                var offset = other.PathPosition - routine.PathPosition;
                var ahead = Vector2.Dot(direction, offset);
                if (ahead <= 0f || ahead >= separation + distance
                    || (offset - direction * ahead).sqrMagnitude > separation * separation * 0.25f)
                    continue;
                var otherDirection = (other.Route[other.RouteIndex] - other.PathPosition).normalized;
                if (Vector2.Dot(direction, otherDirection) >= 0.7f)
                    distance = Mathf.Min(distance, Mathf.Max(0f, ahead - separation));
            }
            return distance;
        }

        private void CaptureIndividualPaths()
        {
            foreach (var routine in individualRoutines.Values)
            {
                if (!routine.RouteReady || routine.Completed || routine.VisitPhase == TouristVisitPhase.InService && !routine.LeavingBuilding)
                {
                    individualWave.RecordTouristPath(routine.TouristId, default);
                    continue;
                }
                var points = new float[routine.Route.Count * 2];
                for (var index = 0; index < routine.Route.Count; index++)
                {
                    points[index * 2] = routine.Route[index].x;
                    points[index * 2 + 1] = routine.Route[index].y;
                }
                individualWave.RecordTouristPath(routine.TouristId, new TouristPathCheckpoint
                {
                    Points = points, Cursor = Mathf.Min(routine.RouteIndex, routine.Route.Count), QueueRank = routine.QueueRank,
                    StairStart = routine.StairStartIndex, StairEnd = routine.StairEndIndex,
                    PortalEntry = routine.PortalEntryRouteIndex, PortalExit = routine.PortalExitRouteIndex,
                    PortalDelay = routine.PortalDelayRemaining, BoardingFade = routine.BoardingFadeRemaining,
                    BarAisle = routine.LeavingBarSeat, LeavingReceptionFrontDoor = routine.LeavingReceptionFrontDoor,
                    AtDestination = routine.AtDestination,
                    Visible = routine.Tourist.activeSelf, Phase = routine.VisitPhase
                });
            }
        }

        private void RestoreIndividualPath(TouristRoutineState routine, Vector2 position, TouristPathCheckpoint path)
        {
            routine.Route.Clear();
            for (var index = 0; index < path.Points.Length; index += 2)
                routine.Route.Add(new Vector2(path.Points[index], path.Points[index + 1]));
            routine.RouteIndex = path.Cursor;
            routine.StairStartIndex = path.StairStart;
            routine.StairEndIndex = path.StairEnd;
            routine.PortalEntryRouteIndex = path.PortalEntry;
            routine.PortalExitRouteIndex = path.PortalExit;
            routine.PortalDelayRemaining = path.PortalDelay;
            routine.BoardingFadeRemaining = path.BoardingFade;
            if (path.BoardingFade > 0f)
                ApplyBoardingFade(routine);
            routine.LeavingBarSeat = path.BarAisle;
            routine.LeavingReceptionFrontDoor = path.LeavingReceptionFrontDoor;
            routine.AtDestination = path.AtDestination;
            routine.RouteReady = true;
            routine.PathPosition = position;
            var rect = (RectTransform)routine.Tourist.transform;
            var targetIndex = Mathf.Clamp(routine.RouteIndex, 0, routine.Route.Count - 1);
            SetWalkingLayer(rect, routine.IsOnRestaurantStairRoute,
                IsAtForegroundEntrance(routine, targetIndex, routine.Route[targetIndex]), path.BarAisle);
            SetWalkingPosition(rect, position);
            SetTouristActive(routine.Tourist, path.Visible);
        }

        private void StopCapturingIndividualPaths()
        {
            if (individualWave == null)
                return;
            individualWave.CapturingTouristPaths -= CaptureIndividualPaths;
            individualWave = null;
        }
    }
}
