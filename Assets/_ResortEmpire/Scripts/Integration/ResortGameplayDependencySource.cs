using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    [DisallowMultipleComponent]
    public sealed class ResortGameplayDependencySource : MonoBehaviour, IResortProgressionDependencySource, IResortVipDependencySource
    {
        [SerializeField] private ResortEconomyConfig configuration;
        [Tooltip("Optional. VIP visits are disabled when empty.")]
        [SerializeField] private ResortVipConfig vipConfiguration;
        public ResortVipConfig VipConfiguration => vipConfiguration;
        public ProgressionConfig ProgressionConfig => configuration == null
            ? throw new System.InvalidOperationException("Assign the economy configuration asset.") : configuration.CreateRuntimeConfig();
        public IProgressionPersistence CreatePersistence() =>
            GameSessionNavigator.PendingNewGamePersistence
            ?? SaveSlotStorage.CreateActivePersistence(ResortSaveLocation.Root);
    }
}
