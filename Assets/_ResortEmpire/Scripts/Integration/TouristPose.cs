namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>What a tourist visual is doing, for character art that animates each state.</summary>
    public enum TouristPose
    {
        Idle = 0,
        Walking = 1,
        Seated = 2,
        Lounging = 3
    }

    /// <summary>
    /// Optional hook for tourist character prefabs. When the tourist prefab has a component that
    /// implements this interface, the island visuals report each pose change to it, so animated NPC
    /// assets can switch clips without knowing about waves, queues or service. Visuals keep moving,
    /// flipping and seating the character's RectTransform themselves; a prefab without the hook
    /// shows its static sprite as before.
    /// </summary>
    public interface ITouristPoseView
    {
        void SetPose(TouristPose pose);
    }
}
