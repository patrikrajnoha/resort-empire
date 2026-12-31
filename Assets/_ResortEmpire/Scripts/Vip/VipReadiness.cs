using System;
using System.Collections.Generic;
using System.Linq;

namespace ResortEmpire.Gameplay.Vip
{
    /// <summary>
    /// The processing state of one VIP request. Missing means a consumable has not been provided, so
    /// the request cannot start. Quality restrictions are tracked separately, so a request can be Ready
    /// and restricted at the same time.
    /// </summary>
    public enum VipRequestReadinessState
    {
        Missing = 0,
        Ready = 1,
        Completed = 2,
        InProgress = 3
    }

    public enum VipRequirementKind
    {
        Unset = 0,
        // Consumable requirements: a shortage makes the request Missing.
        Materials = 1,
        Decor = 2,
        // Roster requirements: a gap limits the request's maximum quality.
        Building = 3,
        Manager = 4,
        Specialist = 5,
        /// <summary>A requirement the game does not recognize. It always limits quality, or blocks service when it is consumable.</summary>
        Unknown = 6
    }

    /// <summary>One requirement the resort does not meet, with a reason the player can read.</summary>
    public readonly struct VipMissingRequirement
    {
        internal VipMissingRequirement(VipRequirementKind kind, string reason, VipVenue venue = VipVenue.Unset,
            VipStaffRole role = VipStaffRole.Unset, string decorId = null, int required = 0, int available = 0)
        {
            Kind = kind;
            Reason = reason;
            Venue = venue;
            Role = role;
            DecorId = decorId;
            Required = required;
            Available = available;
        }

        public VipRequirementKind Kind { get; }
        /// <summary>For example "Spa not built", "Butler not hired" or "Needs 2 Materials".</summary>
        public string Reason { get; }
        public VipVenue Venue { get; }
        public VipStaffRole Role { get; }
        public string DecorId { get; }
        /// <summary>For Materials: the amount Fix costs.</summary>
        public int Required { get; }
        /// <summary>For Materials: the current balance.</summary>
        public int Available { get; }
        public bool IsConsumable => Kind == VipRequirementKind.Materials || Kind == VipRequirementKind.Decor;
        public override string ToString() => Reason;
    }

    /// <summary>State and readiness of one request. Both the Preview (S6) and the Request Board (S7) read this.</summary>
    public sealed class VipRequestReadiness
    {
        internal VipRequestReadiness(VipRequestDefinition definition, VipRequestReadinessState state,
            IReadOnlyList<VipMissingRequirement> shortages, IReadOnlyList<VipMissingRequirement> restrictions,
            double qualityCap, int materials)
        {
            Definition = definition;
            State = state;
            ConsumableShortages = shortages;
            QualityRestrictions = restrictions;
            QualityCap = qualityCap;
            FixMaterialsCost = shortages.Where(item => item.Kind == VipRequirementKind.Materials).Sum(item => item.Required);
            CanFix = FixMaterialsCost > 0 && materials >= FixMaterialsCost;
        }

        /// <summary>Shared configuration. Treat it as read-only.</summary>
        public VipRequestDefinition Definition { get; }
        public string RequestId => Definition.Id;
        public VipRequestReadinessState State { get; }
        /// <summary>Materials and decor that have not been provided. When not empty, the request is Missing.</summary>
        public IReadOnlyList<VipMissingRequirement> ConsumableShortages { get; }
        /// <summary>Missing buildings, Managers and Specialists, plus unknown requirements. They lower <see cref="QualityCap"/>.</summary>
        public IReadOnlyList<VipMissingRequirement> QualityRestrictions { get; }
        /// <summary>
        /// The highest quality (0 to 1) this request can reach. It is locked when the request starts. Before
        /// that, it follows the current resort. 1 means no limit.
        /// </summary>
        public double QualityCap { get; }
        /// <summary>The Materials a Fix costs. 0 when there is nothing to fix with Materials.</summary>
        public int FixMaterialsCost { get; }
        /// <summary>True when Fix is possible and affordable. Decor, buildings and staff cannot be fixed with Materials.</summary>
        public bool CanFix { get; }

        public bool IsReady => State == VipRequestReadinessState.Ready;
        public bool IsQualityRestricted => QualityRestrictions.Count > 0;

        public IEnumerable<VipVenue> MissingVenues => QualityRestrictions.Where(item => item.Kind == VipRequirementKind.Building).Select(item => item.Venue);
        public IEnumerable<VipStaffRole> MissingManagers => QualityRestrictions.Where(item => item.Kind == VipRequirementKind.Manager).Select(item => item.Role);
        public IEnumerable<VipStaffRole> MissingSpecialists => QualityRestrictions.Where(item => item.Kind == VipRequirementKind.Specialist).Select(item => item.Role);

        /// <summary>Player-facing shortage text, or an empty string.</summary>
        public string ShortageSummary => string.Join(", ", ConsumableShortages.Select(item => item.Reason));
        /// <summary>Player-facing restriction text, or an empty string.</summary>
        public string RestrictionSummary => string.Join(", ", QualityRestrictions.Select(item => item.Reason));
    }

    /// <summary>Readiness of all requests of one VIP visit.</summary>
    public sealed class VipVisitReadiness
    {
        internal VipVisitReadiness(VipGuestDefinition guest, IReadOnlyList<VipRequestReadiness> requests)
        {
            Guest = guest;
            Requests = requests;
        }

        /// <summary>Shared configuration. Treat it as read-only.</summary>
        public VipGuestDefinition Guest { get; }
        public VipGuestType GuestType => Guest.Type;
        public IReadOnlyList<VipRequestReadiness> Requests { get; }

        public int MissingRequestCount => Requests.Count(request => request.State == VipRequestReadinessState.Missing);
        public int ReadyRequestCount => Requests.Count(request => request.IsReady);
        public int RestrictedRequestCount => Requests.Count(request => request.State != VipRequestReadinessState.Completed && request.IsQualityRestricted);
        /// <summary>True when every request that has not started is Ready with no quality restriction.</summary>
        public bool IsFullyPrepared => Requests.All(request => request.State == VipRequestReadinessState.Completed
            || request.State == VipRequestReadinessState.InProgress || (request.IsReady && !request.IsQualityRestricted));

        public VipRequestReadiness Get(string requestId) =>
            Requests.FirstOrDefault(request => string.Equals(request.RequestId, requestId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"VIP '{Guest.Id}' has no request '{requestId}'.");
    }

    /// <summary>
    /// The single readiness rule, used before acceptance (S6) and during request management (S7). It only
    /// reads the resort. It never hires staff, buys buildings or spends Materials.
    /// </summary>
    public static class VipReadinessEvaluator
    {
        /// <summary>
        /// Evaluates every request of <paramref name="guest"/>. A request that needs Materials stays Missing
        /// until the player pays for it with Fix. Materials are never taken automatically.
        /// </summary>
        /// <param name="progress">Saved progress of an accepted visit (fixed, in progress, completed). Null before acceptance.</param>
        public static VipVisitReadiness Evaluate(VipGuestDefinition guest, VipResortState resort,
            IEnumerable<VipRequestProgressData> progress = null)
        {
            if (guest == null) throw new ArgumentNullException(nameof(guest));
            if (resort == null) throw new ArgumentNullException(nameof(resort));
            var progressById = (progress ?? Enumerable.Empty<VipRequestProgressData>())
                .Where(item => item != null && item.RequestId != null)
                .GroupBy(item => item.RequestId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            var requests = new List<VipRequestReadiness>();
            foreach (var request in guest.Requests ?? Array.Empty<VipRequestDefinition>())
            {
                if (request == null) continue;
                progressById.TryGetValue(request.Id ?? string.Empty, out var saved);
                var started = saved != null && (saved.Completed || saved.InProgress);
                var shortages = started ? new List<VipMissingRequirement>() : Consumables(request, resort, saved?.Fixed == true);
                var restrictions = Restrictions(request, resort);
                var cap = started ? saved.QualityCap : restrictions.Count == 0 ? 1d : RestrictedCap(request.UnpreparedQualityCap);
                var state = saved?.Completed == true ? VipRequestReadinessState.Completed
                    : saved?.InProgress == true ? VipRequestReadinessState.InProgress
                    : shortages.Count > 0 ? VipRequestReadinessState.Missing : VipRequestReadinessState.Ready;
                requests.Add(new VipRequestReadiness(request, state, shortages, restrictions, cap, resort.Materials));
            }
            return new VipVisitReadiness(guest, requests);
        }

        private static List<VipMissingRequirement> Consumables(VipRequestDefinition request, VipResortState resort, bool isFixed)
        {
            var shortages = new List<VipMissingRequirement>();
            var required = request.MaterialsRequired;
            if (required < 0)
                shortages.Add(new VipMissingRequirement(VipRequirementKind.Unknown, "Invalid Materials requirement"));
            else if (required > 0 && !isFixed)
                shortages.Add(new VipMissingRequirement(VipRequirementKind.Materials,
                    resort.Materials >= required ? $"Needs {required} Materials" : $"Needs {required} Materials (you have {resort.Materials})",
                    required: required, available: resort.Materials));

            if (request.RequiredDecor == null)
                shortages.Add(new VipMissingRequirement(VipRequirementKind.Unknown, "Decor requirements unavailable"));
            else
                foreach (var decorId in request.RequiredDecor)
                    if (!resort.HasDecor(decorId))
                        shortages.Add(new VipMissingRequirement(VipRequirementKind.Decor,
                            string.IsNullOrWhiteSpace(decorId) ? "Unknown decor missing" : $"Decor '{decorId}' not placed", decorId: decorId));
            return shortages;
        }

        private static List<VipMissingRequirement> Restrictions(VipRequestDefinition request, VipResortState resort)
        {
            var restrictions = new List<VipMissingRequirement>();
            if (request.Venue == VipVenue.Unset || !Enum.IsDefined(typeof(VipVenue), request.Venue))
                restrictions.Add(new VipMissingRequirement(VipRequirementKind.Unknown, "Unknown service venue"));
            else if (!resort.HasVenue(request.Venue))
                restrictions.Add(new VipMissingRequirement(VipRequirementKind.Building, $"{VenueName(request.Venue)} not built", venue: request.Venue));

            if (request.RequiredStaff == null)
            {
                restrictions.Add(new VipMissingRequirement(VipRequirementKind.Unknown, "Staff requirements unavailable"));
                return restrictions;
            }
            foreach (var role in request.RequiredStaff)
            {
                if (role == VipStaffRole.Unset || !Enum.IsDefined(typeof(VipStaffRole), role))
                    restrictions.Add(new VipMissingRequirement(VipRequirementKind.Unknown, "Unknown staff requirement"));
                else if (!resort.HasStaff(role))
                    restrictions.Add(new VipMissingRequirement(
                        VipStaffRoles.CategoryOf(role) == VipStaffCategory.Manager ? VipRequirementKind.Manager : VipRequirementKind.Specialist,
                        $"{role} not hired", role: role));
            }
            return restrictions;
        }

        /// <summary>An invalid configured cap gives 0, never full quality.</summary>
        private static double RestrictedCap(double cap) =>
            double.IsNaN(cap) || double.IsInfinity(cap) || cap <= 0 || cap > 1 ? 0d : cap;

        public static string VenueName(VipVenue venue) => venue switch
        {
            VipVenue.Reception => "Reception",
            VipVenue.Restaurant => "Restaurant",
            VipVenue.BeachBar => "Beach Bar",
            VipVenue.Pool => "Pool",
            VipVenue.Bungalows => "Bungalows",
            VipVenue.Spa => "Spa",
            _ => "Unknown venue"
        };
    }
}
