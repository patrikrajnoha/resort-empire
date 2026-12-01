namespace ResortEmpire.Gameplay.Progression
{
    // Serialized in profile checkpoints. Keep these values stable.
    public enum TutorialMilestone
    {
        Welcome = 0,
        Forecast = 1,
        Workers = 2,
        ReadyToStart = 3,
        Queues = 4,
        Completed = 5,
        Skipped = 6
    }

    [System.Flags]
    public enum IslandTutorialTip
    {
        None = 0,
        UpgradeLocation = 1,
        PoolPlot = 2,
        BungalowsPlot = 4
    }
}
