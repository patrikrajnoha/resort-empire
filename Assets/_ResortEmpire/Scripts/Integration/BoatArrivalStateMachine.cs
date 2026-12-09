using ResortEmpire.Gameplay;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Where the guest boat is for the current wave.</summary>
    public enum BoatPresence
    {
        /// <summary>No wave: the boat is not shown.</summary>
        Hidden = 0,
        /// <summary>The arrival animation is playing (or frozen by a pause).</summary>
        Sailing = 1,
        /// <summary>The boat is at the dock and its guests are ashore.</summary>
        Docked = 2
    }

    /// <summary>What the boat visuals must do after a lifecycle change.</summary>
    public enum BoatCommand
    {
        None = 0,
        /// <summary>Start the arrival animation from offscreen.</summary>
        StartSailing = 1,
        /// <summary>Place the boat at the dock at once, without animating (restored or rejoined wave).</summary>
        DockImmediately = 2,
        /// <summary>The wave is over: hide the boat and reset for the next wave.</summary>
        Hide = 3
    }

    /// <summary>
    /// Decides when the guest boat sails in. The arrival plays once per wave, when the wave starts
    /// (WAVE_INCOMING). Pausing, resuming or minimizing the app only freezes or continues a boat
    /// that is still sailing and never restarts one that has docked. A wave that is already active
    /// when the island appears (a restored save) shows the boat docked without replaying the arrival.
    /// </summary>
    public sealed class BoatArrivalStateMachine
    {
        public BoatPresence Presence { get; private set; }

        /// <summary>True while a sailing boat must hold still (the wave is paused).</summary>
        public bool Frozen { get; private set; }

        public BoatCommand Apply(GamePhase phase)
        {
            switch (phase)
            {
                case GamePhase.WAVE_INCOMING:
                    Frozen = false;
                    if (Presence != BoatPresence.Hidden)
                        return BoatCommand.None;
                    Presence = BoatPresence.Sailing;
                    return BoatCommand.StartSailing;

                case GamePhase.WAVE_ACTIVE:
                case GamePhase.WAVE_PAUSED:
                    Frozen = phase == GamePhase.WAVE_PAUSED && Presence == BoatPresence.Sailing;
                    if (Presence != BoatPresence.Hidden)
                        return BoatCommand.None;
                    // The wave was already running before this island appeared: its guests have arrived.
                    Presence = BoatPresence.Docked;
                    return BoatCommand.DockImmediately;

                default:
                    Frozen = false;
                    if (Presence == BoatPresence.Hidden)
                        return BoatCommand.None;
                    Presence = BoatPresence.Hidden;
                    return BoatCommand.Hide;
            }
        }

        /// <summary>The arrival animation reached the dock.</summary>
        public bool CompleteArrival()
        {
            if (Presence != BoatPresence.Sailing)
                return false;
            Presence = BoatPresence.Docked;
            Frozen = false;
            return true;
        }
    }
}
