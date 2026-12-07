using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Tests
{
    /// <summary>Tourist visuals in synchronized mode, driven by a real wave in the gameplay bootstrap.</summary>
    public sealed class TouristSynchronizationTests
    {
        private GameObject bootstrapObject;
        private ResortGameplayBootstrap bootstrap;
        private GameObject islandObject;
        private GameObject containerObject;
        private GameObject touristPrefab;
        private GameObject boatSignalObject;
        private BoatArrivalSignal boatArrivalSignal;
        private Texture2D navigationTexture;
        private TouristVisualSpawner spawner;
        private GuestQueueVisualizer visualizer;
        private MethodInfo spawnerStep;
        private MethodInfo visualizerStep;
        private MethodInfo stateChanged;

        [SetUp]
        public void SetUp()
        {
            ResortDebugLevelOverride.Clear();
            bootstrapObject = new GameObject("TouristSyncBootstrapTest");
            bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            Assert.That(bootstrap.TryConfigure(new SlowReceptionDependencies()), Is.True);

            islandObject = new GameObject("IslandContent", typeof(RectTransform));
            var islandBase = new GameObject("IslandBase", typeof(RectTransform)).GetComponent<RectTransform>();
            islandBase.SetParent(islandObject.transform, false);
            islandBase.sizeDelta = new Vector2(1448f, 1086f);
            containerObject = new GameObject("TouristVisuals", typeof(RectTransform));
            containerObject.SetActive(false);
            var container = containerObject.GetComponent<RectTransform>();
            container.SetParent(islandObject.transform, false);

            navigationTexture = new Texture2D(181, 136, TextureFormat.RGBA32, false);
            var pixels = new Color32[181 * 136];
            for (var index = 0; index < pixels.Length; index++)
                pixels[index] = new Color32(255, 255, 255, 255);
            navigationTexture.SetPixels32(pixels);
            navigationTexture.Apply();

            touristPrefab = new GameObject("TouristCharacter", typeof(RectTransform), typeof(Image), typeof(RecordingPoseView));
            touristPrefab.GetComponent<RectTransform>().sizeDelta = new Vector2(40f, 48f);
            touristPrefab.SetActive(false);
            boatSignalObject = new GameObject("BoatArrivalSignal");
            boatArrivalSignal = boatSignalObject.AddComponent<BoatArrivalSignal>();

            spawner = containerObject.AddComponent<TouristVisualSpawner>();
            Set(spawner, "gameplayBootstrap", bootstrap);
            Set(spawner, "boatArrivalSignal", boatArrivalSignal);
            Set(spawner, "touristContainer", container);
            Set(spawner, "spawnPoint", CreatePoint(container, "TouristSpawnPoint", new Vector2(100f, -300f)));
            Set(spawner, "islandBase", islandBase);
            Set(spawner, "navigationMapTexture", navigationTexture);
            Set(spawner, "receptionPoint", CreatePoint(container, "TouristReceptionPoint", new Vector2(100f, -200f)));
            Set(spawner, "receptionExitPoint", CreatePoint(container, "TouristReceptionExitPoint", new Vector2(0f, -150f)));
            Set(spawner, "barSeatPoint", CreatePoint(container, "TouristBarSeatPoint", new Vector2(-150f, 0f)));
            Set(spawner, "barSeatOverlay", CreatePoint(container, "TouristBarSeatOverlay", Vector2.zero));
            Set(spawner, "restaurantPoint", CreatePoint(container, "TouristRestaurantPoint", new Vector2(300f, -20f)));
            Set(spawner, "receptionEntryPoint", CreatePoint(container, "ReceptionEntrancePoint", new Vector2(100f, -100f)));
            Set(spawner, "restaurantEntryPoint", CreatePoint(container, "RestaurantEntrancePoint", new Vector2(300f, 0f)));
            Set(spawner, "touristPrefab", touristPrefab);
            Set(spawner, "synchronizationInterval", 0.1f);

            visualizer = containerObject.AddComponent<GuestQueueVisualizer>();
            Set(visualizer, "gameplayBootstrap", bootstrap);
            Set(visualizer, "touristSpawner", spawner);
            containerObject.SetActive(true);

            typeof(TouristVisualSpawner).GetMethod("BindToGameplay", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(spawner, null);
            spawner.SynchronizeWithService = true;
            spawnerStep = typeof(TouristVisualSpawner).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
            visualizerStep = typeof(GuestQueueVisualizer).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged = typeof(TouristVisualSpawner).GetMethod("HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        }

        [TearDown]
        public void TearDown()
        {
            ResortDebugLevelOverride.Clear();
            if (spawner != null)
                typeof(TouristVisualSpawner).GetMethod("UnbindFromGameplay", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(spawner, null);
            if (visualizer != null)
                typeof(GuestQueueVisualizer).GetMethod("Unbind", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(visualizer, null);
            foreach (var created in new Object[] { islandObject, touristPrefab, boatSignalObject, navigationTexture, bootstrapObject })
            {
                if (created != null)
                    Object.DestroyImmediate(created);
            }
        }

        [Test]
        public void NoTouristsAppearBeforeTheBoatDocks()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(1d);
            Step(0.2f);

            Assert.That(spawner.IsPresentingWave, Is.False);
            Assert.That(spawner.ActiveTouristCount, Is.Zero);
        }

        [Test]
        public void BuildingOccupantsMatchGuestsInServiceAndLeaveWhenServiceEnds()
        {
            StartWaveWithDockedBoat();
            bootstrap.AdvanceSimulation(0.5d);
            Step(0.2f);

            Assert.That(InService(BuildingId.Reception), Is.EqualTo(1), "One reception seat is occupied.");
            Assert.That(spawner.GetOccupantCount(BuildingId.Reception), Is.EqualTo(1));
            Assert.That(spawner.GetOccupantCount(BuildingId.BeachBar), Is.Zero, "Buildings without guests show no occupants.");

            // The guest's 4-second service ends and the next waiting guest is admitted.
            bootstrap.AdvanceSimulation(4.2d);
            Step(0.2f);
            Assert.That(spawner.GetOccupantCount(BuildingId.Reception), Is.EqualTo(InService(BuildingId.Reception)));
            Assert.That(spawner.LeavingTouristCount, Is.GreaterThanOrEqualTo(1), "The served guest walks back to the pier.");
        }

        [Test]
        public void RepeatedNotificationsPauseAndResumeNeverDuplicateTourists()
        {
            StartWaveWithDockedBoat();
            bootstrap.AdvanceSimulation(0.5d);
            Step(0.2f);
            var before = spawner.ActiveTouristCount;

            boatArrivalSignal.NotifyArrived();
            stateChanged.Invoke(spawner, new object[] { GamePhase.WAVE_INCOMING, GamePhase.WAVE_ACTIVE });
            Step(0.2f);
            Assert.That(spawner.ActiveTouristCount, Is.EqualTo(before));

            Assert.That(bootstrap.TryPauseWave().Succeeded, Is.True);
            var positions = TouristPositions();
            for (var frame = 0; frame < 20; frame++)
                Step(0.2f);
            Assert.That(spawner.ActiveTouristCount, Is.EqualTo(before), "A paused wave neither adds nor removes guests.");
            Assert.That(TouristPositions(), Is.EqualTo(positions), "A paused wave freezes the guests in place.");

            Assert.That(bootstrap.TryResumeWave().Succeeded, Is.True);
            Step(0.2f);
            Assert.That(spawner.GetOccupantCount(BuildingId.Reception), Is.EqualTo(InService(BuildingId.Reception)));
        }

        [Test]
        public void GuestsAlreadyInServiceAppearInPlaceWhenTheIslandIsShownMidWave()
        {
            // Like a restored save or a late dock: service started before the tourists were shown.
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(1.5d);
            Assert.That(InService(BuildingId.Reception), Is.EqualTo(1));

            boatArrivalSignal.NotifyArrived();
            Step(0.2f);

            var routines = Routines();
            Assert.That(routines.Count, Is.EqualTo(1));
            Assert.That((bool)Get(routines[0], "AtDestination"), Is.True, "The restored guest is already inside, not walking from the pier.");
            Assert.That(((GameObject)Get(routines[0], "Tourist")).activeSelf, Is.False, "Reception guests are hidden inside.");
        }

        [Test]
        public void AfterTheWaveGuestsWalkToThePierAndDissatisfiedGuestsLeaveWithFeedback()
        {
            StartWaveWithDockedBoat();
            for (var second = 0; second < 40 && bootstrap.CurrentPhase != GamePhase.WAVE_COMPLETE; second++)
            {
                bootstrap.AdvanceSimulation(1d);
                Step(0.25f);
            }

            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            var records = bootstrap.CurrentWaveSnapshot.CompletionRecords;
            var expected = 0;
            foreach (var departure in DissatisfiedGuestPlanner.Plan(
                         DissatisfiedGuestPlanner.CountDissatisfied(records, wait => wait <= 10d ? 100d : 0d), 6))
                expected += departure.Count;
            Assert.That(expected, Is.GreaterThan(0), "Slow single-seat service must leave some guests dissatisfied.");

            Assert.That(spawner.IsPresentingWave, Is.True, "Guests do not vanish the moment the wave completes.");
            Assert.That(visualizer.DissatisfiedDepartureCount, Is.EqualTo(expected), "Departures follow the final results.");
            Assert.That(bootstrap.CurrentWaveSnapshot.CompletionRecords.Count, Is.EqualTo(records.Count),
                "Departures add no gameplay records or penalties.");

            for (var frame = 0; frame < 200 && spawner.ActiveTouristCount > 0; frame++)
                Step(0.1f);
            Assert.That(spawner.ActiveTouristCount, Is.Zero, "Everyone reaches the pier and leaves the island.");
            Assert.That(spawner.GetOccupantCount(BuildingId.Reception), Is.Zero);
        }

        [Test]
        public void DissatisfiedDeparturesAreShownEvenWhenTheOccupancyLimitIsFull()
        {
            Set(spawner, "synchronizedTouristLimit", 3);
            StartWaveWithDockedBoat();
            for (var second = 0; second < 40 && bootstrap.CurrentPhase != GamePhase.WAVE_COMPLETE; second++)
            {
                bootstrap.AdvanceSimulation(1d);
                Step(0.25f);
            }

            var expected = 0;
            foreach (var departure in DissatisfiedGuestPlanner.Plan(DissatisfiedGuestPlanner.CountDissatisfied(
                         bootstrap.CurrentWaveSnapshot.CompletionRecords, wait => wait <= 10d ? 100d : 0d), 6))
                expected += departure.Count;

            Assert.That(expected, Is.GreaterThan(0));
            Assert.That(visualizer.DissatisfiedDepartureCount, Is.EqualTo(expected),
                "Guests still walking out after their service must not use up the farewell walkers.");
        }

        [Test]
        public void LeavingTheResultsScreenClearsEveryTourist()
        {
            StartWaveWithDockedBoat();
            bootstrap.AdvanceSimulation(0.5d);
            Step(0.2f);
            Assert.That(spawner.ActiveTouristCount, Is.GreaterThan(0));

            stateChanged.Invoke(spawner, new object[] { GamePhase.WAVE_COMPLETE, GamePhase.AWAITING_WAVE });
            Step(0.2f);

            Assert.That(spawner.IsPresentingWave, Is.False);
            Assert.That(spawner.ActiveTouristCount, Is.Zero);
            foreach (Transform child in containerObject.transform)
            {
                if (child.name.StartsWith("TouristVisual_"))
                    Assert.That(child.gameObject.activeSelf, Is.False, child.name);
            }
        }

        [Test]
        public void TouristPrefabsWithAPoseHookAreToldWhatTheGuestIsDoing()
        {
            StartWaveWithDockedBoat();
            bootstrap.AdvanceSimulation(0.5d);
            Step(0.2f);
            // The first guest's service ends, so they walk back to the pier.
            bootstrap.AdvanceSimulation(4.2d);
            Step(0.2f);
            for (var frame = 0; frame < 5; frame++)
                Step(0.1f);

            var walking = false;
            foreach (var routine in Routines())
            {
                var pose = ((GameObject)Get(routine, "Tourist")).GetComponent<RecordingPoseView>();
                walking |= pose.Poses.Contains(TouristPose.Walking);
            }

            Assert.That(walking, Is.True);
        }

        [Test]
        public void TheResortSceneDrivesTouristsFromServiceData()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                TouristVisualSpawner sceneSpawner = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    sceneSpawner = root.GetComponentInChildren<TouristVisualSpawner>(true);
                    if (sceneSpawner != null)
                        break;
                }

                Assert.That(sceneSpawner, Is.Not.Null);
                Assert.That(sceneSpawner.SynchronizeWithService, Is.True);
                Assert.That(sceneSpawner.GetComponent<GuestQueueVisualizer>(), Is.Not.Null,
                    "Queues, bubbles and departures share the synchronized tourists.");
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private void StartWaveWithDockedBoat()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(0.01d);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            boatArrivalSignal.NotifyArrived();
            Assert.That(spawner.IsPresentingWave, Is.True);
        }

        private void Step(float deltaTime)
        {
            spawnerStep.Invoke(spawner, new object[] { deltaTime });
            visualizerStep.Invoke(visualizer, new object[] { deltaTime });
        }

        private int InService(BuildingId buildingId)
        {
            foreach (var need in bootstrap.CurrentWaveSnapshot.Needs)
            {
                if (need.BuildingId == buildingId)
                    return need.ActiveServiceCount;
            }

            return 0;
        }

        private List<object> Routines()
        {
            var list = (IList)typeof(TouristVisualSpawner).GetField("touristRoutines", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(spawner);
            var result = new List<object>();
            foreach (var routine in list)
            {
                if (!(bool)Get(routine, "Completed"))
                    result.Add(routine);
            }

            return result;
        }

        private List<Vector2> TouristPositions()
        {
            var positions = new List<Vector2>();
            foreach (var routine in Routines())
                positions.Add(((RectTransform)((GameObject)Get(routine, "Tourist")).transform).anchoredPosition);
            return positions;
        }

        private static object Get(object target, string fieldName)
        {
            return target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).GetValue(target);
        }

        private static RectTransform CreatePoint(RectTransform parent, string name, Vector2 position)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = position;
            return rect;
        }

        private static void Set(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(target, value);
        }

        private sealed class RecordingPoseView : MonoBehaviour, ITouristPoseView
        {
            public readonly List<TouristPose> Poses = new List<TouristPose>();

            public void SetPose(TouristPose pose)
            {
                Poses.Add(pose);
            }
        }

        private sealed class SlowReceptionDependencies : IResortGameplayDependencySource
        {
            // One reception seat with a 4-second service: arrivals queue and some wait past the grace.
            public IBuildingSnapshotProvider BuildingProvider { get; } = new TestBuildingProvider(capacity: 1, serviceDuration: 4d);
            public IWaveDefinitionProvider WaveDefinitionProvider { get; } = new WaveProvider();
            public WaveSimulationConfig SimulationConfig { get; } = new WaveSimulationConfig(0d, 1d, 0.5d);
            public IReadOnlyList<BuildingId> InitialWorkerAssignments { get; } = new[] { BuildingId.Reception, BuildingId.Restaurant };
        }

        private sealed class WaveProvider : IWaveDefinitionProvider
        {
            public WaveDefinition GetNextWave()
            {
                return new WaveDefinition(1, 2d, new[] { new NeedDemandDefinition(NeedType.Rooms, 5) });
            }
        }
    }
}
