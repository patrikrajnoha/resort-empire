using System;
using System.Collections.Generic;

namespace ResortEmpire.Gameplay.Waves
{
    public enum TouristVisitPhase
    {
        OnBoat, Disembarking, BetweenVisits, Traveling, Waiting, Admitted, InService, Departing, Boarded
    }

    public readonly struct TouristVisitSnapshot
    {
        internal TouristVisitSnapshot(TouristCheckpoint state, long needUnitId, BuildingId building,
            int queueRank, double waitingSeconds)
        {
            State = state;
            NeedUnitId = needUnitId;
            Building = building;
            QueueRank = queueRank;
            WaitingSeconds = waitingSeconds;
        }

        public TouristCheckpoint State { get; }
        public long NeedUnitId { get; }
        public BuildingId Building { get; }
        public int QueueRank { get; }
        public double WaitingSeconds { get; }
    }

    [Serializable]
    public struct TouristPathCheckpoint
    {
        public float[] Points;
        public int Cursor;
        public int QueueRank;
        public int StairStart;
        public int StairEnd;
        public int PortalEntry;
        public int PortalExit;
        public float PortalDelay;
        public float BoardingFade;
        public bool AtDestination;
        public bool Visible;
        public bool BarAisle;
        public bool LeavingReceptionFrontDoor;
        public TouristVisitPhase Phase;
    }

    [Serializable]
    public struct TouristCheckpoint
    {
        public int Id;
        public TouristVisitPhase Phase;
        public int UnreleasedNeeds;
        public BuildingId LastBuilding;
        public bool HasVisited;
        public double LongestWait;
        public bool HasPosition;
        public float X;
        public float Y;
        public bool LeavingBuilding;
        public int Seat;
        public long[] NeedIds;
        public TouristPathCheckpoint Path;

        internal TouristCheckpoint Copy()
        {
            var copy = this;
            copy.NeedIds = NeedIds == null ? null : (long[])NeedIds.Clone();
            copy.Path.Points = Path.Points == null ? null : (float[])Path.Points.Clone();
            return copy;
        }
    }

    public sealed partial class WaveManager
    {
        private sealed class Tourist
        {
            public TouristCheckpoint State;
            public readonly LinkedList<NeedRuntime> Needs = new LinkedList<NeedRuntime>();
            public readonly Queue<PlannedVisit> Itinerary = new Queue<PlannedVisit>();
            public Dictionary<long, NeedRuntime> RestoringNeeds;
            public NeedRuntime Current => Needs.First?.Value;
        }

        private readonly struct PlannedVisit
        {
            public PlannedVisit(NeedFlowRuntime flow, ScheduledEventRuntime scheduled, int index)
            {
                Flow = flow;
                Scheduled = scheduled;
                Index = index;
            }

            public NeedFlowRuntime Flow { get; }
            private ScheduledEventRuntime Scheduled { get; }
            private int Index { get; }
            public bool ReleasedOrFiltered => Scheduled == null ? Index < Flow.BaseEmitted
                : Scheduled.IsFiltered || Index < Scheduled.Emitted;
            public BuildingId? Destination => (Scheduled == null ? Flow : Scheduled.Flow)?.Building.BuildingId;
        }

        private static BuildingId? NextDestination(Tourist tourist)
        {
            if (tourist.Current != null)
                return tourist.Current.BuildingId;
            while (tourist.Itinerary.Count > 0 && tourist.Itinerary.Peek().ReleasedOrFiltered)
                tourist.Itinerary.Dequeue();
            return tourist.Itinerary.Count == 0 ? null : tourist.Itinerary.Peek().Destination;
        }

        private Tourist[] tourists = Array.Empty<Tourist>();
        private NeedFlowRuntime openingArrivalFlow;
        private int boardedTourists;
        private int nextDisembarkation;
        private readonly Dictionary<long, Tourist> touristByNeed = new Dictionary<long, Tourist>();
        private readonly Dictionary<BuildingId, int> queueRanks = new Dictionary<BuildingId, int>();
        private readonly Dictionary<long, int> waitingRanks = new Dictionary<long, int>();

        public bool UseIndividualTourists { get; set; }
        public bool HasIndividualTourists => tourists.Length > 0;
        public event Action CapturingTouristPaths;

        private bool CanMoveTourists => HasIndividualTourists && CurrentPhase == GamePhase.WAVE_ACTIVE && !clock.IsPaused;

        private void ResetTourists(bool? restoreIndividualTourists = null)
        {
            touristByNeed.Clear();
            boardedTourists = 0;
            nextDisembarkation = 0;
            openingArrivalFlow = null;
            var enabled = restoreIndividualTourists ?? UseIndividualTourists;
            tourists = new Tourist[enabled ? definition.VisualGuestCount : 0];
            if (!HasIndividualTourists)
                return;

            for (var index = 0; index < tourists.Length; index++)
                tourists[index] = new Tourist { State = new TouristCheckpoint { Id = index + 1, Seat = -1 } };

            // Partition the actual release schedule across the scheduled disembarkations.
            // Consecutive releases go to the same tourist so a later visit is usually ready
            // by the time they finish their current one. The rush reserves visits before its
            // target is chosen, so a tourist can never be recalled after leaving.
            var tickets = new List<(double Time, int[] Assignments, int Index, int Order, PlannedVisit Visit)>();
            foreach (var flow in flows)
            {
                flow.Tourists = new int[flow.BaseDemandTotal];
                for (var index = 0; index < flow.Tourists.Length; index++)
                    tickets.Add((definition.ArrivalDuration * (index + 1d) / flow.Tourists.Length,
                        flow.Tourists, index, tickets.Count, new PlannedVisit(flow, null, index)));
            }
            foreach (var scheduled in scheduledEvents)
            {
                scheduled.Tourists = new int[scheduled.Definition.DemandUnits];
                if (scheduled.IsFiltered)
                    continue;
                for (var index = 0; index < scheduled.Tourists.Length; index++)
                    tickets.Add((scheduled.Definition.StartTime
                        + scheduled.Definition.Duration * (index + 1d) / scheduled.Tourists.Length,
                        scheduled.Tourists, index, tickets.Count, new PlannedVisit(null, scheduled, index)));
            }
            tickets.Sort((left, right) =>
            {
                var order = left.Time.CompareTo(right.Time);
                return order != 0 ? order : left.Order.CompareTo(right.Order);
            });
            // Advance just the opening visit to the start of the active wave. Keep the
            // original ticket order so the itinerary also matches existing checkpoints.
            if (tickets.Count > 0)
                openingArrivalFlow = tickets[0].Visit.Flow;
            for (var index = 0; index < tickets.Count; index++)
            {
                var ticket = tickets[index];
                var touristIndex = (int)((long)index * tourists.Length / tickets.Count);
                ticket.Assignments[ticket.Index] = touristIndex;
                var tourist = tourists[touristIndex];
                tourist.Itinerary.Enqueue(ticket.Visit);
                tourist.State.UnreleasedNeeds++;
            }
        }

        private void AddTouristNeed(int touristIndex, NeedRuntime unit)
        {
            var tourist = tourists[touristIndex];
            tourist.State.UnreleasedNeeds--;
            tourist.Needs.AddLast(unit);
            touristByNeed.Add(unit.NeedUnitId, tourist);
            UpdateItinerary(tourist);
        }

        private void SkipTouristEvent(ScheduledEventRuntime scheduled)
        {
            if (!HasIndividualTourists)
                return;
            foreach (var index in scheduled.Tourists)
            {
                var tourist = tourists[index];
                tourist.State.UnreleasedNeeds--;
                UpdateItinerary(tourist);
            }
        }

        private static void UpdateItinerary(Tourist tourist)
        {
            if (tourist.State.Phase != TouristVisitPhase.BetweenVisits && tourist.State.Phase != TouristVisitPhase.Traveling)
                return;
            if (NextDestination(tourist).HasValue)
                tourist.State.Phase = TouristVisitPhase.Traveling;
            else if (tourist.State.UnreleasedNeeds == 0)
                tourist.State.Phase = TouristVisitPhase.Departing;
            else
                tourist.State.Phase = TouristVisitPhase.BetweenVisits;
        }

        public bool TryDisembarkTourist(bool boatDocked, out int id)
        {
            id = 0;
            if (!boatDocked || !CanMoveTourists || nextDisembarkation == tourists.Length)
                return false;
            var scheduledTime = definition.ArrivalDuration * nextDisembarkation / Math.Max(1, tourists.Length - 1);
            if (scheduledTime > waveElapsed)
                return false;
            var tourist = tourists[nextDisembarkation];
            // Stay aboard until the first visit has released. A tourist landing earlier
            // would walk to the door and stand there idle until the demand exists.
            if (tourist.State.Phase != TouristVisitPhase.OnBoat
                || tourist.State.UnreleasedNeeds > 0 && tourist.Current == null)
                return false;
            tourist.State.Phase = TouristVisitPhase.Disembarking;
            id = tourist.State.Id;
            return true;
        }

        public bool TryReachIsland(int id)
        {
            var tourist = GetMovingTourist(id, TouristVisitPhase.Disembarking);
            if (tourist == null)
                return false;
            nextDisembarkation++;
            tourist.State.Phase = TouristVisitPhase.BetweenVisits;
            UpdateItinerary(tourist);
            return true;
        }

        public bool TryJoinTouristQueue(int id)
        {
            var tourist = GetMovingTourist(id, TouristVisitPhase.Traveling);
            if (tourist?.Current == null)
                return false;
            var need = tourist.Current;
            // Waiting is timed from physical arrival at the line. Travel before this
            // point does not contribute to any building's waiting score.
            var arrived = new NeedRuntime(need.NeedUnitId, CurrentWaveId, need.NeedType, clock.CurrentTime);
            tourist.Needs.First.Value = arrived;
            var building = buildingsById[arrived.BuildingId];
            if (!building.Queue.Enqueue(arrived))
                throw new InvalidOperationException("Tourist could not join the service queue.");
            tourist.State.Phase = TouristVisitPhase.Waiting;
            return true;
        }

        public bool TryAdmitTourist(int id)
        {
            var tourist = GetMovingTourist(id, TouristVisitPhase.Waiting);
            if (tourist == null)
                return false;
            var building = buildingsById[tourist.Current.BuildingId];
            if (!CanAdmitTourist(tourist, building))
                return false;
            if (!building.Queue.TryDequeue(out var unit) || !unit.TryEndWait(clock.CurrentTime))
                throw new InvalidOperationException("Tourist admission requires a place in line.");
            building.ReservedSeats++;
            tourist.State.Phase = TouristVisitPhase.Admitted;
            return true;
        }

        public bool CanAdmitTourist(int id)
        {
            var tourist = GetMovingTourist(id, TouristVisitPhase.Waiting);
            return tourist != null && CanAdmitTourist(tourist, buildingsById[tourist.Current.BuildingId]);
        }

        private static bool CanAdmitTourist(Tourist tourist, BuildingRuntime building) =>
            building.ServiceSlots.ActiveCount + building.ReservedSeats < building.ServiceSlots.Capacity
            && building.Queue.WaitingUnits.Count > 0 && building.Queue.WaitingUnits[0] == tourist.Current;

        public bool TrySeatTourist(int id)
        {
            var tourist = GetMovingTourist(id, TouristVisitPhase.Admitted);
            if (tourist == null)
                return false;
            var building = buildingsById[tourist.Current.BuildingId];
            if (!building.ServiceSlots.TryStartService(tourist.Current, clock.CurrentTime))
                throw new InvalidOperationException("A tourist could not occupy their reserved seat.");
            building.ReservedSeats--;
            tourist.State.Phase = TouristVisitPhase.InService;
            return true;
        }

        private void CompleteTouristNeed(long unitId)
        {
            if (!touristByNeed.Remove(unitId, out var tourist))
                return;
            var completed = tourist.Current;
            tourist.Needs.RemoveFirst();
            tourist.State.LongestWait = Math.Max(tourist.State.LongestWait, completed.WaitingDuration);
            tourist.State.LastBuilding = completed.BuildingId;
            tourist.State.HasVisited = true;
            tourist.State.LeavingBuilding = true;
            tourist.State.Phase = TouristVisitPhase.BetweenVisits;
            UpdateItinerary(tourist);
        }

        public bool TryBoardTourist(int id)
        {
            var tourist = GetMovingTourist(id, TouristVisitPhase.Departing);
            if (tourist == null)
                return false;
            tourist.State.Phase = TouristVisitPhase.Boarded;
            boardedTourists++;
            return true;
        }

        private Tourist GetMovingTourist(int id, TouristVisitPhase phase) =>
            CanMoveTourists && id > 0 && id <= tourists.Length && tourists[id - 1].State.Phase == phase
                ? tourists[id - 1] : null;

        public void RecordTouristPosition(int id, float x, float y, bool leavingBuilding, int seat)
        {
            var tourist = tourists[id - 1];
            tourist.State.HasPosition = true;
            tourist.State.X = x;
            tourist.State.Y = y;
            tourist.State.LeavingBuilding = leavingBuilding;
            tourist.State.Seat = seat;
        }

        public void RecordTouristPath(int id, TouristPathCheckpoint path) => tourists[id - 1].State.Path = path;

        public void ReadTouristVisits(List<TouristVisitSnapshot> result)
        {
            result.Clear();
            queueRanks.Clear();
            waitingRanks.Clear();
            foreach (var building in buildings)
            {
                var waiting = building.Queue.WaitingUnits;
                for (var rank = 0; rank < waiting.Count; rank++)
                    waitingRanks.Add(waiting[rank].NeedUnitId, rank);
                queueRanks.Add(building.BuildingId, waiting.Count);
            }
            foreach (var tourist in tourists)
                if (tourist.State.Phase != TouristVisitPhase.Traveling || tourist.Current != null)
                    AppendTouristVisit(result, tourist);
            // Travellers whose visits have released take precedence at the approach.
            foreach (var tourist in tourists)
                if (tourist.State.Phase == TouristVisitPhase.Traveling && tourist.Current == null)
                    AppendTouristVisit(result, tourist);
        }

        private void AppendTouristVisit(List<TouristVisitSnapshot> result, Tourist tourist)
        {
            var need = tourist.Current;
            var phase = tourist.State.Phase;
            if (phase == TouristVisitPhase.OnBoat || phase == TouristVisitPhase.Boarded)
                return;
            var building = NextDestination(tourist) ?? tourist.State.LastBuilding;
            var rank = -1;
            if (phase == TouristVisitPhase.Waiting)
                rank = waitingRanks[need.NeedUnitId];
            else if (phase == TouristVisitPhase.Traveling)
                rank = queueRanks[building]++;
            var wait = phase == TouristVisitPhase.Waiting ? clock.CurrentTime - need.ArrivalTime : 0d;
            result.Add(new TouristVisitSnapshot(tourist.State, need?.NeedUnitId ?? 0L, building, rank, wait));
        }

        private TouristCheckpoint[] CaptureTouristCheckpoints(List<WaveUnitCheckpoint> units)
        {
            if (!HasIndividualTourists)
                return null;
            CapturingTouristPaths?.Invoke();
            var result = new TouristCheckpoint[tourists.Length];
            for (var index = 0; index < tourists.Length; index++)
            {
                var tourist = tourists[index];
                var saved = tourist.State;
                saved.NeedIds = new long[tourist.Needs.Count];
                var needIndex = 0;
                foreach (var unit in tourist.Needs)
                {
                    if (needIndex != 0 || saved.Phase != TouristVisitPhase.InService && saved.Phase != TouristVisitPhase.Waiting)
                        units.Add(WaveUnitCheckpoint.Waiting(unit));
                    saved.NeedIds[needIndex++] = unit.NeedUnitId;
                }
                result[index] = saved;
            }
            return result;
        }

        private Dictionary<long, (Tourist Tourist, bool Current)> RestoreTouristCheckpoints(TouristCheckpoint[] saved)
        {
            var unitOwners = new Dictionary<long, (Tourist Tourist, bool Current)>();
            if (!HasIndividualTourists)
                return unitOwners;

            Check(saved.Length == tourists.Length);
            var unreleased = new int[tourists.Length];
            foreach (var flow in flows)
                if (flow.Tourists != null)
                    for (var index = flow.BaseEmitted; index < flow.Tourists.Length; index++)
                        unreleased[flow.Tourists[index]]++;
            foreach (var scheduled in scheduledEvents)
                if (!scheduled.IsFiltered)
                    for (var index = scheduled.Emitted; index < scheduled.Tourists.Length; index++)
                        unreleased[scheduled.Tourists[index]]++;

            var stillOnBoat = false;
            for (var index = 0; index < tourists.Length; index++)
            {
                var state = saved[index];
                var tourist = tourists[index];
                var phase = state.Phase;
                Check(state.Id == index + 1 && state.NeedIds != null && state.UnreleasedNeeds == unreleased[index]
                    && Enum.IsDefined(typeof(TouristVisitPhase), phase)
                    && (!state.HasVisited || buildingsById.ContainsKey(state.LastBuilding))
                    && (!state.HasPosition || float.IsFinite(state.X) && float.IsFinite(state.Y))
                    && double.IsFinite(state.LongestWait) && state.LongestWait >= 0);
                var path = state.Path;
                if (path.Points != null && path.Points.Length > 0)
                    Check(path.Points.Length % 2 == 0 && path.Cursor >= 0 && path.Cursor <= path.Points.Length / 2
                        && path.PortalDelay >= 0f && path.BoardingFade >= 0f
                        && Array.TrueForAll(path.Points, float.IsFinite));
                if (phase == TouristVisitPhase.Boarded || phase == TouristVisitPhase.Departing)
                    Check(state.NeedIds.Length == 0 && state.UnreleasedNeeds == 0);
                if (phase >= TouristVisitPhase.Waiting && phase <= TouristVisitPhase.InService)
                    Check(state.NeedIds.Length > 0);
                if (phase == TouristVisitPhase.Traveling)
                    Check(state.NeedIds.Length > 0 || state.UnreleasedNeeds > 0);
                Check(!stillOnBoat || phase == TouristVisitPhase.OnBoat);
                stillOnBoat |= phase == TouristVisitPhase.OnBoat || phase == TouristVisitPhase.Disembarking;
                if (!stillOnBoat)
                    nextDisembarkation++;
                if (phase == TouristVisitPhase.Boarded)
                    boardedTourists++;
                tourist.State = state;
                tourist.RestoringNeeds = new Dictionary<long, NeedRuntime>();
                for (var needIndex = 0; needIndex < state.NeedIds.Length; needIndex++)
                    Check(unitOwners.TryAdd(state.NeedIds[needIndex], (tourist, needIndex == 0)));
            }
            return unitOwners;
        }

        private void FinishRestoringTourists(Dictionary<long, (Tourist Tourist, bool Current)> unitOwners)
        {
            Check(unitOwners.Count == touristByNeed.Count);
            foreach (var building in buildings)
                Check(building.ReservedSeats + building.ServiceSlots.ActiveCount <= building.ServiceSlots.Capacity);
            foreach (var tourist in tourists)
            {
                foreach (var id in tourist.State.NeedIds)
                {
                    Check(tourist.RestoringNeeds.TryGetValue(id, out var unit));
                    tourist.Needs.AddLast(unit);
                }
                Check(tourist.State.Phase != TouristVisitPhase.InService || tourist.Current.State == NeedUnitState.IN_SERVICE);
                tourist.State.NeedIds = null;
                tourist.RestoringNeeds = null;
                UpdateItinerary(tourist);
            }
        }
    }
}
