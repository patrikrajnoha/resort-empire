using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class MobileDeveloperModeTests
    {
        private GameObject owner;
        private ResortGameplayBootstrap game;
        private DebugCommandManager commands;
        private ProgressionConfig config;
        private float originalTimeScale;

        [SetUp]
        public void SetUp()
        {
            originalTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            owner = new GameObject("Mobile Developer Mode test");
            game = owner.AddComponent<ResortGameplayBootstrap>();
            commands = new DebugCommandManager(game);
            config = EconomyTestFixtures.Config();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(owner);
            Time.timeScale = originalTimeScale;
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        public void PresetSetsUpWaveWithItsNormalEligibilityAndNoSkippedRewards(int wave)
        {
            Configure();
            Run($"set_wave {wave}");
            var profile = game.ProfileId;
            Assert.That(game.NextWaveForecast.WaveId, Is.EqualTo(wave));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            Assert.That(game.CompletedWaves, Is.EqualTo(wave - 1));
            Assert.That(game.Resources, Is.EqualTo(new ResourceSnapshot(0, 0, 0)));
            Assert.That(game.Buildings[(int)BuildingId.Pool].IsEligible, Is.EqualTo(wave >= 4));
            Assert.That(game.Buildings[(int)BuildingId.Bungalows].IsEligible, Is.EqualTo(wave >= 7));
            Assert.That(game.NextWaveForecast.Demand.Select(need => need.BuildingId),
                Is.EqualTo(new[] { BuildingId.Reception, BuildingId.Restaurant, BuildingId.BeachBar }));
            Assert.That(game.CurrentWorkerAssignments.Count, Is.EqualTo(2));
            if (wave >= 4)
            {
                Run("add_coins 1100");
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.False);
                Assert.That(game.NextWaveForecast.Demand.Any(need => need.BuildingId == BuildingId.Pool), Is.True);
                Assert.That(game.CurrentWorkerAssignments.Count, Is.EqualTo(3));
                Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.EqualTo(wave >= 7));
                Assert.That(game.CurrentWorkerAssignments.Count, Is.EqualTo(wave >= 7 ? 4 : 3));
            }
            var before = game.Resources;
            Run($"set_wave {wave}");
            Assert.That(game.ProfileId, Is.EqualTo(profile));
            Assert.That(game.Resources, Is.EqualTo(before));

            Run("next_wave");
            Assert.That(commands.ExecuteResult($"set_wave {wave}").Succeeded, Is.False);
            Run("complete_wave");
            Assert.That(game.CurrentWaveResult.WaveId, Is.EqualTo(wave));
            var reward = game.CurrentWaveResult;
            Assert.That(game.TryClaimWaveReward(profile + ":wave:" + (wave - 1)).Succeeded, Is.False);
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.True);
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.False);
            Assert.That(game.Resources.Coins, Is.EqualTo(before.Coins + reward.Rewards.Coins));
        }

        [Test]
        public void InvalidCommandsAndQaCheckpointsLeaveAllRealSlotsUnchanged()
        {
            var root = Path.Combine(Path.GetTempPath(), "resort-qa-slots-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var scope = ResortSaveLocation.Redirect(root);
                SaveSlotStorage.SetActiveSlot(root, 2);
                foreach (var slot in new[] { 1, 3 })
                {
                    using var seed = new ResortProgressionRuntime(config, SaveSlotStorage.CreatePersistence(root, slot));
                }
                Assert.That(game.TryConfigureProgression(config, SaveSlotStorage.CreateActivePersistence(root)), Is.True);
                var profiles = new[] { 1, 2, 3 }.Select(slot => SaveSlotStorage.GetSlotPath(root, slot)).ToArray();
                var before = profiles.Select(File.ReadAllBytes).ToArray();
                var profile = game.ProfileId;
                foreach (var invalid in new[] { "set_wave 0", "set_wave 9", "set_wave two", "set_wave",
                    "add_coins 7", "set_building_level Reception 3", "unlock_all", "reset_workers", "next_wave", "game_speed 3" })
                    Assert.That(commands.ExecuteResult(invalid).Succeeded, Is.False, invalid);
                Assert.That(game.TryDebugAddResources(9, 0).Succeeded, Is.False);
                Assert.That(game.ProfileId, Is.EqualTo(profile));

                Run("set_wave 7");
                Assert.That(game.IsDebugSession, Is.True);
                Assert.That(game.IsUsingLocalSaveSlot(root, 2), Is.False);
                Run("add_coins 1000");
                Run("set_building_level Reception 3");
                Run("unlock_all");
                Run("next_wave");
                game.AdvanceSimulation(20d);
                Invoke("SaveActiveWaveIfDue");
                Invoke("OnApplicationPause", true);
                Invoke("OnApplicationPause", false);
                Run("complete_wave");
                Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId).Succeeded, Is.True);
                Assert.That(game.TrySaveProgress().Succeeded, Is.True);
                Invoke("RunPeriodicAutosave");
                Invoke("OnApplicationQuit");
                Assert.That(SaveSlotStorage.GetActiveSlot(root), Is.EqualTo(2));
                for (var i = 0; i < profiles.Length; i++)
                    Assert.That(File.ReadAllBytes(profiles[i]), Is.EqualTo(before[i]));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void LevelsAndResourcesValidateAndPublishTheirCanonicalState()
        {
            Configure();
            Run("set_wave 2");
            var workers = game.CurrentWorkerAssignments.ToArray();
            var buildingUpdates = 0;
            var resourceUpdates = 0;
            game.BuildingsChanged += _ => buildingUpdates++;
            game.ResourcesChanged += _ => resourceUpdates++;

            foreach (var level in new[] { 1, 2, 3, 3 })
            {
                Run($"set_building_level Reception {level}");
                Assert.That(game.Buildings[0].Level, Is.EqualTo(level));
                Assert.That(game.Buildings[0].Capacity, Is.EqualTo(config.Capacities[level - 1]));
                Assert.That(game.Resources.Coins, Is.Zero);
                Assert.That(game.CurrentWorkerAssignments, Is.EqualTo(workers));
            }
            Assert.That(buildingUpdates, Is.GreaterThanOrEqualTo(2));
            foreach (var invalid in new[] { "set_building_level Reception 0", "set_building_level Reception 4",
                "set_building_level Pool 2", "add_coins -1", "add_coins nope", "add_energy 0" })
                Assert.That(commands.ExecuteResult(invalid).Succeeded, Is.False, invalid);
            Run("add_coins 10");
            Run("add_coins 10");
            Run("add_energy 7");
            Run("add_energy 7");
            Assert.That(game.Resources, Is.EqualTo(new ResourceSnapshot(20, 14, 0)));
            Assert.That(commands.ExecuteResult("add_coins 2147483647").Succeeded, Is.False);
            Assert.That(resourceUpdates, Is.EqualTo(4));
        }

        [Test]
        public void DebugCoinCreditsLeaveRoomForAFullRewardClaim()
        {
            Configure();
            Run("set_wave 8");
            var maximumUnits = config.BaseDemand.Max() * config.PurchaseCosts.Length + config.RushUnits;
            var reserve = (int)Math.Floor(maximumUnits * config.CoinsPerUnit * config.CoinMultipliers.Max());
            var allowed = int.MaxValue - reserve;
            var excessive = commands.ExecuteResult($"add_coins {int.MaxValue}");
            Assert.That(excessive.Succeeded, Is.False);
            Assert.That(excessive.Message, Does.Contain(allowed.ToString()));
            Assert.That(game.Resources.Coins, Is.Zero);
            Run($"add_coins {allowed}");

            Run("next_wave");
            Run("complete_wave");
            var reward = game.CurrentWaveResult;
            Assert.That(commands.ExecuteResult("add_coins 1").Succeeded, Is.False, "Unclaimed rewards still need headroom.");
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.True);
            Assert.That(game.Resources.Coins, Is.EqualTo(allowed + reward.Rewards.Coins));
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.False);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            Run($"add_coins {int.MaxValue - game.Resources.Coins}");
            Assert.That(game.Resources.Coins, Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void ReloadingNormalProgressionInTheSameSceneResetsQaSpeed()
        {
            var normal = new TestProgressionPersistence();
            Assert.That(game.TryConfigureProgression(config, normal), Is.True);
            var originalProfile = game.ProfileId;
            Run("set_wave 7");
            Run("game_speed 3");
            Assert.That(game.DebugSimulationSpeed, Is.EqualTo(3));
            Time.timeScale = 0f;
            Assert.That(game.TryReloadProgression(normal), Is.True);
            Assert.That(game.ProfileId, Is.EqualTo(originalProfile));
            Assert.That(game.IsDebugSession, Is.False);
            Assert.That(game.DebugSimulationSpeed, Is.EqualTo(1));
            Assert.That(Time.timeScale, Is.Zero);

            Time.timeScale = 1f;
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 1f);
            Assert.That(game.SimulationTime, Is.EqualTo(1d));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
        }

        [Test]
        public void AcceleratedFramesMatchNormalWaveAndFreezeWhilePaused()
        {
            Configure();
            var normal = SimulateAt(1);
            Run("set_wave 1");
            var doubleSpeed = SimulateAt(2);
            Run("set_wave 1");
            var tripleSpeed = SimulateAt(3);
            foreach (var accelerated in new[] { doubleSpeed, tripleSpeed })
            {
                Assert.That(accelerated.ServedUnits, Is.EqualTo(normal.ServedUnits));
                Assert.That(accelerated.Satisfaction, Is.EqualTo(normal.Satisfaction).Within(1e-8));
                Assert.That(accelerated.Rewards, Is.EqualTo(normal.Rewards));
            }
        }

        private WaveResult SimulateAt(int speed)
        {
            Run("set_wave 2");
            Run("add_energy 10");
            Assert.That(commands.ExecuteResult("game_speed 5").Succeeded, Is.False);
            Run($"game_speed {speed}");
            Run("next_wave");

            Time.timeScale = 0f;
            Invoke("AdvanceFrame", 0f);
            Assert.That(commands.ExecuteResult("complete_wave").Succeeded, Is.False);
            Assert.That(game.SimulationTime, Is.Zero);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
            Time.timeScale = 1f;
            Invoke("AdvanceFrame", 2f);
            Assert.That(game.SimulationTime, Is.EqualTo(2d * speed));
            while (game.SimulationTime < 12d) Invoke("AdvanceFrame", 2f);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(game.TryUseEnergyBoost(BuildingId.Reception).Succeeded, Is.True);
            var boost = game.EnergyBoostRemaining(BuildingId.Reception);
            var beforePause = game.SimulationTime;
            Assert.That(game.TryPauseWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 4f);
            Assert.That(game.SimulationTime, Is.EqualTo(beforePause));
            Assert.That(game.EnergyBoostRemaining(BuildingId.Reception), Is.EqualTo(boost));
            Assert.That(commands.ExecuteResult("complete_wave").Succeeded, Is.False);
            Assert.That(game.TryResumeWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 0.25f);
            Assert.That(game.EnergyBoostRemaining(BuildingId.Reception), Is.EqualTo(boost - 0.25 * speed).Within(1e-6));
            Run("game_speed 1");
            var normalStart = game.SimulationTime;
            Invoke("AdvanceFrame", 1f);
            Assert.That(game.SimulationTime, Is.EqualTo(normalStart + 1));
            Run($"game_speed {speed}");
            for (var frame = 0; frame < 400 && !game.CurrentWaveSnapshot.ArrivalsClosed; frame++)
                Invoke("AdvanceFrame", 0.25f);
            Assert.That(game.CurrentWaveSnapshot.ArrivalsClosed, Is.True);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE), "The unstaffed queue still needs to drain.");
            for (var frame = 0; frame < 4000 && game.CurrentPhase == GamePhase.WAVE_ACTIVE; frame++)
                Invoke("AdvanceFrame", 0.25f);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            var result = game.CurrentWaveResult;
            Assert.That(game.TryClaimWaveReward(result.RewardId).Succeeded, Is.True);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            return result;
        }

        private void Configure() =>
            Assert.That(game.TryConfigureProgression(config, new TestProgressionPersistence()), Is.True);

        private void Run(string command)
        {
            var result = commands.ExecuteResult(command);
            Assert.That(result.Succeeded, Is.True, $"{command}: {result.Message}");
        }

        private void Invoke(string method, params object[] arguments) =>
            typeof(ResortGameplayBootstrap).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(game, arguments);
    }

    public sealed class MobileDeveloperModeBuildTests
    {
        [Test]
        public void EditorExposesDeveloperControls()
        {
            Assert.That(DebugModePanel.IsAvailable, Is.True);
            Assert.That(typeof(DebugModePanel).GetMethod(nameof(DebugModePanel.OpenFromSettings)), Is.Not.Null);
            Assert.That(typeof(ResortGameplayBootstrap).GetMethod(nameof(ResortGameplayBootstrap.TryDebugAddResources)), Is.Not.Null);
        }

        [Test]
        public void AndroidReleaseScriptsExcludePrivilegedCommandsAndPanelEntryPoints()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                Assert.Ignore("Run with Android selected in Build Profiles or pass -buildTarget Android in batch mode.");

            var output = Path.Combine(Path.GetTempPath(), "resort-qa-release-scripts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);
            try
            {
                var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings
                {
                    group = BuildTargetGroup.Android,
                    target = BuildTarget.Android,
                    options = ScriptCompilationOptions.None
                }, output);
                Assert.That(result.assemblies, Is.Not.Empty);
                using var integration = ReadPlayerAssembly(output, typeof(DebugModePanel));
                using var progression = ReadPlayerAssembly(output, typeof(ResortProgressionRuntime));
                using var ui = ModuleDefinition.ReadModule(Path.Combine(output, "Assembly-CSharp.dll"));
                var panel = integration.GetType(typeof(DebugModePanel).FullName);
                var bootstrap = integration.GetType(typeof(ResortGameplayBootstrap).FullName);
                var runtime = progression.GetType(typeof(ResortProgressionRuntime).FullName);
                var pauseMenu = ui.GetType("ResortEmpire.Gameplay.UI.PauseMenuController");
                Assert.That(integration.GetType(typeof(DebugCommandManager).FullName), Is.Null);
                Assert.That(panel.Fields.Single(field => field.Name == nameof(DebugModePanel.IsAvailable)).Constant, Is.False);
                Assert.That(panel.Methods.Any(method => method.Name == nameof(DebugModePanel.OpenFromSettings)
                    || method.Name == "RegisterInstaller" || method.Name == nameof(DebugModePanel.SelectWave)), Is.False);
                var enable = panel.Methods.Single(method => method.Name == "OnEnable");
                Assert.That(enable.Body.Instructions.Any(instruction => instruction.Operand is MethodReference method
                    && method.DeclaringType.FullName == "UnityEngine.GameObject" && method.Name == "SetActive"), Is.True);
                Assert.That(bootstrap.Methods.Any(method => method.Name.StartsWith("TryDebug", StringComparison.Ordinal)), Is.False);
                Assert.That(runtime.Methods.Any(method => method.Name.StartsWith("TryDebug", StringComparison.Ordinal)
                    || method.Name == nameof(ResortProgressionRuntime.CreateDebugWavePreset)), Is.False);
                Assert.That(pauseMenu.Methods.Single(method => method.Name == "OpenDeveloperMode").Body.Instructions
                    .Any(instruction => instruction.OpCode.FlowControl == Mono.Cecil.Cil.FlowControl.Call), Is.False);
            }
            finally { Directory.Delete(output, true); }
        }

        private static ModuleDefinition ReadPlayerAssembly(string output, Type editorType) =>
            ModuleDefinition.ReadModule(Path.Combine(output, editorType.Assembly.GetName().Name + ".dll"));
    }
}
