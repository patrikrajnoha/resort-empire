using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

[assembly: InternalsVisibleTo("ResortEmpire.Gameplay.EditMode.Tests")]
[assembly: InternalsVisibleTo("ResortEmpire.Gameplay.PlayMode.Tests")]

namespace ResortEmpire.Gameplay.Integration
{
    internal enum CloudUploadDecision { Write, Reconcile, ForgetUnpublished, Divergent, Missing, Deleted }

    [Serializable]
    internal sealed class CloudCheckpoint
    {
        public string Owner, Slot, Revision, Parent, Profile, Hash, Payload, Device;
        public bool Deleted;

        internal bool IsSameHead(CloudCheckpoint other) => other != null
            && Owner == other.Owner && Slot == other.Slot && Revision == other.Revision
            && Parent == other.Parent && Profile == other.Profile && Hash == other.Hash
            && Deleted == other.Deleted && Device == other.Device && Payload == other.Payload;

        internal void ValidateEnvelope(string owner, int slot)
        {
            if (string.IsNullOrEmpty(owner) || Owner != owner || Slot != "slot-" + slot
                || slot < 1 || slot > SaveSlotStorage.SlotCount)
                throw new UnauthorizedAccessException("Cloud checkpoint owner or slot does not match.");
            if (!Guid.TryParseExact(Revision, "N", out _) || !Guid.TryParseExact(Device, "N", out _)
                || (Parent != "" && !Guid.TryParseExact(Parent, "N", out _)) || Parent == Revision)
                throw new InvalidDataException("Cloud revision metadata is invalid.");
            if (Deleted)
            {
                if (Hash != "deleted" || Payload != null || (Profile != "" && !Guid.TryParseExact(Profile, "N", out _)))
                    throw new InvalidDataException("Cloud deletion metadata is invalid.");
                return;
            }

            if (!Guid.TryParseExact(Profile, "N", out _) || string.IsNullOrEmpty(Payload)
                || Encoding.UTF8.GetByteCount(Payload) > FirebaseTrackingService.MaxCloudPayloadBytes
                || FirebaseTrackingService.CloudPayloadChecksum(Payload) != Hash)
                throw new InvalidDataException("Cloud checkpoint metadata or integrity is invalid.");
            var checkpoint = JsonFileProgressionPersistence.Deserialize(Payload);
            if (checkpoint.ProfileId != Profile)
                throw new InvalidDataException("Cloud checkpoint profile does not match its payload.");
        }
    }

    internal static class CloudSaveProtocol
    {
        internal static CloudUploadDecision DecideUpload(CloudCheckpoint remote, string acknowledged,
            string parent, string revision, bool delete, bool equivalent, bool confirmedTombstone)
        {
            if (remote == null)
            {
                if (!confirmedTombstone && string.IsNullOrEmpty(acknowledged) && string.IsNullOrEmpty(parent))
                    return delete ? CloudUploadDecision.ForgetUnpublished : CloudUploadDecision.Write;
                return CloudUploadDecision.Missing;
            }
            if (remote.Revision == revision)
                return equivalent && remote.Deleted == delete ? CloudUploadDecision.Reconcile : CloudUploadDecision.Divergent;
            if (remote.Deleted)
            {
                if (delete && remote.Revision == parent) return CloudUploadDecision.Reconcile;
                return !delete && confirmedTombstone && remote.Revision == parent
                    ? CloudUploadDecision.Write : CloudUploadDecision.Deleted;
            }

            if (confirmedTombstone) return CloudUploadDecision.Divergent;
            if (!delete && equivalent && (remote.Revision == parent
                || (!string.IsNullOrEmpty(parent) && remote.Parent == parent)))
                return CloudUploadDecision.Reconcile;
            return remote.Revision == parent ? CloudUploadDecision.Write : CloudUploadDecision.Divergent;
        }

        internal static bool Equivalent(CloudCheckpoint remote, string payload, string profile,
            ProgressionConfig configuration)
        {
            if (remote.Deleted || remote.Profile != profile || string.IsNullOrEmpty(payload)) return false;
            if (remote.Payload == payload) return true;
            if (configuration == null) return false;

            var remoteData = FirebaseTrackingService.ValidateCloudPayload(remote.Payload, remote.Hash, profile, configuration);
            var local = FirebaseTrackingService.ValidateCloudPayload(payload,
                FirebaseTrackingService.CloudPayloadChecksum(payload), profile, configuration);
            return JsonUtility.ToJson(remoteData) == JsonUtility.ToJson(local);
        }

        internal static string ReadLocal(string path)
        {
            try { return AtomicCheckpointFile.ReadText(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal static bool LocalMatches(string path, string expected) =>
            string.Equals(ReadLocal(path), expected, StringComparison.Ordinal);

        internal static void RequireUnchanged(CloudCheckpoint expected, CloudCheckpoint remote, string path, string local)
        {
            if (!expected.IsSameHead(remote) || !LocalMatches(path, local))
                throw new InvalidOperationException("The cloud or local checkpoint changed. Review the slot again.");
        }
    }
}
