using System.Collections.Generic;
using System.Linq;

namespace ResortEmpire.Gameplay.Vip
{
    /// <summary>One request of a visit, with its configuration and processing progress.</summary>
    public readonly struct VipRequestState
    {
        internal VipRequestState(VipRequestDefinition definition, VipRequestProgressData progress)
        {
            Definition = definition;
            Completed = progress?.Completed == true;
            Quality = progress?.Quality ?? 0;
            InProgress = progress?.InProgress == true;
            RemainingSeconds = progress?.RemainingSeconds ?? 0;
            Fixed = progress?.Fixed == true;
            SpedUp = progress?.SpedUp == true;
        }

        /// <summary>Shared configuration. Treat it as read-only.</summary>
        public VipRequestDefinition Definition { get; }
        public bool Completed { get; }
        /// <summary>The quality reached, capped by the readiness at start. 0 until completed.</summary>
        public double Quality { get; }
        public bool InProgress { get; }
        public double RemainingSeconds { get; }
        /// <summary>Processing progress from 0 to 1, for the Request Board.</summary>
        public double Progress => Completed ? 1 : InProgress && Definition.ProcessingSeconds > 0
            ? System.Math.Clamp(1 - RemainingSeconds / Definition.ProcessingSeconds, 0, 1) : 0;
        public bool Fixed { get; }
        public bool SpedUp { get; }
    }

    /// <summary>
    /// What the Home screen, VIP Preview (S6), Request Board (S7) and Result screen (S8) need to know about
    /// the current visit. A new snapshot is created on every query, and it does not change afterwards.
    /// </summary>
    public sealed class VipVisitSnapshot
    {
        internal VipVisitSnapshot(VipVisitData data, VipGuestDefinition guest, int offerExpiresAtWave)
        {
            VisitId = data.VisitId;
            Guest = guest;
            Status = data.Status;
            OfferExpiresAtWave = data.Status == VipVisitStatus.Available ? offerExpiresAtWave : 0;
            AvailableAgainAtWave = data.Status == VipVisitStatus.Postponed ? data.AvailableAgainAtWave : 0;
            ArrivalNoticeSeconds = guest.ArrivalNoticeSeconds;
            VisitDurationSeconds = guest.VisitDurationSeconds;
            ArrivalSecondsRemaining = data.Status <= VipVisitStatus.Arriving
                ? System.Math.Max(0, guest.ArrivalNoticeSeconds - data.ArrivalElapsed) : 0;
            VisitSecondsRemaining = data.Status == VipVisitStatus.Completed
                ? 0 : System.Math.Max(0, guest.VisitDurationSeconds - data.VisitElapsed);
            EndReason = data.EndReason;
            Requests = data.Requests.Length == 0
                ? guest.Requests.Select(request => new VipRequestState(request, null)).ToArray()
                : data.Requests.Select(progress => new VipRequestState(guest.GetRequest(progress.RequestId), progress)).ToArray();
        }

        public string VisitId { get; }
        /// <summary>Shared configuration. Treat it as read-only.</summary>
        public VipGuestDefinition Guest { get; }
        public VipGuestType GuestType => Guest.Type;
        public VipVisitStatus Status { get; }

        /// <summary>The claimed-wave count at which an available offer expires. 0 means it never expires.</summary>
        public int OfferExpiresAtWave { get; }
        /// <summary>The claimed-wave count at which a postponed offer returns.</summary>
        public int AvailableAgainAtWave { get; }

        /// <summary>For the S6 "ARRIVING IN" countdown. Equal to the total notice time until the visit is accepted.</summary>
        public double ArrivalSecondsRemaining { get; }
        public double ArrivalNoticeSeconds { get; }
        public double VisitSecondsRemaining { get; }
        public double VisitDurationSeconds { get; }
        public VipVisitEndReason EndReason { get; }

        /// <summary>All configured requests. Before acceptance, all of them are unfinished.</summary>
        public IReadOnlyList<VipRequestState> Requests { get; }

        public bool CanDecide => Status == VipVisitStatus.Available;
        public bool AcceptsRequestProgress => Status == VipVisitStatus.Active;
    }

    /// <summary>The final data of a completed visit, for the VIP evaluation system and the Result screen (S8).</summary>
    public sealed class VipVisitResult
    {
        internal VipVisitResult(VipVisitSnapshot visit)
        {
            VisitId = visit.VisitId;
            GuestType = visit.GuestType;
            EndReason = visit.EndReason;
            Requests = visit.Requests;
            CompletedMainRequests = visit.Requests.Count(request => request.Completed && !request.Definition.IsBonus);
            BonusCompleted = visit.Requests.Any(request => request.Completed && request.Definition.IsBonus);
        }

        public string VisitId { get; }
        public VipGuestType GuestType { get; }
        public VipVisitEndReason EndReason { get; }
        public IReadOnlyList<VipRequestState> Requests { get; }
        public int CompletedMainRequests { get; }
        public bool BonusCompleted { get; }
        public bool AllRequestsCompleted => Requests.All(request => request.Completed);
    }
}
