using System;
using System.Collections.Generic;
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

        /// <summary>The Materials balance. Materials are the only consumable that VIP requests use.</summary>
        public int Materials => (pendingCompletion ?? checkpoint).Materials;

        /// <summary>
        /// What the resort can offer a VIP right now:
        /// owned buildings come from the building system and Materials from the economy.
        /// The game has no Spa ownership, Manager/Specialist roster or decor yet, so those count as missing.
        /// </summary>
        public VipResortState CaptureVipResortState()
        {
            var venues = new List<VipVenue>();
            foreach (var building in Buildings.States)
                if (building.IsOwned) venues.Add(VipVenues.FromWaveBuilding(building.BuildingId));
            // Fill these in when Spa ownership (SCRUM-136), the roster (SCRUM-16) and decor exist.
            return new VipResortState(venues, Array.Empty<VipStaffRole>(), Materials, Array.Empty<string>());
        }

        /// <summary>
        /// Request states (Missing, Ready, In progress, Completed) with shortages and quality limits of the
        /// current visit. S6 reads it before Accept and S7 during the visit. Null when no visit exists.
        /// </summary>
        public VipVisitReadiness EvaluateVipReadiness() => vip?.EvaluateReadiness(CaptureVipResortState());

        /// <summary>The Energy cost of one VIP request Speed Up. It uses the existing Speed Up tuning.</summary>
        public int VipSpeedUpCost => config.EnergyBoostCost;

        /// <summary>Raised after the VIP visit status changes. The value is null when no visit remains.</summary>
        public event Action<VipVisitSnapshot> VipVisitChanged;
        /// <summary>Raised once when a visit completes. Not raised again when a completed visit is restored.</summary>
        public event Action<VipVisitResult> VipVisitCompleted;
        /// <summary>Raised once when a request finishes processing. Arguments: the visit id and the completed request.</summary>
        public event Action<string, VipRequestState> VipRequestCompleted;

        public bool TryAcceptVipVisit(string visitId) => VipCommand(() => vip.TryAccept(visitId));
        public bool TryPostponeVipVisit(string visitId) => VipCommand(() => vip.TryPostpone(visitId, ClaimedWaves));
        public bool TryDeclineVipVisit(string visitId) => VipCommand(() => vip.TryDecline(visitId, ClaimedWaves));
        public bool TryFinishVipVisit(string visitId) => VipCommand(() => vip.TryFinish(visitId));
        public bool TryCloseVipResult(string visitId) => VipCommand(() => vip.TryCloseResult(visitId, ClaimedWaves));

        /// <summary>Starts one Ready request. Missing roster requirements limit its quality but never block it.</summary>
        public bool TryStartVipRequest(string visitId, string requestId) =>
            VipCommand(() => vip.TryStartRequest(visitId, requestId, CaptureVipResortState()));

        /// <summary>Serve All: starts every Ready request with one save. Missing requests are skipped.</summary>
        public bool TryServeAllVipRequests(string visitId) =>
            VipCommand(() => vip.StartReadyRequests(visitId, CaptureVipResortState()) > 0);

        /// <summary>
        /// Fix: pays a Missing request's Materials. The Materials deduction and the fixed request are saved
        /// together. If either fails, nothing changes, so a Fix is never charged twice.
        /// </summary>
        public bool TryFixVipRequest(string visitId, string requestId) => Execute(() =>
        {
            if (vip == null) return Reject("VIP visits are not configured.");
            var before = vip.Capture();
            var status = vip.Status;
            var completed = CompletedVipRequests();
            var materialsBefore = Materials;
            if (!vip.TryFixRequest(visitId, requestId, CaptureVipResortState(), out var cost)) return Reject(vip.LastError);
            if (!SaveVipSpend(before, next => next.Materials -= cost)) return false;
            PublishTransaction(ProgressionTransactionKind.VipRequestFixed, 0, null, Resources, materialsBefore);
            PublishVipChange(status, completed);
            return true;
        });

        /// <summary>Speed Up: spends Energy to shorten an in-progress request, using the existing Speed Up tuning. Once per request.</summary>
        public bool TrySpeedUpVipRequest(string visitId, string requestId) => Execute(() =>
        {
            if (vip == null) return Reject("VIP visits are not configured.");
            if (Resources.Energy < config.EnergyBoostCost) return Reject("Speed Up needs " + config.EnergyBoostCost + " Energy.");
            var before = vip.Capture();
            var status = vip.Status;
            var completed = CompletedVipRequests();
            var resourcesBefore = Resources;
            if (!vip.TrySpeedUpRequest(visitId, requestId, config.EnergyBoostTimeReduction)) return Reject(vip.LastError);
            if (!SaveVipSpend(before, next => next.Energy -= config.EnergyBoostCost)) return false;
            PublishTransaction(ProgressionTransactionKind.VipRequestSpedUp, 0, null, resourcesBefore);
            PublishVipChange(status, completed);
            return true;
        });

        /// <summary>
        /// Moves the VIP arrival and visit timers forward. Status changes are saved right away. If saving
        /// fails, the change stays in memory and is saved with the next checkpoint.
        /// </summary>
        public void AdvanceVip(double elapsedSeconds)
        {
            if (vip == null || executing) return;
            var before = vip.Status;
            var completed = CompletedVipRequests();
            if (!vip.Advance(elapsedSeconds)) return;
            executing = true;
            try
            {
                LastCommandError = null;
                if (!PersistVipState()) vipUnsaved = true;
            }
            finally { executing = false; }
            PublishVipChange(before, completed);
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
            var completed = CompletedVipRequests();
            if (!change()) return Reject(vip.LastError);
            if (!PersistVipState())
            {
                vip.Restore(before);
                return false;
            }
            PublishVipChange(status, completed);
            return true;
        });

        /// <summary>
        /// Saves a VIP change together with a resource deduction. Spending is only allowed when the
        /// checkpoint can be written immediately, so resources and VIP state never disagree.
        /// </summary>
        private bool SaveVipSpend(VipVisitSaveData vipBefore, Action<ProgressionSaveData> spend)
        {
            var next = CaptureCheckpoint();
            spend(next);
            bool saved;
            if (IsCheckpointPhase(State.CurrentState)) saved = Commit(next);
            else if (IsActiveWavePhase && Waves.IsConfigurationStable)
            {
                // Commit publishes resource changes itself. The active-wave save does not.
                saved = SaveActiveWave(next, Waves.CaptureActiveWave());
                if (saved && next.Energy != Resources.Energy)
                {
                    resources.Apply(new ResourceSnapshot(next.Coins, next.Energy, next.ResortValue, next.Reputation));
                    Publish(ResourcesChanged, Resources);
                }
            }
            else saved = Reject("The resort is busy with a wave transition. Try again in a moment.");
            if (!saved) vip.Restore(vipBefore);
            return saved;
        }

        private void Publish<T1, T2>(Action<T1, T2> handlers, T1 first, T2 second)
        {
            if (handlers == null) return;
            foreach (Action<T1, T2> handler in handlers.GetInvocationList())
                try { handler(first, second); }
                catch (Exception exception) { NotificationDiagnostic = exception.Message; }
        }

        private HashSet<string> CompletedVipRequests()
        {
            var completed = new HashSet<string>(StringComparer.Ordinal);
            var visit = vip?.Current;
            if (visit != null)
                foreach (var request in visit.Requests)
                    if (request.Completed) completed.Add(request.Definition.Id);
            return completed;
        }

        private bool PersistVipState()
        {
            if (IsCheckpointPhase(State.CurrentState)) return Commit(CaptureCheckpoint());
            if (IsActiveWavePhase && Waves.IsConfigurationStable) return SaveActiveWave(CaptureCheckpoint(), Waves.CaptureActiveWave());
            // During wave transitions, the next checkpoint or active-wave autosave includes the VIP state.
            vipUnsaved = true;
            return true;
        }

        private void PublishVipChange(VipVisitStatus before, HashSet<string> completedBefore)
        {
            var visit = CurrentVipVisit;
            if (visit != null)
                foreach (var request in visit.Requests)
                    if (request.Completed && !completedBefore.Contains(request.Definition.Id))
                        Publish(VipRequestCompleted, visit.VisitId, request);
            Publish(VipVisitChanged, visit);
            if (before != VipVisitStatus.Completed && vip.Status == VipVisitStatus.Completed)
                Publish(VipVisitCompleted, CurrentVipResult);
        }
    }
}
