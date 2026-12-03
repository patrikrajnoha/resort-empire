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
            public string ConflictingRevision;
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
            if (state.CloudSeen == null) state.CloudSeen = new bool[3];
            if (state.CloudPending == null) state.CloudPending = new List<CloudItem>();
            if (state.CloudHashes.Length != 3 || state.CloudRevisions.Length != 3
                || state.CloudAcknowledged.Length != 3 || state.CloudSeen.Length != 3)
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
                var file = SaveSlotStorage.GetSlotPath(ResortSaveLocation.Root, slot);
                bool exists;
                try { File.GetAttributes(file); exists = true; }
                catch (FileNotFoundException) { exists = false; }
                catch (DirectoryNotFoundException) { exists = false; }
                if (!exists && !state.CloudSeen[index]) continue;
                string payload = null, hash = "deleted", profile = null;
                if (exists)
                {
                    payload = File.ReadAllText(file, Encoding.UTF8);
                    RequireSaveFields(payload);
                    var data = JsonUtility.FromJson<ProgressionSaveData>(payload);
                    if (data == null || data.Version != 1 || string.IsNullOrEmpty(data.ProfileId)
                        || data.Buildings == null || data.Workers == null || data.ClaimedRewardIds == null)
                    { Debug.LogWarning("[Cloud Save] Synchronization failed: invalid local slot " + slot); continue; }
                    profile = data.ProfileId;
                    hash = CloudPayloadChecksum(payload);
                }
                if (state.CloudHashes[index] == hash) continue;
                var item = new CloudItem { Slot = slot, Revision = Guid.NewGuid().ToString("N"),
                    Parent = state.CloudRevisions[index], Hash = hash, Payload = payload, ProfileId = profile, Deleted = !exists };
                if (!sending && state.CloudPending.Count > 0 && !state.CloudPending[state.CloudPending.Count - 1].Attempted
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
                if (!item.Attempted) { item.Attempted = true; Persist(); }
                var reference = player.Collection("saves").Document("slot-" + item.Slot);
                var values = new Dictionary<string, object> {
                    {"schemaVersion", 1}, {"revision", item.Revision}, {"parentRevision", item.Parent ?? ""},
                    {"profileId", item.ProfileId ?? ""}, {"ownerUid", uid}, {"slotId", "slot-" + item.Slot},
                    {"deviceId", state.DeviceId}, {"checksum", item.Hash}, {"deleted", item.Deleted},
                    {"updatedAt", FieldValue.ServerTimestamp} };
                if (!item.Deleted) values["payload"] = item.Payload;
                string conflictingRevision = null;
                var accepted = await db.RunTransactionAsync(async transaction => {
                    var remote = await transaction.GetSnapshotAsync(reference);
                    if (identity.AuthenticatedUid != uid) throw new InvalidOperationException("Player session changed.");
                    var current = remote.Exists && remote.TryGetValue("revision", out string r) ? r : null;
                    if (remote.Exists && (!remote.TryGetValue("ownerUid", out string remoteOwner) || remoteOwner != uid
                        || !remote.TryGetValue("slotId", out string remoteSlot) || remoteSlot != "slot-" + item.Slot))
                    { conflictingRevision = current; return false; }
                    if (!CanApplyCloudRevision(remote.Exists, current, item.Parent, item.Revision))
                    { conflictingRevision = current; return false; }
                    if (current == item.Revision)
                    {
                        if (!remote.TryGetValue("checksum", out string remoteHash) || remoteHash != item.Hash
                            || !remote.TryGetValue("deleted", out bool remoteDeleted) || remoteDeleted != item.Deleted)
                        { conflictingRevision = current; return false; }
                        return true;
                    }
                    transaction.Set(reference, values, SetOptions.Overwrite);
                    return true;
                });
                if (!accepted)
                {
                    LastCloudError = "Conflict detected for slot " + item.Slot;
                    item.Conflicted = true;
                    item.ConflictingRevision = conflictingRevision;
                    Persist();
                    Debug.LogWarning("[Cloud Save] Conflict detected (slot " + item.Slot + "); local and cloud versions preserved.");
                    conflictedSlots.Add(item.Slot); i++; continue;
                }
                if (outboxWritePending || identity.AuthenticatedUid != uid) return;
                state.CloudAcknowledged[item.Slot - 1] = item.Revision;
                state.CloudPending.RemoveAt(i);
                Persist();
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

        private sealed class ValidationPersistence : IProgressionPersistence
        {
            private readonly ProgressionSaveData value;
            public ValidationPersistence(ProgressionSaveData data) { value = data; }
            public ProgressionSaveData Load() => value.Copy();
            public void Save(ProgressionSaveData ignored) { }
        }

        private static void RequireSaveFields(string json)
        {
            var fields = new HashSet<string>();
            var depth = 0;
            var arrays = 0;
            for (var i = 0; i < json.Length; i++)
            {
                var c = json[i];
                if (c == '"')
                {
                    var start = ++i;
                    var escaped = false;
                    while (i < json.Length)
                    {
                        if (json[i] == '\\') { escaped = true; i += 2; continue; }
                        if (json[i] == '"') break;
                        i++;
                    }
                    if (i >= json.Length) throw new InvalidDataException("Invalid JSON string.");
                    var next = i + 1;
                    while (next < json.Length && char.IsWhiteSpace(json[next])) next++;
                    if (depth == 1 && arrays == 0 && next < json.Length && json[next] == ':')
                    {
                        if (escaped || !fields.Add(json.Substring(start, i - start)))
                            throw new InvalidDataException("Invalid or duplicated root field.");
                    }
                }
                else if (c == '{') depth++;
                else if (c == '}') depth--;
                else if (c == '[') arrays++;
                else if (c == ']') arrays--;
            }
            var required = new[] { "Version", "ProfileId", "Coins", "Energy", "ResortValue", "ClaimedWaves",
                "Phase", "Buildings", "Workers", "ClaimedRewardIds", "Result" };
            // Active-wave and tutorial fields were added without a schema bump; the local loader supplies their defaults.
            if (depth != 0 || arrays != 0) throw new InvalidDataException("Invalid JSON structure.");
            foreach (var field in required) if (!fields.Contains(field))
                throw new InvalidDataException("Cloud save is missing required field: " + field);
        }
        public static ProgressionSaveData ValidateCloudPayload(string payload, string checksum, string profileId, ProgressionConfig config)
        {
            if (string.IsNullOrEmpty(payload) || Encoding.UTF8.GetByteCount(payload) > MaxCloudPayloadBytes
                || string.IsNullOrEmpty(checksum) || CloudPayloadChecksum(payload) != checksum)
                throw new InvalidDataException("Cloud payload size or checksum is invalid.");
            RequireSaveFields(payload);
            var data = JsonUtility.FromJson<ProgressionSaveData>(payload);
            if (data == null || data.ProfileId != profileId) throw new InvalidDataException("Cloud profile does not match the payload.");
            if (data.Result != null && data.Result.WaveId == 0) data.Result = null;
            if (data.ActiveWave != null && data.ActiveWave.WaveId == 0) data.ActiveWave = null;
            ResortProgressionRuntime.ValidateSave(data, config);
            // Constructing the canonical runtime also validates active-wave restoration and Worker assignments.
            using (new ResortProgressionRuntime(config, new ValidationPersistence(data))) { }
            return data;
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
            try { payload = File.ReadAllText(file, Encoding.UTF8); }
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
            ProgressionConfig menuConfiguration = null, Func<bool> menuIsOpen = null)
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
                var remote = await Firestore.Collection("players").Document(uid)
                    .Collection("saves").Document("slot-" + slot).GetSnapshotAsync(Source.Server);
                if (identity.AuthenticatedUid != uid || !remote.Exists) throw new InvalidDataException("Cloud slot or authenticated session unavailable.");
                if (!remote.TryGetValue("ownerUid", out string owner) || owner != uid
                    || !remote.TryGetValue("slotId", out string slotId) || slotId != "slot-" + slot
                    || !remote.TryGetValue("schemaVersion", out long version) || version != 1
                    || !remote.TryGetValue("deleted", out bool deleted) || deleted
                    || !remote.TryGetValue("revision", out string revision) || !Guid.TryParseExact(revision, "N", out _)
                    || !remote.TryGetValue("parentRevision", out string parentRevision)
                    || (!string.IsNullOrEmpty(parentRevision) && !Guid.TryParseExact(parentRevision, "N", out _))
                    || !remote.TryGetValue("deviceId", out string deviceId) || !Guid.TryParseExact(deviceId, "N", out _)
                    || !remote.TryGetValue("profileId", out string profile)
                    || !remote.TryGetValue("checksum", out string checksum)
                    || !remote.TryGetValue("payload", out string payload))
                    throw new InvalidDataException("Cloud save metadata is invalid or the slot is deleted.");
                var data = ValidateCloudPayload(payload, checksum, profile, configuration);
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
                var existed = File.Exists(slotPath);
                if (active && !existed) throw new InvalidOperationException("The running gameplay save is missing; restore cancelled.");
                if (existed)
                {
                    var local = new JsonFileProgressionPersistence(slotPath).Load();
                    if (local == null || !IsExistingRestoreLineageSafe(local.ProfileId, profile,
                        CloudPayloadChecksum(File.ReadAllText(slotPath, Encoding.UTF8)), state.CloudHashes[slot - 1],
                        state.CloudAcknowledged[slot - 1], state.CloudRevisions[slot - 1], revision, parentRevision))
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
                if (identity.AuthenticatedUid != uid || outboxWritePending || !CanRestoreInContext() || ResortSaveLocation.Root != root
                    || state.CloudPending.Exists(x => x.Slot == slot)
                    || SaveSlotStorage.GetActiveSlot(root) != activeSlot
                    || (!fromMenu && !game.IsUsingLocalSaveSlot(root, activeSlot))
                    || (active && game.HasUnsavedProgressForCloudRestore())
                    || File.Exists(slotPath) != existed
                    || (existed && CloudPayloadChecksum(File.ReadAllText(slotPath, Encoding.UTF8)) != state.CloudHashes[slot - 1]))
                    throw new InvalidOperationException("Local state changed during confirmation; restore cancelled.");
                var backup = existed ? slotPath + ".cloud-backup-" + Guid.NewGuid().ToString("N") : null;
                if (backup != null) File.Copy(slotPath, backup);
                // Persist the intended revision before replacement so a restart can distinguish a restored save from a local edit.
                state.RestoreSlot = slot;
                state.RestoreHash = CloudPayloadChecksum(JsonUtility.ToJson(data, true));
                state.RestoreRevision = revision;
                Persist();
                new JsonFileProgressionPersistence(slotPath).Save(data);
                if (active && !game.TryReloadProgression(SaveSlotStorage.CreatePersistence(root, slot)))
                {
                    var rollback = slotPath + ".rollback-" + Guid.NewGuid().ToString("N");
                    try { File.Copy(backup, rollback); File.Replace(rollback, slotPath, null); }
                    finally { if (File.Exists(rollback)) File.Delete(rollback); }
                    game.TryReloadProgression(SaveSlotStorage.CreatePersistence(root, slot));
                    throw new InvalidOperationException("The downloaded save could not be loaded; the original local save was restored.");
                }
                restored = true;
                FinishRestoreIntent(true);
                Persist();
                Debug.Log("[Cloud Save] Restore successful (slot " + slot + ")");
                return true;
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
