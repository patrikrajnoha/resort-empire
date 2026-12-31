using System;
using System.Collections.Generic;

namespace ResortEmpire.Gameplay.Vip
{
    public enum VipVisitStatus
    {
        /// <summary>No VIP visit is offered or running.</summary>
        None = 0,
        /// <summary>Offered to the player. Waiting for Accept, Maybe later or Decline.</summary>
        Available = 1,
        /// <summary>The player chose Maybe later. The offer returns after the configured number of waves.</summary>
        Postponed = 2,
        /// <summary>Accepted. The VIP arrives when the arrival notice runs out.</summary>
        Arriving = 3,
        /// <summary>The VIP is on the Request Board and requests can be processed.</summary>
        Active = 4,
        /// <summary>The visit has ended and its result is waiting to be closed.</summary>
        Completed = 5
    }

    public enum VipVisitOutcome
    {
        Unset = 0,
        Declined = 1,
        Expired = 2,
        Completed = 3,
        /// <summary>The saved visit no longer matched the VIP content (for example, request ids changed) and was closed without a result.</summary>
        ContentChanged = 4
    }

    public enum VipVisitEndReason
    {
        None = 0,
        /// <summary>The player ended the visit.</summary>
        Finished = 1,
        /// <summary>The visit duration ran out.</summary>
        TimeExpired = 2
    }

    /// <summary>
    /// Saved VIP lifecycle state. Every field defaults to "nothing has happened yet", so saves
    /// written before VIP visits existed load as a fresh VIP state.
    /// </summary>
    [Serializable]
    public sealed class VipVisitSaveData
    {
        /// <summary>The number of visits created so far. Each visit's id uses its creation number.</summary>
        public int VisitsCreated;
        /// <summary>Position of the next guest in <see cref="VipVisitRules.GuestOrder"/>.</summary>
        public int GuestOrderIndex;
        /// <summary>The earliest claimed-wave count for the next offer.</summary>
        public int NextOfferWave;
        public VipVisitData Current = new VipVisitData();
        public List<VipVisitRecord> History = new List<VipVisitRecord>();

        public VipVisitSaveData Copy()
        {
            var copy = (VipVisitSaveData)MemberwiseClone();
            copy.Current = Current?.Copy();
            copy.History = History == null ? null : History.ConvertAll(record => record?.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class VipVisitData
    {
        public string VisitId;
        public int Number;
        public VipGuestType GuestType;
        public VipVisitStatus Status;
        /// <summary>Claimed waves when the visit last became available. Used for expiry.</summary>
        public int OfferedAtWave;
        /// <summary>Claimed waves at which a postponed visit is offered again.</summary>
        public int AvailableAgainAtWave;
        public double ArrivalElapsed;
        public double VisitElapsed;
        /// <summary>One entry per configured request. Empty until the visit is accepted.</summary>
        public VipRequestProgressData[] Requests = Array.Empty<VipRequestProgressData>();
        public VipVisitEndReason EndReason;

        public VipVisitData Copy()
        {
            var copy = (VipVisitData)MemberwiseClone();
            copy.Requests = Requests == null ? null : Array.ConvertAll(Requests, request => request?.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class VipRequestProgressData
    {
        public string RequestId;
        /// <summary>The request's Materials were paid with Fix. Saved with the Materials deduction, so a Fix is never charged twice.</summary>
        public bool Fixed;
        public bool InProgress;
        /// <summary>Processing time left while <see cref="InProgress"/>. 0 otherwise.</summary>
        public double RemainingSeconds;
        /// <summary>Energy Speed Up was used. Each request can be sped up once.</summary>
        public bool SpedUp;
        /// <summary>The quality cap when the request started. It is final for that service run. 0 until started.</summary>
        public double QualityCap;
        public bool Completed;
        /// <summary>The achieved quality in [0, 1]. Always 0 for an unfinished request.</summary>
        public double Quality;

        public VipRequestProgressData Copy() => (VipRequestProgressData)MemberwiseClone();
    }

    /// <summary>A closed visit. Its id can never be offered, accepted or completed again.</summary>
    [Serializable]
    public sealed class VipVisitRecord
    {
        public string VisitId;
        public VipGuestType GuestType;
        public VipVisitOutcome Outcome;

        public VipVisitRecord Copy() => (VipVisitRecord)MemberwiseClone();
    }
}
