using System;
using System.Collections.Generic;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>One snapshot of S3's staffing counts, destination and valid sources.</summary>
    public sealed class WorkerAllocationContext
    {
        private readonly Dictionary<BuildingId, int> slots;
        private readonly Dictionary<BuildingId, int> assigned;

        private WorkerAllocationContext(Dictionary<BuildingId, int> slots, IEnumerable<BuildingId> assignments,
            BuildingId? target, BuildingId? focus, GamePhase phase)
        {
            this.slots = slots;
            assigned = new Dictionary<BuildingId, int>();
            foreach (var building in assignments)
                assigned[building] = Assigned(building) + 1;

            var owned = new List<BuildingId>(slots.Keys);
            owned.Sort();
            OwnedBuildings = owned.AsReadOnly();
            Target = target;
            Focus = focus.HasValue && slots.ContainsKey(focus.Value) ? focus : null;
            MovesAllowed = phase == GamePhase.AWAITING_WAVE || phase == GamePhase.WAVE_ACTIVE;
            foreach (var max in slots.Values) HasMultipleSlots |= max > 1;

            if (target.HasValue)
            {
                Destination = HasFreeSlot(target.Value) ? target : null;
                return;
            }

            // Keep the Prototype's vacant building as the default. Extra slots can also be selected.
            foreach (var building in owned)
            {
                if (!HasFreeSlot(building)) continue;
                if (!Destination.HasValue) Destination = building;
                if (Assigned(building) != 0) continue;
                Destination = building;
                break;
            }
        }

        public IReadOnlyList<BuildingId> OwnedBuildings { get; }
        public BuildingId? Target { get; }
        public BuildingId? Focus { get; }
        public BuildingId? Destination { get; }
        public bool MovesAllowed { get; }
        public bool HasMultipleSlots { get; }

        public int Assigned(BuildingId building) => assigned.TryGetValue(building, out var count) ? count : 0;
        public int Slots(BuildingId building) => slots.TryGetValue(building, out var count) ? count : 0;
        public bool IsStaffed(BuildingId building) => Assigned(building) > 0;
        public bool HasFreeSlot(BuildingId building) => Assigned(building) < Slots(building);

        public bool CanMoveFrom(BuildingId source) =>
            MovesAllowed && Destination.HasValue && source != Destination.Value && Slots(source) > 0 && IsStaffed(source);

        public static WorkerAllocationContext Capture(IResortGameplayUiFacade gameplay, BuildingId? target, BuildingId? focus)
        {
            if (gameplay == null) throw new ArgumentNullException(nameof(gameplay));
            var slots = new Dictionary<BuildingId, int>();
            foreach (var building in gameplay.Buildings)
                if (building.IsOwned && building.WorkerSlotCount > 0)
                    slots.Add(building.BuildingId, building.WorkerSlotCount);
            var assignments = new List<BuildingId>();
            foreach (var worker in gameplay.CurrentWorkerAssignments)
                assignments.Add(worker.BuildingId);
            return new WorkerAllocationContext(slots, assignments, target, focus, gameplay.CurrentPhase);
        }

        public static WorkerAllocationContext Resolve(IEnumerable<BuildingId> ownedBuildings, IEnumerable<BuildingId> staffedBuildings,
            BuildingId? target, BuildingId? focus, GamePhase phase)
        {
            if (ownedBuildings == null) throw new ArgumentNullException(nameof(ownedBuildings));
            if (staffedBuildings == null) throw new ArgumentNullException(nameof(staffedBuildings));
            var slots = new Dictionary<BuildingId, int>();
            foreach (var building in ownedBuildings) slots[building] = 1;
            return new WorkerAllocationContext(slots, staffedBuildings, target, focus, phase);
        }
    }
}
