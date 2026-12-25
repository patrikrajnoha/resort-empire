using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class SaveConflictRecoveryTests
    {
        private const string Owner = "simulated-player";

        [TestCase("new", CloudUploadDecision.Write)]
        [TestCase("unpublished_delete", CloudUploadDecision.ForgetUnpublished)]
        [TestCase("local_ahead", CloudUploadDecision.Write)]
        [TestCase("identical_parent", CloudUploadDecision.Reconcile)]
        [TestCase("identical_direct_child", CloudUploadDecision.Reconcile)]
        [TestCase("identical_unknown_lineage", CloudUploadDecision.Divergent)]
        [TestCase("divergent_child", CloudUploadDecision.Divergent)]
        [TestCase("retry", CloudUploadDecision.Reconcile)]
        [TestCase("retry_mismatch", CloudUploadDecision.Divergent)]
        [TestCase("cloud_missing", CloudUploadDecision.Missing)]
        [TestCase("tombstone", CloudUploadDecision.Deleted)]
        [TestCase("confirmed_tombstone", CloudUploadDecision.Write)]
        [TestCase("stale_tombstone", CloudUploadDecision.Deleted)]
        [TestCase("replaced_tombstone", CloudUploadDecision.Divergent)]
        public void RevisionDecisionsPreserveTheExpectedParent(string scenario, object expected)
        {
            var parent = Id();
            var proposed = Id();
            var acknowledged = parent;
            var equivalent = false;
            var confirm = false;
            var remote = new CloudCheckpoint { Revision = parent, Parent = "" };
            switch (scenario)
            {
                case "new":
                case "unpublished_delete":
                    acknowledged = parent = null;
                    remote = null;
                    break;
                case "identical_parent": equivalent = true; break;
                case "identical_direct_child":
                case "divergent_child":
                    remote.Revision = Id();
                    remote.Parent = parent;
                    equivalent = scenario != "divergent_child";
                    break;
                case "identical_unknown_lineage":
                    remote.Revision = Id();
                    equivalent = true;
                    break;
                case "retry":
                case "retry_mismatch":
                    remote.Revision = proposed;
                    equivalent = scenario == "retry";
                    break;
                case "cloud_missing": remote = null; break;
                case "tombstone":
                case "confirmed_tombstone":
                case "stale_tombstone":
                    remote.Deleted = true;
                    confirm = scenario != "tombstone";
                    if (scenario == "stale_tombstone") remote.Revision = Id();
                    break;
                case "replaced_tombstone":
                    confirm = true;
                    break;
            }

            Assert.That(CloudSaveProtocol.DecideUpload(remote, acknowledged, parent, proposed, scenario == "unpublished_delete", equivalent, confirm),
                Is.EqualTo(expected));
        }

        [Test]
        public void TwoSimulatedClientsUsingOneParentCannotOverwriteEachOther()
        {
            var shared = Id();
            var revisionA = Id();
            var revisionB = Id();
            var slot = new CloudCheckpoint { Revision = shared, Parent = "" };
            Assert.That(CloudSaveProtocol.DecideUpload(slot, shared, shared, revisionA, false, false, false),
                Is.EqualTo(CloudUploadDecision.Write));
            slot.Revision = revisionA;
            slot.Parent = shared;
            Assert.That(CloudSaveProtocol.DecideUpload(slot, shared, shared, revisionB, false, false, false),
                Is.EqualTo(CloudUploadDecision.Divergent));
            Assert.That(CloudSaveProtocol.DecideUpload(slot, shared, shared, revisionA, false, true, false),
                Is.EqualTo(CloudUploadDecision.Reconcile));
            Assert.That(slot.Revision, Is.EqualTo(revisionA));
        }

        [Test]
        public void EnvelopeRejectsUnauthorizedAndIncompleteCheckpoints()
        {
            var config = EconomyTestFixtures.Config();
            var data = ResortProgressionRuntime.CreateDebugWavePreset(config, 1);
            var remote = Head(data);
            Assert.DoesNotThrow(() => remote.ValidateEnvelope(Owner, 1));
            Assert.Throws<UnauthorizedAccessException>(() => remote.ValidateEnvelope("other-player", 1));
            Assert.Throws<UnauthorizedAccessException>(() => remote.ValidateEnvelope(Owner, 2));
            remote.Parent = "missing-parent";
            Assert.Throws<InvalidDataException>(() => remote.ValidateEnvelope(Owner, 1));
            remote.Parent = "";
            remote.Profile = Id();
            Assert.Throws<InvalidDataException>(() => remote.ValidateEnvelope(Owner, 1));
            remote.Profile = data.ProfileId;
            remote.Payload = "{}";
            Assert.Throws<InvalidDataException>(() => remote.ValidateEnvelope(Owner, 1));
            remote.Hash = FirebaseTrackingService.CloudPayloadChecksum(remote.Payload);
            Assert.Throws<InvalidDataException>(() => remote.ValidateEnvelope(Owner, 1));

            data.Version = 900;
            remote = Head(data);
            Assert.Throws<InvalidDataException>(() => remote.ValidateEnvelope(Owner, 1));
        }

        [Test]
        public void IdenticalV1AndV2CheckpointsCanReconcileByCanonicalState()
        {
            var config = EconomyTestFixtures.Config();
            var legacy = ResortProgressionRuntime.CreateDebugWavePreset(config, 1);
            legacy.Version = ProgressionSaveData.LegacyVersion;
            var cloud = Head(legacy);
            cloud.ValidateEnvelope(Owner, 1);
            var canonical = FirebaseTrackingService.ValidateCloudPayload(cloud.Payload, cloud.Hash, cloud.Profile, config);
            Assert.That(canonical.Version, Is.EqualTo(ProgressionSaveData.CurrentVersion));
            var local = JsonUtility.ToJson(canonical, true);
            Assert.That(cloud.Payload, Is.Not.EqualTo(local));
            Assert.That(CloudSaveProtocol.Equivalent(cloud, local, cloud.Profile, config), Is.True);
            canonical.Coins++;
            Assert.That(CloudSaveProtocol.Equivalent(cloud, JsonUtility.ToJson(canonical, true), cloud.Profile, config), Is.False);
        }

        [Test]
        public void ADeclaredTombstoneRequiresExpectedProfileAndExplicitPublication()
        {
            var profile = Id();
            var parent = Id();
            var cloud = new CloudCheckpoint { Owner = Owner, Slot = "slot-1", Profile = profile, Device = Id(),
                Revision = Id(), Parent = parent, Deleted = true, Hash = "deleted" };
            Assert.DoesNotThrow(() => cloud.ValidateEnvelope(Owner, 1));
            Assert.That(FirebaseTrackingService.CanPublishAfterTombstone(cloud, profile, parent), Is.True);
            Assert.That(FirebaseTrackingService.CanPublishAfterTombstone(cloud, Id(), parent), Is.False);
            cloud.Profile = "";
            Assert.That(FirebaseTrackingService.CanPublishAfterTombstone(cloud, profile, parent), Is.True);
            Assert.That(FirebaseTrackingService.CanPublishAfterTombstone(cloud, profile, Id()), Is.False);
            cloud.Payload = "{}";
            Assert.Throws<InvalidDataException>(() => cloud.ValidateEnvelope(Owner, 1));
        }

        [Test]
        public void ConfirmationRejectsRemoteOrLocalChangesAndLeavesBothNumberedSlotsIntact()
        {
            var root = Path.Combine(Path.GetTempPath(), "scrum78-" + Id());
            try
            {
                var config = EconomyTestFixtures.Config();
                var expected = Head(ResortProgressionRuntime.CreateDebugWavePreset(config, 1));
                var slot1 = SaveSlotStorage.GetSlotPath(root, 1);
                var slot2 = SaveSlotStorage.GetSlotPath(root, 2);
                AtomicCheckpointFile.WriteText(slot1, expected.Payload);
                AtomicCheckpointFile.WriteText(slot2, expected.Payload);
                var remote = JsonUtility.FromJson<CloudCheckpoint>(JsonUtility.ToJson(expected));
                remote.Parent = Id();
                Assert.Throws<InvalidOperationException>(() => CloudSaveProtocol.RequireUnchanged(expected, remote, slot1, expected.Payload));
                remote.Parent = expected.Parent;
                AtomicCheckpointFile.WriteText(slot1, expected.Payload + "\n");
                Assert.Throws<InvalidOperationException>(() => CloudSaveProtocol.RequireUnchanged(expected, remote, slot1, expected.Payload));
                Assert.That(File.ReadAllText(slot1), Is.EqualTo(expected.Payload + "\n"));
                Assert.That(File.ReadAllText(slot2), Is.EqualTo(expected.Payload));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void RetainedCloudAndLocalCopiesSurviveRestartWhileTheSlotCanProgressOffline()
        {
            var root = Path.Combine(Path.GetTempPath(), "scrum78-retained-" + Id());
            GameObject owner = null;
            try
            {
                var configuration = EconomyTestFixtures.Config(500);
                var disk = SaveSlotStorage.CreatePersistence(root, 1);
                using (new ResortProgressionRuntime(configuration, disk)) { }
                var existing = disk.Load();
                var local = JsonUtility.ToJson(existing, true);
                existing.Coins += 50;
                var cloud = Head(existing);
                var outbox = Path.Combine(root, "firebase-tracking-outbox-v1.json");
                owner = new GameObject("Simulated conflict tracker");
                var tracker = owner.AddComponent<FirebaseTrackingService>();
                const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(FirebaseTrackingService);
                var stateType = type.GetNestedType("State", BindingFlags.NonPublic);
                var itemType = type.GetNestedType("CloudItem", BindingFlags.NonPublic);
                var state = Activator.CreateInstance(stateType, true);
                var item = Activator.CreateInstance(itemType, true);
                itemType.GetField("Slot").SetValue(item, 1);
                itemType.GetField("Revision").SetValue(item, Id());
                itemType.GetField("Payload").SetValue(item, local);
                ((System.Collections.IList)stateType.GetField("CloudPending").GetValue(state)).Add(item);
                type.GetField("state", privateInstance).SetValue(tracker, state);
                type.GetField("path", privateInstance).SetValue(tracker, outbox);

                type.GetMethod("RecordUploadConflict", privateInstance).Invoke(tracker, new object[] { item, cloud, "Divergent." });
                var reloaded = JsonUtility.FromJson(AtomicCheckpointFile.ReadText(outbox), stateType);
                type.GetField("state", privateInstance).SetValue(tracker, reloaded);
                var retained = ((System.Collections.IList)stateType.GetField("CloudPending").GetValue(reloaded))[0];
                Assert.That(tracker.TryGetCloudConflict(1, out _, out var revision), Is.True);
                Assert.That(revision, Is.EqualTo(cloud.Revision));
                Assert.That(itemType.GetField("Payload").GetValue(retained), Is.EqualTo(local));
                var retainedCloud = (CloudCheckpoint)itemType.GetField("RetainedRemote").GetValue(retained);
                Assert.That(retainedCloud.IsSameHead(cloud), Is.True);
                using var offline = new ResortProgressionRuntime(configuration, disk);
                Assert.That(offline.Resources.Coins, Is.EqualTo(500));
                Assert.That(offline.TryUpgradeBuilding(BuildingId.Reception), Is.True);
                Assert.That(disk.Load().Buildings[0].Level, Is.EqualTo(2));
                Assert.That(SaveSlotStorage.CreatePersistence(root, 2).Load(), Is.Null);
            }
            finally
            {
                if (owner != null) UnityEngine.Object.DestroyImmediate(owner);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void CanonicalRecoveryPreservesWorkersActiveProgressAndClaimedVip()
        {
            var config = EconomyTestFixtures.Config(1000);
            config.SuccessfulVipReputationReward = 7;
            var disk = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWorkerPreset(config, 7) };
            var visit = Guid.NewGuid();
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                Assert.That(game.TryClaimVipReward(game.ProfileId, visit, true), Is.True);
                Assert.That(game.TryReassignWorker(BuildingId.Pool, BuildingId.Reception), Is.True);
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(10d);
                Assert.That(game.TrySaveProgress(), Is.True);
            }
            var cloud = Head(disk.Data);
            cloud.ValidateEnvelope(Owner, 1);
            var restored = FirebaseTrackingService.ValidateCloudPayload(cloud.Payload, cloud.Hash, cloud.Profile, config);
            Assert.That(restored.Coins, Is.EqualTo(disk.Data.Coins));
            Assert.That(restored.Workers.Select(worker => (worker.WorkerId, worker.BuildingId)),
                Is.EqualTo(disk.Data.Workers.Select(worker => (worker.WorkerId, worker.BuildingId))));
            Assert.That(restored.ClaimedRewardIds, Is.EqualTo(disk.Data.ClaimedRewardIds));
            Assert.That(restored.ActiveWave.ClockTime, Is.EqualTo(disk.Data.ActiveWave.ClockTime).Within(1e-12));
            foreach (var unit in restored.ActiveWave.Units)
            {
                var original = disk.Data.ActiveWave.Units.Single(x => x.Id == unit.Id);
                Assert.That(unit.State, Is.EqualTo(original.State));
                Assert.That(unit.Progress, Is.EqualTo(original.Progress).Within(1e-12));
            }
            Assert.That(restored.Workers.Count(worker => worker.BuildingId == BuildingId.Reception), Is.EqualTo(2));
            Assert.That(restored.Reputation, Is.EqualTo(7));
            Assert.That(restored.ActiveWave.Units, Is.Not.Empty);
            using var running = new ResortProgressionRuntime(config, new TestProgressionPersistence { Data = restored });
            running.Waves.Advance(10000d);
            Assert.That(running.State.CurrentState, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            EconomyTestFixtures.ClaimAndContinue(running);
            var reputation = running.Resources.Reputation;
            Assert.That(running.TryClaimVipReward(running.ProfileId, visit, true), Is.False);
            Assert.That(running.LastCommandError, Does.Contain("already been claimed"));
            Assert.That(running.Resources.Reputation, Is.EqualTo(reputation));

            restored.Coins = -1;
            var invalid = Head(restored);
            Assert.Throws<InvalidDataException>(() =>
                FirebaseTrackingService.ValidateCloudPayload(invalid.Payload, invalid.Hash, invalid.Profile, config));
        }

        [TestCase("identical", "Identical", "No; reconciliation only")]
        [TestCase("local_ahead", "Local ahead", "No; matched parent")]
        [TestCase("cloud_ahead", "Cloud ahead", "Automatic recovery; confirmation needed")]
        [TestCase("divergent", "Divergent", "Both for this slot")]
        [TestCase("invalid", "Invalid checkpoint", "Both")]
        [TestCase("interrupted", "Interrupted acknowledgement", "No; safe retry")]
        [TestCase("unauthorized", "Unauthorized owner", "Both")]
        [TestCase("missing", "Known cloud checkpoint missing", "Both")]
        [TestCase("deleted", "Deleted cloud checkpoint", "Automatic sync and recovery")]
        [TestCase("stale", "Stale recovery", "Recovery")]
        public void DeveloperScenariosUseOnlySimulatedCheckpoints(string scenario, string state, string blocked)
        {
            var result = CloudRecoveryDiagnostics.Run(scenario, EconomyTestFixtures.Config());
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Message, Does.StartWith($"SIMULATED {scenario} - PASS\n"));
            Assert.That(result.Message, Does.Match(@"(?m)^Revisions: local [0-9a-f]{8} \| cloud ([0-9a-f]{8}|missing)$"));
            Assert.That(result.Message, Does.Contain($"\nState: {state}\n").And.Match(@"(?m)^Decision: .+$"));
            Assert.That(result.Message, Does.EndWith($"\nLocal preserved: yes | Sync/recovery blocked: {blocked}"));
        }

        private static string Id() => Guid.NewGuid().ToString("N");

        private static CloudCheckpoint Head(ProgressionSaveData data)
        {
            var payload = JsonUtility.ToJson(data, true);
            return new CloudCheckpoint { Owner = Owner, Slot = "slot-1", Device = Id(), Revision = Id(), Parent = "",
                Profile = data.ProfileId, Payload = payload, Hash = FirebaseTrackingService.CloudPayloadChecksum(payload) };
        }
    }
}
