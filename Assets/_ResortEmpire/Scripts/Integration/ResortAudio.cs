using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// The game's single audio player. One instance is created on startup and survives scene loads,
    /// so menu and gameplay music crossfade instead of starting twice. Gameplay sounds follow
    /// existing events only (wave state, boat arrival, committed economy transactions, button taps);
    /// audio never changes gameplay. Volumes come from the Settings sliders (PlayerPrefs).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ResortAudio : MonoBehaviour
    {
        public const string MusicVolumeKey = "MusicVolume";
        public const string SfxVolumeKey = "SfxVolume";
        private const int EffectVoices = 6;
        private const float ButtonScanInterval = 1.5f;
        private const float GuestFootstepDelay = 0.45f;

        private readonly Dictionary<ResortSound, float> lastPlayed = new Dictionary<ResortSound, float>();
        private readonly Dictionary<ResortSound, int> playCounts = new Dictionary<ResortSound, int>();
        private readonly HashSet<Button> hookedButtons = new HashSet<Button>();
        private readonly List<AudioSource> effectSources = new List<AudioSource>(EffectVoices);
        private AudioSource[] musicSources;
        private ResortAudioLibrary library;
        private int activeMusic;
        private float crossfade = 1f;
        private float musicVolume = 1f;
        private float sfxVolume = 1f;
        private bool wavePaused;
        private bool applicationPaused;
        private float nextButtonScan;
        private float guestFootstepsAt = -1f;
        private ResortGameplayBootstrap gameplay;
        private BoatArrivalSignal boat;

        public static ResortAudio Instance { get; private set; }

        /// <summary>The music clip currently playing (or fading in).</summary>
        public AudioClip CurrentMusic => musicSources == null ? null : musicSources[activeMusic].clip;
        public float MusicVolume => musicVolume;
        public float SfxVolume => sfxVolume;

        /// <summary>How many times <paramref name="sound"/> has played since startup (QA and tests).</summary>
        public int PlayCount(ResortSound sound) => playCounts.TryGetValue(sound, out var count) ? count : 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateOnStartup()
        {
            if (Instance != null)
                return;
            var library = Resources.Load<ResortAudioLibrary>(ResortAudioLibrary.ResourcePath);
            if (library == null)
                return;
            Create(library, persistent: true);
        }

        /// <summary>Creates the audio player. Also used by tests with their own library.</summary>
        public static ResortAudio Create(ResortAudioLibrary library, bool persistent)
        {
            var host = new GameObject("ResortAudio");
            if (persistent)
                DontDestroyOnLoad(host);
            var audio = host.AddComponent<ResortAudio>();
            audio.Initialize(library);
            return audio;
        }

        /// <summary>Plays a sound effect unless the same one played a moment ago. Returns whether it played.</summary>
        public static bool Play(ResortSound sound) => Instance != null && Instance.PlayEffect(sound);

        /// <summary>Applies and remembers the Settings music level (0–1).</summary>
        public static void SetMusicVolume(float value)
        {
            PlayerPrefs.SetFloat(MusicVolumeKey, Mathf.Clamp01(value));
            if (Instance != null)
            {
                Instance.musicVolume = Mathf.Clamp01(value);
                Instance.ApplyMusicLevels();
            }
        }

        /// <summary>Applies and remembers the Settings sound-effect level (0–1).</summary>
        public static void SetSfxVolume(float value)
        {
            PlayerPrefs.SetFloat(SfxVolumeKey, Mathf.Clamp01(value));
            if (Instance != null)
                Instance.sfxVolume = Mathf.Clamp01(value);
        }

        /// <summary>The music for a scene: the menu track on the Main Menu, the resort track in gameplay.</summary>
        public static AudioClip MusicFor(ResortAudioLibrary library, string sceneName)
        {
            if (library == null)
                return null;
            return sceneName == GameSessionNavigator.MainMenuScene ? library.MainMenuMusic : library.GameplayMusic;
        }

        /// <summary>The sound for a committed economy action.</summary>
        public static ResortSound SoundFor(ProgressionTransactionKind kind)
        {
            switch (kind)
            {
                case ProgressionTransactionKind.BuildingPurchased: return ResortSound.BuildingPurchase;
                case ProgressionTransactionKind.BuildingUpgraded: return ResortSound.BuildingUpgrade;
                case ProgressionTransactionKind.EnergyBoostUsed: return ResortSound.EnergyBoost;
                default: return ResortSound.RewardClaim;
            }
        }

        private void Initialize(ResortAudioLibrary audioLibrary)
        {
            if (Instance != null && Instance != this)
            {
                // Never two players: a second one would double the music.
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
                return;
            }

            Instance = this;
            library = audioLibrary;
            musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MusicVolumeKey, 1f));
            sfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(SfxVolumeKey, 1f));
            musicSources = new[] { CreateSource("Music A", true), CreateSource("Music B", true) };
            for (var index = 0; index < EffectVoices; index++)
                effectSources.Add(CreateSource("Effect " + index, false));

            SceneManager.sceneLoaded += HandleSceneLoaded;
            SceneManager.sceneUnloaded += HandleSceneUnloaded;
            var active = SceneManager.GetActiveScene();
            if (active.IsValid())
                HandleSceneLoaded(active, LoadSceneMode.Single);
        }

        private AudioSource CreateSource(string sourceName, bool loop)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = false;
            return source;
        }

        private void OnDestroy()
        {
            Shutdown();
        }

        /// <summary>Stops listening to scenes and gameplay and releases the shared instance.</summary>
        public void Shutdown()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
            UnbindGameplay();
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            var deltaTime = Time.unscaledDeltaTime;
            if (crossfade < 1f)
            {
                crossfade = library.MusicCrossfadeSeconds <= 0f ? 1f : Mathf.Min(1f, crossfade + deltaTime / library.MusicCrossfadeSeconds);
                ApplyMusicLevels();
                if (crossfade >= 1f)
                    musicSources[1 - activeMusic].Stop();
            }

            if (guestFootstepsAt >= 0f && Time.unscaledTime >= guestFootstepsAt)
            {
                guestFootstepsAt = -1f;
                PlayEffect(ResortSound.GuestsArrive);
            }

            if (Time.unscaledTime >= nextButtonScan)
            {
                nextButtonScan = Time.unscaledTime + ButtonScanInterval;
                HookButtons();
            }
        }

        private void OnApplicationPause(bool paused)
        {
            // Android backgrounding: hold the music where it is and drop pending effects.
            applicationPaused = paused;
            foreach (var source in musicSources)
            {
                if (paused) source.Pause();
                else if (source.clip != null) source.UnPause();
            }

            if (paused)
            {
                foreach (var source in effectSources)
                    source.Stop();
                guestFootstepsAt = -1f;
            }
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive)
                return;

            ShowSceneMusic(scene.name);
            EnsureSingleListener();
            hookedButtons.Clear();
            nextButtonScan = 0f;
            BindGameplay();
        }

        /// <summary>
        /// Every sound is 2D, so the listener's position does not matter, but exactly one must exist:
        /// the Resort camera has none, the Main Menu camera has one. Keep ours only when needed.
        /// </summary>
        private void EnsureSingleListener()
        {
            var own = GetComponent<AudioListener>();
            var sceneHasListener = false;
            foreach (var listener in FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude))
            {
                if (listener != own && listener.enabled)
                {
                    sceneHasListener = true;
                    break;
                }
            }

            if (sceneHasListener && own != null)
            {
                if (Application.isPlaying) Destroy(own);
                else DestroyImmediate(own);
            }
            else if (!sceneHasListener && own == null)
                gameObject.AddComponent<AudioListener>();
        }

        /// <summary>Switches to the music for <paramref name="sceneName"/>, keeping it playing if it is already on.</summary>
        public void ShowSceneMusic(string sceneName)
        {
            PlayMusic(MusicFor(library, sceneName));
        }

        private void HandleSceneUnloaded(Scene scene)
        {
            UnbindGameplay();
            guestFootstepsAt = -1f;
        }

        private void PlayMusic(AudioClip clip)
        {
            var current = musicSources[activeMusic];
            if (clip != null && clip == current.clip)
                return; // Same track continues across the transition; never restart or double it.

            if (clip == null)
            {
                activeMusic = 1 - activeMusic;
                musicSources[activeMusic].clip = null;
                musicSources[activeMusic].Stop();
                crossfade = 0f;
                return;
            }

            activeMusic = 1 - activeMusic;
            var next = musicSources[activeMusic];
            next.clip = clip;
            next.time = 0f;
            next.Play();
            crossfade = current.isPlaying ? 0f : 1f;
            if (crossfade >= 1f)
                current.Stop();
            ApplyMusicLevels();
        }

        private void ApplyMusicLevels()
        {
            if (musicSources == null || library == null)
                return;
            var level = library.MusicVolume * musicVolume * (wavePaused ? library.PausedMusicLevel : 1f);
            musicSources[activeMusic].volume = level * crossfade;
            musicSources[1 - activeMusic].volume = level * (1f - crossfade);
        }

        private bool PlayEffect(ResortSound sound)
        {
            if (applicationPaused || library == null || sfxVolume <= 0f || !library.TryGet(sound, out var clip, out var volume))
                return false;

            var now = Time.unscaledTime;
            if (lastPlayed.TryGetValue(sound, out var last) && now - last < library.RepeatGuardSeconds && now >= last)
                return false;
            lastPlayed[sound] = now;

            AudioSource voice = null;
            foreach (var source in effectSources)
            {
                if (!source.isPlaying)
                {
                    voice = source;
                    break;
                }
            }

            voice = voice ?? effectSources[0];
            voice.clip = clip;
            voice.volume = volume * sfxVolume;
            voice.Play();
            playCounts.TryGetValue(sound, out var played);
            playCounts[sound] = played + 1;
            return true;
        }

        private void BindGameplay()
        {
            UnbindGameplay();
            gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplay != null)
            {
                gameplay.StateChanged += HandleStateChanged;
                gameplay.TransactionCommitted += HandleTransaction;
                SetWavePaused(gameplay.CurrentPhase == GamePhase.WAVE_PAUSED);
            }
            else
            {
                SetWavePaused(false);
            }

            boat = FindAnyObjectByType<BoatArrivalSignal>();
            if (boat != null)
                boat.Arrived += HandleBoatArrived;
        }

        private void UnbindGameplay()
        {
            if (gameplay != null)
            {
                gameplay.StateChanged -= HandleStateChanged;
                gameplay.TransactionCommitted -= HandleTransaction;
                gameplay = null;
            }

            if (boat != null)
            {
                boat.Arrived -= HandleBoatArrived;
                boat = null;
            }
        }

        private void HandleStateChanged(GamePhase previous, GamePhase next)
        {
            SetWavePaused(next == GamePhase.WAVE_PAUSED);
            if (next == GamePhase.WAVE_INCOMING)
                PlayEffect(ResortSound.WaveStart);
            else if (next == GamePhase.WAVE_COMPLETE)
                PlayEffect(ResortSound.WaveComplete);
        }

        private void HandleTransaction(ProgressionTransaction transaction)
        {
            PlayEffect(SoundFor(transaction.Kind));
        }

        private void HandleBoatArrived()
        {
            // A restored wave places the boat at the dock silently; only a real arrival rings the bell.
            if (boat != null && !boat.LastArrivalAnimated)
                return;
            PlayEffect(ResortSound.ShipArrival);
            guestFootstepsAt = Time.unscaledTime + GuestFootstepDelay;
        }

        private void SetWavePaused(bool paused)
        {
            if (wavePaused == paused)
                return;
            wavePaused = paused;
            ApplyMusicLevels();
        }

        /// <summary>Adds the tap sound to every button in the loaded scenes, once each.</summary>
        private void HookButtons()
        {
            foreach (var button in FindObjectsByType<Button>(FindObjectsInactive.Include))
            {
                if (button == null || !hookedButtons.Add(button))
                    continue;
                button.onClick.AddListener(PlayClick);
            }
        }

        private static void PlayClick()
        {
            Play(ResortSound.UiClick);
        }
    }
}
