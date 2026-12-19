using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class AutosaveCheckpointTests
    {
        [Test]
        public void PeriodicCheckpointDefersToActiveWaveAutosaveAndStillSavesPausedWave()
        {
            var root = Path.Combine(Path.GetTempPath(), "resort-autosave-" + Guid.NewGuid().ToString("N"));
            var owner = new GameObject("Autosave checkpoint test");
            try
            {
                using var scope = ResortSaveLocation.Redirect(root);
                var game = owner.AddComponent<ResortGameplayBootstrap>();
                var disk = SaveSlotStorage.CreatePersistence(root, 1);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var periodicSave = typeof(ResortGameplayBootstrap).GetMethod("RunPeriodicAutosave", flags);
                var waveSave = typeof(ResortGameplayBootstrap).GetMethod("SaveActiveWaveIfDue", flags);
                Assert.That(game.TryConfigureProgression(EconomyTestFixtures.Config(), disk), Is.True);
                Assert.That(game.TryStartWave().Succeeded, Is.True);
                game.AdvanceSimulation(20);

                periodicSave.Invoke(game, null);
                Assert.That(disk.Load().ActiveWave, Is.Null, "Only the in-wave scheduler should save an active wave.");
                waveSave.Invoke(game, null);
                Assert.That(disk.Load().ActiveWave.ClockTime, Is.EqualTo(20d));

                game.AdvanceSimulation(5);
                Assert.That(game.TryPauseWave().Succeeded, Is.True);
                periodicSave.Invoke(game, null);
                Assert.That(disk.Load().ActiveWave.ClockTime, Is.EqualTo(25d));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void ConfirmedChangesAndApplicationSuspensionCheckpointOnlyTheLoadedSaveV2Slot()
        {
            var root = Path.Combine(Path.GetTempPath(), "resort-suspend-v2-" + Guid.NewGuid().ToString("N"));
            var owner = new GameObject("Save V2 lifecycle test");
            try
            {
                using var scope = ResortSaveLocation.Redirect(root);
                var config = EconomyTestFixtures.Config(1000);
                config.InitialReputation = 7;
                var disk = SaveSlotStorage.CreatePersistence(root, 1);
                using (new ResortProgressionRuntime(config, SaveSlotStorage.CreatePersistence(root, 2))) { }
                var otherPath = SaveSlotStorage.GetSlotPath(root, 2);
                var otherBytes = File.ReadAllBytes(otherPath);
                var game = owner.AddComponent<ResortGameplayBootstrap>();
                Assert.That(game.TryConfigureProgression(config, disk), Is.True);

                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception).Succeeded, Is.True);
                Assert.That(disk.Load().Coins, Is.EqualTo(800));
                Assert.That(disk.Load().Buildings[(int)BuildingId.Reception].Level, Is.EqualTo(2));
                Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
                Assert.That(Array.Exists(disk.Load().Workers, worker => worker.BuildingId == BuildingId.BeachBar), Is.True);
                Assert.That(game.TryStartWave().Succeeded, Is.True);
                game.AdvanceSimulation(20d);
                Assert.That(game.TryReassignWorker(BuildingId.Restaurant, BuildingId.Reception).Succeeded, Is.True);
                Assert.That(disk.Load().ActiveWave, Is.Null);

                var suspend = typeof(ResortGameplayBootstrap).GetMethod("OnApplicationPause",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                suspend.Invoke(game, new object[] { true });
                game.AdvanceSimulation(5d);
                var saved = disk.Load();
                Assert.That(saved.Version, Is.EqualTo(ProgressionSaveData.CurrentVersion));
                Assert.That(saved.ActiveWave.ClockTime, Is.EqualTo(20d));
                Assert.That(saved.Reputation, Is.EqualTo(7));
                Assert.That(Array.Exists(saved.Workers, worker => worker.BuildingId == BuildingId.Reception), Is.True);
                Assert.That(File.ReadAllBytes(otherPath), Is.EqualTo(otherBytes));
                using var restored = new ResortProgressionRuntime(config, disk);
                Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                Assert.That(restored.Clock.CurrentTime, Is.EqualTo(20d));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void OrdinaryActiveWaveCheckpointRestoresWithoutInterruptingSimulation()
        {
            var disk = new TestProgressionPersistence();
            double savedTime;
            int savedUnits;
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(32);
                Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                Assert.That(game.HasUnsavedProgress, Is.True);
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
                Assert.That(game.HasUnsavedProgress, Is.False);
                savedTime = game.Clock.CurrentTime;
                savedUnits = disk.Data.ActiveWave.Units.Length;
                Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                game.Waves.Advance(5);
                Assert.That(game.Clock.CurrentTime, Is.GreaterThan(savedTime));
            }
            using (var restored = new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk))
            {
                Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                Assert.That(restored.Clock.CurrentTime, Is.EqualTo(savedTime));
                Assert.That(restored.Waves.CaptureActiveWave().Units.Length, Is.EqualTo(savedUnits));
            }
        }

        [Test]
        public void FailedActiveCheckpointCanRetryWithoutChangingBalancesOrPhase()
        {
            var disk = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(20);
                var before = game.Resources;
                disk.FailWrites = true;
                Assert.That(game.TrySaveProgress(), Is.False);
                Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                Assert.That(game.Resources.Coins, Is.EqualTo(before.Coins));
                Assert.That(game.Resources.Energy, Is.EqualTo(before.Energy));
                disk.FailWrites = false;
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
                Assert.That(disk.Data.ActiveWave, Is.Not.Null);
            }
        }

        [Test]
        public void WorkerMoveIsDirtyEvenWithoutAdvancingSimulationTime()
        {
            var disk = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(20);
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
                var time = game.Clock.CurrentTime;
                Assert.That(game.TryReassignWorker(BuildingId.Restaurant, BuildingId.BeachBar), Is.True);
                Assert.That(game.Clock.CurrentTime, Is.EqualTo(time));
                Assert.That(game.HasUnsavedProgress, Is.True);
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
                Assert.That(game.HasUnsavedProgress, Is.False);
            }
        }
        [Test]
        public void IncomingWaveDefersCheckpoint()
        {
            var disk = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk))
            {
                Assert.That(game.TryStartWave(), Is.True);
                Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_INCOMING));
                Assert.That(game.TrySaveProgress(), Is.False);
                Assert.That(disk.Data.ActiveWave, Is.Null);
            }
        }
    }
}
