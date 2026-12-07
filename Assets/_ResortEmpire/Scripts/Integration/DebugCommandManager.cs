#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;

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
            Register("set_buildings_level", "<1-3>", "Set all owned building levels.", a => SetLevel(a, false));
            Register("set_building_level", "<building_id> <1-3>", "Set one owned building level.", a => SetLevel(a, true));
            Register("unlock_all", "", "Construct currently eligible buildings.", a => InSession(() =>
                Report(game.TryDebugUnlockAvailableBuildings(), "Eligible buildings constructed.")), 0);
            Register("wave_status", "", "Show wave and checkpoint state.", _ =>
                InSession(() => ResortGameplayCommandResult.Success(WaveStatus())), 0);
            Register("next_wave", "", "Start the next QA wave after claiming any prior reward.", _ => InSession(() =>
                Report(game.TryDebugStartNextWave(), "Next QA wave started.")), 0);
            Register("set_wave", "<1-8>", "Open a temporary QA preset before the selected wave.", SetWave, 1);
            Register("complete_wave", "[on_resume]", "Simulate the current wave to its result.", CompleteWave);
            Register("wave_report", "[copy]", "Show the last QA wave result or copy it as JSON.", WaveReport);
            Register("export_metrics", "", "Export completed-wave and service metrics as CSV.",
                _ => GameplayMetricsExport.Export(ResortSaveLocation.Root), 0);
            Register("set_workers_max", "", "Check the current staffing limit.", _ => InSession(() =>
                ResortGameplayCommandResult.Success(
                    $"All {game.CurrentWorkerAssignments.Count} available workers are assigned. One owned building remains vacant.")), 0);
            Register("reset_workers", "", "Restore default worker assignments.", _ => InSession(() =>
                Report(game.TryDebugResetWorkers(), "Default worker assignments restored.")), 0);
            Register("game_speed", "<1-3>", "Set the wave simulation speed.", Speed);
            Register("fps", "", "Toggle the live FPS and Android memory readout.", _ =>
                togglePerformanceMetrics?.Invoke() ?? ResortGameplayCommandResult.Unavailable("Performance readout unavailable."), 0);
            Register("game_status", "", "Show the resort and active save slot.", _ =>
                InSession(() => ResortGameplayCommandResult.Success(GameStatus())), 0);
            Register("load_preset", "<name>", "Load a configured testing preset.", Preset);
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

        private static ResortGameplayCommandResult Report(ResortGameplayCommandResult result, string success) =>
            result.Succeeded ? ResortGameplayCommandResult.Success(success) : result;

        private ResortGameplayCommandResult SetLevel(string[] args, bool single)
        {
            if (args.Length != (single ? 3 : 2) || !int.TryParse(args[args.Length - 1], out var level)
                || level < 1 || level > 3)
                return ResortGameplayCommandResult.Rejected(single
                    ? "Usage: set_building_level <building_id> <1-3>" : "Usage: set_buildings_level <1-3>");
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
            if (!game.IsDebugSession)
                return ResortGameplayCommandResult.Rejected("Select a wave to start an isolated QA session.");
            var report = game.DebugLastWaveReport;
            if (report == null)
                return ResortGameplayCommandResult.Rejected("Finish a wave in this QA session first.");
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
            return $"Coins: {game.Resources.Coins} | Energy: {game.Resources.Energy} | {session} | {game.DebugSimulationSpeed}x"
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
            if (args.Length != 2) return ResortGameplayCommandResult.Rejected("Usage: load_preset <name>");
            if (presets == null)
                return ResortGameplayCommandResult.Unavailable("No named preset adapter is configured. Use set_wave <1-8>.");
            return InSession(() =>
            {
                if (!game.IsDebugSession || game.CurrentPhase != GamePhase.AWAITING_WAVE)
                    return ResortGameplayCommandResult.Rejected("Load named presets between waves in an isolated QA session.");
                return presets.TryLoad(args[1], out var message)
                    ? ResortGameplayCommandResult.Success(message) : ResortGameplayCommandResult.Rejected(message);
            });
        }
    }
}
#endif
