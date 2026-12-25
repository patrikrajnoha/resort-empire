#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    internal static class CloudRecoveryDiagnostics
    {
        private const string Scenarios = "identical, local_ahead, cloud_ahead, divergent, invalid, interrupted, unauthorized, missing, deleted, stale";

        internal static string Status(string lastResult) =>
            (lastResult ?? "SIMULATED status - PASS\nScenario: none run\nRevisions: local n/a | cloud n/a\nState: ready; no conflict evaluated\nDecision: choose a scenario\nLocal preserved: yes | Sync/recovery blocked: n/a")
            + "\nOffline, in-memory only. Syntax: cloud_conflict <scenario>\n" + Scenarios;

        internal static ResortGameplayCommandResult Run(string scenario, ProgressionConfig config)
        {
            var name = scenario.ToLowerInvariant();
            if (config == null)
                return Failure(name, "A loaded resort is needed for the fixture's economy configuration.");

            var checkpoint = ResortProgressionRuntime.CreateDebugWavePreset(config, 1);
            var baseline = JsonUtility.ToJson(checkpoint);
            checkpoint.Coins = checkpoint.Coins == int.MaxValue ? checkpoint.Coins - 1 : checkpoint.Coins + 1;
            var changed = JsonUtility.ToJson(checkpoint);
            checkpoint.Coins = checkpoint.Coins == int.MaxValue ? checkpoint.Coins - 1 : checkpoint.Coins + 1;
            var otherChange = JsonUtility.ToJson(checkpoint);
            // Handle an extreme configured starting balance with two distinct, valid edits.
            if (otherChange == baseline)
            {
                checkpoint.Coins = int.MaxValue - 2;
                otherChange = JsonUtility.ToJson(checkpoint);
            }

            var common = Guid.NewGuid().ToString("N");
            var proposed = Guid.NewGuid().ToString("N");
            var cloudChild = Guid.NewGuid().ToString("N");
            const string owner = "simulated-player";
            var remote = new CloudCheckpoint
            {
                Owner = owner, Slot = "slot-1", Revision = common, Parent = "",
                Profile = checkpoint.ProfileId, Device = Guid.NewGuid().ToString("N")
            };
            SetPayload(baseline);
            var local = baseline;
            var localRevision = common;
            bool expected;
            string state, decision, blocked;

            switch (name)
            {
                case "identical":
                    expected = Upload() == CloudUploadDecision.Reconcile;
                    state = "Identical";
                    decision = "Acknowledge matching content; no replay";
                    blocked = "No; reconciliation only";
                    break;
                case "local_ahead":
                    local = changed;
                    localRevision = proposed;
                    expected = Upload() == CloudUploadDecision.Write;
                    state = "Local ahead";
                    decision = "Allow upload against matching parent";
                    blocked = "No; matched parent";
                    break;
                case "cloud_ahead":
                    SetCloudChild(changed);
                    var localHash = FirebaseTrackingService.CloudPayloadChecksum(local);
                    expected = FirebaseTrackingService.IsExistingRestoreLineageSafe(checkpoint.ProfileId, remote.Profile,
                        localHash, localHash, common, common, remote.Revision, remote.Parent);
                    state = "Cloud ahead";
                    decision = "Offer recovery with confirmation and fresh heads";
                    blocked = "Automatic recovery; confirmation needed";
                    break;
                case "divergent":
                    SetCloudChild(otherChange);
                    local = changed;
                    localRevision = proposed;
                    expected = Upload() == CloudUploadDecision.Divergent;
                    state = "Divergent";
                    decision = "Keep both checkpoints and allow offline play";
                    blocked = "Both for this slot";
                    break;
                case "invalid":
                    remote.Payload = "{}";
                    try { remote.ValidateEnvelope(owner, 1); expected = false; }
                    catch (InvalidDataException) { expected = true; }
                    state = "Invalid checkpoint";
                    decision = "Reject invalid payload";
                    blocked = "Both";
                    break;
                case "interrupted":
                    localRevision = proposed;
                    local = changed;
                    remote.Revision = proposed;
                    remote.Parent = common;
                    SetPayload(changed);
                    expected = Upload() == CloudUploadDecision.Reconcile;
                    state = "Interrupted acknowledgement";
                    decision = "Acknowledge installed revision; no duplicate write";
                    blocked = "No; safe retry";
                    break;
                case "unauthorized":
                    try { remote.ValidateEnvelope("another-player", 1); expected = false; }
                    catch (UnauthorizedAccessException) { expected = true; }
                    state = "Unauthorized owner";
                    decision = "Reject owner mismatch";
                    blocked = "Both";
                    break;
                case "deleted":
                    remote.Deleted = true;
                    remote.Payload = null;
                    remote.Hash = "deleted";
                    expected = Upload() == CloudUploadDecision.Deleted;
                    state = "Deleted cloud checkpoint";
                    decision = "Require explicit publication against tombstone";
                    blocked = "Automatic sync and recovery";
                    break;
                case "missing":
                    remote = null;
                    expected = Upload() == CloudUploadDecision.Missing;
                    state = "Known cloud checkpoint missing";
                    decision = "Keep local; do not recreate automatically";
                    blocked = "Both";
                    break;
                case "stale":
                    var inspected = JsonUtility.FromJson<CloudCheckpoint>(JsonUtility.ToJson(remote));
                    SetCloudChild(changed);
                    expected = !inspected.IsSameHead(remote);
                    state = "Stale recovery";
                    decision = "Reject confirmation and inspect again";
                    blocked = "Recovery";
                    break;
                default:
                    return Failure(name, "Unknown scenario. Choose " + Scenarios + ".");
            }

            var localPreserved = local == (localRevision == proposed ? changed : baseline);
            var passed = expected && localPreserved;
            var cloudRevision = remote == null ? "missing" : ShortRevision(remote.Revision);
            var message = $"SIMULATED {name} - {(passed ? "PASS" : "FAIL")}\n"
                + $"Revisions: local {ShortRevision(localRevision)} | cloud {cloudRevision}\n"
                + $"State: {(expected ? state : "unexpected protocol result")}\n"
                + $"Decision: {(expected ? decision : "fixture did not match expected outcome")}\n"
                + $"Local preserved: {(localPreserved ? "yes" : "no")} | Sync/recovery blocked: {(expected ? blocked : "unknown")}";
            return passed ? ResortGameplayCommandResult.Success(message) : ResortGameplayCommandResult.Rejected(message);

            CloudUploadDecision Upload()
            {
                remote?.ValidateEnvelope(owner, 1);
                var equivalent = remote != null && CloudSaveProtocol.Equivalent(remote, local, checkpoint.ProfileId, config);
                return CloudSaveProtocol.DecideUpload(remote, common, common, proposed,
                    delete: false, equivalent: equivalent, confirmedTombstone: false);
            }

            void SetPayload(string payload)
            {
                remote.Payload = payload;
                remote.Hash = FirebaseTrackingService.CloudPayloadChecksum(payload);
            }

            void SetCloudChild(string payload)
            {
                remote.Revision = cloudChild;
                remote.Parent = common;
                SetPayload(payload);
                remote.ValidateEnvelope(owner, 1);
                FirebaseTrackingService.ValidateCloudPayload(payload, remote.Hash, checkpoint.ProfileId, config);
            }
        }

        internal static ResortGameplayCommandResult Failure(string scenario, string reason) =>
            ResortGameplayCommandResult.Rejected($"SIMULATED {scenario} - FAIL\n"
                + "Revisions: local n/a | cloud n/a\nState: diagnostic could not run\n"
                + $"Decision: {reason}\nLocal preserved: yes | Sync/recovery blocked: n/a");

        private static string ShortRevision(string revision) => revision.Substring(0, 8);
    }
}
#endif