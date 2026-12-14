using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEditor;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class ResortAudioTests
    {
        private ResortAudioLibrary library;
        private ResortAudio audio;
        private float savedMusic;
        private float savedSfx;
        private bool hadMusic;
        private bool hadSfx;

        [SetUp]
        public void SetUp()
        {
            // Keep the developer's own Settings levels intact.
            hadMusic = PlayerPrefs.HasKey(ResortAudio.MusicVolumeKey);
            hadSfx = PlayerPrefs.HasKey(ResortAudio.SfxVolumeKey);
            savedMusic = PlayerPrefs.GetFloat(ResortAudio.MusicVolumeKey, 1f);
            savedSfx = PlayerPrefs.GetFloat(ResortAudio.SfxVolumeKey, 1f);
            PlayerPrefs.SetFloat(ResortAudio.MusicVolumeKey, 1f);
            PlayerPrefs.SetFloat(ResortAudio.SfxVolumeKey, 1f);

            library = ScriptableObject.CreateInstance<ResortAudioLibrary>();
            library.MainMenuMusic = Tone("menu", 2f);
            library.GameplayMusic = Tone("gameplay", 2f);
            library.Sounds = new[]
            {
                new ResortAudioLibrary.SoundEntry { Sound = ResortSound.UiClick, Clip = Tone("click", 0.05f), Volume = 0.7f },
                new ResortAudioLibrary.SoundEntry { Sound = ResortSound.RewardClaim, Clip = Tone("coins", 0.2f), Volume = 1f }
            };
            audio = ResortAudio.Create(library, persistent: false);
        }

        [TearDown]
        public void TearDown()
        {
            if (audio != null)
            {
                audio.Shutdown();
                Object.DestroyImmediate(audio.gameObject);
            }

            foreach (var entry in library.Sounds)
                Object.DestroyImmediate(entry.Clip);
            Object.DestroyImmediate(library.MainMenuMusic);
            Object.DestroyImmediate(library.GameplayMusic);
            Object.DestroyImmediate(library);
            Restore(ResortAudio.MusicVolumeKey, hadMusic, savedMusic);
            Restore(ResortAudio.SfxVolumeKey, hadSfx, savedSfx);
        }

        [Test]
        public void EachSceneGetsItsOwnTrackAndRepeatedLoadsKeepItPlaying()
        {
            audio.ShowSceneMusic(GameSessionNavigator.MainMenuScene);
            Assert.That(audio.CurrentMusic, Is.SameAs(library.MainMenuMusic));

            audio.ShowSceneMusic(GameSessionNavigator.MainMenuScene);
            Assert.That(audio.CurrentMusic, Is.SameAs(library.MainMenuMusic), "Reloading the same scene must not restart or double the music.");

            audio.ShowSceneMusic(GameSessionNavigator.GameplayScene);
            Assert.That(audio.CurrentMusic, Is.SameAs(library.GameplayMusic));
        }

        [Test]
        public void OnlyOneAudioPlayerExists()
        {
            var second = ResortAudio.Create(library, persistent: false);

            Assert.That(ResortAudio.Instance, Is.SameAs(audio));
            Assert.That(second == null, Is.True, "A second player is removed so music never plays twice.");
            Assert.That(Object.FindObjectsByType<ResortAudio>(FindObjectsInactive.Include).Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude).Length, Is.EqualTo(1),
                "Exactly one listener: the scene's own or, when it has none, the audio player's.");
        }

        [Test]
        public void TheSameSoundIsNotRepeatedWithinTheGuard()
        {
            Assert.That(ResortAudio.Play(ResortSound.UiClick), Is.True);
            Assert.That(ResortAudio.Play(ResortSound.UiClick), Is.False, "A double tap must not double the sound.");
            Assert.That(audio.PlayCount(ResortSound.UiClick), Is.EqualTo(1));
            Assert.That(ResortAudio.Play(ResortSound.RewardClaim), Is.True, "Different sounds are independent.");
            Assert.That(ResortAudio.Play(ResortSound.EnergyBoost), Is.False, "A sound without a clip is skipped quietly.");
        }

        [Test]
        public void SettingsVolumesApplyAndPersist()
        {
            ResortAudio.SetSfxVolume(0f);
            Assert.That(ResortAudio.Play(ResortSound.RewardClaim), Is.False, "Muted effects do not play.");
            Assert.That(PlayerPrefs.GetFloat(ResortAudio.SfxVolumeKey), Is.Zero);

            ResortAudio.SetMusicVolume(0.25f);
            Assert.That(audio.MusicVolume, Is.EqualTo(0.25f));
            Assert.That(PlayerPrefs.GetFloat(ResortAudio.MusicVolumeKey), Is.EqualTo(0.25f));
        }

        [Test]
        public void CommittedEconomyActionsHaveTheirOwnSounds()
        {
            Assert.That(ResortAudio.SoundFor(ProgressionTransactionKind.BuildingPurchased), Is.EqualTo(ResortSound.BuildingPurchase));
            Assert.That(ResortAudio.SoundFor(ProgressionTransactionKind.BuildingUpgraded), Is.EqualTo(ResortSound.BuildingUpgrade));
            Assert.That(ResortAudio.SoundFor(ProgressionTransactionKind.EnergyBoostUsed), Is.EqualTo(ResortSound.EnergyBoost));
            Assert.That(ResortAudio.SoundFor(ProgressionTransactionKind.WaveRewardClaimed), Is.EqualTo(ResortSound.RewardClaim));
        }

        [Test]
        public void TheProjectLibraryHasMusicForBothScenesAndEverySound()
        {
            var project = Resources.Load<ResortAudioLibrary>(ResortAudioLibrary.ResourcePath);
            Assert.That(project, Is.Not.Null, "Audio starts automatically only when the library is in Resources.");
            Assert.That(project.MainMenuMusic, Is.Not.Null);
            Assert.That(project.GameplayMusic, Is.Not.Null);
            foreach (ResortSound sound in System.Enum.GetValues(typeof(ResortSound)))
                Assert.That(project.TryGet(sound, out _, out var volume) && volume > 0f, Is.True, sound.ToString());

            var importer = (AudioImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(project.GameplayMusic));
            Assert.That(importer.defaultSampleSettings.loadType, Is.EqualTo(AudioClipLoadType.Streaming),
                "Long tracks stream so they do not sit decoded in Android memory.");
        }

        private static AudioClip Tone(string name, float seconds)
        {
            var samples = Mathf.CeilToInt(seconds * 8000);
            var clip = AudioClip.Create(name, samples, 1, 8000, false);
            clip.SetData(new float[samples], 0);
            return clip;
        }

        private static void Restore(string key, bool had, float value)
        {
            if (had) PlayerPrefs.SetFloat(key, value);
            else PlayerPrefs.DeleteKey(key);
        }
    }
}
