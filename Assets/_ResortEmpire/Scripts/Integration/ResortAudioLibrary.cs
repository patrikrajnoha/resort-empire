using System;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Sound effects the game can play. Clips are assigned in <see cref="ResortAudioLibrary"/>.</summary>
    public enum ResortSound
    {
        UiClick = 0,
        ShipArrival = 1,
        GuestsArrive = 2,
        WaveStart = 3,
        WaveComplete = 4,
        BuildingPurchase = 5,
        BuildingUpgrade = 6,
        RewardClaim = 7,
        EnergyBoost = 8
    }

    /// <summary>
    /// The game's music and sound effects with a mix level for each. Loaded from
    /// Resources/ResortAudioLibrary so audio works in every scene without scene wiring.
    /// Swap a clip here to change a sound; no code changes are needed.
    /// </summary>
    [CreateAssetMenu(menuName = "Resort Empire/Audio Library", fileName = "ResortAudioLibrary")]
    public sealed class ResortAudioLibrary : ScriptableObject
    {
        public const string ResourcePath = "ResortAudioLibrary";

        [Serializable]
        public struct SoundEntry
        {
            public ResortSound Sound;
            public AudioClip Clip;
            [Range(0f, 1f)] public float Volume;
        }

        [Header("Music")]
        public AudioClip MainMenuMusic;
        public AudioClip GameplayMusic;
        [Range(0f, 1f)] public float MusicVolume = 0.55f;
        [Min(0f), Tooltip("Seconds to crossfade between the menu and gameplay tracks.")]
        public float MusicCrossfadeSeconds = 1.2f;
        [Range(0f, 1f), Tooltip("Music level while a wave is paused.")]
        public float PausedMusicLevel = 0.4f;

        [Header("Sound effects")]
        public SoundEntry[] Sounds = Array.Empty<SoundEntry>();
        [Min(0f), Tooltip("The same sound is not repeated within this many seconds (double taps, repeated events).")]
        public float RepeatGuardSeconds = 0.08f;

        public bool TryGet(ResortSound sound, out AudioClip clip, out float volume)
        {
            foreach (var entry in Sounds)
            {
                if (entry.Sound != sound || entry.Clip == null)
                    continue;
                clip = entry.Clip;
                volume = entry.Volume;
                return true;
            }

            clip = null;
            volume = 0f;
            return false;
        }
    }
}
