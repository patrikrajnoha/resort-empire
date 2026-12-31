using System;

namespace ResortEmpire.Gameplay.Vip
{
    // Zero is reserved as "Unset" in every VIP enum. A serialized entry whose value was never
    // authored stays at zero, so validation rejects it instead of quietly treating it as valid content.

    /// <summary>The four MVP VIP guest types.</summary>
    public enum VipGuestType
    {
        Unset = 0,
        TravelBlogger = 1,
        WeddingCouple = 2,
        Investor = 3,
        Influencer = 4
    }

    public enum VipDifficulty
    {
        Unset = 0,
        Easy = 1,
        Normal = 2,
        Hard = 3
    }

    /// <summary>Each VIP has three main requests and one bonus request.</summary>
    public enum VipRequestKind
    {
        Unset = 0,
        Main = 1,
        Bonus = 2
    }

    /// <summary>
    /// Where a VIP request is served. The ordinary wave buildings map to <see cref="BuildingId"/>.
    /// Spa is VIP-only, so it lives here and not in <see cref="BuildingId"/>. That keeps it out of
    /// wave needs and Worker slots.
    /// </summary>
    public enum VipVenue
    {
        Unset = 0,
        Reception = 1,
        Restaurant = 2,
        BeachBar = 3,
        Pool = 4,
        Bungalows = 5,
        Spa = 6
    }

    /// <summary>
    /// Roster roles that a VIP request may require. Managers each belong to one ordinary building.
    /// Specialists have no building. Workers are not listed, because VIP requests never use Worker
    /// allocation.
    /// </summary>
    public enum VipStaffRole
    {
        Unset = 0,
        Receptionist = 1,
        Chef = 2,
        Bartender = 3,
        Lifeguard = 4,
        Bellhop = 5,
        Butler = 6,
        Captain = 7
    }

    public enum VipStaffCategory
    {
        Manager = 0,
        Specialist = 1
    }

    public static class VipVenues
    {
        public static bool IsSpa(VipVenue venue) => venue == VipVenue.Spa;

        /// <summary>The VIP venue served by an ordinary wave building.</summary>
        public static VipVenue FromWaveBuilding(BuildingId building) => building switch
        {
            BuildingId.Reception => VipVenue.Reception,
            BuildingId.Restaurant => VipVenue.Restaurant,
            BuildingId.BeachBar => VipVenue.BeachBar,
            BuildingId.Pool => VipVenue.Pool,
            BuildingId.Bungalows => VipVenue.Bungalows,
            _ => VipVenue.Unset
        };

        /// <summary>Maps an ordinary venue to its wave building. Returns false for Spa and Unset.</summary>
        public static bool TryGetWaveBuilding(VipVenue venue, out BuildingId building)
        {
            switch (venue)
            {
                case VipVenue.Reception: building = BuildingId.Reception; return true;
                case VipVenue.Restaurant: building = BuildingId.Restaurant; return true;
                case VipVenue.BeachBar: building = BuildingId.BeachBar; return true;
                case VipVenue.Pool: building = BuildingId.Pool; return true;
                case VipVenue.Bungalows: building = BuildingId.Bungalows; return true;
                default: building = default; return false;
            }
        }
    }

    public static class VipStaffRoles
    {
        public static VipStaffCategory CategoryOf(VipStaffRole role) => role switch
        {
            VipStaffRole.Receptionist or VipStaffRole.Chef or VipStaffRole.Bartender
                or VipStaffRole.Lifeguard or VipStaffRole.Bellhop => VipStaffCategory.Manager,
            VipStaffRole.Butler or VipStaffRole.Captain => VipStaffCategory.Specialist,
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Not a VIP roster role.")
        };

        /// <summary>The ordinary building a Manager belongs to. Returns false for Specialists.</summary>
        public static bool TryGetManagedBuilding(VipStaffRole role, out BuildingId building)
        {
            switch (role)
            {
                case VipStaffRole.Receptionist: building = BuildingId.Reception; return true;
                case VipStaffRole.Chef: building = BuildingId.Restaurant; return true;
                case VipStaffRole.Bartender: building = BuildingId.BeachBar; return true;
                case VipStaffRole.Lifeguard: building = BuildingId.Pool; return true;
                case VipStaffRole.Bellhop: building = BuildingId.Bungalows; return true;
                default: building = default; return false;
            }
        }
    }
}
