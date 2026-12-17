using System;
using System.Linq;

namespace ResortEmpire.Gameplay.Vip
{
    /// <summary>
    /// When VIP visits are offered, how long Maybe later postpones them, and when an unanswered offer
    /// expires. All timing is counted in claimed regular waves. Time away from the game therefore
    /// never makes an offer expire.
    /// </summary>
    [Serializable]
    public sealed class VipVisitRules
    {
        /// <summary>Claimed waves needed before the first VIP offer.</summary>
        public int FirstOfferAfterWave;
        /// <summary>Claimed waves between the end of one visit (declined, expired or result closed) and the next offer.</summary>
        public int WavesBetweenVisits;
        /// <summary>Claimed waves before a postponed (Maybe later) offer becomes available again. At least 1.</summary>
        public int PostponeWaves;
        /// <summary>Claimed waves an offer stays available before it expires. 0 means it never expires.</summary>
        public int OfferExpiresAfterWaves;
        /// <summary>The order in which VIP types are offered. The sequence repeats.</summary>
        public VipGuestType[] GuestOrder;

        public VipVisitRules Copy()
        {
            var copy = (VipVisitRules)MemberwiseClone();
            copy.GuestOrder = (VipGuestType[])GuestOrder?.Clone();
            return copy;
        }

        /// <summary>Throws <see cref="ArgumentException"/> when a rule is missing or out of range.</summary>
        public void Validate(VipContentConfig content)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            Require(FirstOfferAfterWave >= 0, "The first VIP offer wave cannot be negative.");
            Require(WavesBetweenVisits >= 0, "Waves between VIP visits cannot be negative.");
            Require(PostponeWaves >= 1, "Maybe later must postpone a VIP offer by at least one wave.");
            Require(OfferExpiresAfterWaves >= 0, "VIP offer expiry cannot be negative.");
            Require(GuestOrder != null && GuestOrder.Length > 0, "The VIP guest order is empty.");
            Require(GuestOrder.All(type => type != VipGuestType.Unset && content.Guests.Any(guest => guest.Type == type)),
                "The VIP guest order references a VIP type without a configuration.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new ArgumentException(message);
        }
    }
}
