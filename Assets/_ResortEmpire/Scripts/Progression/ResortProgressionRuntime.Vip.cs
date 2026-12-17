using System;
using ResortEmpire.Gameplay.Vip;

namespace ResortEmpire.Gameplay.Progression
{
    /// <summary>
    /// Optional VIP visits run next to the regular wave state machine. VIP commands never change the
    /// game phase, the active wave, resources or Workers. They only save the VIP state. Between waves it
    /// goes into a normal checkpoint. During an active wave it goes into the active-wave checkpoint, so
    /// the wave is not reset.
    /// </summary>
    public sealed partial class ResortProgressionRuntime
    {
        private VipVisitManager vip;
        private bool vipUnsaved;

        public bool IsVipEnabled => vip != null;
        /// <summary>The current VIP visit for the Home screen, S6, S7 and S8, or null.</summary>
        public VipVisitSnapshot CurrentVipVisit => vip?.Current;
        /// <summary>The final data of a completed visit, for VIP evaluation, or null.</summary>
        public VipVisitResult CurrentVipResult => vip?.Result;

        /// <summary>Raised after the VIP visit status changes. The value is null when no visit remains.</summary>
        public event Action<VipVisitSnapshot> VipVisitChanged;
        /// <summary>Raised once when a visit completes. Not raised again when a completed visit is restored.</summary>
        public event Action<VipVisitResult> VipVisitCompleted;

        public bool TryAcceptVipVisit(string visitId) => VipCommand(() => vip.TryAccept(visitId));
        public bool TryPostponeVipVisit(string visitId) => VipCommand(() => vip.TryPostpone(visitId, ClaimedWaves));
        public bool TryDeclineVipVisit(string visitId) => VipCommand(() => vip.TryDecline(visitId, ClaimedWaves));
        public bool TryFinishVipVisit(string visitId) => VipCommand(() => vip.TryFinish(visitId));
        public bool TryCloseVipResult(string visitId) => VipCommand(() => vip.TryCloseResult(visitId, ClaimedWaves));

        /// <summary>For VIP request processing: records a finished request with its quality in [0, 1].</summary>
        public bool TryRecordVipRequestCompleted(string visitId, string requestId, double quality) =>
            VipCommand(() => vip.TryRecordRequestCompleted(visitId, requestId, quality));

        /// <summary>
        /// Moves the VIP arrival and visit timers forward. Status changes are saved right away. If saving
        /// fails, the change stays in memory and is saved with the next checkpoint.
        /// </summary>
        public void AdvanceVip(double elapsedSeconds)
        {
            if (vip == null || executing) return;
            var before = vip.Status;
            if (!vip.Advance(elapsedSeconds)) return;
            executing = true;
            try
            {
                LastCommandError = null;
                if (!PersistVipState()) vipUnsaved = true;
            }
            finally { executing = false; }
            PublishVipChange(before);
        }

        private void InitializeVip(VipContentConfig content, VipVisitRules rules)
        {
            if (content == null || rules == null) return;
            vip = new VipVisitManager(content, rules, checkpoint.ProfileId, checkpoint.Vip);
            vip.RefreshAvailability(checkpoint.ClaimedWaves);
            checkpoint.Vip = vip.Capture();
        }

        /// <summary>Applies VIP availability for the claimed-wave count in <paramref name="next"/>. Returns the prior state for rollback.</summary>
        private VipVisitSaveData PrepareVipAvailability(ProgressionSaveData next, out bool changed)
        {
            changed = false;
            if (vip == null) return null;
            var before = vip.Capture();
            changed = vip.RefreshAvailability(next.ClaimedWaves);
            next.Vip = vip.Capture();
            return before;
        }

        private bool VipCommand(Func<bool> change) => Execute(() =>
        {
            if (vip == null) return Reject("VIP visits are not configured.");
            var before = vip.Capture();
            var status = vip.Status;
            if (!change()) return Reject(vip.LastError);
            if (!PersistVipState())
            {
                vip.Restore(before);
                return false;
            }
            PublishVipChange(status);
            return true;
        });

        private bool PersistVipState()
        {
            if (IsCheckpointPhase(State.CurrentState)) return Commit(CaptureCheckpoint());
            if (IsActiveWavePhase && Waves.IsConfigurationStable) return SaveActiveWave(CaptureCheckpoint(), Waves.CaptureActiveWave());
            // During wave transitions, the next checkpoint or active-wave autosave includes the VIP state.
            vipUnsaved = true;
            return true;
        }

        private void PublishVipChange(VipVisitStatus before)
        {
            Publish(VipVisitChanged, CurrentVipVisit);
            if (before != VipVisitStatus.Completed && vip.Status == VipVisitStatus.Completed)
                Publish(VipVisitCompleted, CurrentVipResult);
        }
    }
}
