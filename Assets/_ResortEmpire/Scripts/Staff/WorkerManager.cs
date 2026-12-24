using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using ResortEmpire.Gameplay;

namespace ResortEmpire.Gameplay.Staff
{
    /// <summary>Anonymous Prototype Worker pool and zero-cost assignment commands.</summary>
    public sealed class WorkerManager : IWorkerAssignmentProvider, IWorkerAssignmentConfigurationHost
    {
        private readonly IBuildingSnapshotProvider buildingProvider;
        private readonly GameState gameState;
        private readonly double recruitmentCapRatio;
        private readonly List<WorkerAssignmentSnapshot> assignments = new List<WorkerAssignmentSnapshot>();
        private readonly HashSet<BuildingId> knownOwnedBuildings = new HashSet<BuildingId>();
        private IActiveWaveConfigurationGuard configurationGuard;
        private int nextWorkerId = 1;
        private IReadOnlyList<WorkerAssignmentSnapshot> assignmentSnapshot = new ReadOnlyCollection<WorkerAssignmentSnapshot>(new List<WorkerAssignmentSnapshot>());
        private IReadOnlyList<BuildingId> emptyOwnedBuildingSnapshot = new ReadOnlyCollection<BuildingId>(new List<BuildingId>());

        public WorkerManager(
            IBuildingSnapshotProvider buildingProvider,
            GameState gameState,
            IEnumerable<BuildingId> initialAssignments,
            double recruitmentCapRatio = 0)
        {
            this.buildingProvider = buildingProvider ?? throw new ArgumentNullException(nameof(buildingProvider));
            this.gameState = gameState ?? throw new ArgumentNullException(nameof(gameState));
            this.recruitmentCapRatio = recruitmentCapRatio;
            if (initialAssignments == null)
                throw new ArgumentNullException(nameof(initialAssignments));

            var buildingSnapshots = ReadBuildingSnapshots();
            foreach (var building in buildingSnapshots.Values)
            {
                if (building.IsOwned && building.WorkerSlotCount > 0)
                    knownOwnedBuildings.Add(building.BuildingId);
            }

            foreach (var buildingId in initialAssignments)
            {
                BuildingSnapshot building;
                if (!buildingSnapshots.TryGetValue(buildingId, out building))
                    throw new ArgumentException("Initial assignment references an unknown building.", nameof(initialAssignments));
                if (!building.IsOwned)
                    throw new ArgumentException("Initial assignment references an unowned building.", nameof(initialAssignments));
                if (GetAssignedWorkerCount(buildingId) >= building.WorkerSlotCount)
                    throw new ArgumentException("Initial assignments exceed a building's Worker-slot count.", nameof(initialAssignments));

                assignments.Add(new WorkerAssignmentSnapshot(nextWorkerId++, buildingId));
            }

            if (!IsValidWorkerCount(assignments.Count, knownOwnedBuildings.Count, CountSlots(buildingSnapshots), recruitmentCapRatio))
                throw new ArgumentException("Initial Worker count exceeds the staffing policy.", nameof(initialAssignments));

            RefreshSnapshots(buildingSnapshots);
        }

        public event Action<WorkerAssignmentChange> AssignmentChanged;

        public IReadOnlyList<WorkerAssignmentSnapshot> Assignments => assignmentSnapshot;
        public IReadOnlyList<BuildingId> EmptyOwnedBuildings => emptyOwnedBuildingSnapshot;
        public int WorkerCount => assignments.Count;

        public static bool IsValidWorkerCount(int count, int ownedServiceBuildings, int totalSlots, double recruitmentCapRatio)
        {
            var bundled = Math.Max(0, ownedServiceBuildings - 1);
            var cap = recruitmentCapRatio == 0d ? bundled : (int)Math.Floor(totalSlots * recruitmentCapRatio);
            return count >= bundled && count <= cap;
        }

        private static int CountSlots(Dictionary<BuildingId, BuildingSnapshot> buildings)
        {
            var total = 0;
            foreach (var building in buildings.Values)
                if (building.IsOwned) total += building.WorkerSlotCount;
            return total;
        }

        /// <summary>Restores stable Worker IDs from a validated between-wave checkpoint.</summary>
        public void RestoreAssignments(IReadOnlyList<WorkerAssignmentSnapshot> restored)
        {
            if (gameState.CurrentState != GamePhase.AWAITING_WAVE && gameState.CurrentState != GamePhase.WAVE_COMPLETE
                && gameState.CurrentState != GamePhase.UPGRADE)
                throw new InvalidOperationException("Cannot restore Workers during a wave.");
            if (restored == null) throw new ArgumentNullException(nameof(restored));
            var buildings = ReadBuildingSnapshots();
            var ids = new HashSet<int>();
            var counts = new Dictionary<BuildingId, int>();
            var owned = new HashSet<BuildingId>();
            foreach (var building in buildings.Values)
                if (building.IsOwned && building.WorkerSlotCount > 0) owned.Add(building.BuildingId);
            var nextId = 1;
            foreach (var worker in restored)
            {
                counts.TryGetValue(worker.BuildingId, out var assigned);
                if (worker.WorkerId <= 0 || worker.WorkerId == int.MaxValue || !ids.Add(worker.WorkerId)
                    || !owned.Contains(worker.BuildingId) || assigned >= buildings[worker.BuildingId].WorkerSlotCount)
                    throw new ArgumentException("Invalid saved Worker assignments.", nameof(restored));
                counts[worker.BuildingId] = assigned + 1;
                nextId = Math.Max(nextId, worker.WorkerId + 1);
            }
            if (!IsValidWorkerCount(restored.Count, owned.Count, CountSlots(buildings), recruitmentCapRatio))
                throw new ArgumentException("Saved Worker count exceeds the staffing policy.", nameof(restored));
            assignments.Clear();
            assignments.AddRange(restored);
            knownOwnedBuildings.Clear();
            knownOwnedBuildings.UnionWith(owned);
            nextWorkerId = nextId;
            RefreshSnapshots(buildings);
        }

        public void AttachConfigurationGuard(IActiveWaveConfigurationGuard guard)
        {
            if (guard == null)
                throw new ArgumentNullException(nameof(guard));
            if (configurationGuard != null && !ReferenceEquals(configurationGuard, guard))
                throw new InvalidOperationException("A WorkerManager cannot be rebound to a different active-wave configuration guard.");

            configurationGuard = guard;
        }

        public int GetAssignedWorkerCount(BuildingId buildingId)
        {
            var count = 0;
            foreach (var assignment in assignments)
            {
                if (assignment.BuildingId == buildingId)
                    count++;
            }
            return count;
        }

        public bool TryReassignWorker(BuildingId sourceBuildingId, BuildingId destinationBuildingId) =>
            TryReassignWorker(sourceBuildingId, destinationBuildingId, null);

        public bool TryReassignWorker(BuildingId sourceBuildingId, BuildingId destinationBuildingId,
            Func<WorkerAssignmentChange, bool> saveBeforeApply, bool notify = true)
        {
            if (!TryPlanReassignment(sourceBuildingId, destinationBuildingId, out var change)
                || (saveBeforeApply != null && !saveBeforeApply(change))) return false;

            var index = assignments.FindIndex(assignment => assignment.WorkerId == change.WorkerId);
            assignments[index] = new WorkerAssignmentSnapshot(change.WorkerId, destinationBuildingId);
            RefreshSnapshots(ReadBuildingSnapshots());
            if (notify) AssignmentChanged?.Invoke(change);
            return true;
        }

        public bool TryPlanReassignment(BuildingId sourceBuildingId, BuildingId destinationBuildingId,
            out WorkerAssignmentChange change)
        {
            change = default;
            if (gameState.CurrentState != GamePhase.AWAITING_WAVE
                && gameState.CurrentState != GamePhase.WAVE_ACTIVE)
                return false;
            if (sourceBuildingId == destinationBuildingId)
                return false;
            if (gameState.CurrentState == GamePhase.WAVE_ACTIVE
                && configurationGuard != null
                && !configurationGuard.IsConfigurationStable)
                return false;

            var buildingSnapshots = ReadBuildingSnapshots();
            BuildingSnapshot source;
            BuildingSnapshot destination;
            if (!buildingSnapshots.TryGetValue(sourceBuildingId, out source)
                || !buildingSnapshots.TryGetValue(destinationBuildingId, out destination))
                return false;
            if (!source.IsOwned || !destination.IsOwned)
                return false;
            if (GetAssignedWorkerCount(destinationBuildingId) >= destination.WorkerSlotCount)
                return false;

            var assignmentIndex = assignments.FindIndex(assignment => assignment.BuildingId == sourceBuildingId);
            if (assignmentIndex < 0)
                return false;

            change = new WorkerAssignmentChange(assignments[assignmentIndex].WorkerId, sourceBuildingId, destinationBuildingId);
            return true;
        }

        /// <summary>
        /// Applies an externally confirmed ownership change. It is intentionally not a purchase operation.
        /// A duplicate notification is a safe no-op and cannot create another Worker.
        /// </summary>
        public bool TryApplyOwnershipChange(BuildingId buildingId)
        {
            if (gameState.CurrentState != GamePhase.AWAITING_WAVE)
                return false;
            if (knownOwnedBuildings.Contains(buildingId))
                return false;

            var buildingSnapshots = ReadBuildingSnapshots();
            BuildingSnapshot building;
            if (!buildingSnapshots.TryGetValue(buildingId, out building) || !building.IsOwned)
                return false;
            if (building.WorkerSlotCount <= 0 || GetAssignedWorkerCount(buildingId) >= building.WorkerSlotCount
                || !IsValidWorkerCount(WorkerCount + 1, knownOwnedBuildings.Count + 1, CountSlots(buildingSnapshots), recruitmentCapRatio))
                return false;

            knownOwnedBuildings.Add(buildingId);
            assignments.Add(new WorkerAssignmentSnapshot(nextWorkerId++, buildingId));
            RefreshSnapshots(buildingSnapshots);
            return true;
        }

        private Dictionary<BuildingId, BuildingSnapshot> ReadBuildingSnapshots()
        {
            var snapshots = buildingProvider.Buildings;
            if (snapshots == null)
                throw new InvalidOperationException("Building provider returned no snapshot list.");

            var result = new Dictionary<BuildingId, BuildingSnapshot>();
            foreach (var snapshot in snapshots)
            {
                if (result.ContainsKey(snapshot.BuildingId))
                    throw new InvalidOperationException("Building provider returned duplicate building identifiers.");
                result.Add(snapshot.BuildingId, snapshot);
            }
            return result;
        }

        private void RefreshSnapshots(Dictionary<BuildingId, BuildingSnapshot> buildingSnapshots)
        {
            assignments.Sort((left, right) => left.WorkerId.CompareTo(right.WorkerId));
            assignmentSnapshot = new ReadOnlyCollection<WorkerAssignmentSnapshot>(new List<WorkerAssignmentSnapshot>(assignments));

            var emptyBuildings = new List<BuildingId>();
            foreach (var pair in buildingSnapshots)
            {
                if (pair.Value.IsOwned && pair.Value.WorkerSlotCount > 0 && GetAssignedWorkerCount(pair.Key) == 0)
                    emptyBuildings.Add(pair.Key);
            }
            emptyBuildings.Sort();
            emptyOwnedBuildingSnapshot = new ReadOnlyCollection<BuildingId>(emptyBuildings);
        }
    }
}
