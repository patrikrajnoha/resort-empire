using System;
using ResortEmpire.Gameplay.Vip;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// VIP visit access for the Home screen, VIP Preview (S6), Request Board (S7) and VIP Result (S8).
    /// VIP visits are optional. A missing or invalid VIP configuration disables them and leaves regular
    /// gameplay unaffected.
    /// </summary>
    public sealed partial class ResortGameplayBootstrap
    {
        private VipContentConfig vipContent;
        private VipVisitRules vipRules;

        public bool IsVipEnabled => progression?.IsVipEnabled == true;
        /// <summary>The offered, postponed, arriving, active or completed visit, or null.</summary>
        public VipVisitSnapshot CurrentVipVisit => progression?.CurrentVipVisit;
        public VipVisitResult CurrentVipResult => progression?.CurrentVipResult;
        /// <summary>Readiness and quality limits of the current visit for S6 and S7, or null. Re-read it after resources or buildings change.</summary>
        public VipVisitReadiness CurrentVipReadiness => progression?.EvaluateVipReadiness();

        public event Action<VipVisitSnapshot> VipVisitChanged;
        public event Action<VipVisitResult> VipVisitCompleted;
        /// <summary>Raised once when a VIP request finishes processing. Arguments: the visit id and the request.</summary>
        public event Action<string, VipRequestState> VipRequestCompleted;

        public ResortGameplayCommandResult TryAcceptVipVisit(string visitId) =>
            ProgressionCommand(() => progression.TryAcceptVipVisit(visitId));
        public ResortGameplayCommandResult TryPostponeVipVisit(string visitId) =>
            ProgressionCommand(() => progression.TryPostponeVipVisit(visitId));
        public ResortGameplayCommandResult TryDeclineVipVisit(string visitId) =>
            ProgressionCommand(() => progression.TryDeclineVipVisit(visitId));
        public ResortGameplayCommandResult TryFinishVipVisit(string visitId) =>
            ProgressionCommand(() => progression.TryFinishVipVisit(visitId));
        public ResortGameplayCommandResult TryCloseVipResult(string visitId) =>
            ProgressionCommand(() => progression.TryCloseVipResult(visitId));
        public ResortGameplayCommandResult TryStartVipRequest(string visitId, string requestId) =>
            ProgressionCommand(() => progression.TryStartVipRequest(visitId, requestId));
        public ResortGameplayCommandResult TryServeAllVipRequests(string visitId) =>
            ProgressionCommand(() => progression.TryServeAllVipRequests(visitId));
        public ResortGameplayCommandResult TryFixVipRequest(string visitId, string requestId) =>
            ProgressionCommand(() => progression.TryFixVipRequest(visitId, requestId));
        public ResortGameplayCommandResult TrySpeedUpVipRequest(string visitId, string requestId) =>
            ProgressionCommand(() => progression.TrySpeedUpVipRequest(visitId, requestId));
        /// <summary>The Energy cost of a VIP request Speed Up, or null when the runtime is not configured.</summary>
        public int? VipSpeedUpCost => progression?.VipSpeedUpCost;

        private void ReadVipDependencies(IResortVipDependencySource source)
        {
            vipContent = null;
            vipRules = null;
            var asset = source?.VipConfiguration;
            if (asset == null) return;
            try
            {
                vipContent = asset.CreateRuntimeConfig();
                vipRules = asset.CreateRuntimeVisitRules();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException)
            {
                vipContent = null;
                vipRules = null;
                Debug.LogWarning("[VIP] VIP visits are disabled: " + exception.Message, this);
            }
        }

        private void AdvanceVipVisit(float deltaSeconds)
        {
            // VIP timers stop while the game is paused, suspended or changing scenes.
            if (progression == null || !progression.IsVipEnabled || applicationSuspended || Time.timeScale <= 0f
                || GameSessionNavigator.IsTransitioning || CurrentPhase == GamePhase.WAVE_PAUSED || deltaSeconds <= 0f)
                return;
            progression.AdvanceVip(deltaSeconds);
        }

        private void HandleVipVisitChanged(VipVisitSnapshot visit) => Notify(VipVisitChanged, visit);
        private void HandleVipVisitCompleted(VipVisitResult result) => Notify(VipVisitCompleted, result);
        private void HandleVipRequestCompleted(string visitId, VipRequestState request)
        {
            if (VipRequestCompleted == null) return;
            foreach (Action<string, VipRequestState> handler in VipRequestCompleted.GetInvocationList())
                try { handler(visitId, request); }
                catch (Exception exception) { Debug.LogException(exception, this); }
        }
    }
}
