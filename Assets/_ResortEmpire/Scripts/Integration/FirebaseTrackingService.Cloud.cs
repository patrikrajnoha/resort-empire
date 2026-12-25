using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Firebase.Firestore;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class FirebaseTrackingService
    {
        // Leave headroom for document names, field names and metadata below Firestore's 1 MiB document limit.
        internal const int MaxCloudPayloadBytes = 900 * 1024;
        [Serializable] private sealed class CloudItem
        {
            public int Slot;
            public string Revision, Parent, Hash, Payload, ProfileId;
            public bool Deleted, Attempted, Conflicted;
            public string ConflictingRevision, ConflictReason;
            public CloudCheckpoint RetainedRemote;
            public bool ConfirmedTombstone;
        }
        private bool cloudOperation;
        public string LastCloudError { get; private set; }

        /// <summary>Exposes a retained conflict to a future conflict-resolution UI without changing either record.</summary>
        public bool TryGetCloudConflict(int slot, out string localRevision, out string serverRevision)
        {
            localRevision = null;
            serverRevision = null;
            if (state?.CloudPending == null) return false;
            foreach (var item in state.CloudPending)
            {
                if (item.Slot != slot || !item.Conflicted) continue;
                localRevision = item.Revision;
                serverRevision = item.ConflictingRevision;
                return true;
            }
            return false;
        }

        private void InitializeCloudState()
        {
            if (state.CloudHashes == null) state.CloudHashes = new string[3];
            if (state.CloudRevisions == null) state.CloudRevisions = new string[3];
            if (state.CloudAcknowledged == null) state.CloudAcknowledged = new string[3];
            if (state.CloudProfiles == null) state.CloudProfiles = new string[3];
            if (state.CloudSeen == null) state.CloudSeen = new bool[3];
            if (state.CloudPending == null) state.CloudPending = new List<CloudItem>();
            if (state.CloudHashes.Length != 3 || state.CloudRevisions.Length != 3
                || state.CloudAcknowledged.Length != 3 || state.CloudSeen.Length != 3 || state.CloudProfiles.Length != 3)
                throw new InvalidDataException("Invalid cloud revision state; outbox preserved.");
        }

        public static string CloudPayloadChecksum(string payload)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "");
        }

        private void ScanCloudSlots()
        {
            if (blocked || outboxWritePending || cloudOperation || state == null || identity == null
                || state.RestoreSlot != 0 || string.IsNullOrEmpty(identity.AuthenticatedUid)
                || state.Owner != identity.AuthenticatedUid) return;
            for (var slot = 1; slot <= SaveSlotStorage.SlotCount; slot++)
            {
              try
              {
                var index = slot - 1;
                var file = SaveSlotStorage.GetSnapshotPath(ResortSaveLocation.Root, slot);
                bool exists;
                try { File.GetAttributes(file); exists = true; }
                catch (FileNotFoundException) { exists = false; }
                catch (DirectoryNotFoundException) { exists = false; }
                if (!exists && !state.CloudSeen[index]) continue;
                string payload = null, hash = "deleted", profile = state.CloudProfiles[index];
                if (exists)
                {
                    payload = AtomicCheckpointFile.ReadText(file);
                    var data = JsonFileProgressionPersistence.Deserialize(payload);
                    if (string.IsNullOrEmpty(data.ProfileId)
                        || data.Buildings == null || data.Workers == null || data.ClaimedRewardIds == null)
                    { Debug.LogWarning("[Cloud Save] Synchronization failed: invalid local slot " + slot); continue; }
                    profile = data.ProfileId;
                    state.CloudProfiles[index] = profile;
                    hash = CloudPayloadChecksum(payload);
                }
                if (state.CloudHashes[index] == hash) continue;
                var item = new CloudItem { Slot = slot, Revision = Guid.NewGuid().ToString("N"),
                    Parent = state.CloudRevisions[index], Hash = hash, Payload = payload, ProfileId = profile, Deleted = !exists };
                if (!sending && state.CloudPending.Count > 0 && !state.CloudPending[state.CloudPending.Count - 1].Attempted
                    && !state.CloudPending[state.CloudPending.Count - 1].Conflicted
                    && state.CloudPending[state.CloudPending.Count - 1].Slot == slot)
                {
                    item.Parent = state.CloudPending[state.CloudPending.Count - 1].Parent;
                    state.CloudPending[state.CloudPending.Count - 1] = item;
                }
                else state.CloudPending.Add(item);
                state.CloudSeen[index] = exists;
                state.CloudHashes[index] = hash;
                state.CloudRevisions[index] = item.Revision;
                Persist();
                Debug.Log("[Cloud Save] Local snapshot detected (slot " + slot + ")");
                Debug.Log("[Cloud Save] Upload pending");
                if (!sending) nextSend = Mathf.Min(nextSend, Time.realtimeSinceStartup + 1f);
              }
              catch (Exception e)
              {
                  Debug.LogWarning("[Cloud Save] Slot " + slot + " scan deferred: " + e.Message);
                  if (outboxWritePending) break;
              }
            }
        }

        /// <summary>Accept only a known parent or an idempotent retry of the same revision.</summary>
        public static bool CanApplyCloudRevision(bool exists, string current, string parent, string revision)
        {
            if (string.IsNullOrEmpty(revision) || (exists && string.IsNullOrEmpty(current))) return false;
            return current == revision || (current ?? string.Empty) == (parent ?? string.Empty);
        }
        /// <summary>Allows restore only from the acknowledged local revision or its direct cloud child.</summary>
        public static bool IsExistingRestoreLineageSafe(string localProfile, string cloudProfile,
            string localHash, string recordedHash, string acknowledged, string localRevision,
            string cloudRevision, string cloudParent)
        {
            return !string.IsNullOrEmpty(localProfile) && localProfile == cloudProfile
                && !string.IsNullOrEmpty(localHash) && localHash == recordedHash
                && !string.IsNullOrEmpty(acknowledged) && acknowledged == localRevision
                && (cloudRevision == acknowledged || cloudParent == acknowledged);
        }
        /// <summary>Keeps the ordering within a conflicted slot while allowing independent slots to proceed.</summary>
        public static bool ShouldProcessTrackingSlot(ISet<int> blockedSlots, int slot, bool conflicted)
        {
            if (blockedSlots == null) throw new ArgumentNullException(nameof(blockedSlots));
            if (conflicted) blockedSlots.Add(slot);
            return !blockedSlots.Contains(slot);
        }
        private async Task SendCloudPending(FirebaseFirestore db, DocumentReference player, string uid)
        {
            var conflictedSlots = new HashSet<int>();
            var configuration = FindAnyObjectByType<ResortGameplayBootstrap>()?.ProgressionConfiguration
                ?? FindAnyObjectByType<MainMenuController>()?.CloudSaveConfiguration;
            for (var i = 0; i < state.CloudPending.Count && !outboxWritePending && identity.AuthenticatedUid == uid;)
            {
                var item = state.CloudPending[i];
                if (!ShouldProcessTrackingSlot(conflictedSlots, item.Slot, item.Conflicted)) { i++; continue; }
                try
                {
                if (!item.Deleted && Encoding.UTF8.GetByteCount(item.Payload) > MaxCloudPayloadBytes)
                {
                    Debug.LogWarning("[Cloud Save] Synchronization failed: slot " + item.Slot + " exceeds the safe Firestore payload limit; kept locally.");
                    conflictedSlots.Add(item.Slot); i++; continue;
                }
                if (!item.Deleted && configuration != null)
                    ValidateCloudPayload(item.Payload, item.Hash, item.ProfileId, configuration);
                if (!item.Attempted) { item.Attempted = true; Persist(); }
                var confirmedPath = item.ConfirmedTombstone ? SaveSlotStorage.GetSlotPath(ResortSaveLocation.Root, item.Slot) : null;
                if (confirmedPath != null && !CloudSaveProtocol.LocalMatches(confirmedPath, item.Payload))
                {
                    RecordUploadConflict(item, null, "The confirmed local checkpoint changed.");
                    conflictedSlots.Add(item.Slot); i++; continue;
                }
                var reference = player.Collection("saves").Document("slot-" + item.Slot);
                var values = new Dictionary<string, object> {
                    {"schemaVersion", 1}, {"revision", item.Revision}, {"parentRevision", item.Parent ?? ""},
                    {"profileId", item.ProfileId ?? ""}, {"ownerUid", uid}, {"slotId", "slot-" + item.Slot},
                    {"deviceId", state.DeviceId}, {"checksum", item.Hash}, {"deleted", item.Deleted},
                    {"updatedAt", FieldValue.ServerTimestamp} };
                if (!item.Deleted) values["payload"] = item.Payload;
                var acknowledged = state.CloudAcknowledged[item.Slot - 1];
                var outcome = await db.RunTransactionAsync(async transaction =>
                {
                    var remote = await transaction.GetSnapshotAsync(reference);
                    if (identity.AuthenticatedUid != uid) throw new InvalidOperationException("Player session changed.");
                    CloudCheckpoint head = null;
                    CloudUploadDecision decision;
                    try
                    {
                        head = ReadCloudCheckpoint(remote, uid, item.Slot);
                        if (head != null && !head.Deleted && head.Profile != item.ProfileId)
                            return (Decision: CloudUploadDecision.Divergent, Head: (CloudCheckpoint)null, Reason: "Cloud profile does not match the local save.");
                        if (configuration != null && head != null && !head.Deleted)
                            ValidateCloudPayload(head.Payload, head.Hash, head.Profile, configuration);
                        var equivalent = head != null && (head.Revision == item.Revision
                            ? head.Hash == item.Hash && head.Payload == item.Payload
                            : !item.Deleted && CloudSaveProtocol.Equivalent(head, item.Payload, item.ProfileId, configuration));
                        decision = CloudSaveProtocol.DecideUpload(head, acknowledged, item.Parent, item.Revision,
                            item.Deleted, equivalent, item.ConfirmedTombstone);
                    }
                    catch (Exception exception) when (IsCheckpointValidationError(exception))
                    {
                        return (Decision: CloudUploadDecision.Divergent, Head: (CloudCheckpoint)null, Reason: "Cloud checkpoint validation failed.");
                    }
                    if (decision == CloudUploadDecision.Write)
                    {
                        if (confirmedPath != null && !CloudSaveProtocol.LocalMatches(confirmedPath, item.Payload))
                            return (Decision: CloudUploadDecision.Divergent, Head: head, Reason: "The confirmed local checkpoint changed.");
                        if (item.Deleted) values["profileId"] = head.Profile;
                        transaction.Set(reference, values, SetOptions.Overwrite);
                    }
                    return (Decision: decision, Head: head, Reason: (string)null);
                });
                if (outboxWritePending || identity.AuthenticatedUid != uid) return;
                if (outcome.Decision == CloudUploadDecision.ForgetUnpublished)
                {
                    AcknowledgeCloudUpload(item, i, null);
                    continue;
                }
                if (outcome.Decision != CloudUploadDecision.Write && outcome.Decision != CloudUploadDecision.Reconcile)
                {
                    RecordUploadConflict(item, outcome.Head, outcome.Reason ?? DescribeUploadConflict(outcome.Decision));
                    conflictedSlots.Add(item.Slot); i++; continue;
                }
                AcknowledgeCloudUpload(item, i, outcome.Decision == CloudUploadDecision.Reconcile
                    ? outcome.Head.Revision : item.Revision);
                LastCloudError = null;
                Debug.Log("[Cloud Save] Upload successful (slot " + item.Slot + ")");
                }
                catch (Exception e)
                {
                    LastCloudError = e.Message;
                    Debug.LogWarning("[Cloud Save] Slot " + item.Slot + " upload deferred: " + e.Message);
                    if (outboxWritePending || identity.AuthenticatedUid != uid) return;
                    conflictedSlots.Add(item.Slot);
                    i++;
                }
            }
        }

        private void RecordUploadConflict(CloudItem item, CloudCheckpoint remote, string reason)
        {
            item.Conflicted = true;
            item.ConflictingRevision = remote?.Revision;
            item.ConflictReason = reason;
            item.RetainedRemote = remote;
            Persist();
            LastCloudError = "Conflict detected for slot " + item.Slot + ". " + reason;
            Debug.LogWarning("[Cloud Save] " + LastCloudError);
        }

        private static string DescribeUploadConflict(CloudUploadDecision decision) => decision switch
        {
            CloudUploadDecision.Deleted => "The cloud save was deleted. Local progress is available offline.",
            CloudUploadDecision.Missing => "The previously known cloud save is missing. Local progress is available offline.",
            _ => "The revisions diverged. Local progress is available offline."
        };

        private void AcknowledgeCloudUpload(CloudItem item, int pendingIndex, string revision)
        {
            var index = item.Slot - 1;
            state.CloudAcknowledged[index] = revision;
            if (state.CloudRevisions[index] == item.Revision) state.CloudRevisions[index] = revision;
            state.CloudPending.RemoveAt(pendingIndex);
            var nextIndex = state.CloudPending.FindIndex(pendingIndex, entry => entry.Slot == item.Slot);
            var next = nextIndex < 0 ? null : state.CloudPending[nextIndex];
            if (next != null && !next.Attempted && next.Parent == item.Revision) next.Parent = revision;
            Persist();
        }

        private static bool IsCheckpointValidationError(Exception exception) => exception is InvalidDataException
            || exception is ArgumentException || exception is InvalidOperationException || exception is UnauthorizedAccessException;

        private static CloudCheckpoint ReadCloudCheckpoint(DocumentSnapshot remote, string uid, int slot)
        {
            if (!remote.Exists) return null;
            if (!remote.TryGetValue("schemaVersion", out long schema) || schema != 1
                || !remote.TryGetValue("ownerUid", out string owner) || !remote.TryGetValue("slotId", out string slotId)
                || !remote.TryGetValue("revision", out string revision) || !remote.TryGetValue("parentRevision", out string parent)
                || !remote.TryGetValue("deviceId", out string device) || !remote.TryGetValue("profileId", out string profile)
                || !remote.TryGetValue("checksum", out string checksum) || !remote.TryGetValue("deleted", out bool deleted))
                throw new InvalidDataException("Cloud save envelope is incomplete or unsupported.");
            remote.TryGetValue("payload", out string payload);
            var head = new CloudCheckpoint { Owner = owner, Slot = slotId, Revision = revision, Parent = parent,
                Profile = profile, Device = device, Hash = checksum, Deleted = deleted, Payload = payload };
            head.ValidateEnvelope(uid, slot);
            return head;
        }

        private sealed class ValidationPersistence : IProgressionPersistence
        {
            public ProgressionSaveData Value { get; private set; }
            public ValidationPersistence(ProgressionSaveData data) { Value = data; }
            public ProgressionSaveData Load() => Value.Copy();
            public void Save(ProgressionSaveData data) { Value = data; }
        }

        public static ProgressionSaveData ValidateCloudPayload(string payload, string checksum, string profileId, ProgressionConfig config)
        {
            if (string.IsNullOrEmpty(payload) || Encoding.UTF8.GetByteCount(payload) > MaxCloudPayloadBytes
                || string.IsNullOrEmpty(checksum) || CloudPayloadChecksum(payload) != checksum)
                throw new InvalidDataException("Cloud payload size or checksum is invalid.");
            var data = JsonFileProgressionPersistence.Deserialize(payload);
            if (data.ProfileId != profileId) throw new InvalidDataException("Cloud profile does not match the payload.");
            ResortProgressionRuntime.ValidateSave(data, config);
            // Constructing the canonical runtime also validates active-wave restoration and Worker assignments.
            var validation = new ValidationPersistence(data);
            using (new ResortProgressionRuntime(config, validation)) { }
            return validation.Value;
        }

        public Task TestCloudSaveDownloadAsync(int slot) => DownloadCloudSlot(slot, false, false);
        /// <summary>The caller must obtain explicit user confirmation before passing true.</summary>
        public Task RestoreCloudSaveAsync(int slot, bool userConfirmed) => DownloadCloudSlot(slot, true, userConfirmed);

        internal Task<bool> RestoreCloudSaveFromMenuAsync(int slot, ProgressionConfig configuration, Func<bool> menuIsOpen) =>
            DownloadCloudSlot(slot, true, true, configuration.Copy(), menuIsOpen);

        private void RecoverRestoreIntent()
        {
            if (state.RestoreSlot == 0) return;
            if (state.RestoreSlot < 1 || state.RestoreSlot > SaveSlotStorage.SlotCount
                || string.IsNullOrEmpty(state.RestoreHash) || !Guid.TryParseExact(state.RestoreRevision, "N", out _))
                throw new InvalidDataException("Invalid pending cloud restore.");

            var file = SaveSlotStorage.GetSlotPath(Path.GetDirectoryName(path), state.RestoreSlot);
            string payload;
            try { payload = AtomicCheckpointFile.ReadText(file); }
            catch (FileNotFoundException) { payload = null; }
            catch (DirectoryNotFoundException) { payload = null; }
            FinishRestoreIntent(payload != null && CloudPayloadChecksum(payload) == state.RestoreHash);
        }

        private void FinishRestoreIntent(bool installed)
        {
            if (installed)
            {
                var index = state.RestoreSlot - 1;
                state.CloudHashes[index] = state.RestoreHash;
                state.CloudRevisions[index] = state.RestoreRevision;
                state.CloudAcknowledged[index] = state.RestoreRevision;
                state.CloudSeen[index] = true;
            }
            state.RestoreSlot = 0;
            state.RestoreHash = null;
            state.RestoreRevision = null;
        }

        private async Task<bool> DownloadCloudSlot(int slot, bool restore, bool userConfirmed,
            ProgressionConfig menuConfiguration = null, Func<bool> menuIsOpen = null, CloudRecoveryTicket ticket = null)
        {
            if (slot < 1 || slot > SaveSlotStorage.SlotCount || state == null || state.RestoreSlot != 0
                || blocked || outboxWritePending || cloudOperation || sending
                || identity == null || string.IsNullOrEmpty(identity.AuthenticatedUid) || state.Owner != identity.AuthenticatedUid)
            { LastCloudError = "Identity or outbox is unavailable or busy."; Debug.LogWarning("[Cloud Save] Synchronization failed: " + LastCloudError); return false; }
            var fromMenu = menuConfiguration != null;
            var game = fromMenu ? null : FindAnyObjectByType<ResortGameplayBootstrap>();
            var configuration = menuConfiguration ?? game?.ProgressionConfiguration;
            if (configuration == null || (restore && !CanRestoreInContext()))
            {
                LastCloudError = "Restore requires the Main Menu or a configured resort between waves.";
                Debug.LogWarning("[Cloud Save] " + LastCloudError);
                return false;
            }
            LastCloudError = null;
            var uid = identity.AuthenticatedUid;
            var root = ResortSaveLocation.Root;
            var slotPath = SaveSlotStorage.GetSlotPath(root, slot);
            var restored = false;
            try
            {
                ScanCloudSlots();
                if (restore && (outboxWritePending || game?.HasPendingTutorialSave == true
                    || state.CloudPending.Exists(x => x.Slot == slot)))
                    throw new InvalidOperationException("Local changes are pending; restore has been blocked.");
                cloudOperation = true;
                var reference = CloudSlot(uid, slot);
                var head = ReadCloudCheckpoint(await reference.GetSnapshotAsync(Source.Server), uid, slot);
                if (identity.AuthenticatedUid != uid || head == null || head.Deleted)
                    throw new InvalidDataException("Cloud slot or authenticated session unavailable. Local progress was kept.");
                if (ticket != null)
                {
                    if (ticket.Root != root || ticket.ActiveSlot != SaveSlotStorage.GetActiveSlot(root))
                        throw new InvalidOperationException("The active slot changed. Review the slot again.");
                    RequireTicket(ticket, head, slotPath);
                }
                var data = ValidateCloudPayload(head.Payload, head.Hash, head.Profile, configuration);
                Debug.Log("[Cloud Save] Download successful (slot " + slot + ")");
                if (!restore) return true;
                // Recheck local state after the network round trip; never overwrite unsaved or diverged work.
                if (identity.AuthenticatedUid != uid || outboxWritePending || !CanRestoreInContext() || ResortSaveLocation.Root != root
                    || state.CloudPending.Exists(x => x.Slot == slot))
                    throw new InvalidOperationException("Local state changed during download.");
                var activeSlot = SaveSlotStorage.GetActiveSlot(root);
                if (!fromMenu && !game.IsUsingLocalSaveSlot(root, activeSlot))
                    throw new InvalidOperationException("The active slot does not match the running gameplay save.");
                var active = !fromMenu && activeSlot == slot;
                if (active && game.HasUnsavedProgressForCloudRestore())
                    throw new InvalidOperationException("Active gameplay contains unsaved progress.");
                var localPayload = CloudSaveProtocol.ReadLocal(slotPath);
                var existed = localPayload != null;
                var localRevision = state.CloudRevisions[slot - 1];
                var acknowledged = state.CloudAcknowledged[slot - 1];
                if (active && !existed) throw new InvalidOperationException("The running gameplay save is missing; restore cancelled.");
                if (!existed && SaveSlotStorage.GetSnapshotPath(root, slot) != slotPath)
                    throw new InvalidOperationException("Load the local legacy save once before restoring this slot.");
                if (existed)
                {
                    var local = JsonFileProgressionPersistence.Deserialize(localPayload);
                    if (!IsExistingRestoreLineageSafe(local.ProfileId, head.Profile,
                        CloudPayloadChecksum(localPayload), state.CloudHashes[slot - 1],
                        acknowledged, localRevision, head.Revision, head.Parent))
                        throw new InvalidOperationException("Local profile or revision relationship is uncertain; restore blocked.");
                }
                else if (state.CloudSeen[slot - 1] || !string.IsNullOrEmpty(state.CloudRevisions[slot - 1]))
                    throw new InvalidOperationException("The local slot was deleted or has unresolved history.");
                if (!userConfirmed)
                {
#if UNITY_EDITOR
                    if (!EditorUtility.DisplayDialog("Restore cloud save", "Restore slot " + slot + "? Existing local data will be backed up first.", "Restore", "Cancel")) return false;
#else
                    throw new InvalidOperationException("Explicit player confirmation is required.");
#endif
                }
                var current = ReadCloudCheckpoint(await reference.GetSnapshotAsync(Source.Server), uid, slot);
                if (identity.AuthenticatedUid != uid || state.Owner != uid || outboxWritePending || !CanRestoreInContext()
                    || ResortSaveLocation.Root != root || state.CloudPending.Exists(x => x.Slot == slot)
                    || localRevision != state.CloudRevisions[slot - 1] || acknowledged != state.CloudAcknowledged[slot - 1]
                    || SaveSlotStorage.GetActiveSlot(root) != activeSlot
                    || (!fromMenu && !game.IsUsingLocalSaveSlot(root, activeSlot))
                    || (active && game.HasUnsavedProgressForCloudRestore())
                    || (!existed && SaveSlotStorage.GetSnapshotPath(root, slot) != slotPath))
                    throw new InvalidOperationException("Local state changed during confirmation; restore cancelled.");
                var same = existed && CloudSaveProtocol.Equivalent(head, localPayload, head.Profile, configuration);
                return AtomicCheckpointFile.WithPath(slotPath, () =>
                {
                    CloudSaveProtocol.RequireUnchanged(head, current, slotPath, localPayload);
                    if (same)
                    {
                        var index = slot - 1;
                        state.CloudHashes[index] = CloudPayloadChecksum(localPayload);
                        state.CloudRevisions[index] = head.Revision;
                        state.CloudAcknowledged[index] = head.Revision;
                        state.CloudProfiles[index] = head.Profile;
                        state.CloudSeen[index] = true;
                        Persist();
                        Debug.Log("[Cloud Save] Identical checkpoint reconciled (slot " + slot + ")");
                        return true;
                    }

                    var backup = existed ? slotPath + ".cloud-backup-" + Guid.NewGuid().ToString("N") : null;
                    if (backup != null) AtomicCheckpointFile.WriteBytes(backup, AtomicCheckpointFile.ReadBytes(slotPath), overwrite: false);
                    // An intent is published before replacement. Restart only acknowledges matching installed bytes.
                    state.RestoreSlot = slot;
                    state.RestoreHash = CloudPayloadChecksum(JsonUtility.ToJson(data, true));
                    state.RestoreRevision = head.Revision;
                    Persist();
                    new JsonFileProgressionPersistence(slotPath).Save(data);
                    if (active && !game.TryReloadProgression(SaveSlotStorage.CreatePersistence(root, slot)))
                    {
                        AtomicCheckpointFile.WriteBytes(slotPath, AtomicCheckpointFile.ReadBytes(backup));
                        game.TryReloadProgression(SaveSlotStorage.CreatePersistence(root, slot));
                        throw new InvalidOperationException("The downloaded save could not be loaded; the original local save was restored.");
                    }
                    restored = true;
                    state.CloudProfiles[slot - 1] = head.Profile;
                    FinishRestoreIntent(true);
                    Persist();
                    Debug.Log("[Cloud Save] Restore successful (slot " + slot + ")");
                    return true;
                });
            }
            catch (Exception e)
            {
                LastCloudError = e.Message;
                Debug.LogWarning(restored ? "[Cloud Save] Save restored; outbox update will be retried: " + e.Message
                    : "[Cloud Save] Synchronization failed: " + e.Message);
                return restored;
            }
            finally { cloudOperation = false; }

            bool CanRestoreInContext()
            {
                if (fromMenu) return menuIsOpen() && !GameSessionNavigator.IsTransitioning;
                return game != null && game.IsConfigured && (game.CurrentPhase == GamePhase.AWAITING_WAVE
                    || game.CurrentPhase == GamePhase.WAVE_COMPLETE || game.CurrentPhase == GamePhase.UPGRADE);
            }
        }

#if UNITY_EDITOR
        [MenuItem("Resort Empire/Firebase/Sync Cloud Saves Now")]
        private static void SyncCloudNow()
        {
            var t = FindAnyObjectByType<FirebaseTrackingService>();
            if (!Application.isPlaying || t == null) { Debug.LogWarning("[Cloud Save] Enter Play Mode first."); return; }
            try { t.BindAndScan(); t.ScanCloudSlots(); t.nextSend = 0f; Debug.Log("[Cloud Save] Upload pending"); }
            catch (Exception e) { t.LastCloudError = e.Message; Debug.LogWarning("[Cloud Save] Synchronization failed: " + e.Message); }
        }
        [MenuItem("Resort Empire/Firebase/Inspect Cloud Save Status")]
        private static void InspectCloudStatus()
        {
            var t = FindAnyObjectByType<FirebaseTrackingService>();
            if (t == null || t.state == null) { Debug.Log("[Cloud Save] Service unavailable."); return; }
            Debug.Log("[Cloud Save] Pending snapshots: " + t.state.CloudPending.Count + "; blocked: " + t.blocked + "; sending: " + t.sending);
            foreach (var item in t.state.CloudPending) if (item.Conflicted)
                Debug.LogWarning("[Cloud Save] Conflict in slot " + item.Slot + "; local revision " + item.Revision + ", server revision " + item.ConflictingRevision);
        }
        [MenuItem("Resort Empire/Firebase/Test Cloud Save Download/Slot 1")] private static void Download1() => DownloadMenu(1, false);
        [MenuItem("Resort Empire/Firebase/Test Cloud Save Download/Slot 2")] private static void Download2() => DownloadMenu(2, false);
        [MenuItem("Resort Empire/Firebase/Test Cloud Save Download/Slot 3")] private static void Download3() => DownloadMenu(3, false);
        [MenuItem("Resort Empire/Firebase/Restore Cloud Save/Slot 1")] private static void Restore1() => DownloadMenu(1, true);
        [MenuItem("Resort Empire/Firebase/Restore Cloud Save/Slot 2")] private static void Restore2() => DownloadMenu(2, true);
        [MenuItem("Resort Empire/Firebase/Restore Cloud Save/Slot 3")] private static void Restore3() => DownloadMenu(3, true);
        private static async void DownloadMenu(int slot, bool restore)
        {
            var t = FindAnyObjectByType<FirebaseTrackingService>();
            if (!Application.isPlaying || t == null) { Debug.LogWarning("[Cloud Save] Enter Play Mode first."); return; }
            await t.DownloadCloudSlot(slot, restore, false);
        }
#endif
    }
}
