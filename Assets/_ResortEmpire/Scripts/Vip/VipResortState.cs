using System;
using System.Collections.Generic;
using System.Linq;

namespace ResortEmpire.Gameplay.Vip
{
    /// <summary>
    /// What the resort has right now, as read from the existing building, staff and economy systems.
    /// Something that is not listed counts as missing. An unknown requirement therefore never
    /// grants full quality.
    /// </summary>
    public sealed class VipResortState
    {
        private readonly HashSet<VipVenue> venues;
        private readonly HashSet<VipStaffRole> staff;
        private readonly HashSet<string> decor;

        public VipResortState(IEnumerable<VipVenue> availableVenues, IEnumerable<VipStaffRole> hiredStaff,
            int materials, IEnumerable<string> placedDecor = null)
        {
            if (materials < 0) throw new ArgumentOutOfRangeException(nameof(materials), "Materials cannot be negative.");
            venues = new HashSet<VipVenue>((availableVenues ?? Enumerable.Empty<VipVenue>()).Where(venue => venue != VipVenue.Unset));
            staff = new HashSet<VipStaffRole>((hiredStaff ?? Enumerable.Empty<VipStaffRole>()).Where(role => role != VipStaffRole.Unset));
            decor = new HashSet<string>((placedDecor ?? Enumerable.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.Ordinal);
            Materials = materials;
        }

        /// <summary>The Materials balance from the economy. Materials are the only consumable currency.</summary>
        public int Materials { get; }

        public bool HasVenue(VipVenue venue) => venue != VipVenue.Unset && venues.Contains(venue);
        public bool HasStaff(VipStaffRole role) => role != VipStaffRole.Unset && staff.Contains(role);
        public bool HasDecor(string decorId) => !string.IsNullOrWhiteSpace(decorId) && decor.Contains(decorId);

        /// <summary>The same resort with a different Materials balance. Useful to preview the result of a Fix.</summary>
        public VipResortState WithMaterials(int materials) => new VipResortState(venues, staff, materials, decor);
    }
}
