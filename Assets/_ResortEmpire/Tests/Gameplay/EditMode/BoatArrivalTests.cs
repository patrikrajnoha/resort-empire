using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class BoatArrivalStateMachineTests
    {
        [Test]
        public void ANewWaveSailsInOnceAndKeepsSailingAsTheWaveBecomesActive()
        {
            var boat = new BoatArrivalStateMachine();

            Assert.That(boat.Apply(GamePhase.WAVE_INCOMING), Is.EqualTo(BoatCommand.StartSailing));
            Assert.That(boat.Apply(GamePhase.WAVE_INCOMING), Is.EqualTo(BoatCommand.None), "Repeated notifications never restart it.");
            Assert.That(boat.Apply(GamePhase.WAVE_ACTIVE), Is.EqualTo(BoatCommand.None));
            Assert.That(boat.Presence, Is.EqualTo(BoatPresence.Sailing));
            Assert.That(boat.CompleteArrival(), Is.True);
            Assert.That(boat.Presence, Is.EqualTo(BoatPresence.Docked));
        }

        [Test]
        public void MinimizingAndRestoringTheAppNeverRestartsADockedBoat()
        {
            var boat = new BoatArrivalStateMachine();
            boat.Apply(GamePhase.WAVE_INCOMING);
            boat.Apply(GamePhase.WAVE_ACTIVE);
            boat.CompleteArrival();

            // The app goes to the background (the wave pauses) and comes back (it resumes).
            for (var cycle = 0; cycle < 3; cycle++)
            {
                Assert.That(boat.Apply(GamePhase.WAVE_PAUSED), Is.EqualTo(BoatCommand.None));
                Assert.That(boat.Apply(GamePhase.WAVE_ACTIVE), Is.EqualTo(BoatCommand.None));
            }

            Assert.That(boat.Presence, Is.EqualTo(BoatPresence.Docked));
            Assert.That(boat.Frozen, Is.False);
        }

        [Test]
        public void PausingWhileSailingFreezesTheBoatAndResumingContinuesIt()
        {
            var boat = new BoatArrivalStateMachine();
            boat.Apply(GamePhase.WAVE_INCOMING);
            boat.Apply(GamePhase.WAVE_ACTIVE);

            Assert.That(boat.Apply(GamePhase.WAVE_PAUSED), Is.EqualTo(BoatCommand.None));
            Assert.That(boat.Frozen, Is.True);
            Assert.That(boat.Apply(GamePhase.WAVE_ACTIVE), Is.EqualTo(BoatCommand.None), "Resume continues; it does not restart.");
            Assert.That(boat.Frozen, Is.False);
            Assert.That(boat.Presence, Is.EqualTo(BoatPresence.Sailing));
        }

        [Test]
        public void ARestoredWaveShowsTheBoatDockedWithoutReplayingTheArrival()
        {
            var boat = new BoatArrivalStateMachine();

            Assert.That(boat.Apply(GamePhase.WAVE_PAUSED), Is.EqualTo(BoatCommand.DockImmediately));
            Assert.That(boat.Presence, Is.EqualTo(BoatPresence.Docked));
            Assert.That(boat.Apply(GamePhase.WAVE_ACTIVE), Is.EqualTo(BoatCommand.None), "Resuming the restored wave keeps it docked.");
        }

        [Test]
        public void TheNextWaveSailsInAgain()
        {
            var boat = new BoatArrivalStateMachine();
            boat.Apply(GamePhase.WAVE_INCOMING);
            boat.CompleteArrival();
            boat.Apply(GamePhase.WAVE_RESOLVING);
            Assert.That(boat.Apply(GamePhase.WAVE_COMPLETE), Is.EqualTo(BoatCommand.None));
            Assert.That(boat.Presence, Is.EqualTo(BoatPresence.Hidden));
            boat.Apply(GamePhase.UPGRADE);
            boat.Apply(GamePhase.AWAITING_WAVE);

            Assert.That(boat.Apply(GamePhase.WAVE_INCOMING), Is.EqualTo(BoatCommand.StartSailing));
        }
    }

    /// <summary>The real boat component against a real wave and simulated app backgrounding.</summary>
    public sealed class BoatArrivalAnimationTests
    {
        private GameObject bootstrapObject;
        private ResortGameplayBootstrap bootstrap;
        private GameObject boatObject;
        private BoatArrivalSignal signal;
        private Component animation;
        private RectTransform boatRect;
        private int arrivals;
        private System.Type animationType;

        [SetUp]
        public void SetUp()
        {
            arrivals = 0;
            bootstrapObject = new GameObject("BoatTestBootstrap");
            bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            Assert.That(bootstrap.TryConfigure(new Dependencies()), Is.True);

            animationType = System.Type.GetType("ResortEmpire.UI.BoatArrivalAnimation, Assembly-CSharp");
            Assert.That(animationType, Is.Not.Null);
            var parent = new GameObject("Island", typeof(RectTransform)).GetComponent<RectTransform>();
            parent.sizeDelta = new Vector2(1000f, 600f);
            boatObject = new GameObject("Boat", typeof(RectTransform), typeof(CanvasGroup));
            boatObject.SetActive(false);
            boatRect = boatObject.GetComponent<RectTransform>();
            boatRect.SetParent(parent, false);
            boatRect.anchoredPosition = new Vector2(10f, -200f); // the dock
            signal = boatObject.AddComponent<BoatArrivalSignal>();
            signal.Arrived += () => arrivals++;
            animation = boatObject.AddComponent(animationType);
            boatObject.SetActive(true);
            Invoke("Awake");
            Invoke("OnEnable");
        }

        [TearDown]
        public void TearDown()
        {
            Invoke("OnDestroy");
            Object.DestroyImmediate(boatRect.parent.gameObject);
            Object.DestroyImmediate(bootstrapObject);
        }

        [Test]
        public void MinimizingTheAppDuringAWaveDoesNotReplayTheArrival()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(0.01d);
            Sail(5f);
            Assert.That(signal.HasArrived, Is.True);
            Assert.That(arrivals, Is.EqualTo(1));
            var docked = boatRect.anchoredPosition;

            // Android: the app goes to the background and returns, which pauses and resumes the wave.
            SetApplicationPaused(true);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_PAUSED));
            Sail(1f);
            SetApplicationPaused(false);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE), "The wave continues from where it was.");
            Sail(1f);

            Assert.That(arrivals, Is.EqualTo(1), "The arrival is not triggered again.");
            Assert.That(signal.HasArrived, Is.True);
            Assert.That(boatRect.anchoredPosition, Is.EqualTo(docked), "The boat stays at the dock.");
            Assert.That(Get<BoatPresence>("Presence"), Is.EqualTo(BoatPresence.Docked));
        }

        [Test]
        public void TheNextWaveStillSailsIn()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(0.01d);
            Sail(5f);
            bootstrap.AdvanceSimulation(10000d);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            Assert.That(signal.HasArrived, Is.False, "The boat leaves with the wave.");

            // This test runtime has no rewards to claim; step the lifecycle on to the next wave.
            Invoke("HandleStateChanged", GamePhase.UPGRADE, GamePhase.AWAITING_WAVE);
            Invoke("HandleStateChanged", GamePhase.AWAITING_WAVE, GamePhase.WAVE_INCOMING);

            Assert.That(Get<bool>("IsMoving"), Is.True, "Starting a new wave sails the boat in again.");
            Assert.That(signal.HasArrived, Is.False);
            Sail(5f);
            Assert.That(arrivals, Is.EqualTo(2));
        }

        [Test]
        public void WakeFadesWithBoatSpeedAndStaysQuietWhenDocked()
        {
            var idleType = System.Type.GetType("ResortEmpire.UI.BoatIdleAnimation, Assembly-CSharp");
            Assert.That(idleType, Is.Not.Null);
            var splashObject = new GameObject("Splash", typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
            splashObject.transform.SetParent(boatRect.parent, false);
            var splash = splashObject.GetComponent<UnityEngine.UI.Image>();
            splash.color = new Color(1f, 1f, 1f, 0.8f);
            splash.rectTransform.localScale = new Vector3(1.2f, 0.8f, 1f);
            var texture = new Texture2D(2, 2);
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, 2f, 2f), Vector2.one * 0.5f);
            try
            {
                var idle = boatObject.AddComponent(idleType);
                idleType.GetField("boatWave", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(idle, splash);
                idleType.GetField("splashFrames", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(idle, new[] { sprite });
                animationType.GetField("boatIdleAnimation", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(animation, idle);

                Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
                bootstrap.AdvanceSimulation(0.01d);
                Assert.That(splash.enabled, Is.True);
                Assert.That(splash.color.a, Is.EqualTo(0f).Within(0.001f));

                Sail(1.25f); // Halfway through the default 2.5-second arrival.
                var peakAlpha = splash.color.a;
                var peakScale = splash.rectTransform.localScale.x;
                Assert.That(peakAlpha, Is.GreaterThan(0.7f));
                Assert.That(peakScale, Is.EqualTo(1.2f).Within(0.05f));

                Sail(0.5f); // The boat has started braking.
                Assert.That(splash.color.a, Is.GreaterThan(0f));
                Assert.That(splash.color.a, Is.LessThan(peakAlpha));
                Sail(0.5f); // The wake is already gone, before docking.
                Assert.That(Get<bool>("IsMoving"), Is.True);
                Assert.That(splash.color.a, Is.EqualTo(0f).Within(0.001f));
                Assert.That(splash.rectTransform.localScale.x, Is.LessThan(peakScale * 0.7f));

                SetApplicationPaused(true);
                Assert.That(splash.enabled, Is.False);
                SetApplicationPaused(false);
                Assert.That(splash.enabled, Is.True);
                Assert.That(splash.color.a, Is.EqualTo(0f).Within(0.001f));
                Sail(0.4f);
                Assert.That(splash.enabled, Is.False, "A docked boat has no moving wake.");
            }
            finally
            {
                Object.DestroyImmediate(splashObject);
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(texture);
            }
        }

        private void SetApplicationPaused(bool paused)
        {
            // Unity sends OnApplicationPause only in Play Mode, so call the bootstrap's handler directly.
            typeof(ResortGameplayBootstrap)
                .GetMethod("OnApplicationPause", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(bootstrap, new object[] { paused });
        }

        private void Sail(float seconds)
        {
            var update = animationType.GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
            // Drive the animation frame by frame; Update clamps each step, so many small frames are needed.
            var frames = Mathf.CeilToInt(seconds / 0.05f);
            for (var frame = 0; frame < frames; frame++)
            {
                SetElapsedStep(0.05f);
                update.Invoke(animation, null);
            }
        }

        private void SetElapsedStep(float step)
        {
            // Edit-mode time does not advance, so add the frame time to the animation directly.
            var field = animationType.GetField("elapsed", BindingFlags.Instance | BindingFlags.NonPublic);
            if (Get<bool>("IsMoving"))
                field.SetValue(animation, (float)field.GetValue(animation) + step);
        }

        private void Invoke(string method, params object[] arguments)
        {
            animationType.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(animation, arguments.Length == 0 ? null : arguments);
        }

        private T Get<T>(string property)
        {
            return (T)animationType.GetProperty(property).GetValue(animation);
        }

        private sealed class Dependencies : IResortGameplayDependencySource
        {
            public IBuildingSnapshotProvider BuildingProvider { get; } = new TestBuildingProvider();
            public IWaveDefinitionProvider WaveDefinitionProvider { get; } = new WaveProvider();
            public WaveSimulationConfig SimulationConfig { get; } = new WaveSimulationConfig(0d, 1d, 0.5d);
            public IReadOnlyList<BuildingId> InitialWorkerAssignments { get; } = new[] { BuildingId.Reception, BuildingId.Restaurant };
        }

        private sealed class WaveProvider : IWaveDefinitionProvider
        {
            public WaveDefinition GetNextWave()
            {
                return new WaveDefinition(1, 10d, new[] { new NeedDemandDefinition(NeedType.Rooms, 2) });
            }
        }
    }
}
