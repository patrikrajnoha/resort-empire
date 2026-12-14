#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    [Serializable]
    internal sealed class DebugWaveReport
    {
        public int schemaVersion = 1;
        public int waveId;
        public StartSnapshot start;
        public Outcome outcome;
        public Rewards rewards;
        public BuildingWait[] buildingWaits;
        internal WaveResult Result { get; }

        internal DebugWaveReport(StartSnapshot start, WaveResult result)
        {
            Result = result;
            this.start = start?.WaveId == result.WaveId ? start : new StartSnapshot(result.WaveId,
                Array.Empty<BuildingStateSnapshot>(), Array.Empty<WorkerAssignmentSnapshot>());
            waveId = result.WaveId;
            outcome = new Outcome
            {
                servedNeeds = result.ServedUnits,
                satisfactionPercent = result.Satisfaction,
                stars = result.Stars,
                perfect = result.Perfect
            };
            rewards = new Rewards
            {
                coins = result.Rewards.Coins,
                energy = result.Rewards.Energy,
                resortValue = result.Rewards.ResortValue
            };
            buildingWaits = result.Waiting.Select(wait => new BuildingWait
            {
                buildingId = wait.BuildingId.ToString(),
                servedNeeds = wait.ServedUnits,
                averageWaitSeconds = wait.AverageWait,
                maxWaitSeconds = wait.MaxWait,
                totalWaitNeedSeconds = wait.TotalWait,
                staffedWaitNeedSeconds = wait.CapacityWait,
                unstaffedWaitNeedSeconds = wait.UnstaffedWait
            }).ToArray();
        }

        internal string ToJson() => JsonUtility.ToJson(this, prettyPrint: true);

        [Serializable]
        internal sealed class StartSnapshot
        {
            internal int WaveId { get; }
            public Building[] ownedBuildings;
            public Assignment[] workerAssignments;

            internal StartSnapshot(int waveId, IReadOnlyList<BuildingStateSnapshot> buildings,
                IReadOnlyList<WorkerAssignmentSnapshot> assignments)
            {
                WaveId = waveId;
                ownedBuildings = buildings.Where(building => building.IsOwned).Select(building => new Building
                {
                    buildingId = building.BuildingId.ToString(),
                    level = building.Level,
                    capacity = building.Capacity
                }).ToArray();
                workerAssignments = assignments.Select(assignment => new Assignment
                {
                    workerId = assignment.WorkerId,
                    buildingId = assignment.BuildingId.ToString()
                }).ToArray();
            }
        }

        [Serializable]
        internal struct Building
        {
            public string buildingId;
            public int level;
            public int capacity;
        }

        [Serializable]
        internal struct Assignment
        {
            public int workerId;
            public string buildingId;
        }

        [Serializable]
        internal struct Outcome
        {
            public int servedNeeds;
            public double satisfactionPercent;
            public int stars;
            public bool perfect;
        }

        [Serializable]
        internal struct Rewards
        {
            public int coins;
            public int energy;
            public int resortValue;
        }

        [Serializable]
        internal struct BuildingWait
        {
            public string buildingId;
            public int servedNeeds;
            public double averageWaitSeconds;
            public double maxWaitSeconds;
            public double totalWaitNeedSeconds;
            public double staffedWaitNeedSeconds;
            public double unstaffedWaitNeedSeconds;
        }
    }
}
#endif
