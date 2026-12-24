using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class MultipleWorkerTests
    {
        private static ProgressionConfig Config()
        {
            var config = EconomyTestFixtures.Config(1000);
            config.InitialEnergy = 12;
            config.InitialReputation = 7;
            config.SecondWorkerUtilizationGain = .3d;
            config.ThirdWorkerUtilizationGain = .15d;
            config.WorkerRecruitmentCapRatio = .8d;
            return config;
        }

        [TestCase(1, 1)]
        [TestCase(2, 1)]
        [TestCase(3, 1)]
        [TestCase(4, 2)]
        [TestCase(5, 3)]
        public void RegularSlotsFollowTheCommittedBuildingLevel(int level, int slots)
        {
            var config = Config();
            var disk = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWorkerPreset(config, 7) };
            using var game = new ResortProgressionRuntime(config, disk);
            var original = game.Workers.Assignments.ToArray();
            Assert.That(game.TryDebugSetBuildingLevel(BuildingId.Reception, level, allowStaffingLevels: true), Is.True, game.LastCommandError);
            Assert.That(game.Buildings.States[(int)BuildingId.Reception].WorkerSlotCount, Is.EqualTo(slots));
            Assert.That(game.Workers.Assignments, Is.EqualTo(original));
            Assert.That(disk.Data.Buildings[(int)BuildingId.Reception].Level, Is.EqualTo(level));
        }

        [Test]
        public void SlotlessServicesAreExcludedAndConfiguredLimitsAreCopied()
        {
            var config = Config();
            Assert.That(Enum.GetNames(typeof(BuildingId)), Does.Not.Contain("Spa"));
            Assert.That(config.WorkerSlots((BuildingId)5, 5), Is.Zero);
            Assert.That(config.WorkerSlots(BuildingId.Pool, 0), Is.Zero);
            config.WorkerSlotsByLevel = new[] { 1, 1, 1, 2, 2 };
            var copy = config.Copy();
            config.WorkerSlotsByLevel[4] = 3;
            Assert.That(copy.WorkerSlots(BuildingId.Reception, 5), Is.EqualTo(2));
        }

        [Test]
        public void StaffedDestinationAcceptsTwoMovesAndRejectsFullOrInvalidAssignments()
        {
            var config = Config();
            var disk = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWorkerPreset(config, 7) };
            using var game = new ResortProgressionRuntime(config, disk);
            var original = game.Workers.Assignments.Select(worker => worker.WorkerId).ToArray();
            var wallet = game.Resources;
            var reception = BuildingId.Reception;
            var capacity = game.Buildings.States[(int)reception].Capacity;
            Assert.That(game.TryReassignWorker(BuildingId.Pool, reception), Is.True);
            Assert.That(game.Workers.GetAssignedWorkerCount(reception), Is.EqualTo(2));
            Assert.That(game.Workers.GetAssignedWorkerCount(BuildingId.Pool), Is.Zero);
            Assert.That(game.TryReassignWorker(BuildingId.Pool, reception), Is.False);
            Assert.That(game.TryReassignWorker(BuildingId.Bungalows, reception), Is.True);
            Assert.That(game.Workers.GetAssignedWorkerCount(reception), Is.EqualTo(3));
            Assert.That(game.TryReassignWorker(BuildingId.Restaurant, reception), Is.False);
            Assert.That(game.TryReassignWorker(reception, (BuildingId)5), Is.False);
            Assert.That(game.TryReassignWorker(reception, reception), Is.False);
            Assert.That(game.TryDebugSetBuildingLevel(reception, 4, allowStaffingLevels: true), Is.False);
            Assert.That(game.Workers.Assignments.Select(worker => worker.WorkerId), Is.EqualTo(original));
            Assert.That(game.Resources, Is.EqualTo(wallet));
            Assert.That(game.Buildings.States[(int)reception].Capacity, Is.EqualTo(capacity));
            EconomyTestFixtures.Complete(game);
            EconomyTestFixtures.ClaimAndContinue(game);
            using var restored = new ResortProgressionRuntime(config, disk);
            Assert.That(restored.Workers.GetAssignedWorkerCount(reception), Is.EqualTo(3));
            Assert.That(restored.Workers.Assignments.Select(worker => worker.WorkerId), Is.EqualTo(original));
        }

        [Test]
        public void ActiveMovesCheckpointBeforePublishingAndKeepOccupiedWorkAndSpeed()
        {
            var config = Config();
            var disk = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWorkerPreset(config, 7) };
            using var game = new ResortProgressionRuntime(config, disk);
            Assert.That(game.TryStartWave(), Is.True, game.LastCommandError);
            game.Waves.Advance(10d);
            var before = game.Waves.CaptureActiveWave();
            var reception = before.Units.First(unit => unit.Need == NeedType.Rooms && unit.State == NeedUnitState.IN_SERVICE);
            var pool = before.Units.First(unit => unit.Need == NeedType.Relax && unit.State == NeedUnitState.IN_SERVICE);
            var resources = game.Resources;

            disk.FailWrites = true;
            Assert.That(game.TryReassignWorker(BuildingId.Pool, BuildingId.Reception), Is.False);
            Assert.That(game.Workers.GetAssignedWorkerCount(BuildingId.Reception), Is.EqualTo(1));
            Assert.That(game.Workers.GetAssignedWorkerCount(BuildingId.Pool), Is.EqualTo(1));
            Assert.That(disk.Data.ActiveWave, Is.Null);
            disk.FailWrites = false;

            Assert.That(game.TryReassignWorker(BuildingId.Pool, BuildingId.Reception), Is.True, game.LastCommandError);
            Assert.That(game.TryReassignWorker(BuildingId.Bungalows, BuildingId.Reception), Is.True, game.LastCommandError);
            Assert.That(game.Resources, Is.EqualTo(resources));
            Assert.That(disk.Data.ActiveWave.Units.Single(unit => unit.Id == reception.Id).Progress, Is.EqualTo(reception.Progress));
            Assert.That(disk.Data.ActiveWave.Units.Single(unit => unit.Id == pool.Id).Progress, Is.EqualTo(pool.Progress));

            using var restored = new ResortProgressionRuntime(config, disk);
            Assert.That(restored.Workers.GetAssignedWorkerCount(BuildingId.Reception), Is.EqualTo(3));
            Assert.That(restored.Workers.GetAssignedWorkerCount(BuildingId.Pool), Is.Zero);
            foreach (var runtime in new[] { game, restored })
            {
                runtime.Waves.Advance(.5d);
                var after = runtime.Waves.CaptureActiveWave();
                Assert.That(after.Units.Single(unit => unit.Id == reception.Id).Progress - reception.Progress,
                    Is.EqualTo(.5d * 1.45d / 12d).Within(1e-8));
                Assert.That(after.Units.Single(unit => unit.Id == pool.Id).Progress - pool.Progress,
                    Is.EqualTo(.5d * .33d / 12d).Within(1e-8));
            }
        }

        [Test]
        public void AddingASecondWorkerSignalsRecoveryWithoutChangingSeats()
        {
            var tracker = new WaveNeedStatusTracker();
            WaveProgressSnapshot Observe(double time, int queue, int workers) => tracker.Update(1, false,
                new[] { new NeedQueueObservation(NeedType.Rooms, 0, 20, queue, 1, 1, workers) }, time);
            Observe(0d, 3, 1);
            Assert.That(Observe(5d, 6, 1).Needs.Single().Status, Is.EqualTo(NeedServiceStatus.BOTTLENECK));
            var recovering = Observe(5d, 6, 2).Needs.Single();
            Assert.That(recovering.Status, Is.EqualTo(NeedServiceStatus.RECOVERING));
            Assert.That(recovering.AssignedWorkers, Is.EqualTo(2));
            Assert.That(recovering.Capacity, Is.EqualTo(1));
        }

        [Test]
        public void DiminishingReturnsAreConfigurableAndValidated()
        {
            var config = Config();
            var rate = config.SimulationConfig;
            Assert.That(rate.UtilizationForWorkers(0), Is.EqualTo(.33d));
            Assert.That(rate.UtilizationForWorkers(1), Is.EqualTo(1d));
            Assert.That(rate.UtilizationForWorkers(2), Is.EqualTo(1.3d));
            Assert.That(rate.UtilizationForWorkers(3), Is.EqualTo(1.45d).Within(1e-12));
            config.ThirdWorkerUtilizationGain = .31d;
            Assert.Throws<ArgumentOutOfRangeException>(config.Validate);
            config.ThirdWorkerUtilizationGain = .10d;
            config.SecondWorkerUtilizationGain = .20d;
            Assert.That(config.SimulationConfig.UtilizationForWorkers(3), Is.EqualTo(1.3d).Within(1e-12));
        }

        [Test]
        public void RejectsDuplicateOverfilledAndOverCapSaves()
        {
            var config = Config();
            var save = ResortProgressionRuntime.CreateDebugWorkerPreset(config, 7);
            var invalid = save.Copy();
            invalid.Workers[1].WorkerId = invalid.Workers[0].WorkerId;
            Assert.Throws<InvalidDataException>(() => ResortProgressionRuntime.ValidateSave(invalid, config));

            invalid = save.Copy();
            invalid.Workers[1].BuildingId = BuildingId.Pool;
            Assert.Throws<InvalidDataException>(() => ResortProgressionRuntime.ValidateSave(invalid, config));

            invalid = save.Copy();
            var extras = new[] { BuildingId.Reception, BuildingId.Reception, BuildingId.Restaurant };
            invalid.Workers = invalid.Workers.Concat(extras.Select((building, index) =>
                new WorkerSaveData { BuildingId = building, WorkerId = 5 + index })).ToArray();
            // The seven Workers fit the eight slots, but floor(8 × .8) is six.
            Assert.Throws<InvalidDataException>(() => ResortProgressionRuntime.ValidateSave(invalid, config));
        }

        [Test]
        public void NumberedSlotsAndOfflineFirebaseValidationPreserveWorkersAndRewards()
        {
            var root = Path.Combine(Path.GetTempPath(), "scrum45-" + Guid.NewGuid().ToString("N"));
            try
            {
                var config = Config();
                var first = SaveSlotStorage.CreatePersistence(root, 1);
                var second = SaveSlotStorage.CreatePersistence(root, 2);
                first.Save(ResortProgressionRuntime.CreateDebugWorkerPreset(config, 7));
                using (var original = new ResortProgressionRuntime(config, first))
                    Assert.That(original.TryReassignWorker(BuildingId.Pool, BuildingId.Reception), Is.True);
                using (new ResortProgressionRuntime(config, second)) { }
                var saved = first.Load();
                var json = JsonUtility.ToJson(saved, true);
                var cloud = FirebaseTrackingService.ValidateCloudPayload(json,
                    FirebaseTrackingService.CloudPayloadChecksum(json), saved.ProfileId, config);
                Assert.That(cloud.Workers.Select(worker => (worker.WorkerId, worker.BuildingId)),
                    Is.EqualTo(saved.Workers.Select(worker => (worker.WorkerId, worker.BuildingId))));
                Assert.That(cloud.Reputation, Is.EqualTo(7));
                Assert.That(cloud.ClaimedRewardIds, Is.EqualTo(saved.ClaimedRewardIds).And.Count.EqualTo(6));
                Assert.That(second.Load().Workers, Has.Length.EqualTo(2));

                var legacy = second.Load();
                legacy.Version = ProgressionSaveData.LegacyVersion;
                File.WriteAllText(SaveSlotStorage.GetSlotPath(root, 2), JsonUtility.ToJson(legacy, true));
                using var migrated = new ResortProgressionRuntime(config, second);
                Assert.That(migrated.Workers.Assignments.Select(worker => (worker.WorkerId, worker.BuildingId)),
                    Is.EqualTo(legacy.Workers.Select(worker => (worker.WorkerId, worker.BuildingId))));
                Assert.That(second.Load().Version, Is.EqualTo(ProgressionSaveData.CurrentVersion));
                Assert.That(first.Load().Workers.Count(worker => worker.BuildingId == BuildingId.Reception), Is.EqualTo(2));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
