using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Waves;
using UnityEditor;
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
            StartWave();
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

            var first = Routines().Single(routine => UnitId(routine) != 0 && !Flag(routine, "WaitingForService"));
            AdvanceVisuals(5f);
            Assert.That(Flag(first, "AtDestination"), Is.True);
            Assert.That(ActiveVisual(first), Is.False, "Reception service is represented inside the building.");

            bootstrap.AdvanceSimulation(4.2d);
            Step(0.2f);
            Assert.That(bootstrap.CurrentWaveSnapshot.CompletionRecords.Any(record => record.NeedUnitId == 1), Is.True);
            Assert.That(Flag(first, "Leaving"), Is.True);
            Assert.That(UnitId(first), Is.Zero);
            Assert.That(spawner.GetOccupantCount(BuildingId.Reception), Is.EqualTo(InService(BuildingId.Reception)));
            AdvanceVisuals(10f);
            Assert.That(Flag(first, "Completed"), Is.True, "The released guest returns to the pier.");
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
            StartWave();
            bootstrap.AdvanceSimulation(1.5d);
            Assert.That(InService(BuildingId.Reception), Is.EqualTo(1));
            // Reopening the presenter is different from the first boat docking on a live wave.
            spawner.SynchronizeWithService = false;
            spawner.SynchronizeWithService = true;
            boatArrivalSignal.NotifyArrived();
            Step(0.2f);

            var first = Routines().Single(routine => !Flag(routine, "WaitingForService"));
            Assert.That(UnitId(first), Is.EqualTo(1));
            Assert.That(Flag(first, "AtDestination"), Is.True);
            Assert.That(ActiveVisual(first), Is.False, "Reception guests already receiving service stay inside.");
            Assert.That(Routines().Where(routine => Flag(routine, "WaitingForService")).All(routine => Flag(routine, "AtDestination")), Is.True);
            var ids = Routines().Select(UnitId).ToArray();
            boatArrivalSignal.NotifyArrived();
            Step(0.3f);
            Assert.That(Routines().Select(UnitId), Is.EqualTo(ids), "Reopening must not replay represented arrivals.");
        }

        [Test]
        public void ScriptedSaveRestoresOccupiedSeatsAndQueuesWithoutReplayingArrivals()
        {
            var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
            var save = new TestProgressionPersistence();
            Assert.That(bootstrap.TryConfigureProgression(config, save), Is.True);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(47.3d); // Wave time is 45.3 s: the fourth Drink is waiting.
            var before = bootstrap.CurrentWaveSnapshot;
            Assert.That(before.WaitingQueueLength, Is.GreaterThan(0));
            Assert.That(bootstrap.TrySaveProgress().Succeeded, Is.True);

            boatArrivalSignal.ResetArrival();
            spawner.SynchronizeWithService = false;
            Assert.That(bootstrap.TryReloadProgression(save), Is.True);
            Assert.That(bootstrap.IsAwaitingWaveResume, Is.True);
            spawner.SynchronizeWithService = true;
            Step(0.3f);
            Assert.That(Routines(), Is.Empty);

            Assert.That(bootstrap.TryResumeWave().Succeeded, Is.True);
            boatArrivalSignal.NotifyArrived(false);
            Step(0.05f);
            var restored = Routines().ToArray();
            Assert.That(restored, Is.Not.Empty);
            Assert.That(restored.All(routine => Flag(routine, "AtDestination") && UnitId(routine) > 0), Is.True);
            Assert.That(restored.Select(UnitId), Is.Unique);
            Assert.That(bootstrap.CurrentWaveSnapshot.WaitingQueueLength, Is.EqualTo(before.WaitingQueueLength));
            Assert.That(bootstrap.CurrentWaveSnapshot.ActiveServiceCount, Is.EqualTo(before.ActiveServiceCount));

            boatArrivalSignal.NotifyArrived(false);
            Step(0.3f);
            Assert.That(Routines(), Is.EquivalentTo(restored));
            bootstrap.AdvanceSimulation(4d); // Advances past only the next scheduled arrival.
            Step(0.3f);
            Assert.That(Routines().Except(restored).Count(routine => !Flag(routine, "AtDestination")), Is.EqualTo(1));
        }

        [Test]
        public void RealFifoQueueGrowsWithoutStackingAndTheSameGuestStepsIntoService()
        {
            StartWaveWithDockedBoat();
            bootstrap.AdvanceSimulation(0.5d);
            Step(0.2f);
            Assert.That(Routines().Any(routine => Flag(routine, "WaitingForService")), Is.False);

            bootstrap.AdvanceSimulation(1d);
            Step(0.3f);
            AdvanceVisuals(5f);
            var queue = Routines().Where(routine => Flag(routine, "WaitingForService")).OrderBy(UnitId).ToArray();
            Assert.That(queue.Select(UnitId), Is.EqualTo(new long[] { 2, 3 }));
            Assert.That(queue.Select(routine => (Vector2)Get(routine, "PathPosition")).Distinct().Count(), Is.EqualTo(queue.Length));

            bootstrap.AdvanceSimulation(3d);
            Step(0.3f);
            Assert.That(Flag(queue[0], "WaitingForService"), Is.False);
            Assert.That(UnitId(queue[0]), Is.EqualTo(2), "The first waiting figure keeps its identity on admission.");
            Assert.That(Flag(queue[1], "WaitingForService"), Is.True);
            Assert.That(Routines().Where(routine => UnitId(routine) > 0).Select(UnitId), Is.Unique);
        }

        [Test]
        public void CompletionBeforeArrivalTurnsBackWithoutEnteringAndSimultaneousCompletionsReleaseBothGuests()
        {
            Assert.That(bootstrap.TryConfigure(new SlowServiceDependencies(NeedType.Rooms, 0, paired: true)), Is.True);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(0.5d);
            boatArrivalSignal.NotifyArrived();
            Step(0.2f);
            var first = Routines().Where(routine => UnitId(routine) > 0).ToArray();
            Assert.That(first, Has.Length.EqualTo(2));
            Assert.That(first.All(routine => !Flag(routine, "AtDestination")), Is.True);

            bootstrap.AdvanceSimulation(4d);
            Step(0.3f);
            var completed = bootstrap.CurrentWaveSnapshot.CompletionRecords;
            Assert.That(completed.Select(record => record.ServiceCompletionTime).Distinct().Count(), Is.EqualTo(1));
            Assert.That(completed, Has.Count.EqualTo(2));
            foreach (var guest in first)
            {
                Assert.That(Flag(guest, "Leaving"), Is.True, "Each completed ticket must turn its own walker back.");
                Assert.That(UnitId(guest), Is.Zero);
                Assert.That((int)Get(guest, "RoutineIndex"), Is.EqualTo(5), "The next destination is the pier.");
            }
            Assert.That(Routines().Any(routine => UnitId(routine) == 1 || UnitId(routine) == 2), Is.False);
        }

        [Test]
        public void WorkerTransferKeepsTheQueueUntilGameplayAdmitsTheFrontGuest()
        {
            StartWave(NeedType.Drinks);
            bootstrap.AdvanceSimulation(1.5d);
            boatArrivalSignal.NotifyArrived();
            Step(0.2f);
            AdvanceVisuals(7f);
            var front = Routines().Where(routine => Flag(routine, "WaitingForService")).OrderBy(UnitId).First();

            Assert.That(bootstrap.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Step(0.3f);
            Assert.That(Flag(front, "WaitingForService"), Is.True, "Moving the Worker cannot remove someone from the line.");
            bootstrap.AdvanceSimulation(4d);
            Step(0.3f);
            Assert.That(Flag(front, "WaitingForService"), Is.False);
            Assert.That(UnitId(front), Is.EqualTo(2));
        }

        [Test]
        public void ScheduledGuestsStartAtThePierAndKeepTheirVisualWhenEnteringServiceFromTheQueue()
        {
            StartWave(NeedType.Drinks, visualGuestCount: 3);
            boatArrivalSignal.NotifyArrived();
            var pier = ((RectTransform)Get(spawner, "spawnPoint")).anchoredPosition;
            var arrivals = new HashSet<object>();
            var queued = new HashSet<object>();
            var admittedFromQueue = false;

            for (var frame = 0; frame < 800; frame++)
            {
                bootstrap.AdvanceSimulation(0.05d);
                Step(0.05f);
                foreach (var routine in Routines())
                {
                    // Visitors already ashore who take a later place in line are not boardings (SCRUM-139).
                    if (!Flag(routine, "Onshore") && arrivals.Add(routine))
                        Assert.That(Vector2.Distance((Vector2)Get(routine, "PathPosition"), pier), Is.LessThan(25f));

                    if ((bool)Get(routine, "WaitingForService"))
                        queued.Add(routine);
                    else if (queued.Contains(routine) && !(bool)Get(routine, "Leaving"))
                        admittedFromQueue = true;
                }
            }

            Assert.That(arrivals, Has.Count.EqualTo(3));
            Assert.That(admittedFromQueue, Is.True);
            Assert.That(bootstrap.CurrentWaveSnapshot.DemandArrived, Is.EqualTo(5));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ResortSceneShowsAll52WaveEightArrivalsFromThePier(bool purchaseOptionalBuildings, bool blockPoolEntrance)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                var (sceneSpawner, sceneQueues, nodes) = BindSceneSpawner(scene);

                var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                    "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
                config.InitialCoins = 100;
                var preset = ResortProgressionRuntime.CreateDebugWavePreset(config, 8);
                Assert.That(bootstrap.TryConfigureProgression(config, new TestProgressionPersistence { Data = preset }), Is.True);
                if (purchaseOptionalBuildings)
                {
                    Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                    Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.True);
                }

                RenderOwnedBuildings(nodes);
                if (blockPoolEntrance)
                    nodes.Single(node => node.name == "PoolEntrancePoint").anchoredPosition += Vector2.up * 10000f;

                Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
                boatArrivalSignal.NotifyArrived();
                var pier = (Vector2)sceneSpawner.TouristContainer.InverseTransformPoint(
                    ((RectTransform)Get(sceneSpawner, "spawnPoint")).position);
                var arrivals = new HashSet<object>();
                var visited = new HashSet<BuildingId>();
                var sawLounger = false;
                var sawPoolService = false;

                for (var frame = 0; frame < 1850; frame++)
                {
                    bootstrap.AdvanceSimulation(0.05d);
                    if (blockPoolEntrance && !sawPoolService) sawPoolService = InService(BuildingId.Pool) > 0;
                    spawnerStep.Invoke(sceneSpawner, new object[] { 0.05f });
                    visualizerStep.Invoke(sceneQueues, new object[] { 0.05f });
                    foreach (var visitor in (IList)Get(sceneSpawner, "touristRoutines"))
                    {
                        // Visitors already ashore who take a later place in line are not boardings (SCRUM-139).
                        if (!Flag(visitor, "Onshore") && arrivals.Add(visitor))
                        {
                            Assert.That(Vector2.Distance((Vector2)Get(visitor, "PathPosition"), pier), Is.LessThan(25f));
                        }
                        var id = UnitId(visitor);
                        if (id > 0) visited.Add((BuildingId)Get(visitor, "AssignedBuilding"));
                        sawLounger |= Get(visitor, "PoolSeat") is RectTransform;
                    }
                }

                Assert.That(arrivals, Has.Count.EqualTo(52));
                Assert.That((int)Get(sceneSpawner, "scriptedVisitorsArrived"), Is.EqualTo(52), "Queue assignment adds no boardings.");
                if (blockPoolEntrance)
                {
                    Assert.That(sawPoolService, Is.True, "An unreachable entrance must not block gameplay service.");
                    Assert.That(sawLounger, Is.False, "Never place fallback figures through a blocked Pool entrance.");
                }
                else
                {
                    Assert.That(visited, Has.Count.EqualTo(purchaseOptionalBuildings ? 5 : 3));
                }
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void PoolLoungerIsReleasedOnCompletionAndReusedByAnotherActiveService()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                var (sceneSpawner, _, nodes) = BindSceneSpawner(scene);
                var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                    "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
                config.InitialCoins = 100;
                // Fixture-only demand isolates the Pool until other services arrive at the end.
                config.ScriptedWaves[7] = new ScriptedWaveProgression { Guests = 52, Rooms = 1, Drinks = 1, Food = 1, Relax = 18 };
                var save = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWavePreset(config, 8) };
                Assert.That(bootstrap.TryConfigureProgression(config, save), Is.True);
                Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                RenderOwnedBuildings(nodes);
                Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
                boatArrivalSignal.NotifyArrived();

                bootstrap.AdvanceSimulation(7.05d);
                Assert.That(InService(BuildingId.Pool), Is.EqualTo(1));
                for (var i = 0; i < 500; i++) spawnerStep.Invoke(sceneSpawner, new object[] { 0.05f });
                var first = ((IList)Get(sceneSpawner, "touristRoutines")).Cast<object>()
                    .Single(guest => UnitId(guest) != 0);
                var seat = Get(first, "PoolSeat") as RectTransform;
                Assert.That(seat, Is.Not.Null, "An active Pool guest reaches an authored lounger.");

                bootstrap.AdvanceSimulation(12d);
                Assert.That(Get(first, "PoolSeat"), Is.Null, "Completion releases the lounger immediately.");
                for (var i = 0; i < 500; i++) spawnerStep.Invoke(sceneSpawner, new object[] { 0.05f });
                Assert.That(((IList)Get(sceneSpawner, "touristRoutines")).Cast<object>()
                    .Any(guest => UnitId(guest) > 0 && ReferenceEquals(Get(guest, "PoolSeat"), seat)), Is.True,
                    "A later active need can use the same lounger.");
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private (TouristVisualSpawner Spawner, GuestQueueVisualizer Queues, RectTransform[] Nodes)
            BindSceneSpawner(UnityEngine.SceneManagement.Scene scene, bool individualVisitors = false)
        {
            var nodes = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RectTransform>(true)).ToArray();
            var sceneSpawner = nodes.Single(node => node.name == "TouristVisuals").GetComponent<TouristVisualSpawner>();
            var sceneQueues = sceneSpawner.GetComponent<GuestQueueVisualizer>();
            Set(sceneSpawner, "individualTouristLifecycle", individualVisitors);
            Set(sceneSpawner, "gameplayBootstrap", bootstrap);
            Set(sceneSpawner, "boatArrivalSignal", boatArrivalSignal);
            Set(sceneSpawner, "receptionEntryPoint", nodes.Single(node => node.name == "ReceptionEntrancePoint"));
            Set(sceneSpawner, "restaurantEntryPoint", nodes.Single(node => node.name == "RestaurantEntrancePoint"));
            Set(sceneSpawner, "receptionNavigationObstacle", nodes.FirstOrDefault(node => node.name == "Reception"));
            Set(sceneSpawner, "barNavigationObstacle", nodes.FirstOrDefault(node => node.name == "BeachBarSprite"));
            Set(sceneQueues, "gameplayBootstrap", bootstrap);
            typeof(TouristVisualSpawner).GetMethod("BindToGameplay", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(sceneSpawner, null);

            return (sceneSpawner, sceneQueues, nodes);
        }

        [TestCase(1, 12, 22, 1)]
        [TestCase(2, 18, 44, 1)]
        [TestCase(3, 24, 48, 1)]
        [TestCase(4, 26, 56, 1)]
        [TestCase(5, 34, 76, 2)]
        [TestCase(6, 40, 95, 1)]
        [TestCase(7, 42, 105, 1)]
        [TestCase(8, 52, 135, 1)]
        [TestCase(8, 52, 135, 3)]
        public void IndividualVisitorsBoardOnceAndMatchPhysicalServiceInTheResortScene(
            int waveId, int expectedTourists, int expectedNeeds, int startingBuildingLevel)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                var (sceneSpawner, queues, nodes) = BindSceneSpawner(scene, individualVisitors: true);
                var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                    "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
                config.InitialCoins = 1000;
                var preset = ResortProgressionRuntime.CreateDebugWavePreset(config, waveId);
                foreach (var building in preset.Buildings.Where(building => building.Level > 0))
                    building.Level = startingBuildingLevel;
                var save = new TestProgressionPersistence { Data = preset };
                Assert.That(bootstrap.TryConfigureProgression(config, save), Is.True);
                if (waveId >= 4)
                    Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                if (waveId >= 7)
                    Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.True);
                RenderOwnedBuildings(nodes);
                Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);

                const float step = 0.1f;
                void Frame()
                {
                    bootstrap.AdvanceSimulation(step);
                    spawnerStep.Invoke(sceneSpawner, new object[] { step });
                    visualizerStep.Invoke(queues, new object[] { step });
                }

                for (var frame = 0; frame < 60; frame++)
                    Frame();
                Assert.That(sceneSpawner.ActiveTouristCount, Is.Zero);
                Assert.That(bootstrap.CurrentWaveSnapshot.ActiveServiceCount, Is.Zero);
                boatArrivalSignal.NotifyArrived();

                var identities = new HashSet<int>();
                var boarding = new HashSet<int>();
                var servedBuildings = new HashSet<BuildingId>();
                var boardedTourists = new HashSet<int>();
                var maxWaiting = 0;
                var peakQueue = 0;
                var exerciseRestore = waveId == 1 || waveId == 8 && startingBuildingLevel == 1;
                var savedAndRestored = false;
                var movedWorker = false;
                var lastFrame = 0;
                var mostRecentCompletion = 0;
                var completed = 0;
                for (; lastFrame < 9000 && bootstrap.CurrentPhase != GamePhase.WAVE_COMPLETE; lastFrame++)
                {
                    Frame();
                    var routines = ((IList)Get(sceneSpawner, "touristRoutines")).Cast<object>().ToArray();
                    var frameIds = new HashSet<int>();
                    var leaving = 0;
                    foreach (var routine in routines)
                    {
                        var id = (int)Get(routine, "TouristId");
                        Assert.That(frameIds.Add(id), Is.True, "Each identity has at most one figure.");
                        var phase = (TouristVisitPhase)Get(routine, "VisitPhase");
                        if (identities.Add(id))
                        {
                            Assert.That(phase, Is.EqualTo(TouristVisitPhase.Disembarking));
                            boarding.Add(id);
                        }
                        if ((float)Get(routine, "BoardingFadeRemaining") > 0f)
                            boardedTourists.Add(id);
                        if (phase == TouristVisitPhase.Departing)
                            leaving++;
                    }
                    Assert.That(routines.Count(routine => (TouristVisitPhase)Get(routine, "VisitPhase")
                        == TouristVisitPhase.Disembarking), Is.LessThanOrEqualTo(1));
                    var wave = bootstrap.CurrentWaveSnapshot;
                    if (wave.CompletedUnits != completed)
                    {
                        completed = wave.CompletedUnits;
                        mostRecentCompletion = lastFrame;
                    }
                    if (wave.ArrivalsClosed && wave.Backlog > 0 && lastFrame - mostRecentCompletion > 1500)
                        break;
                    foreach (var service in wave.Needs)
                    {
                        Assert.That(sceneSpawner.GetOccupantCount(service.BuildingId), Is.EqualTo(service.ActiveServiceCount),
                            $"Occupied seats match at {service.BuildingId} in frame {lastFrame}.");
                        Assert.That(queues.GetVisibleGuestCount(service.BuildingId), Is.EqualTo(service.WaitingQueueLength),
                            $"Visible line matches at {service.BuildingId} in frame {lastFrame}.");
                        if (service.ActiveServiceCount > 0)
                            servedBuildings.Add(service.BuildingId);
                        if (service.BuildingId == BuildingId.BeachBar)
                            Assert.That(sceneSpawner.VisibleBarSeatCount, Is.EqualTo(service.ActiveServiceCount));
                        if (service.BuildingId == BuildingId.Restaurant)
                            Assert.That(sceneSpawner.VisibleRestaurantSeatCount, Is.EqualTo(service.ActiveServiceCount));
                        if (service.BuildingId == BuildingId.Pool)
                        {
                            var loungers = routines.Where(routine => (TouristVisitPhase)Get(routine, "VisitPhase") == TouristVisitPhase.InService
                                    && (BuildingId)Get(routine, "AssignedBuilding") == BuildingId.Pool
                                    && Flag(routine, "AtDestination"))
                                .Select(routine => Get(routine, "PoolSeat")).ToArray();
                            Assert.That(loungers.Count(lounger => lounger != null), Is.EqualTo(service.ActiveServiceCount));
                            Assert.That(loungers.Distinct().Count(), Is.EqualTo(loungers.Length));
                        }
                        maxWaiting = System.Math.Max(maxWaiting, service.WaitingQueueLength);
                    }
                    if (maxWaiting > peakQueue)
                    {
                        peakQueue = maxWaiting;
                        var slots = wave.Needs.SelectMany(need => queues.GetQueueSlots(need.BuildingId)).ToArray();
                        Assert.That(slots.Distinct().Count(), Is.EqualTo(slots.Length));
                    }
                    if (leaving > 0)
                        Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

                    if (waveId == 8 && startingBuildingLevel == 1 && !movedWorker && wave.WaitingQueueLength > 0)
                    {
                        var staffed = wave.WorkerAssignments.Select(worker => worker.BuildingId).ToArray();
                        var destination = wave.Needs.First(need => !staffed.Contains(need.BuildingId)).BuildingId;
                        Assert.That(bootstrap.TryReassignWorker(staffed[0], destination).Succeeded, Is.True);
                        movedWorker = true;
                    }

                    if (exerciseRestore && !savedAndRestored && bootstrap.ActiveWaveElapsed > 35 && wave.ActiveServiceCount > 0)
                    {
                        var positions = routines.ToDictionary(routine => (int)Get(routine, "TouristId"),
                            routine => (Vector2)Get(routine, "PathPosition"));
                        if (waveId == 8)
                        {
                            var suspend = typeof(ResortGameplayBootstrap).GetMethod("OnApplicationPause",
                                BindingFlags.Instance | BindingFlags.NonPublic);
                            var time = bootstrap.SimulationTime;
                            suspend.Invoke(bootstrap, new object[] { true });
                            Frame();
                            Assert.That(bootstrap.SimulationTime, Is.EqualTo(time));
                            suspend.Invoke(bootstrap, new object[] { false });
                            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                            Assert.That(boatArrivalSignal.HasArrived, Is.True);
                        }
                        Assert.That(bootstrap.TryPauseWave().Succeeded, Is.True);
                        for (var frame = 0; frame < 15; frame++)
                            Frame();
                        foreach (var routine in routines)
                            Assert.That((Vector2)Get(routine, "PathPosition"),
                                Is.EqualTo(positions[(int)Get(routine, "TouristId")]));
                        Assert.That(bootstrap.TrySaveProgress().Succeeded, Is.True);
                        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.Guid.NewGuid().ToString("N") + ".json");
                        try
                        {
                            var disk = new JsonFileProgressionPersistence(path);
                            disk.Save(save.Data);
                            save.Data = disk.Load();
                        }
                        finally { System.IO.File.Delete(path); }
                        Assert.That(bootstrap.TryReloadProgression(save), Is.True, bootstrap.ConfigurationDiagnostic);
                        Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_PAUSED));
                        Frame();
                        Assert.That(bootstrap.TryResumeWave().Succeeded, Is.True);
                        savedAndRestored = true;
                    }
                }
                Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE),
                    $"Wave blocked after {lastFrame} frames. Completed {bootstrap.CurrentWaveSnapshot.CompletedUnits}/{expectedNeeds}. " +
                    string.Join(", ", ((IList)Get(sceneSpawner, "touristRoutines")).Cast<object>()
                        .Select(r => $"{Get(r, "TouristId")} {Get(r, "VisitPhase")} {Get(r, "AssignedBuilding")} " +
                            $"at {Get(r, "PathPosition")} with rank {Get(r, "QueueRank")}, " +
                            $"route {Get(r, "RouteIndex")}/{((IList)Get(r, "Route")).Count}, ready {Get(r, "RouteReady")}, " +
                            $"exiting {Get(r, "LeavingBuilding")}, settled {Get(r, "AtDestination")}")));
                Assert.That(boarding, Has.Count.EqualTo(expectedTourists));
                Assert.That(boardedTourists, Has.Count.EqualTo(expectedTourists));
                Assert.That(bootstrap.CurrentWaveSnapshot.CompletionRecords, Has.Count.EqualTo(expectedNeeds));
                Assert.That(servedBuildings, Has.Count.EqualTo(waveId < 4 ? 3 : waveId < 7 ? 4 : 5));
                if (startingBuildingLevel == 1)
                    Assert.That(maxWaiting, Is.Positive);
                Assert.That(savedAndRestored, Is.EqualTo(exerciseRestore));
                if (waveId == 8 && startingBuildingLevel == 1)
                    Assert.That(movedWorker, Is.True);
                Assert.That(sceneSpawner.ActiveTouristCount, Is.Zero);
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private void RenderOwnedBuildings(RectTransform[] nodes)
        {
            // Preview scenes do not run the island art presenter's OnEnable. In gameplay,
            // it activates the owned Pool and its child lounger layouts on BuildingsChanged.
            var presenter = nodes.SelectMany(node => node.GetComponents<MonoBehaviour>())
                .Single(component => component != null && component.GetType().Name == "ResortIslandPresenter");
            Set(presenter, "gameplay", bootstrap);
            presenter.GetType().GetMethod("Render", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(presenter, new object[] { bootstrap.Buildings });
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

        [Test]
        public void BeachBarGuestsHoldADrinkOnlyWhileSeated()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_ResortEmpire/Prefabs/Characters/TouristCharacter.prefab");
            Assert.That(prefab, Is.Not.Null);
            Set(spawner, "touristPrefab", prefab);

            StartWave(NeedType.Drinks);
            bootstrap.AdvanceSimulation(1.5d);
            Assert.That(InService(BuildingId.BeachBar), Is.EqualTo(1));
            boatArrivalSignal.NotifyArrived();
            Step(0.2f);

            var representative = Routines().Single(routine => UnitId(routine) == 1);
            Assert.That(Flag(representative, "AtDestination"), Is.False);
            var tourist = (GameObject)Get(representative, "Tourist");
            Assert.That(tourist.transform.Find("TouristProp"), Is.Null, "Approaching guests do not hold drinks.");
            AdvanceVisuals(12f);
            Assert.That(Flag(representative, "AtDestination"), Is.True);
            Assert.That(spawner.VisibleBarSeatCount, Is.EqualTo(1));
            var prop = tourist.transform.Find("TouristProp")?.GetComponent<Image>();
            Assert.That(prop, Is.Not.Null);
            Assert.That(prop.isActiveAndEnabled, Is.True);
            Assert.That(prop.sprite.name, Is.EqualTo("tourist-drink"));

            bootstrap.AdvanceSimulation(7d);
            Assert.That(Flag(representative, "Leaving"), Is.True);
            Assert.That(prop.isActiveAndEnabled, Is.False, "Completion clears the drink before the next visual frame.");
            Step(0.3f);
            AdvanceVisuals(12f);
            var next = Routines().Single(routine => UnitId(routine) == 2);
            Assert.That(Flag(next, "AtDestination"), Is.True, "A waiting guest can reuse the released stool.");
            Assert.That(spawner.VisibleBarSeatCount, Is.EqualTo(1));
        }

        private void AdvanceVisuals(float seconds)
        {
            for (var elapsed = 0f; elapsed < seconds; elapsed += 0.05f)
                Step(0.05f);
        }

        private static bool Flag(object routine, string field) => (bool)Get(routine, field);
        private static long UnitId(object routine) => (long)Get(routine, "NeedUnitId");
        private static bool ActiveVisual(object routine) => ((GameObject)Get(routine, "Tourist")).activeSelf;

        private void StartWave(NeedType need = NeedType.Rooms, int visualGuestCount = 0)
        {
            Assert.That(bootstrap.TryConfigure(new SlowServiceDependencies(need, visualGuestCount)), Is.True);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
        }

        private void StartWaveWithDockedBoat()
        {
            StartWave();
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

        private sealed class SlowServiceDependencies : IResortGameplayDependencySource
        {
            public SlowServiceDependencies(NeedType need, int visualGuestCount, bool paired = false)
            {
                WaveDefinitionProvider = new WaveProvider(need, visualGuestCount, paired);
            }

            // A single slow seat per building makes arrivals queue and wait past the grace.
            public IBuildingSnapshotProvider BuildingProvider { get; } = new TestBuildingProvider(capacity: 1, serviceDuration: 4d);
            public IWaveDefinitionProvider WaveDefinitionProvider { get; }
            public WaveSimulationConfig SimulationConfig { get; } = new WaveSimulationConfig(0d, 1d, 0.5d);
            public IReadOnlyList<BuildingId> InitialWorkerAssignments { get; } = new[] { BuildingId.Reception, BuildingId.Restaurant };
        }

        private sealed class WaveProvider : IWaveDefinitionProvider
        {
            private readonly NeedType need;
            private readonly int visualGuestCount;
            private readonly bool paired;

            public WaveProvider(NeedType need, int visualGuestCount, bool paired)
            {
                this.need = need;
                this.visualGuestCount = visualGuestCount;
                this.paired = paired;
            }

            public WaveDefinition GetNextWave()
            {
                var demands = new List<NeedDemandDefinition> { new NeedDemandDefinition(need, 5) };
                if (paired) demands.Add(new NeedDemandDefinition(NeedType.Food, 5));
                return new WaveDefinition(1, 2d, demands, visualGuestCount: visualGuestCount);
            }
        }
    }
}
