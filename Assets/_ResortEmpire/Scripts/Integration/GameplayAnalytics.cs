using System;
using System.Collections.Generic;
using System.IO;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Observes the canonical progression runtime without changing its state.</summary>
    internal sealed class GameplayAnalytics : IDisposable
    {
        private const double SampleInterval = 1d;
        private readonly ResortProgressionRuntime progression;
        private readonly WaveManager waves;
        private readonly GameplayAnalyticsJournal journal;
        private readonly string sessionId = Guid.NewGuid().ToString("N");
        private readonly long sessionStartedUtcTicks = DateTime.UtcNow.Ticks;
        private readonly bool debugSession;
        private double nextSampleAt;
        private int sequence;
        private bool reportedError;

        public GameplayAnalytics(ResortProgressionRuntime progression, string root, bool debugSession)
        {
            this.progression = progression;
            this.debugSession = debugSession;
            waves = progression.Waves;
            journal = new GameplayAnalyticsJournal(Path.Combine(root, "gameplay-analytics", sessionId + ".jsonl"));
            nextSampleAt = progression.Clock.CurrentTime;
            progression.State.StateChanged += OnStateChanged;
            waves.WaveCompleted += OnWaveCompleted;
            progression.Workers.AssignmentChanged += OnWorkerMoved;
            progression.WorkerAssignmentChanged += OnWorkerMoved;
            progression.TransactionCommitted += OnTransaction;

            if (progression.State.CurrentState == GamePhase.WAVE_PAUSED && waves.CurrentWaveId > 0)
                RecordWave("wave_restored", includeSetup: true);
        }

        public void Sample()
        {
            if (progression.State.CurrentState != GamePhase.WAVE_ACTIVE || progression.Clock.CurrentTime < nextSampleAt)
                return;
            RecordWave("queue_sample");
            nextSampleAt = progression.Clock.CurrentTime + SampleInterval;
        }

        private void OnStateChanged(GamePhase previous, GamePhase next)
        {
            if (waves.CurrentWaveId == 0) return;
            if (next == GamePhase.WAVE_INCOMING)
                RecordWave("wave_started", previous, includeSetup: true);
            else
                RecordWave("wave_phase_changed", previous);

            if (next == GamePhase.WAVE_ACTIVE)
                nextSampleAt = progression.Clock.CurrentTime + SampleInterval;
        }

        private void OnWaveCompleted(WaveSnapshot snapshot) =>
            RecordWave("wave_completed", snapshot: snapshot, result: progression.CurrentWaveResult);

        private void RecordWave(string kind, GamePhase? previous = null, bool includeSetup = false,
            WaveSnapshot snapshot = null, WaveResult result = null)
        {
            try
            {
                snapshot ??= waves.CaptureSnapshot(includeCompletionRecords: false);
                WaveEvent record = new WaveEvent();
                if (includeSetup)
                    record = new WaveSetupEvent { buildings = CaptureBuildings(), resources = new BalanceSample(progression.Resources) };
                else if (result != null)
                    record = new CompletedWaveEvent { result = new ResultSample(result) };
                record.arrivalsClosed = snapshot.ArrivalsClosed;
                record.previousPhase = previous?.ToString();
                record.demand = snapshot.DemandTotal;
                record.arrived = snapshot.DemandArrived;
                record.served = snapshot.CompletedUnits;
                record.services = new ServiceSample[snapshot.Needs.Count];
                for (var index = 0; index < record.services.Length; index++)
                {
                    var service = snapshot.Needs[index];
                    var wait = waves.GetQueueWait(service.BuildingId);
                    record.services[index] = new ServiceSample(service, wait);
                }
                Write(record, kind, snapshot.WaveId);
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException)
            {
                ReportError(exception.Message);
            }
        }

        private BuildingSample[] CaptureBuildings()
        {
            var buildings = progression.Buildings.States;
            var setup = new BuildingSample[buildings.Count];
            for (var index = 0; index < setup.Length; index++)
            {
                var building = buildings[index];
                setup[index] = CaptureBuilding(building, includeBoost: true);
            }
            return setup;
        }

        private BuildingSample CaptureBuilding(BuildingStateSnapshot building, bool includeBoost)
        {
            var sample = new BuildingSample(building, progression.Workers.Assignments);
            if (includeBoost)
            {
                sample.boostUsed = waves.HasUsedServiceBoost(building.BuildingId);
                sample.boostRemainingSeconds = waves.ServiceBoostRemaining(building.BuildingId);
            }
            return sample;
        }

        private void OnWorkerMoved(WorkerAssignmentChange change)
        {
            var waveId = progression.State.CurrentState == GamePhase.WAVE_ACTIVE
                ? waves.CurrentWaveId : progression.CurrentWaveResult?.WaveId ?? progression.NextRegularWaveId;
            Write(new WorkerEvent
            {
                workerId = change.WorkerId,
                fromBuilding = change.SourceBuildingId.ToString(),
                toBuilding = change.DestinationBuildingId.ToString(),
            }, "worker_moved", waveId);
        }

        private void OnTransaction(ProgressionTransaction transaction)
        {
            var record = new TransactionEvent
            {
                action = transaction.Kind.ToString(),
                coinsDelta = transaction.After.Coins - transaction.Before.Coins,
                energyDelta = transaction.After.Energy - transaction.Before.Energy,
                resortValueDelta = transaction.After.ResortValue - transaction.Before.ResortValue,
                resources = new BalanceSample(transaction.After),
            };
            if (transaction.BuildingId.HasValue)
            {
                var building = progression.Buildings.States[(int)transaction.BuildingId.Value];
                record.building = new[] { CaptureBuilding(building, transaction.Kind == ProgressionTransactionKind.EnergyBoostUsed) };
            }
            Write(record, "resource_transaction", transaction.WaveId);
        }

        private void Write(AnalyticsEvent record, string kind, int waveId)
        {
            if (journal.Error is string error)
            {
                ReportError(error);
                return;
            }
            record.kind = kind;
            record.sessionId = sessionId;
            record.sessionStartedUtcTicks = sessionStartedUtcTicks;
            record.playthroughId = progression.ProfileId;
            record.debugSession = debugSession;
            record.sequence = ++sequence;
            record.waveId = waveId;
            record.phase = progression.State.CurrentState.ToString();
            record.simulationSeconds = progression.Clock.CurrentTime;
            record.waveSeconds = waves.CurrentWaveId == waveId ? waves.ElapsedSinceWaveStart : 0d;
            try { journal.Append(JsonUtility.ToJson(record)); }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException)
            { ReportError(exception.Message); }
        }

        private void ReportError(string message)
        {
            if (reportedError) return;
            reportedError = true;
            Debug.LogWarning("[Gameplay Analytics] " + message);
        }

        public void Dispose()
        {
            progression.State.StateChanged -= OnStateChanged;
            waves.WaveCompleted -= OnWaveCompleted;
            progression.Workers.AssignmentChanged -= OnWorkerMoved;
            progression.WorkerAssignmentChanged -= OnWorkerMoved;
            progression.TransactionCommitted -= OnTransaction;
        }

        [Serializable]
        private abstract class AnalyticsEvent
        {
            public int schemaVersion = 1;
            public string kind;
            public string sessionId;
            public long sessionStartedUtcTicks;
            public string playthroughId;
            public bool debugSession;
            public int sequence;
            public int waveId;
            public string phase;
            public double simulationSeconds;
            public double waveSeconds;
        }

        [Serializable]
        private class WaveEvent : AnalyticsEvent
        {
            public string previousPhase;
            public bool arrivalsClosed;
            public int demand;
            public int arrived;
            public int served;
            public ServiceSample[] services;
        }

        [Serializable]
        private sealed class WaveSetupEvent : WaveEvent
        {
            public BuildingSample[] buildings;
            public BalanceSample resources;
        }

        [Serializable]
        private sealed class WorkerEvent : AnalyticsEvent
        {
            public int workerId;
            public string fromBuilding;
            public string toBuilding;
        }

        [Serializable]
        private sealed class TransactionEvent : AnalyticsEvent
        {
            public string action;
            public int coinsDelta;
            public int energyDelta;
            public int resortValueDelta;
            public BalanceSample resources;
            public BuildingSample[] building;
        }

        [Serializable]
        private struct BalanceSample
        {
            public int coins;
            public int energy;
            public int resortValue;

            public BalanceSample(ResourceSnapshot resources)
            {
                coins = resources.Coins;
                energy = resources.Energy;
                resortValue = resources.ResortValue;
            }
        }

        [Serializable]
        private sealed class CompletedWaveEvent : WaveEvent
        {
            public ResultSample result;
        }

        [Serializable]
        private struct ServiceSample
        {
            public string buildingId;
            public string needType;
            public int demand;
            public int arrived;
            public int served;
            public int waiting;
            public int inService;
            public int capacity;
            public double staffedQueueWaitSeconds;
            public double unstaffedQueueWaitSeconds;

            public ServiceSample(NeedFlowSnapshot service, BuildingQueueWait wait)
            {
                buildingId = service.BuildingId.ToString();
                needType = service.NeedType.ToString();
                demand = service.DemandTotal;
                arrived = service.DemandArrived;
                served = service.CompletedUnits;
                waiting = service.WaitingQueueLength;
                inService = service.ActiveServiceCount;
                capacity = service.Capacity;
                staffedQueueWaitSeconds = wait.CapacityWait;
                unstaffedQueueWaitSeconds = wait.UnstaffedWait;
            }
        }

        [Serializable]
        private struct BuildingSample
        {
            public string buildingId;
            public int level;
            public int workerId;
            public bool boostUsed;
            public double boostRemainingSeconds;

            public BuildingSample(BuildingStateSnapshot building, IReadOnlyList<WorkerAssignmentSnapshot> assignments)
            {
                buildingId = building.BuildingId.ToString();
                level = building.Level;
                workerId = 0;
                boostUsed = false;
                boostRemainingSeconds = 0d;
                foreach (var assignment in assignments)
                    if (assignment.BuildingId == building.BuildingId)
                        workerId = assignment.WorkerId;
            }
        }

        [Serializable]
        private sealed class ResultSample
        {
            public double satisfaction;
            public int stars;
            public bool perfect;
            public int coins;
            public int energy;
            public int resortValue;
            public WaitingSample[] waits;

            public ResultSample(WaveResult result)
            {
                satisfaction = result.Satisfaction;
                stars = result.Stars;
                perfect = result.Perfect;
                coins = result.Rewards.Coins;
                energy = result.Rewards.Energy;
                resortValue = result.Rewards.ResortValue;
                waits = new WaitingSample[result.Waiting.Count];
                for (var index = 0; index < waits.Length; index++) waits[index] = new WaitingSample(result.Waiting[index]);
            }
        }

        [Serializable]
        private struct WaitingSample
        {
            public string buildingId;
            public int served;
            public double totalWaitSeconds;
            public double longestWaitSeconds;

            public WaitingSample(BuildingWaitSnapshot wait)
            {
                buildingId = wait.BuildingId.ToString();
                served = wait.ServedUnits;
                totalWaitSeconds = wait.TotalWait;
                longestWaitSeconds = wait.MaxWait;
            }
        }
    }
}
