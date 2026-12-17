using ResortEmpire.Gameplay.Vip;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Asset holding the static VIP guest and request content. Preview, Request Board and result
    /// systems read a validated copy from <see cref="CreateRuntimeConfig"/> and never the asset itself.
    /// </summary>
    [CreateAssetMenu(menuName = "Resort Empire/VIP Guest Configuration")]
    public sealed class ResortVipConfig : ScriptableObject
    {
        [Tooltip("Set IsPlaceholderContent until the approved VIP content tables replace the values.")]
        [SerializeField] private VipContentConfig content;

        public VipContentConfig CreateRuntimeConfig() => content == null
            ? throw new System.InvalidOperationException("No VIP content is assigned.") : content.Copy();
    }
}
