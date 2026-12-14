using System;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Presentation-only signal raised when the guest boat reaches the dock.
    /// It carries no gameplay state and does not participate in wave simulation.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BoatArrivalSignal : MonoBehaviour
    {
        public event Action Arrived;
        public event Action<float> ManualSimulationStep;

        internal void StepManually(float deltaTime) => ManualSimulationStep?.Invoke(deltaTime);

        public bool HasArrived { get; private set; }

        /// <summary>
        /// True when the latest arrival was the sailing animation, false when the boat was placed at
        /// the dock for a wave that was already running (a restored save). Arrival effects such as the
        /// harbour bell play only for a real arrival.
        /// </summary>
        public bool LastArrivalAnimated { get; private set; }

        public void BeginArrival()
        {
            HasArrived = false;
        }

        /// <summary>The boat sailed in and docked.</summary>
        public void NotifyArrived()
        {
            NotifyArrived(true);
        }

        /// <summary>The boat is at the dock; <paramref name="animated"/> is false when it was placed there directly.</summary>
        public void NotifyArrived(bool animated)
        {
            HasArrived = true;
            LastArrivalAnimated = animated;
            Arrived?.Invoke();
        }

        public void ResetArrival()
        {
            HasArrived = false;
        }
    }
}
