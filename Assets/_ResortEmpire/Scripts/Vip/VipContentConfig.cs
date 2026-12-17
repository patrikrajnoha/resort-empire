using System;
using System.Collections.Generic;
using System.Linq;

namespace ResortEmpire.Gameplay.Vip
{
    /// <summary>
    /// One VIP service request. Requirements come in three separate groups:
    /// the venue and staff roster set the quality cap, Materials are consumed, and decor must be present.
    /// No field assigns a Worker, because VIP requests never use Worker allocation.
    /// </summary>
    [Serializable]
    public sealed class VipRequestDefinition
    {
        /// <summary>Unique within its VIP guest.</summary>
        public string Id;
        public string Title;
        public string Description;
        public VipRequestKind Kind;

        /// <summary>The building or Spa service the request needs.</summary>
        public VipVenue Venue;
        /// <summary>Managers and Specialists the request expects. A missing role caps quality.</summary>
        public VipStaffRole[] RequiredStaff;
        /// <summary>Consumable Materials spent when the request is served. Zero means none.</summary>
        public int MaterialsRequired;
        /// <summary>Decoration content ids that must be placed. Empty means none.</summary>
        public string[] RequiredDecor;

        public double ProcessingSeconds;
        /// <summary>How much this request contributes to the VIP's satisfaction.</summary>
        public double SatisfactionWeight;
        /// <summary>The highest quality (0 to 1] reachable when the venue or roster is not prepared.</summary>
        public double UnpreparedQualityCap;

        public bool IsBonus => Kind == VipRequestKind.Bonus;
        public bool RequiresSpa => VipVenues.IsSpa(Venue);
        public IEnumerable<VipStaffRole> RequiredManagers => Staff(VipStaffCategory.Manager);
        public IEnumerable<VipStaffRole> RequiredSpecialists => Staff(VipStaffCategory.Specialist);

        private IEnumerable<VipStaffRole> Staff(VipStaffCategory category) =>
            (RequiredStaff ?? Array.Empty<VipStaffRole>()).Where(role => VipStaffRoles.CategoryOf(role) == category);

        internal VipRequestDefinition Copy() => new VipRequestDefinition
        {
            Id = Id,
            Title = Title,
            Description = Description,
            Kind = Kind,
            Venue = Venue,
            RequiredStaff = (VipStaffRole[])RequiredStaff.Clone(),
            MaterialsRequired = MaterialsRequired,
            RequiredDecor = (string[])RequiredDecor.Clone(),
            ProcessingSeconds = ProcessingSeconds,
            SatisfactionWeight = SatisfactionWeight,
            UnpreparedQualityCap = UnpreparedQualityCap
        };
    }

    /// <summary>One VIP guest type: display info, difficulty, timing and its four requests.</summary>
    [Serializable]
    public sealed class VipGuestDefinition
    {
        public VipGuestType Type;
        /// <summary>A stable content id, unique across all VIP guests.</summary>
        public string Id;
        public string DisplayName;
        public string Description;
        public string Promise;
        public VipDifficulty Difficulty;

        /// <summary>How long the arrival notice or preview is shown before the VIP arrives.</summary>
        public double ArrivalNoticeSeconds;
        /// <summary>How long the VIP stays on the Request Board.</summary>
        public double VisitDurationSeconds;

        public VipRequestDefinition[] Requests;

        public IEnumerable<VipRequestDefinition> MainRequests => Requests.Where(request => request.Kind == VipRequestKind.Main);
        public VipRequestDefinition BonusRequest => Requests.Single(request => request.IsBonus);
        public bool RequiresSpa => Requests.Any(request => request.RequiresSpa);

        public VipRequestDefinition GetRequest(string requestId) =>
            Requests.FirstOrDefault(request => string.Equals(request.Id, requestId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"VIP '{Id}' has no request '{requestId}'.");

        internal VipGuestDefinition Copy() => new VipGuestDefinition
        {
            Type = Type,
            Id = Id,
            DisplayName = DisplayName,
            Description = Description,
            Promise = Promise,
            Difficulty = Difficulty,
            ArrivalNoticeSeconds = ArrivalNoticeSeconds,
            VisitDurationSeconds = VisitDurationSeconds,
            Requests = Requests.Select(request => request.Copy()).ToArray()
        };
    }

    /// <summary>
    /// The static VIP content: all four guest types and their requests. The data is authored in an asset.
    /// <see cref="Copy"/> validates it and returns an independent runtime copy, so the shared asset is
    /// never modified at runtime.
    /// </summary>
    [Serializable]
    public sealed class VipContentConfig
    {
        public const int MainRequestsPerGuest = 3;
        public const int BonusRequestsPerGuest = 1;
        public const int MinimumSpaGuestTypes = 2;

        /// <summary>True while the values are stand-ins and not approved game content.</summary>
        public bool IsPlaceholderContent;
        public VipGuestDefinition[] Guests;

        public VipGuestDefinition Get(VipGuestType type) =>
            Guests.FirstOrDefault(guest => guest.Type == type)
            ?? throw new KeyNotFoundException($"No VIP definition for {type}.");

        public VipContentConfig Copy()
        {
            Validate();
            return new VipContentConfig
            {
                IsPlaceholderContent = IsPlaceholderContent,
                Guests = Guests.Select(guest => guest.Copy()).ToArray()
            };
        }

        /// <summary>Throws <see cref="ArgumentException"/> on missing, duplicate or out-of-range content.</summary>
        public void Validate()
        {
            Require(Guests != null, "VIP guest definitions are missing.");
            var guestTypes = new HashSet<VipGuestType>();
            var guestIds = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < Guests.Length; index++)
            {
                var guest = Guests[index];
                Require(guest != null, $"VIP guest entry {index} is missing.");
                ValidateGuest(guest, $"VIP guest entry {index}");
                Require(guestTypes.Add(guest.Type), $"VIP type {guest.Type} is defined more than once.");
                Require(guestIds.Add(guest.Id), $"VIP id '{guest.Id}' is used more than once.");
            }

            foreach (VipGuestType type in Enum.GetValues(typeof(VipGuestType)))
                Require(type == VipGuestType.Unset || guestTypes.Contains(type), $"VIP type {type} has no definition.");
            Require(Guests.Count(guest => guest.RequiresSpa) >= MinimumSpaGuestTypes,
                $"At least {MinimumSpaGuestTypes} VIP types must have a Spa request.");
        }

        private static void ValidateGuest(VipGuestDefinition guest, string where)
        {
            Require(Defined(guest.Type) && guest.Type != VipGuestType.Unset, $"{where} has no valid VIP type.");
            where = $"VIP {guest.Type}";
            Require(HasText(guest.Id), $"{where} has no id.");
            Require(HasText(guest.DisplayName), $"{where} has no display name.");
            Require(HasText(guest.Description), $"{where} has no description.");
            Require(Defined(guest.Difficulty) && guest.Difficulty != VipDifficulty.Unset, $"{where} has no valid difficulty.");
            Require(Finite(guest.ArrivalNoticeSeconds) && guest.ArrivalNoticeSeconds >= 0, $"{where} has an invalid arrival notice time.");
            Require(Finite(guest.VisitDurationSeconds) && guest.VisitDurationSeconds > 0, $"{where} needs a positive visit duration.");
            Require(guest.Requests != null, $"{where} has no requests.");

            var requestIds = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < guest.Requests.Length; index++)
            {
                var request = guest.Requests[index];
                Require(request != null, $"{where} request entry {index} is missing.");
                ValidateRequest(request, guest.VisitDurationSeconds, $"{where} request entry {index}");
                Require(requestIds.Add(request.Id), $"{where} uses request id '{request.Id}' more than once.");
            }

            Require(guest.Requests.Count(request => request.Kind == VipRequestKind.Main) == MainRequestsPerGuest,
                $"{where} needs exactly {MainRequestsPerGuest} main requests.");
            Require(guest.Requests.Count(request => request.Kind == VipRequestKind.Bonus) == BonusRequestsPerGuest,
                $"{where} needs exactly {BonusRequestsPerGuest} bonus request.");
        }

        private static void ValidateRequest(VipRequestDefinition request, double visitDuration, string where)
        {
            Require(HasText(request.Id), $"{where} has no id.");
            where = $"{where} '{request.Id}'";
            Require(HasText(request.Title), $"{where} has no title.");
            Require(Defined(request.Kind) && request.Kind != VipRequestKind.Unset, $"{where} is neither main nor bonus.");
            Require(Defined(request.Venue) && request.Venue != VipVenue.Unset, $"{where} has no service venue.");
            Require(request.MaterialsRequired >= 0, $"{where} requires a negative Materials amount.");

            Require(request.RequiredStaff != null, $"{where} has no staff list. Use an empty list when no staff is required.");
            var roles = new HashSet<VipStaffRole>();
            foreach (var role in request.RequiredStaff)
            {
                Require(Defined(role) && role != VipStaffRole.Unset, $"{where} lists an unknown staff role.");
                Require(roles.Add(role), $"{where} lists {role} more than once.");
            }

            Require(request.RequiredDecor != null, $"{where} has no decor list. Use an empty list when no decor is required.");
            var decor = new HashSet<string>(StringComparer.Ordinal);
            foreach (var decorId in request.RequiredDecor)
            {
                Require(HasText(decorId), $"{where} lists an empty decor id.");
                Require(decor.Add(decorId), $"{where} lists decor '{decorId}' more than once.");
            }

            Require(Finite(request.ProcessingSeconds) && request.ProcessingSeconds > 0, $"{where} needs a positive processing time.");
            Require(request.ProcessingSeconds <= visitDuration, $"{where} takes longer than the VIP visit.");
            Require(Finite(request.SatisfactionWeight) && request.SatisfactionWeight > 0, $"{where} needs a positive satisfaction weight.");
            Require(Finite(request.UnpreparedQualityCap) && request.UnpreparedQualityCap > 0 && request.UnpreparedQualityCap <= 1,
                $"{where} needs an unprepared quality cap above 0 and at most 1.");
        }

        private static bool Defined<T>(T value) where T : Enum => Enum.IsDefined(typeof(T), value);
        private static bool HasText(string value) => !string.IsNullOrWhiteSpace(value);
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new ArgumentException(message);
        }
    }
}
