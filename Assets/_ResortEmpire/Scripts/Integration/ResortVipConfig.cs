using ResortEmpire.Gameplay.Vip;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Asset holding the static VIP guest and request content and the visit timing rules. Preview, Request
    /// Board and result systems read validated copies from it and never the asset itself.
    /// </summary>
    [CreateAssetMenu(menuName = "Resort Empire/VIP Guest Configuration")]
    public sealed class ResortVipConfig : ScriptableObject
    {
        [Tooltip("Set IsPlaceholderContent until the approved VIP content tables replace the values.")]
        [SerializeField] private VipContentConfig content;
        [Tooltip("When VIP visits are offered, postponed and expired. Counted in claimed waves.")]
        [SerializeField] private VipVisitRules visitRules;

        public VipContentConfig CreateRuntimeConfig() => content == null
            ? throw new System.InvalidOperationException("No VIP content is assigned.") : content.Copy();

        public VipVisitRules CreateRuntimeVisitRules()
        {
            if (visitRules == null) throw new System.InvalidOperationException("No VIP visit rules are assigned.");
            visitRules.Validate(CreateRuntimeConfig());
            return visitRules.Copy();
        }
    }
}
