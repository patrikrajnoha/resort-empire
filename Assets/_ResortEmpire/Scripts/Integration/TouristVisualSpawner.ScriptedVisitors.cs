using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class TouristVisualSpawner
    {
        private readonly int[] arrivalsByBuilding = new int[SynchronizedBuildings.Length];
        private readonly Dictionary<BuildingId, List<Vector2>> fallbackQueueRoutes = new Dictionary<BuildingId, List<Vector2>>();
        private GuestQueueVisualizer queueVisualizer;
        private bool observedWaveStart;
        private double? restoredArrivalElapsed;
        private int scriptedWaveId;
        private int scriptedVisitorsArrived;

        private void SynchronizeScriptedVisitors(WaveSnapshot snapshot)
        {
            var due = CountScheduledArrivals(snapshot, snapshot.ArrivalElapsed);
            if (scriptedWaveId != snapshot.WaveId)
            {
                scriptedWaveId = snapshot.WaveId;
                scriptedVisitorsArrived = 0;
                nextSpawnSlot = 0;
                Array.Clear(arrivalsByBuilding, 0, arrivalsByBuilding.Length);
                fallbackQueueRoutes.Clear();
                if (!observedWaveStart)
                    RestoreScriptedVisitors(snapshot, CountScheduledArrivals(snapshot,
                        restoredArrivalElapsed ?? snapshot.ArrivalElapsed));
            }

            UpdateScriptedQueues(snapshot);
            while (scriptedVisitorsArrived < due && TrySpawnScriptedVisitor(snapshot))
                scriptedVisitorsArrived++;

            ActiveTouristCount = CountActiveSynchronizedRoutines();
        }

        private static int CountScheduledArrivals(WaveSnapshot snapshot, double elapsed) =>
            elapsed >= snapshot.ArrivalDuration ? snapshot.VisualGuestCount
                : snapshot.VisualGuestCount <= 0 ? 0
                : 1 + (int)Math.Floor(elapsed * (snapshot.VisualGuestCount - 1) / snapshot.ArrivalDuration);

        private void RestoreScriptedVisitors(WaveSnapshot snapshot, int alreadyArrived)
        {
            scriptedVisitorsArrived = alreadyArrived;
            nextSpawnSlot = alreadyArrived;

            // Re-create saved visitors through the same boat entrance as live arrivals.
            // Their simulation state is restored separately; this only rebuilds the visuals.
            foreach (var building in serviceStates)
            {
                for (var index = 0; index < building.Target && alreadyArrived > 0; index++, alreadyArrived--)
                {
                    Dispatch(new OccupancyDispatch(building.BuildingId, TouristOrigin.Pier), index, snapshot.WaveId);
                    arrivalsByBuilding[(int)building.BuildingId]++;
                }
            }

            foreach (var building in serviceStates)
            {
                for (var index = 0; index < building.Waiting && alreadyArrived > 0; index++)
                {
                    if (!TryGetScriptedQueuePosition(snapshot, building.BuildingId, index, out var slot)
                        || !TryAcquireTourist(out var visual, Mathf.Max(0, snapshot.VisualGuestCount - synchronizedTouristLimit)))
                        break;

                    var guest = CreateSynchronizedRoutine(visual, building.BuildingId, snapshot.WaveId);
                    guest.RoutineIndex = ToDestinationIndex(building.BuildingId);
                    guest.WaitingForService = true;
                    if (!PrepareScriptedQueueRoute(guest, GetBoatBoardingPosition(), slot, true))
                    {
                        SetTouristActive(visual, false);
                        break;
                    }
                    touristRoutines.Add(guest);
                    arrivalsByBuilding[(int)building.BuildingId]++;
                    alreadyArrived--;
                }
            }
        }

        private bool TrySpawnScriptedVisitor(WaveSnapshot snapshot)
        {
            var start = GetBoatBoardingPosition();
            var remainingBuildings = (1 << SynchronizedBuildings.Length) - 1;
            while (remainingBuildings != 0)
            {
                var building = SelectVisitorBuilding(snapshot, remainingBuildings);
                if (!building.HasValue)
                    return false;

                var buildingId = building.Value.BuildingId;
                remainingBuildings &= ~(1 << (int)buildingId);
                var queueLength = CountScriptedQueue(buildingId);
                var canEnter = queueLength == 0 && GetOccupantCount(buildingId) < building.Value.Target;
                var slot = Vector2.zero;
                if (!canEnter && !TryGetScriptedQueuePosition(snapshot, buildingId, queueLength, out slot))
                    continue;

                if (!TryAcquireTourist(out var visual, Mathf.Max(0, snapshot.VisualGuestCount - synchronizedTouristLimit)))
                    return false;

                var routine = CreateSynchronizedRoutine(visual, buildingId, snapshot.WaveId);
                routine.RoutineIndex = ToDestinationIndex(buildingId);
                var prepared = canEnter
                    ? PrepareRoutine(routine, start, 0f, GetSpawnPointPosition())
                    : PrepareScriptedQueueRoute(routine, start, slot, true);
                if (!prepared)
                {
                    ReleaseBarSeat(routine);
                    SetTouristActive(visual, false);
                    continue;
                }

                touristRoutines.Add(routine);
                nextSpawnSlot++;
                arrivalsByBuilding[(int)buildingId]++;
                return true;
            }

            return false;
        }

        private BuildingServiceState? SelectVisitorBuilding(WaveSnapshot snapshot, int remainingBuildings)
        {
            BuildingServiceState? selected = null;
            var highestScore = long.MinValue;
            foreach (var building in serviceStates)
            {
                var index = (int)building.BuildingId;
                if (!building.Available || (remainingBuildings & (1 << index)) == 0)
                    continue;

                foreach (var need in snapshot.Needs)
                {
                    if (need.BuildingId != building.BuildingId)
                        continue;

                    // Give each owned service a share of the guests proportional to its demand.
                    var score = (long)need.DemandTotal * (scriptedVisitorsArrived + 1L)
                        - (long)arrivalsByBuilding[index] * snapshot.DemandTotal;
                    if (score > highestScore)
                    {
                        highestScore = score;
                        selected = building;
                    }

                    break;
                }
            }

            return selected;
        }

        private void UpdateScriptedQueues(WaveSnapshot snapshot)
        {
            foreach (var building in serviceStates)
            {
                var rank = 0;
                var seats = building.Target - GetOccupantCount(building.BuildingId);
                var finished = snapshot.ArrivalsClosed && building.Target == 0 && building.Waiting == 0;
                foreach (var guest in touristRoutines)
                {
                    if (guest.AssignedBuilding != building.BuildingId || !guest.WaitingForService || guest.Completed)
                        continue;

                    if (guest.AtDestination && finished)
                    {
                        LeaveScriptedQueue(guest);
                        continue;
                    }

                    if (guest.AtDestination && rank == 0 && seats > 0 && TryAdmitScriptedGuest(guest))
                    {
                        seats--;
                        continue;
                    }

                    if (TryGetScriptedQueuePosition(snapshot, building.BuildingId, rank, out var slot)
                        && (guest.Route[guest.Route.Count - 1] - slot).sqrMagnitude > 1f)
                        PrepareScriptedQueueRoute(guest, guest.PathPosition, slot);
                    rank++;
                }
            }
        }

        private int CountScriptedQueue(BuildingId building)
        {
            var count = 0;
            foreach (var guest in touristRoutines)
            {
                if (guest.AssignedBuilding == building && guest.WaitingForService && !guest.Completed)
                    count++;
            }

            return count;
        }

        private bool TryGetScriptedQueuePosition(WaveSnapshot snapshot, BuildingId building, int rank, out Vector2 position)
        {
            if (queueVisualizer == null)
                queueVisualizer = GetComponent<GuestQueueVisualizer>();
            if (queueVisualizer != null && queueVisualizer.TryGetScriptedQueueSlot(snapshot, building, rank, out position))
                return true;

            position = default;
            if (!fallbackQueueRoutes.TryGetValue(building, out var route))
            {
                route = new List<Vector2>();
                if (!TryGetQueueRoute(building, route))
                    return false;
                fallbackQueueRoutes.Add(building, route);
            }

            position = GuestQueueLayout.Sample(route, (rank + 1) * 30f);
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

        private bool TryAdmitScriptedGuest(TouristRoutineState guest)
        {
            var start = guest.PathPosition;
            if (PrepareRoutine(guest, start, 0f) && !guest.WaitingForBarSeat)
            {
                guest.WaitingForService = false;
                return true;
            }

            ReleaseBarSeat(guest);
            guest.Route.Clear();
            guest.Route.Add(start);
            guest.RouteIndex = 1;
            guest.PathPosition = start;
            guest.AtDestination = true;
            return false;
        }

        private void LeaveScriptedQueue(TouristRoutineState guest)
        {
            guest.WaitingForService = false;
            guest.Leaving = true;
            guest.RoutineIndex = PierDestination;
            if (PrepareRoutine(guest, guest.PathPosition, 0f))
                return;

            CompleteRoutine(guest);
            SetTouristActive(guest.Tourist, false);
        }

        internal bool TryGetScriptedQueueGuest(BuildingId building, GuestBubbleAnchor anchor, out RectTransform target)
        {
            target = null;
            if (scriptedWaveId <= 0 || (anchor != GuestBubbleAnchor.FrontGuest && anchor != GuestBubbleAnchor.BackGuest))
                return false;

            foreach (var guest in touristRoutines)
            {
                if (guest.AssignedBuilding != building || !guest.WaitingForService || !guest.AtDestination || guest.Completed)
                    continue;

                target = (RectTransform)guest.Tourist.transform;
                if (anchor == GuestBubbleAnchor.FrontGuest)
                    break;
            }

            return target != null;
        }
    }
}
