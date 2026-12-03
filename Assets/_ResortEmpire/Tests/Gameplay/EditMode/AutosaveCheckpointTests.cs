using System;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Progression;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class AutosaveCheckpointTests
    {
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
