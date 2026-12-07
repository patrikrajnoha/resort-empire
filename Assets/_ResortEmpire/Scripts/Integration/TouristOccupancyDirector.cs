using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Where a tourist visual starts when it is sent to occupy a building.</summary>
    public enum TouristOrigin
    {
        /// <summary>Walks up from the pier: the guest was admitted without waiting.</summary>
        Pier = 0,
        /// <summary>Steps in from the building's own queue: a waiting guest was admitted.</summary>
        Queue = 1,
        /// <summary>Appears already in place: the guest was in service before the island was shown (restore or resume).</summary>
        InPlace = 2
    }

    /// <summary>One building's live service data, as read from the wave snapshot.</summary>
    public readonly struct BuildingServiceState
    {
        public BuildingServiceState(BuildingId buildingId, int inService, int waiting, int visualCapacity, bool available)
        {
            if (inService < 0) throw new ArgumentOutOfRangeException(nameof(inService));
            if (waiting < 0) throw new ArgumentOutOfRangeException(nameof(waiting));
            if (visualCapacity < 0) throw new ArgumentOutOfRangeException(nameof(visualCapacity));

            BuildingId = buildingId;
            InService = inService;
            Waiting = waiting;
            VisualCapacity = visualCapacity;
            Available = available;
        }

        public BuildingId BuildingId { get; }
        /// <summary>Occupied service seats. Waiting guests are drawn by the queue visuals instead.</summary>
        public int InService { get; }
        public int Waiting { get; }
        /// <summary>Most occupants the building can show at once (stools, loungers, tables).</summary>
        public int VisualCapacity { get; }
        /// <summary>False while the building is not owned or has no reachable entrance.</summary>
        public bool Available { get; }

        public int Target => Available ? Math.Min(InService, VisualCapacity) : 0;
    }

    public readonly struct OccupancyDispatch
    {
        public OccupancyDispatch(BuildingId buildingId, TouristOrigin origin)
        {
            BuildingId = buildingId;
            Origin = origin;
        }

        public BuildingId BuildingId { get; }
        public TouristOrigin Origin { get; }
    }

    /// <summary>
    /// Presentation-only plan that keeps tourist visuals at each building equal to the guests the
    /// wave simulation is actually serving there (capped by what the art can show). It reads
    /// snapshot counts and returns dispatches and releases; it never changes gameplay state.
    /// Because each plan compares the target with the tourists already assigned, repeated
    /// notifications, pauses or a restored wave converge to the same picture without duplicates.
    /// </summary>
    public sealed class TouristOccupancyDirector
    {
        private readonly Dictionary<BuildingId, int> previousWaiting = new Dictionary<BuildingId, int>();
        private readonly List<int> deficits = new List<int>();
        private int waveId;
        private bool hasObservedWave;

        /// <summary>Forgets the previous observation, so the next plan places in-service guests in place.</summary>
        public void Reset()
        {
            previousWaiting.Clear();
            hasObservedWave = false;
            waveId = 0;
        }

        /// <summary>
        /// Appends what must change so that tourists match <paramref name="buildings"/>.
        /// <paramref name="assigned"/> counts tourists already heading to or occupying a building and not leaving.
        /// At most <paramref name="freeTourists"/> dispatches are returned; buildings take turns so a
        /// busy building cannot use up every tourist.
        /// </summary>
        public void Plan(
            int observedWaveId,
            IReadOnlyList<BuildingServiceState> buildings,
            Func<BuildingId, int> assigned,
            int freeTourists,
            List<OccupancyDispatch> dispatches,
            List<BuildingId> releases)
        {
            if (buildings == null) throw new ArgumentNullException(nameof(buildings));
            if (assigned == null) throw new ArgumentNullException(nameof(assigned));
            if (dispatches == null) throw new ArgumentNullException(nameof(dispatches));
            if (releases == null) throw new ArgumentNullException(nameof(releases));

            if (!hasObservedWave || observedWaveId != waveId)
            {
                // The first look at a wave shows guests who are already being served where they are.
                previousWaiting.Clear();
                waveId = observedWaveId;
            }

            var warmStart = !hasObservedWave || previousWaiting.Count == 0;
            deficits.Clear();
            for (var index = 0; index < buildings.Count; index++)
            {
                var building = buildings[index];
                var current = Math.Max(0, assigned(building.BuildingId));
                var target = building.Target;
                for (var extra = current; extra > target; extra--)
                    releases.Add(building.BuildingId);
                deficits.Add(Math.Max(0, target - current));
            }

            // Round-robin so each building with missing occupants gets one before any gets two.
            var remaining = Math.Max(0, freeTourists);
            var progress = true;
            while (remaining > 0 && progress)
            {
                progress = false;
                for (var index = 0; index < buildings.Count && remaining > 0; index++)
                {
                    if (deficits[index] <= 0)
                        continue;

                    var building = buildings[index];
                    dispatches.Add(new OccupancyDispatch(building.BuildingId, OriginFor(building, warmStart)));
                    deficits[index]--;
                    remaining--;
                    progress = true;
                }
            }

            for (var index = 0; index < buildings.Count; index++)
                previousWaiting[buildings[index].BuildingId] = buildings[index].Waiting;
            hasObservedWave = true;
        }

        private TouristOrigin OriginFor(BuildingServiceState building, bool warmStart)
        {
            if (warmStart)
                return TouristOrigin.InPlace;

            // A guest admitted while others were waiting came from the queue, not from the pier.
            return previousWaiting.TryGetValue(building.BuildingId, out var waiting) && waiting > 0
                ? TouristOrigin.Queue
                : TouristOrigin.Pier;
        }
    }
}
