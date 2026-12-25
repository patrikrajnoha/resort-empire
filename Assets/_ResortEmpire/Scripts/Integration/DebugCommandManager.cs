#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    public interface ITestingPresetAdapter { bool TryLoad(string name, out string message); }

    public sealed class DebugCommandManager
    {
        private readonly ResortGameplayBootstrap game;
        private readonly ITestingPresetAdapter presets;
        private readonly Action<string> copyToClipboard;
        private readonly Dictionary<string, (string Syntax, string Description, Func<string[], ResortGameplayCommandResult> Run)> commands =
            new Dictionary<string, (string, string, Func<string[], ResortGameplayCommandResult>)>(StringComparer.OrdinalIgnoreCase);

        public DebugCommandManager(ResortGameplayBootstrap game, ITestingPresetAdapter presets = null,
            Func<ResortGameplayCommandResult> togglePerformanceMetrics = null, Action<string> copyToClipboard = null)
        {
            this.game = game;
            this.presets = presets;
            this.copyToClipboard = copyToClipboard;
            Register("add_coins", "<amount>", "Add Coins.", a => Add(a, true));
            Register("add_energy", "<amount>", "Add Energy.", a => Add(a, false));
            Register("reputation_status", "", "Show Reputation, its next milestone and area eligibility.", _ =>
                InSession(() => ResortGameplayCommandResult.Success(ReputationStatus())), 0);
            Register("reputation_preset", "<pool_threshold>", "Open a QA checkpoint with a test Pool milestone.", a =>
                RunReputationAmount(a[1], amount => game.TryDebugSelectWave(game.ProgressionConfiguration.UnlockWaves[(int)BuildingId.Pool] + 1,
                    reputationThreshold: amount)), 1);
            Register("add_reputation", "<amount>", "Grant and save test Reputation in the QA session.", a =>
                RunReputationAmount(a[1], amount => Report(game.TryDebugAddReputation(amount), ReputationStatus())), 1);
            Register("reputation_reload", "", "Reload the QA checkpoint through local disk persistence.", _ =>
                InSession(() => game.TryDebugReloadReputation()), 0);
            Register("worker_preset", "", "Open a temporary Level 4/5 Worker-slot scenario.", _ =>
                InSession(() => game.TryDebugSelectWave(7, workerPreset: true)), 0);
            Register("worker_status", "", "Show current Worker assignments and slots by building.", _ =>
                InSession(() => ResortGameplayCommandResult.Success(WorkerStatus())), 0);
            Register("worker_reload", "", "Round-trip the Worker QA checkpoint through local disk.", _ =>
                InSession(() => game.TryDebugReloadWorkers()), 0);
            Register("cloud_conflict", "<scenario>", "Run an offline cloud recovery policy scenario.", RunCloudDiagnostic);
            Register("cloud_recovery_status", "", "Show the last offline cloud QA result and list scenarios.", args =>
                args.Length == 1 ? ResortGameplayCommandResult.Success(CloudRecoveryDiagnostics.Status(lastCloudDiagnostic))
                    : CloudRecoveryDiagnostics.Failure("status", "Usage: cloud_recovery_status"));
            Register("save_schema", "", "Show the running checkpoint schema and supported legacy version.", _ =>
                InSession(() => ResortGameplayCommandResult.Success(
                    $"Save V{ProgressionSaveData.CurrentVersion}. Supported legacy: V{ProgressionSaveData.LegacyVersion}.")), 0);
            Register("save_migration", "<legacy|unsupported|blocked>", "Probe migration on a disposable checkpoint.", args =>
                InSession(() => ProbeMigration(args[1])), 1);
            Register("set_buildings_level", "<1-3>", "Set all owned building levels.", a => SetLevel(a, false));
            Register("set_building_level", "<building_id> <level>", "Set one owned building level (1–3, or 1–5 in Worker QA).", a => SetLevel(a, true));
            Register("unlock_all", "", "Construct currently eligible buildings.", a => InSession(() =>
                Report(game.TryDebugUnlockAvailableBuildings(), "Eligible buildings constructed.")), 0);
            Register("wave_status", "", "Show wave and checkpoint state.", _ =>
                InSession(() => ResortGameplayCommandResult.Success(WaveStatus())), 0);
            Register("next_wave", "", "Start the next wave after claiming any prior reward.", _ => InSession(() =>
                Report(game.TryDebugStartNextWave(), "Next wave started.")), 0);
            Register("set_wave", "<1-8>", "Open a temporary QA preset before the selected wave.", SetWave, 1);
            Register("complete_wave", "[on_resume]", "Simulate the current wave to its result.", CompleteWave);
            Register("wave_report", "[copy]", "Show the last wave result or copy it as JSON.", WaveReport);
            Register("export_metrics", "", "Export completed-wave and service metrics as CSV.",
                _ => GameplayMetricsExport.Export(ResortSaveLocation.Root), 0);
            Register("set_workers_max", "", "Check the current staffing limit.", _ => InSession(() =>
                ResortGameplayCommandResult.Success(
                    WorkerStatus())), 0);
            Register("reset_workers", "", "Restore default worker assignments.", _ => InSession(() =>
                Report(game.TryDebugResetWorkers(), "Default worker assignments restored.")), 0);
            Register("game_speed", "<1-3>", "Set the wave simulation speed.", Speed);
            Register("fps", "", "Toggle the live FPS and Android memory readout.", _ =>
                togglePerformanceMetrics?.Invoke() ?? ResortGameplayCommandResult.Unavailable("Performance readout unavailable."), 0);
            Register("game_status", "", "Show the resort and active save slot.", _ =>
                InSession(() => ResortGameplayCommandResult.Success(GameStatus())), 0);
            Register("load_preset", "<wave_or_name>", "Load a built-in wave or configured named preset.", Preset);
            Register("help", "[page]", "List command syntax and descriptions.", Help);
        }

        private void Register(string name, string parameters, string description,
            Func<string[], ResortGameplayCommandResult> run, int? argumentCount = null)
        {
            var syntax = string.IsNullOrEmpty(parameters) ? name : name + " " + parameters;
            commands.Add(name, (syntax, description, args =>
                argumentCount.HasValue && args.Length != argumentCount.Value + 1
                    ? ResortGameplayCommandResult.Rejected("Usage: " + syntax) : run(args)));
        }

        private string lastCloudDiagnostic;

        private ResortGameplayCommandResult RunCloudDiagnostic(string[] args)
        {
            var scenario = args.Length > 1 ? args[1] : "none";
            ResortGameplayCommandResult result;
            try
            {
                result = args.Length == 2 ? CloudRecoveryDiagnostics.Run(scenario, game?.ProgressionConfiguration)
                    : CloudRecoveryDiagnostics.Failure(scenario, "Usage: cloud_conflict <scenario>. Run cloud_recovery_status for the list.");
            }
            catch (Exception e)
            {
                result = CloudRecoveryDiagnostics.Failure(scenario, "Diagnostic error: " + e.Message);
            }
            lastCloudDiagnostic = result.Message;
            return result;
        }

        public string Execute(string line) => ExecuteResult(line).Message;

        public ResortGameplayCommandResult ExecuteResult(string line)
        {
            try
            {
                var args = (line ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (args.Length == 0 || !commands.TryGetValue(args[0], out var command))
                    return ResortGameplayCommandResult.Rejected("Unknown command.");
                return command.Run(args);
            }
            catch (Exception e) { return ResortGameplayCommandResult.Unavailable("Command failed: " + e.Message); }
        }

        private ResortGameplayCommandResult Add(string[] args, bool coins)
        {
            if (args.Length != 2 || !int.TryParse(args[1], out var amount) || amount <= 0)
                return ResortGameplayCommandResult.Rejected("Enter a positive integer amount.");
            return InSession(() => Report(game.TryDebugAddResources(coins ? amount : 0, coins ? 0 : amount),
                "Successfully added " + amount + (coins ? " Coins." : " Energy.")));
        }

        private ResortGameplayCommandResult InSession(Func<ResortGameplayCommandResult> run)
        {
            return game == null || !game.IsConfigured || game.TotalWaves == 0
                ? ResortGameplayCommandResult.Unavailable("No active gameplay session.") : run();
        }

        private ResortGameplayCommandResult RunReputationAmount(string input, Func<int, ResortGameplayCommandResult> run) =>
            int.TryParse(input, out var amount) && amount > 0
                ? InSession(() => run(amount)) : ResortGameplayCommandResult.Rejected("Enter a positive integer amount.");

        private ResortGameplayCommandResult ProbeMigration(string scenario)
        {
            if (scenario != "legacy" && scenario != "unsupported" && scenario != "blocked")
                return ResortGameplayCommandResult.Rejected("Usage: save_migration <legacy|unsupported|blocked>");
            var root = Path.Combine(Application.temporaryCachePath, "resort-qa-migration-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(root, "checkpoint.json");
            try
            {
                var config = game.ProgressionConfiguration;
                var preset = ResortProgressionRuntime.CreateDebugWavePreset(config, 4);
                var fixture = JObject.Parse(JsonUtility.ToJson(preset, true));
                fixture["Version"] = scenario == "unsupported" ? ProgressionSaveData.CurrentVersion + 1 : ProgressionSaveData.LegacyVersion;
                fixture.Remove("Materials");
                fixture.Remove("Gems");
                var original = fixture.ToString();
                AtomicCheckpointFile.WriteText(path, original);
                if (scenario == "blocked") Directory.CreateDirectory(path + ".v1-backup");
                try
                {
                    using (new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path))) { }
                }
                catch (Exception exception) when (scenario != "legacy"
                    && (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException))
                {
                    return AtomicCheckpointFile.ReadText(path) == original
                        ? ResortGameplayCommandResult.Success("Checkpoint rejected. Original bytes preserved.\n" + exception.Message)
                        : ResortGameplayCommandResult.Unavailable("The original test checkpoint changed.");
                }

                if (scenario != "legacy")
                    return ResortGameplayCommandResult.Unavailable("The expected rejection did not occur.");
                using var restored = new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path));
                var data = new JsonFileProgressionPersistence(path).Load();
                var backup = AtomicCheckpointFile.ReadText(path + ".v1-backup") == original;
                return ResortGameplayCommandResult.Success(
                    $"Reloaded Save V{data.Version}. Profile preserved: {data.ProfileId == preset.ProfileId}. Original backup: {backup}."
                    + $"\nCoins {data.Coins} | Energy {data.Energy} | Reputation {data.Reputation} | Materials {data.Materials} | Gems {data.Gems}"
                    + $"\nClaimed waves: {restored.ClaimedWaves}. Workers: {restored.Workers.Assignments.Count}.");
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private string ReputationStatus()
        {
            var next = game.NextReputationMilestone;
            var milestone = next.HasValue
                ? $"{(string.IsNullOrWhiteSpace(next.Value.Label) ? next.Value.Id : next.Value.Label)} ({game.Resources.Reputation}/{next.Value.Threshold})"
                : "None remaining";
            var areas = game.Buildings.Where(b => b.BuildingId == BuildingId.Pool || b.BuildingId == BuildingId.Bungalows)
                .Select(b => $"{b.BuildingId}: {(b.IsOwned ? "owned" : b.IsEligible ? "eligible" : "locked")}"
                    + $" (wave {b.UnlockWave}, Reputation {b.PurchaseReputationRequired})");
            return $"Reputation: {game.Resources.Reputation}\nNext milestone: {milestone}\n{string.Join("\n", areas)}";
        }

        private static ResortGameplayCommandResult Report(ResortGameplayCommandResult result, string success) =>
            result.Succeeded ? ResortGameplayCommandResult.Success(success) : result;

        private ResortGameplayCommandResult SetLevel(string[] args, bool single)
        {
            if (args.Length != (single ? 3 : 2) || !int.TryParse(args[args.Length - 1], out var level)
                || level < 1 || level > (single && game?.IsWorkerDebugPreset == true ? 5 : 3))
                return ResortGameplayCommandResult.Rejected(single
                    ? "Usage: set_building_level <building_id> <level>" : "Usage: set_buildings_level <1-3>");
            BuildingId? target = null;
            if (single)
            {
                var name = Enum.GetNames(typeof(BuildingId)).FirstOrDefault(id =>
                    string.Equals(id, args[1], StringComparison.OrdinalIgnoreCase));
                if (name == null)
                    return ResortGameplayCommandResult.Rejected("Unknown building. Use Reception, Restaurant, BeachBar, Pool or Bungalows.");
                target = (BuildingId)Enum.Parse(typeof(BuildingId), name);
            }
            return InSession(() => Report(game.TryDebugSetBuildingLevel(target, level),
                $"{(target.HasValue ? target.ToString() : "Owned buildings")} set to level {level}."));
        }

        private string WorkerStatus()
        {
            var assignments = game.CurrentWorkerAssignments;
            return $"Workers: {assignments.Count} assigned\n" + string.Join("\n", game.Buildings
                .Where(building => building.IsOwned && building.WorkerSlotCount > 0)
                .Select(building => $"{building.BuildingId} Lv{building.Level}: "
                    + $"{assignments.Count(worker => worker.BuildingId == building.BuildingId)}/{building.WorkerSlotCount}"));
        }

        private string WaveStatus()
        {
            var wave = game.CurrentWaveResult?.WaveId ?? (game.CurrentPhase == GamePhase.AWAITING_WAVE
                ? game.NextWaveForecast.WaveId : game.CurrentWaveSnapshot?.WaveId ?? 0);
            var label = wave > 0 ? wave.ToString() : "None remaining";
            var progress = game.IsDebugSession ? "Prior waves accounted for" : "Claimed";
            return $"Wave: {label} ({game.CurrentPhase})\n{progress}: {game.CompletedWaves}/{game.TotalWaves}\nCheckpoint: {game.DebugCheckpointStatus}";
        }

        private ResortGameplayCommandResult SetWave(string[] args)
        {
            if (!int.TryParse(args[1], out var wave))
                return ResortGameplayCommandResult.Rejected("Enter a whole wave number from 1 to 8.");
            return InSession(() => game.TryDebugSelectWave(wave));
        }

        private ResortGameplayCommandResult CompleteWave(string[] args)
        {
            if (args.Length == 1) return InSession(() => game.TryDebugCompleteWave());
            if (args.Length == 2 && string.Equals(args[1], "on_resume", StringComparison.OrdinalIgnoreCase))
                return InSession(() => game.TryDebugCompleteWave(onResume: true));
            return ResortGameplayCommandResult.Rejected("Usage: complete_wave [on_resume]");
        }

        private ResortGameplayCommandResult WaveReport(string[] args)
        {
            var copy = args.Length == 2 && string.Equals(args[1], "copy", StringComparison.OrdinalIgnoreCase);
            if (args.Length != 1 && !copy) return ResortGameplayCommandResult.Rejected("Usage: wave_report [copy]");
            return InSession(() => ShowWaveReport(copy));
        }

        private ResortGameplayCommandResult ShowWaveReport(bool copy)
        {
            var report = game.DebugLastWaveReport;
            if (report == null)
                return ResortGameplayCommandResult.Rejected("Finish a wave in this session first.");
            var result = report.Result;
            if (copy)
            {
                if (copyToClipboard == null)
                    return ResortGameplayCommandResult.Unavailable("Clipboard unavailable.");
                copyToClipboard(report.ToJson());
                return ResortGameplayCommandResult.Success($"Wave {result.WaveId} JSON copied.");
            }

            var header = FormattableString.Invariant(
                $"Wave {result.WaveId} | {result.ServedUnits} served | {result.Satisfaction:F1}% | {result.Stars}/5 stars");
            var rewards = $"Rewards: {result.Rewards.Coins} Coins, {result.Rewards.Energy} Energy, {result.Rewards.ResortValue} Resort Value";
            var waits = result.Waiting.OrderByDescending(wait => wait.TotalWait).Select(wait => FormattableString.Invariant(
                $"{wait.BuildingId}: {wait.ServedUnits} served · avg {wait.AverageWait:F1}s · max {wait.MaxWait:F1}s · capacity {wait.CapacityWait:F1}s · unstaffed {wait.UnstaffedWait:F1}s"));
            return ResortGameplayCommandResult.Success($"{header}\n{rewards}\n{string.Join("\n", waits)}");
        }

        private ResortGameplayCommandResult Speed(string[] args)
        {
            if (args.Length != 2 || !int.TryParse(args[1], out var speed) || speed < 1 || speed > 3)
                return ResortGameplayCommandResult.Rejected("Usage: game_speed <1-3>");
            return InSession(() => Report(game.TryDebugSetSimulationSpeed(speed), $"Wave simulation: {speed}x."));
        }

        private string GameStatus()
        {
            var owned = string.Join(", ", game.Buildings.Where(b => b.IsOwned).Select(b => $"{b.BuildingId} Lv{b.Level}"));
            var workers = string.Join(", ", game.CurrentWorkerAssignments.Select(w => $"#{w.WorkerId}: {w.BuildingId}"));
            var session = game.IsDebugSession ? "Temporary QA session" : $"Slot: {game.DebugActiveSlot?.ToString() ?? "Unavailable"}";
            return $"Coins: {game.Resources.Coins} | Energy: {game.Resources.Energy} | Reputation: {game.Resources.Reputation} | {session} | {game.DebugSimulationSpeed}x"
                + $"\n{WaveStatus()}\nBuildings: {owned}\nWorkers: {workers}";
        }

        private ResortGameplayCommandResult Help(string[] args)
        {
            const int perPage = 3;
            var pages = (commands.Count + perPage - 1) / perPage;
            var page = 1;
            if (args.Length > 2 || (args.Length == 2 && !int.TryParse(args[1], out page)) || page < 1 || page > pages)
                return ResortGameplayCommandResult.Rejected($"Usage: help <1-{pages}>");
            var entries = commands.Values.Skip((page - 1) * perPage).Take(perPage);
            return ResortGameplayCommandResult.Success($"Help {page}/{pages} (type help <page>)\n"
                + string.Join("\n", entries.Select(entry => entry.Syntax + " — " + entry.Description)));
        }

        private ResortGameplayCommandResult Preset(string[] args)
        {
            if (args.Length != 2) return ResortGameplayCommandResult.Rejected("Usage: load_preset <wave_or_name>");
            if (int.TryParse(args[1], out var wave)) return InSession(() => game.TryDebugSelectWave(wave));
            if (presets == null)
                return ResortGameplayCommandResult.Unavailable("No named preset adapter is configured. Use set_wave <1-8>.");
            return InSession(() =>
            {
                if (game.CurrentPhase != GamePhase.AWAITING_WAVE)
                    return ResortGameplayCommandResult.Rejected("Load named presets while awaiting a wave.");
                return presets.TryLoad(args[1], out var message)
                    ? ResortGameplayCommandResult.Success(message) : ResortGameplayCommandResult.Rejected(message);
            });
        }
    }
}
#endif
