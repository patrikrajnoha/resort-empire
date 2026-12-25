using System;
using System.IO;
using System.Threading.Tasks;
using Firebase.Firestore;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class FirebaseTrackingService
    {
        internal sealed class CloudRecoveryTicket
        {
            internal int Slot, ActiveSlot;
            internal string Root, Local, LocalRevision, Acknowledged;
            internal CloudCheckpoint Head;
            internal bool IsIdentical, NeedsPublication;
        }

        private DocumentReference CloudSlot(string uid, int slot) =>
            Firestore.Collection("players").Document(uid).Collection("saves").Document("slot-" + slot);

        internal async Task<CloudRecoveryTicket> PrepareCloudRecoveryAsync(int slot,
            ProgressionConfig configuration, Func<bool> menuIsOpen)
        {
            if (!CanStartCloudRecovery(slot) || configuration == null || !menuIsOpen())
            {
                LastCloudError = "Cloud saves are unavailable or busy. Continue from the local slot.";
                return null;
            }

            var uid = identity.AuthenticatedUid;
            var root = ResortSaveLocation.Root;
            var slotPath = SaveSlotStorage.GetSlotPath(root, slot);
            var activeSlot = SaveSlotStorage.GetActiveSlot(root);
            LastCloudError = null;
            try
            {
                ScanCloudSlots();
                cloudOperation = true;
                var index = slot - 1;
                var local = CloudSaveProtocol.ReadLocal(slotPath);
                var localRevision = state.CloudRevisions[index];
                var acknowledged = state.CloudAcknowledged[index];
                var head = ReadCloudCheckpoint(await CloudSlot(uid, slot).GetSnapshotAsync(Source.Server), uid, slot);
                if (head == null) throw new InvalidDataException("This cloud save is missing. Local progress was kept.");
                CheckRecoveryContext(uid, root, activeSlot, menuIsOpen);
                if (outboxWritePending || !CloudSaveProtocol.LocalMatches(slotPath, local))
                    throw new InvalidOperationException("The local checkpoint changed. Review the slot again.");
                if (local == null && SaveSlotStorage.GetSnapshotPath(root, slot) != slotPath)
                    throw new InvalidOperationException("Load the legacy local save once before using cloud recovery.");

                var ticket = new CloudRecoveryTicket { Slot = slot, Root = root, ActiveSlot = activeSlot,
                    Local = local, LocalRevision = localRevision, Acknowledged = acknowledged, Head = head };
                if (head.Deleted)
                {
                    if (local == null)
                        throw new InvalidOperationException("The cloud save was deleted. There is no local save to publish.");
                    var checkpoint = JsonFileProgressionPersistence.Deserialize(local);
                    ValidateCloudPayload(local, CloudPayloadChecksum(local), checkpoint.ProfileId, configuration);
                    if (!CanPublishAfterTombstone(head, checkpoint.ProfileId, acknowledged))
                        throw new InvalidOperationException("The deleted cloud save does not match this local profile.");
                    if (HasRetainedCloudProgress(slot))
                        throw new InvalidOperationException("The slot still has a retained conflicting checkpoint. Local progress remains available offline.");
                    ticket.NeedsPublication = true;
                }
                else
                {
                    ValidateCloudPayload(head.Payload, head.Hash, head.Profile, configuration);
                    if (state.CloudPending.Exists(item => item.Slot == slot))
                        throw new InvalidOperationException("Slot " + slot + " has pending changes or a cloud conflict. Local progress remains available offline.");
                    if (local == null)
                    {
                        if (state.CloudSeen[index] || !string.IsNullOrEmpty(localRevision))
                            throw new InvalidOperationException("The local slot was deleted or has unresolved history.");
                    }
                    else
                    {
                        var localData = JsonFileProgressionPersistence.Deserialize(local);
                        if (!IsExistingRestoreLineageSafe(localData.ProfileId, head.Profile, CloudPayloadChecksum(local),
                            state.CloudHashes[index], acknowledged, localRevision, head.Revision, head.Parent))
                            throw new InvalidOperationException("Slot " + slot + " has uncertain revision history. Local progress remains available offline.");
                        ticket.IsIdentical = CloudSaveProtocol.Equivalent(head, local, localData.ProfileId, configuration);
                    }
                }
                return ticket;
            }
            catch (Exception exception)
            {
                LastCloudError = exception.Message;
                return null;
            }
            finally { cloudOperation = false; }
        }

        internal static bool CanPublishAfterTombstone(CloudCheckpoint head, string profile, string acknowledged) =>
            head != null && head.Deleted && !string.IsNullOrEmpty(profile)
            && (head.Profile == profile || (head.Profile == ""
                && !string.IsNullOrEmpty(acknowledged) && (acknowledged == head.Parent || acknowledged == head.Revision)));

        internal Task<bool> ApplyPreparedCloudRecoveryAsync(CloudRecoveryTicket ticket, ProgressionConfig configuration,
            Func<bool> menuIsOpen) => ticket.NeedsPublication
                ? QueueConfirmedTombstonePublication(ticket, configuration, menuIsOpen)
                : DownloadCloudSlot(ticket.Slot, true, true, configuration.Copy(), menuIsOpen, ticket);

        private async Task<bool> QueueConfirmedTombstonePublication(CloudRecoveryTicket ticket,
            ProgressionConfig configuration, Func<bool> menuIsOpen)
        {
            if (!CanStartCloudRecovery(ticket.Slot))
            {
                LastCloudError = "Cloud saves are unavailable or busy. Continue from the local slot.";
                return false;
            }

            var uid = identity.AuthenticatedUid;
            var slotPath = SaveSlotStorage.GetSlotPath(ticket.Root, ticket.Slot);
            var index = ticket.Slot - 1;
            cloudOperation = true;
            LastCloudError = null;
            try
            {
                CheckRecoveryContext(uid, ticket.Root, ticket.ActiveSlot, menuIsOpen);
                var head = ReadCloudCheckpoint(await CloudSlot(uid, ticket.Slot).GetSnapshotAsync(Source.Server), uid, ticket.Slot);
                CheckRecoveryContext(uid, ticket.Root, ticket.ActiveSlot, menuIsOpen);
                RequireTicket(ticket, head, slotPath);
                var data = JsonFileProgressionPersistence.Deserialize(ticket.Local);
                var hash = CloudPayloadChecksum(ticket.Local);
                ValidateCloudPayload(ticket.Local, hash, data.ProfileId, configuration);
                if (HasRetainedCloudProgress(ticket.Slot) || !CanPublishAfterTombstone(head, data.ProfileId, ticket.Acknowledged))
                    throw new InvalidOperationException("The cloud tombstone no longer matches this profile.");

                var item = new CloudItem { Slot = ticket.Slot, Revision = Guid.NewGuid().ToString("N"),
                    Parent = head.Revision, Hash = hash, Payload = ticket.Local, ProfileId = data.ProfileId,
                    ConfirmedTombstone = true, RetainedRemote = head };
                // Replace pending upload attempts for this slot with the explicitly confirmed complete local checkpoint.
                // The raw local checkpoint and the remote tombstone stay in place until the transaction succeeds.
                state.CloudPending.RemoveAll(entry => entry.Slot == ticket.Slot);
                state.CloudPending.Add(item);
                state.CloudHashes[index] = hash;
                state.CloudRevisions[index] = item.Revision;
                state.CloudProfiles[index] = item.ProfileId;
                state.CloudSeen[index] = true;
                Persist();
                nextSend = 0f;
                return true;
            }
            catch (Exception exception)
            {
                LastCloudError = exception.Message;
                return false;
            }
            finally { cloudOperation = false; }
        }

        private bool HasRetainedCloudProgress(int slot) => state.CloudPending.Exists(item => item.Slot == slot
            && item.Conflicted && item.RetainedRemote != null && !item.RetainedRemote.Deleted);

        private bool CanStartCloudRecovery(int slot) => slot >= 1 && slot <= SaveSlotStorage.SlotCount
            && state != null && state.RestoreSlot == 0 && !blocked && !outboxWritePending && !cloudOperation && !sending
            && identity != null && !string.IsNullOrEmpty(identity.AuthenticatedUid) && state.Owner == identity.AuthenticatedUid;

        private void CheckRecoveryContext(string uid, string root, int activeSlot, Func<bool> allowed)
        {
            if (identity.AuthenticatedUid != uid || state.Owner != uid || ResortSaveLocation.Root != root
                || SaveSlotStorage.GetActiveSlot(root) != activeSlot || outboxWritePending || !allowed())
                throw new InvalidOperationException("The active slot or player session changed. Review the slot again.");
        }

        private void RequireTicket(CloudRecoveryTicket ticket, CloudCheckpoint remote, string path)
        {
            var index = ticket.Slot - 1;
            if (state.CloudRevisions[index] != ticket.LocalRevision || state.CloudAcknowledged[index] != ticket.Acknowledged)
                throw new InvalidOperationException("Cloud synchronization changed. Review the slot again.");
            CloudSaveProtocol.RequireUnchanged(ticket.Head, remote, path, ticket.Local);
        }
    }
}
