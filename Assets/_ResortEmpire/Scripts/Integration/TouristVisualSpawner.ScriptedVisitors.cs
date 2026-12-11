using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class TouristVisualSpawner
    {
        private readonly struct LiveNeed
        {
            public LiveNeed(BuildingId building, int demand, int queueRank, Vector2 queueSlot = default)
            {
                Building = building;
                Demand = demand;
                QueueRank = queueRank;
                QueueSlot = queueSlot;
            }

            public BuildingId Building { get; }
            public int Demand { get; }
            public int QueueRank { get; }
            public Vector2 QueueSlot { get; }
            public bool IsWaiting => QueueRank >= 0;
        }

        private readonly int[] arrivalsByBuilding = new int[DestinationCount];
        private readonly int[] representedServiceCounts = new int[DestinationCount];
        private readonly Dictionary<long, LiveNeed> representedNeeds = new Dictionary<long, LiveNeed>();
        private readonly HashSet<long> boundNeeds = new HashSet<long>();
        private readonly HashSet<long> failedRoutes = new HashSet<long>();
        private readonly Dictionary<BuildingId, List<Vector2>> fallbackQueueRoutes = new Dictionary<BuildingId, List<Vector2>>();
        private GuestQueueVisualizer queueVisualizer;
        private bool observedWaveStart;
        private double? restoredArrivalElapsed;
        private int representedWaveId;
        private string representedProfile;
        private int scriptedVisitorsArrived;
        private float nextBoardingDelay;

        private void ReconcileVisitors(WaveSnapshot snapshot)
        {
            var profile = gameplayBootstrap.ProfileId;
            var newWave = representedWaveId != snapshot.WaveId || representedProfile != profile;
            if (newWave)
            {
                if (representedWaveId != 0)
                {
                    DeactivateTourists();
                    BeginPresentation();
                }
                representedWaveId = snapshot.WaveId;
                representedProfile = profile;
                scriptedVisitorsArrived = 0;
                nextSpawnSlot = 0;
                nextBoardingDelay = 0f;
                Array.Clear(arrivalsByBuilding, 0, arrivalsByBuilding.Length);
                fallbackQueueRoutes.Clear();
            }

            CaptureRepresentableNeeds(snapshot);
            ReconcileBoundVisitors();
            var scripted = snapshot.VisualGuestCount > 0;
            var limit = scripted ? Math.Max(synchronizedTouristLimit, snapshot.VisualGuestCount) : synchronizedTouristLimit;
            var due = scripted ? CountScheduledArrivals(snapshot, snapshot.ArrivalElapsed) : 0;
            if (newWave && !observedWaveStart)
            {
                // Seats and queues come from the restored simulation. Only the unused part of the
                // original arrival schedule may generate new disembarkations.
                scriptedVisitorsArrived = scripted
                    ? CountScheduledArrivals(snapshot, restoredArrivalElapsed ?? snapshot.ArrivalElapsed)
                    : 0;
                var restoredLimit = scripted ? scriptedVisitorsArrived : limit;
                while (CountActiveSynchronizedRoutines() < restoredLimit
                       && TryAddRepresentative(snapshot, limit, restoreInPlace: true)) { }
                nextSpawnSlot = Math.Max(nextSpawnSlot, scriptedVisitorsArrived);
            }

            if (scripted)
            {
                // Visitors without an available representative slot may disembark, but they
                // cannot occupy service art or join a line until a real need is assigned.
                foreach (var guest in touristRoutines)
                {
                    if (!guest.Disembarking || guest.Completed || !guest.AtDestination) continue;
                    if (!TryBindRepresentative(guest, snapshot, fromPier: false, restoreInPlace: false))
                        StartUnassignedDeparture(guest);
                }

                while (scriptedVisitorsArrived < due && TryAddRepresentative(snapshot, limit, allowDisembarkation: true))
                    scriptedVisitorsArrived++;
            }
            else
            {
                while (CountActiveSynchronizedRoutines() < limit
                       && TryAddRepresentative(snapshot, limit)) { }
            }

            ActiveTouristCount = CountActiveSynchronizedRoutines();
        }

        private static int CountScheduledArrivals(WaveSnapshot snapshot, double elapsed) =>
            elapsed >= snapshot.ArrivalDuration ? snapshot.VisualGuestCount
                : snapshot.VisualGuestCount <= 0 ? 0
                : 1 + (int)Math.Floor(elapsed * (snapshot.VisualGuestCount - 1) / snapshot.ArrivalDuration);

        private void CaptureRepresentableNeeds(WaveSnapshot snapshot)
        {
            representedNeeds.Clear();
            foreach (var flow in snapshot.Needs)
            {
                var destination = ToDestinationIndex(flow.BuildingId);
                if (!IsBuildingShown(destination)) continue;

                var seats = GetVisualCapacity(destination);
                // Keep existing service representatives before allocating unused seats. A queue
                // admission must not evict an active representative just because art has fewer seats.
                foreach (var service in flow.ActiveUnits)
                {
                    if (seats == 0) break;
                    if (!IsAlreadyRepresentingService(service.NeedUnitId)) continue;
                    representedNeeds.Add(service.NeedUnitId, new LiveNeed(flow.BuildingId, flow.DemandTotal, -1));
                    seats--;
                }

                foreach (var service in flow.ActiveUnits)
                {
                    if (seats == 0) break;
                    if (representedNeeds.TryAdd(service.NeedUnitId, new LiveNeed(flow.BuildingId, flow.DemandTotal, -1)))
                        seats--;
                }

                for (var rank = 0; rank < flow.WaitingUnitIds.Count; rank++)
                {
                    if (!TryGetScriptedQueuePosition(snapshot, flow.BuildingId, rank, out var slot)) break;
                    representedNeeds.Add(flow.WaitingUnitIds[rank], new LiveNeed(flow.BuildingId, flow.DemandTotal, rank, slot));
                }
            }
        }

        private bool IsAlreadyRepresentingService(long unitId)
        {
            foreach (var guest in touristRoutines)
                if (guest.NeedUnitId == unitId && IsOccupant(guest))
                    return true;
            return false;
        }

        private void ReconcileBoundVisitors()
        {
            boundNeeds.Clear();
            Array.Clear(representedServiceCounts, 0, representedServiceCounts.Length);
            foreach (var guest in touristRoutines)
            {
                if (guest.Completed || guest.Leaving || guest.NeedUnitId == 0) continue;
                if (!representedNeeds.TryGetValue(guest.NeedUnitId, out var need))
                {
                    BeginLeaving(guest);
                    continue;
                }

                if (need.IsWaiting)
                {
                    if ((!guest.WaitingForService || (guest.Route[guest.Route.Count - 1] - need.QueueSlot).sqrMagnitude > 1f)
                        && !PrepareScriptedQueueRoute(guest, guest.PathPosition, need.QueueSlot))
                    {
                        BeginLeaving(guest);
                        continue;
                    }
                }
                else
                {
                    if (guest.WaitingForService)
                    {
                        if (!PrepareRoutine(guest, guest.PathPosition, 0f) || guest.WaitingForBarSeat)
                        {
                            BeginLeaving(guest);
                            continue;
                        }
                        guest.WaitingForService = false;
                    }

                    representedServiceCounts[(int)need.Building]++;
                }

                boundNeeds.Add(guest.NeedUnitId);
            }
        }

        private bool TryAddRepresentative(WaveSnapshot snapshot, int limit, bool restoreInPlace = false,
            bool allowDisembarkation = false)
        {
            if (!TryAcquireTourist(out var visual, Mathf.Max(0, limit - synchronizedTouristLimit))) return false;
            var guest = CreateSynchronizedRoutine(visual, default, snapshot.WaveId);
            if (!TryBindRepresentative(guest, snapshot, fromPier: true, restoreInPlace: restoreInPlace))
            {
                if (!allowDisembarkation)
                {
                    SetTouristActive(visual, false);
                    return false;
                }

                guest.Disembarking = true;
                guest.RoutineIndex = PierDestination;
                guest.PathPosition = GetBoatBoardingPosition();
                guest.Route.Add(guest.PathPosition);
                guest.Route.Add(GetSpawnPointPosition());
                SetTouristPosition(guest);
                SetTouristActive(visual, true);
            }

            if (allowDisembarkation)
            {
                guest.StartDelayRemaining = nextBoardingDelay;
                guest.HiddenUntilStart = nextBoardingDelay > 0f;
                if (guest.HiddenUntilStart) SetTouristActive(visual, false);
                nextBoardingDelay += 0.18f;
            }

            touristRoutines.Add(guest);
            nextSpawnSlot++;
            return true;
        }

        private bool TryBindRepresentative(TouristRoutineState guest, WaveSnapshot wave, bool fromPier, bool restoreInPlace)
        {
            failedRoutes.Clear();
            var originalPosition = guest.PathPosition;
            var start = fromPier ? GetBoatBoardingPosition() : originalPosition;
            while (TrySelectUnboundNeed(wave, out var id, out var need))
            {
                guest.AssignedBuilding = need.Building;
                guest.RoutineIndex = ToDestinationIndex(need.Building);
                guest.NeedUnitId = id;
                guest.WaitingForService = need.IsWaiting;
                guest.Disembarking = false;

                bool prepared;
                if (restoreInPlace && need.IsWaiting)
                {
                    guest.Route.Clear();
                    guest.Route.Add(need.QueueSlot);
                    guest.RouteIndex = 0;
                    PlaceAtDestinationImmediately(guest);
                    prepared = true;
                }
                else if (restoreInPlace)
                {
                    prepared = PrepareDoorstepRoutine(guest);
                    if (prepared) PlaceAtDestinationImmediately(guest);
                }
                else if (need.IsWaiting)
                {
                    prepared = PrepareScriptedQueueRoute(guest, start, need.QueueSlot, fromPier);
                }
                else
                {
                    prepared = PrepareRoutine(guest, start, 0f, fromPier ? GetSpawnPointPosition() : start)
                        && !guest.WaitingForBarSeat;
                }

                if (prepared && !guest.Leaving && !guest.Completed)
                {
                    boundNeeds.Add(id);
                    if (!need.IsWaiting) representedServiceCounts[(int)need.Building]++;
                    arrivalsByBuilding[(int)need.Building]++;
                    return true;
                }

                if (guest.Leaving || guest.Completed) return true;
                ReleaseBarSeat(guest);
                guest.NeedUnitId = 0;
                failedRoutes.Add(id);
            }

            guest.WaitingForService = false;
            guest.PathPosition = originalPosition;
            return false;
        }

        private bool TrySelectUnboundNeed(WaveSnapshot wave, out long id, out LiveNeed need)
        {
            id = 0;
            need = default;
            var best = long.MinValue;
            foreach (var entry in representedNeeds)
            {
                var candidate = entry.Value;
                if (boundNeeds.Contains(entry.Key) || failedRoutes.Contains(entry.Key)) continue;
                var index = (int)candidate.Building;
                if (!candidate.IsWaiting && representedServiceCounts[index] >= GetVisualCapacity(ToDestinationIndex(candidate.Building)))
                    continue;

                // Use the existing demand mix to distribute scheduled visitors. An active seat
                // beats an equally suitable queue slot, and waiting candidates are in FIFO order.
                var score = (long)candidate.Demand * (nextSpawnSlot + 1L) - (long)arrivalsByBuilding[index] * wave.DemandTotal;
                if (score < best || (score == best && (!need.IsWaiting || candidate.IsWaiting))) continue;
                id = entry.Key;
                need = candidate;
                best = score;
            }

            return id != 0;
        }

        private void StartUnassignedDeparture(TouristRoutineState guest)
        {
            guest.Disembarking = false;
            guest.RoutineIndex = PierDestination;
            guest.Leaving = true;
            EnterDestination(guest);
        }

        private bool TryGetScriptedQueuePosition(WaveSnapshot snapshot, BuildingId building, int rank, out Vector2 position)
        {
            if (queueVisualizer == null)
                queueVisualizer = GetComponent<GuestQueueVisualizer>();
            // A rejected or exhausted authored layout is an intentional cap.
            if (queueVisualizer != null)
                return queueVisualizer.TryGetScriptedQueueSlot(snapshot, building, rank, out position);

            position = default;
            if (!fallbackQueueRoutes.TryGetValue(building, out var route))
            {
                route = new List<Vector2>();
                if (!TryGetQueueRoute(building, route))
                    return false;
                fallbackQueueRoutes.Add(building, route);
            }

            var distance = (rank + 1) * 30f;
            if (distance > GuestQueueLayout.GetLength(route)) return false;
            position = GuestQueueLayout.Sample(route, distance);
            return true;
        }

        private bool PrepareScriptedQueueRoute(TouristRoutineState routine, Vector2 start, Vector2 slot, bool boarding = false)
        {
            var pier = GetSpawnPointPosition();
            var mapStart = islandBase.InverseTransformPoint(touristContainer.TransformPoint(boarding ? pier : start));
            var mapSlot = islandBase.InverseTransformPoint(touristContainer.TransformPoint(slot));
            var waypoints = new List<Vector2>();
            if (TryFindWalkableRoute(mapStart, mapSlot, waypoints))
            {
                routine.PortalEntryRouteIndex = -1;
                routine.PortalExitRouteIndex = -1;
            }
            else if (!TryBuildPortalRoute(mapStart, mapSlot, waypoints, routine))
                return false;

            routine.Route.Clear();
            if (boarding && Vector2.Distance(start, pier) > 1f)
            {
                routine.Route.Add(start);
                routine.Route.Add(pier);
                if (routine.PortalEntryRouteIndex >= 0)
                    routine.PortalEntryRouteIndex += 2;
                if (routine.PortalExitRouteIndex >= 0)
                    routine.PortalExitRouteIndex += 2;
            }
            foreach (var waypoint in waypoints)
                routine.Route.Add(touristContainer.InverseTransformPoint(islandBase.TransformPoint(waypoint)));
            routine.Route.Add(slot);
            routine.RouteIndex = 0;
            routine.StairStartIndex = 0;
            routine.StairEndIndex = 0;
            routine.PathPosition = start;
            routine.AtDestination = false;
            routine.WaitingForService = true;
            SetTouristPosition(routine);
            SetTouristActive(routine.Tourist, true);
            return true;
        }

        internal bool TryGetScriptedQueueGuest(BuildingId building, GuestBubbleAnchor anchor, out RectTransform target)
        {
            target = null;
            if (representedWaveId <= 0 || (anchor != GuestBubbleAnchor.FrontGuest && anchor != GuestBubbleAnchor.BackGuest))
                return false;

            var bestRank = anchor == GuestBubbleAnchor.FrontGuest ? int.MaxValue : -1;
            foreach (var guest in touristRoutines)
            {
                if (guest.AssignedBuilding != building || !guest.WaitingForService || !guest.AtDestination || guest.Completed
                    || !representedNeeds.TryGetValue(guest.NeedUnitId, out var need) || !need.IsWaiting)
                    continue;

                if (anchor == GuestBubbleAnchor.FrontGuest ? need.QueueRank >= bestRank : need.QueueRank <= bestRank)
                    continue;

                bestRank = need.QueueRank;
                target = (RectTransform)guest.Tourist.transform;
            }

            return target != null;
        }
    }
}
