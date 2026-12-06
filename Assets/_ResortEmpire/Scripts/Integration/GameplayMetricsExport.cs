#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Builds completed-wave reports from the local gameplay analytics journal.</summary>
    internal static class GameplayMetricsExport
    {
        private const double MaxObservedSampleGap = 2d;
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        public static ResortGameplayCommandResult Export(string root)
        {
            var input = Path.Combine(root, "gameplay-analytics");
            if (!Directory.Exists(input))
                return ResortGameplayCommandResult.Rejected("No gameplay analytics yet. Finish a wave first.");

            var sessions = Directory.EnumerateFiles(input, "*.jsonl").Select(ReadSession)
                .OrderBy(session => session.StartedUtcTicks).ThenBy(session => session.ModifiedUtcTicks)
                .ThenBy(session => session.Name, StringComparer.Ordinal);
            var completed = CollectAttempts(sessions).Where(attempt => attempt.Completion != null)
                .OrderBy(attempt => attempt.Profile, StringComparer.Ordinal).ThenBy(attempt => attempt.Wave)
                .ThenBy(attempt => attempt.Number).ToArray();
            if (completed.Length == 0)
                return ResortGameplayCommandResult.Rejected("No completed waves found in the gameplay analytics.");

            var waves = new StringBuilder();
            var services = new StringBuilder();
            waves.AppendLine("playthrough_id,wave,attempt,qa,observed_from_start,duration_seconds,demand,served,satisfaction_percent,stars,perfect,reward_claimed,coins_earned,coins_spent,energy_earned,energy_spent,worker_moves,boost_activations");
            services.AppendLine("playthrough_id,wave,attempt,building,service,demand,served,average_wait_seconds,max_wait_seconds,total_wait_need_seconds,staffed_queue_need_seconds,unstaffed_queue_need_seconds,peak_waiting_sampled,queue_observed_seconds,bottleneck_sampled_seconds,start_level,end_level,start_worker,end_worker,worker_moves_in,worker_moves_out,boost_used,energy_spent");
            foreach (var attempt in completed) AppendMetrics(attempt, waves, services);

            var directory = Path.Combine(root, "gameplay-metrics", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "waves.csv"), waves.ToString(), Utf8);
            File.WriteAllText(Path.Combine(directory, "services.csv"), services.ToString(), Utf8);
            return ResortGameplayCommandResult.Success($"Exported {completed.Length} completed waves.\n{directory}");
        }

        private static Session ReadSession(string path)
        {
            var session = new Session
            {
                Name = Path.GetFileName(path),
                StartedUtcTicks = File.GetCreationTimeUtc(path).Ticks,
                ModifiedUtcTicks = File.GetLastWriteTimeUtc(path).Ticks,
            };
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is string line)
            {
                if (line.Length == 0) continue;
                AnalyticsRow row;
                try { row = JsonUtility.FromJson<AnalyticsRow>(line); }
                catch (ArgumentException) { continue; } // A writer may still be appending the final line.
                if (row == null || row.schemaVersion != 1 || string.IsNullOrEmpty(row.playthroughId) || row.waveId <= 0)
                    continue;
                if (session.Rows.Count == 0 && row.sessionStartedUtcTicks > 0)
                    session.StartedUtcTicks = row.sessionStartedUtcTicks;
                session.Rows.Add(row);
            }
            return session;
        }

        private static IEnumerable<WaveAttempt> CollectAttempts(IEnumerable<Session> sessions)
        {
            var active = new Dictionary<(string Profile, int Wave), WaveAttempt>();
            foreach (var session in sessions)
                foreach (var row in session.Rows.OrderBy(row => row.sequence))
                {
                    var key = (row.playthroughId, row.waveId);
                    if (!active.TryGetValue(key, out var attempt))
                    {
                        attempt = new WaveAttempt(row, 1);
                        active.Add(key, attempt);
                    }
                    if (row.kind == "wave_started" && attempt.HasStarted)
                    {
                        if (attempt.Completion != null)
                        {
                            yield return attempt;
                            attempt = new WaveAttempt(row, attempt.Number + 1);
                            active[key] = attempt;
                        }
                        else attempt.RewindToStart();
                    }
                    attempt.Add(row);
                }
            foreach (var attempt in active.Values) yield return attempt;
        }

        private static void AppendMetrics(WaveAttempt attempt, StringBuilder waves, StringBuilder services)
        {
            var done = attempt.Completion;
            var sampleByBuilding = new Dictionary<string, ServiceMetrics>(StringComparer.Ordinal);
            long coinsEarned = 0, coinsSpent = 0, energyEarned = 0, energySpent = 0;
            var moves = 0;
            var claimed = false;
            var finished = false;
            AnalyticsRow previous = null;

            ServiceMetrics ForBuilding(string id)
            {
                if (!sampleByBuilding.TryGetValue(id, out var metric))
                    sampleByBuilding.Add(id, metric = new ServiceMetrics());
                return metric;
            }

            foreach (var row in attempt.Rows)
            {
                if (row.kind == "wave_started" || row.kind == "wave_restored")
                {
                    foreach (var building in row.buildings ?? Array.Empty<BuildingRow>())
                        ForBuilding(building.buildingId).UseSetup(building, row.kind == "wave_started");
                }
                if (row.kind == "worker_moved" && !finished)
                {
                    moves++;
                    var from = ForBuilding(row.fromBuilding);
                    from.EndWorker = 0;
                    from.WorkerMovesOut++;
                    var to = ForBuilding(row.toBuilding);
                    to.EndWorker = row.workerId;
                    to.WorkerMovesIn++;
                }
                if (row.kind == "resource_transaction")
                {
                    coinsEarned += Math.Max(0L, row.coinsDelta);
                    coinsSpent += Math.Max(0L, -(long)row.coinsDelta);
                    energyEarned += Math.Max(0L, row.energyDelta);
                    energySpent += Math.Max(0L, -(long)row.energyDelta);
                    claimed |= row.action == "WaveRewardClaimed";
                    foreach (var building in row.building ?? Array.Empty<BuildingRow>())
                    {
                        var metric = ForBuilding(building.buildingId);
                        if (!finished) metric.UseSetup(building, isStart: false);
                        metric.EnergySpent += Math.Max(0L, -(long)row.energyDelta);
                    }
                }

                if (finished || row.services == null || row.services.Length == 0 || row.waveSeconds > done.waveSeconds) continue;
                foreach (var sample in row.services)
                {
                    var metric = ForBuilding(sample.buildingId);
                    metric.PeakWaiting = Math.Max(metric.PeakWaiting, sample.waiting);
                }
                if (previous != null && previous.phase == "WAVE_ACTIVE")
                {
                    var seconds = row.waveSeconds - previous.waveSeconds;
                    if (seconds > 0d && seconds <= MaxObservedSampleGap)
                        foreach (var sample in previous.services)
                        {
                            var metric = ForBuilding(sample.buildingId);
                            metric.QueueObservedSeconds += seconds;
                            if (sample.waiting > 0 && sample.capacity > 0 && sample.inService >= sample.capacity)
                                metric.BottleneckSeconds += seconds;
                        }
                }
                previous = row;
                if (row == done) finished = true;
            }

            var boosts = sampleByBuilding.Values.Count(metric => metric.BoostUsed);
            Append(waves, attempt.Profile, attempt.Wave, attempt.Number, done.debugSession, attempt.ObservedFromStart,
                done.waveSeconds, done.demand, done.served, done.result.satisfaction, done.result.stars, done.result.perfect,
                claimed, coinsEarned, coinsSpent, energyEarned, energySpent, moves, boosts);

            foreach (var service in done.services ?? Array.Empty<ServiceRow>())
            {
                var wait = Array.Find(done.result.waits ?? Array.Empty<WaitRow>(), row => row.buildingId == service.buildingId);
                var metric = ForBuilding(service.buildingId);
                var average = wait != null && wait.served > 0 ? wait.totalWaitSeconds / wait.served : 0d;
                Append(services, attempt.Profile, attempt.Wave, attempt.Number, service.buildingId, service.needType,
                    service.demand, service.served, average, wait?.longestWaitSeconds ?? 0d, wait?.totalWaitSeconds ?? 0d,
                    service.staffedQueueWaitSeconds, service.unstaffedQueueWaitSeconds, metric.PeakWaiting,
                    metric.QueueObservedSeconds, metric.BottleneckSeconds, metric.StartLevel, metric.EndLevel,
                    metric.StartWorker, metric.EndWorker, metric.WorkerMovesIn, metric.WorkerMovesOut, metric.BoostUsed, metric.EnergySpent);
            }
        }

        private static void Append(StringBuilder output, params object[] fields)
        {
            for (var index = 0; index < fields.Length; index++)
            {
                if (index > 0) output.Append(',');
                var field = fields[index];
                if (field is string label)
                {
                    output.Append('"');
                    if (label.Length > 0 && "=+-@\t\r".IndexOf(label[0]) >= 0) output.Append('\'');
                    output.Append(label.Replace("\"", "\"\"")).Append('"');
                }
                else if (field is bool boolean) output.Append(boolean ? "true" : "false");
                else if (field is double number) output.Append(number.ToString("0.###", CultureInfo.InvariantCulture));
                else output.Append(Convert.ToString(field, CultureInfo.InvariantCulture));
            }
            output.AppendLine();
        }

        private sealed class WaveAttempt
        {
            internal readonly string Profile;
            internal readonly int Wave;
            internal readonly int Number;
            internal readonly List<AnalyticsRow> Rows = new List<AnalyticsRow>();
            internal bool HasStarted { get; private set; }
            internal bool ObservedFromStart { get; private set; }
            internal AnalyticsRow Completion { get; private set; }

            internal WaveAttempt(AnalyticsRow row, int number)
            {
                Profile = row.playthroughId;
                Wave = row.waveId;
                Number = number;
            }

            internal void Add(AnalyticsRow row)
            {
                if (row.kind == "wave_started") HasStarted = ObservedFromStart = true;
                if (row.kind == "wave_restored")
                {
                    HasStarted = true;
                    // A previous session can have observed gameplay after the last saved checkpoint.
                    Rows.RemoveAll(previous => previous.waveSeconds > row.waveSeconds);
                    if (Completion != null && !Rows.Contains(Completion)) Completion = null;
                }
                if (row.kind == "wave_completed" && row.result != null) Completion = row;
                Rows.Add(row);
            }

            internal void RewindToStart()
            {
                Rows.RemoveAll(row => row.phase != "AWAITING_WAVE");
                HasStarted = ObservedFromStart = false;
            }
        }

        private sealed class ServiceMetrics
        {
            internal int? StartLevel;
            internal int? EndLevel;
            internal int? StartWorker;
            internal int? EndWorker;
            internal int PeakWaiting;
            internal int WorkerMovesIn;
            internal int WorkerMovesOut;
            internal long EnergySpent;
            internal bool BoostUsed;
            internal double QueueObservedSeconds;
            internal double BottleneckSeconds;

            internal void UseSetup(BuildingRow building, bool isStart)
            {
                if (isStart)
                {
                    StartLevel = building.level;
                    StartWorker = building.workerId;
                }
                EndLevel = building.level;
                EndWorker = building.workerId;
                BoostUsed |= building.boostUsed;
            }
        }

        private sealed class Session
        {
            internal string Name;
            internal long StartedUtcTicks;
            internal long ModifiedUtcTicks;
            internal readonly List<AnalyticsRow> Rows = new List<AnalyticsRow>();
        }

#pragma warning disable CS0649 // Unity populates the journal fields by name.
        [Serializable]
        private sealed class AnalyticsRow
        {
            public int schemaVersion;
            public int sequence;
            public long sessionStartedUtcTicks;
            public string kind;
            public string playthroughId;
            public int waveId;
            public string phase;
            public bool debugSession;
            public double waveSeconds;
            public int demand;
            public int served;
            public ServiceRow[] services;
            public BuildingRow[] buildings;
            public BuildingRow[] building;
            public ResultRow result;
            public string action;
            public int coinsDelta;
            public int energyDelta;
            public int workerId;
            public string fromBuilding;
            public string toBuilding;
        }

        [Serializable]
        private sealed class BuildingRow
        {
            public string buildingId;
            public int level;
            public int workerId;
            public bool boostUsed;
        }

        [Serializable]
        private sealed class ServiceRow
        {
            public string buildingId;
            public string needType;
            public int demand;
            public int served;
            public int waiting;
            public int inService;
            public int capacity;
            public double staffedQueueWaitSeconds;
            public double unstaffedQueueWaitSeconds;
        }

        [Serializable]
        private sealed class ResultRow
        {
            public double satisfaction;
            public int stars;
            public bool perfect;
            public WaitRow[] waits;
        }

        [Serializable]
        private sealed class WaitRow
        {
            public string buildingId;
            public int served;
            public double totalWaitSeconds;
            public double longestWaitSeconds;
        }
#pragma warning restore CS0649
    }
}
#endif
