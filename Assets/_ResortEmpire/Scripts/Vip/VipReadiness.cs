using System;
using System.Collections.Generic;
using System.Linq;

namespace ResortEmpire.Gameplay.Vip
{
    /// <summary>
    /// Request state from readiness. Missing means a consumable is short, so the request cannot be served
    /// until the shortage is resolved. Quality restrictions are tracked separately, so a request can be
    /// Ready and restricted at the same time. In-progress tracking belongs to request processing.
    /// </summary>
    public enum VipRequestReadinessState
    {
        Missing = 0,
        Ready = 1,
        Completed = 2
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
        /// <summary>A requirement the game does not recognize. It always limits quality.</summary>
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
        /// <summary>For example "Spa not built", "Butler not hired" or "Needs 2 more Materials".</summary>
        public string Reason { get; }
        public VipVenue Venue { get; }
        public VipStaffRole Role { get; }
        public string DecorId { get; }
        /// <summary>For Materials: the amount this request needs.</summary>
        public int Required { get; }
        /// <summary>For Materials: the amount still available to this request after earlier requests reserved theirs.</summary>
        public int Available { get; }
        public bool IsConsumable => Kind == VipRequirementKind.Materials || Kind == VipRequirementKind.Decor;
        public override string ToString() => Reason;
    }

    /// <summary>Readiness of one request. Both the Preview (S6) and the Request Board (S7) read this.</summary>
    public sealed class VipRequestReadiness
    {
        internal VipRequestReadiness(VipRequestDefinition definition, VipRequestReadinessState state,
            IReadOnlyList<VipMissingRequirement> shortages, IReadOnlyList<VipMissingRequirement> restrictions, double qualityCap)
        {
            Definition = definition;
            State = state;
            ConsumableShortages = shortages;
            QualityRestrictions = restrictions;
            QualityCap = qualityCap;
        }

        /// <summary>Shared configuration. Treat it as read-only.</summary>
        public VipRequestDefinition Definition { get; }
        public string RequestId => Definition.Id;
        public VipRequestReadinessState State { get; }
        /// <summary>Missing Materials and decor. When not empty, the request is Missing (unless already completed).</summary>
        public IReadOnlyList<VipMissingRequirement> ConsumableShortages { get; }
        /// <summary>Missing buildings, Managers and Specialists, plus unknown requirements. They lower <see cref="QualityCap"/>.</summary>
        public IReadOnlyList<VipMissingRequirement> QualityRestrictions { get; }
        /// <summary>The highest quality (0 to 1) this request can reach with the current resort. 1 means no limit.</summary>
        public double QualityCap { get; }

        public bool IsReady => State == VipRequestReadinessState.Ready;
        public bool IsQualityRestricted => QualityRestrictions.Count > 0;
        public int MaterialsShortage => ConsumableShortages
            .Where(item => item.Kind == VipRequirementKind.Materials).Sum(item => item.Required - item.Available);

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
        public int RestrictedRequestCount => Requests.Count(request => request.State != VipRequestReadinessState.Completed && request.IsQualityRestricted);
        /// <summary>True when every open request is Ready with no quality restriction.</summary>
        public bool IsFullyPrepared => Requests.All(request => request.State == VipRequestReadinessState.Completed
            || (request.IsReady && !request.IsQualityRestricted));

        public VipRequestReadiness Get(string requestId) =>
            Requests.FirstOrDefault(request => string.Equals(request.RequestId, requestId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"VIP '{Guest.Id}' has no request '{requestId}'.");
    }

    /// <summary>
    /// The single readiness rule used before acceptance (S6) and during request management (S7). It only
    /// reads the resort. It never hires staff, buys buildings or spends Materials.
    /// </summary>
    public static class VipReadinessEvaluator
    {
        /// <summary>
        /// Evaluates every request of <paramref name="guest"/>. Materials are reserved in board order for
        /// requests that are not completed, so two requests never count the same Materials.
        /// </summary>
        /// <param name="completedRequestIds">Requests already completed during the visit. They need no consumables.</param>
        public static VipVisitReadiness Evaluate(VipGuestDefinition guest, VipResortState resort,
            IEnumerable<string> completedRequestIds = null)
        {
            if (guest == null) throw new ArgumentNullException(nameof(guest));
            if (resort == null) throw new ArgumentNullException(nameof(resort));
            var completed = new HashSet<string>(completedRequestIds ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var materialsLeft = resort.Materials;
            var requests = new List<VipRequestReadiness>();
            foreach (var request in guest.Requests ?? Array.Empty<VipRequestDefinition>())
            {
                if (request == null) continue;
                var isCompleted = completed.Contains(request.Id);
                var shortages = isCompleted ? new List<VipMissingRequirement>() : Consumables(request, resort, ref materialsLeft);
                var restrictions = Restrictions(request, resort);
                var cap = restrictions.Count == 0 ? 1d : RestrictedCap(request.UnpreparedQualityCap);
                var state = isCompleted ? VipRequestReadinessState.Completed
                    : shortages.Count > 0 ? VipRequestReadinessState.Missing : VipRequestReadinessState.Ready;
                requests.Add(new VipRequestReadiness(request, state, shortages, restrictions, cap));
            }
            return new VipVisitReadiness(guest, requests);
        }

        private static List<VipMissingRequirement> Consumables(VipRequestDefinition request, VipResortState resort, ref int materialsLeft)
        {
            var shortages = new List<VipMissingRequirement>();
            var required = request.MaterialsRequired;
            if (required < 0)
                shortages.Add(new VipMissingRequirement(VipRequirementKind.Unknown, "Invalid Materials requirement"));
            else if (required > 0)
            {
                if (materialsLeft >= required) materialsLeft -= required;
                else shortages.Add(new VipMissingRequirement(VipRequirementKind.Materials,
                    $"Needs {required - materialsLeft} more Materials", required: required, available: materialsLeft));
            }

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
