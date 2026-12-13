using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Waves;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class TouristVisualSpawnerTests
    {
        private GameObject bootstrapObject;
        private ResortGameplayBootstrap bootstrap;
        private GameObject spawnerObject;
        private TouristVisualSpawner spawner;
        private GameObject containerObject;
        private RectTransform spawnPoint;
        private RectTransform receptionEntryPoint;
        private RectTransform restaurantEntryPoint;
        private RectTransform barSeatOverlay;
        private GameObject touristPrefab;
        private GameObject boatSignalObject;
        private BoatArrivalSignal boatArrivalSignal;
        private GameObject islandBaseObject;
        private Texture2D navigationTexture;

        [SetUp]
        public void SetUp()
        {
            ResortDebugLevelOverride.Clear();
            bootstrapObject = new GameObject("TouristVisualBootstrapTest");
            bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            Assert.That(bootstrap.TryConfigure(new TestDependencies()), Is.True);

            containerObject = new GameObject("TouristContainer");
            containerObject.AddComponent<RectTransform>();
            var spawnPointObject = new GameObject("TouristSpawnPoint");
            spawnPoint = spawnPointObject.AddComponent<RectTransform>();
            spawnPoint.SetParent(containerObject.transform, false);
            spawnPoint.anchoredPosition = new Vector2(123f, -45f);

            touristPrefab = new GameObject("TouristCharacter");
            touristPrefab.AddComponent<RectTransform>();
            var image = touristPrefab.AddComponent<Image>();
            image.raycastTarget = true;
            touristPrefab.SetActive(false);

            boatSignalObject = new GameObject("BoatArrivalSignal");
            boatArrivalSignal = boatSignalObject.AddComponent<BoatArrivalSignal>();

            islandBaseObject = new GameObject("IslandBase");
            var islandBase = islandBaseObject.AddComponent<RectTransform>();
            islandBase.sizeDelta = new Vector2(1448f, 1086f);
            navigationTexture = new Texture2D(181, 136, TextureFormat.RGBA32, false);
            var pixels = new Color32[181 * 136];
            for (var index = 0; index < pixels.Length; index++)
                pixels[index] = new Color32(255, 255, 255, 255);
            navigationTexture.SetPixels32(pixels);
            navigationTexture.Apply();

            var reception = CreateDestination("TouristReceptionPoint", new Vector2(200f, -50f));
            var receptionExit = CreateDestination("TouristReceptionExitPoint", new Vector2(100f, 20f));
            var bar = CreateDestination("TouristBarSeatPoint", new Vector2(250f, 10f));
            var restaurant = CreateDestination("TouristRestaurantPoint", new Vector2(300f, -20f));
            receptionEntryPoint = CreateDestination("ReceptionEntrancePoint", new Vector2(190f, -45f));
            restaurantEntryPoint = CreateDestination("RestaurantEntrancePoint", new Vector2(480f, -100f));
            var barSeatOverlayObject = new GameObject("TouristBarSeatOverlay");
            barSeatOverlay = barSeatOverlayObject.AddComponent<RectTransform>();
            barSeatOverlay.SetParent(containerObject.transform, false);

            spawnerObject = new GameObject("TouristVisualSpawnerTest");
            spawnerObject.SetActive(false);
            spawner = spawnerObject.AddComponent<TouristVisualSpawner>();
            SetPrivateField(spawner, "gameplayBootstrap", bootstrap);
            SetPrivateField(spawner, "boatArrivalSignal", boatArrivalSignal);
            SetPrivateField(spawner, "touristContainer", containerObject.GetComponent<RectTransform>());
            SetPrivateField(spawner, "spawnPoint", spawnPoint);
            SetPrivateField(spawner, "islandBase", islandBase);
            SetPrivateField(spawner, "navigationMapTexture", navigationTexture);
            SetPrivateField(spawner, "receptionPoint", reception);
            SetPrivateField(spawner, "receptionExitPoint", receptionExit);
            SetPrivateField(spawner, "barSeatPoint", bar);
            SetPrivateField(spawner, "barSeatOverlay", barSeatOverlay);
            SetPrivateField(spawner, "restaurantPoint", restaurant);
            SetPrivateField(spawner, "receptionEntryPoint", receptionEntryPoint);
            SetPrivateField(spawner, "restaurantEntryPoint", restaurantEntryPoint);
            SetPrivateField(spawner, "touristPrefab", touristPrefab);
            SetPrivateField(spawner, "touristCount", 5);
            spawnerObject.SetActive(true);
            typeof(TouristVisualSpawner).GetMethod(
                "BindToGameplay", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(spawner, null);
        }

        [TearDown]
        public void TearDown()
        {
            ResortDebugLevelOverride.Clear();
            typeof(TouristVisualSpawner).GetMethod(
                "UnbindFromGameplay", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(spawner, null);
            Object.DestroyImmediate(spawnerObject);
            Object.DestroyImmediate(touristPrefab);
            Object.DestroyImmediate(containerObject);
            Object.DestroyImmediate(boatSignalObject);
            Object.DestroyImmediate(islandBaseObject);
            Object.DestroyImmediate(navigationTexture);
            Object.DestroyImmediate(bootstrapObject);
        }

        [Test]
        public void ResortSceneUsesOneAtlasPerWaveAndRotatesTouristsWhenItReturns()
        {
            const string atlasFolder = "Assets/_ResortEmpire/Art/Shared/WorldAndUI/Characters/Tourists/";
            var atlasNames = new[] { "tourists-atlas.png", "tourists-atlas-2.png", "tourists-atlas-3.png" };
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                var sceneSpawner = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<TouristVisualSpawner>(true))
                    .Single();
                var groupLeaders = new HashSet<Sprite>();
                foreach (var waveId in new[] { 4, 2, 1, 7, 5, 8, 3, 6 })
                {
                    var expectedAtlas = atlasFolder + atlasNames[(waveId - 1) % atlasNames.Length];
                    for (var index = 0; index < 12; index++)
                    {
                        var sprite = sceneSpawner.GetTouristSprite(waveId, index);
                        Assert.That(AssetDatabase.GetAssetPath(sprite), Is.EqualTo(expectedAtlas), $"Wave {waveId}, guest {index}");
                    }
                    Assert.That(groupLeaders.Add(sceneSpawner.GetTouristSprite(waveId, 0)), Is.True,
                        $"Wave {waveId} should start with a different tourist even when its atlas returns.");
                }
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void WaveLifecycleShowsTouristsDuringActiveAndPausedPhasesThenHidesThem()
        {
            Assert.That(spawner.ActiveTouristCount, Is.Zero);

            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True, "Starting the visual test wave failed.");
            Assert.That(spawner.ActiveTouristCount, Is.Zero, "Tourists wait for the boat to reach the dock.");
            bootstrap.AdvanceSimulation(1d);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(spawner.ActiveTouristCount, Is.Zero, "Tourists wait for the arrival signal.");
            boatArrivalSignal.NotifyArrived();
            Assert.That(spawner.ActiveTouristCount, Is.EqualTo(5), "No tourists appeared after boat arrival.");
            Assert.That(containerObject.transform.childCount, Is.EqualTo(13));
            Assert.That(bootstrap.TryPauseWave().Succeeded, Is.True, "Pausing the visual test wave failed.");
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_PAUSED));
            Assert.That(spawner.ActiveTouristCount, Is.EqualTo(5), "Tourists disappeared when the wave was paused.");

            Assert.That(bootstrap.TryResumeWave().Succeeded, Is.True, "Resuming the visual test wave failed.");
            bootstrap.AdvanceSimulation(100d);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            Assert.That(spawner.ActiveTouristCount, Is.Zero);
            Assert.That(containerObject.transform.childCount, Is.EqualTo(13), "The pool is reused instead of recreated.");
        }

        [Test]
        public void RepeatedActivePhaseNotificationsDoNotDuplicateTouristsAndImagesDoNotInterceptRaycasts()
        {
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(stateChanged, Is.Not.Null);

            boatArrivalSignal.NotifyArrived();
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });
            stateChanged.Invoke(spawner, new object[] { GamePhase.WAVE_INCOMING, GamePhase.WAVE_ACTIVE });

            Assert.That(spawner.ActiveTouristCount, Is.EqualTo(5));
            Assert.That(containerObject.transform.childCount, Is.EqualTo(13));
            foreach (var image in containerObject.GetComponentsInChildren<Image>(true))
                Assert.That(image.raycastTarget, Is.False);
        }

        [Test]
        public void TouristsLeaveFromTheSamePierPointWithoutRandomSpread()
        {
            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var tourists = containerObject.GetComponentsInChildren<Image>(true);
            Assert.That(tourists, Has.Length.EqualTo(5));
            for (var index = 0; index < tourists.Length; index++)
                Assert.That(Vector2.Distance(tourists[index].rectTransform.anchoredPosition,
                    spawnPoint.anchoredPosition), Is.LessThan(7f));
        }

        [Test]
        public void TouristsStartOnTheBoatThenCrossToThePier()
        {
            var boat = new GameObject("BoatVisualTest", typeof(RectTransform), typeof(BoatArrivalSignal));
            try
            {
                var boatRect = boat.GetComponent<RectTransform>();
                boatRect.SetParent(containerObject.transform, false);
                boatRect.anchoredPosition = spawnPoint.anchoredPosition + new Vector2(-80f, -70f);
                typeof(TouristVisualSpawner).GetMethod("UnbindFromGameplay", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(spawner, null);
                SetPrivateField(spawner, "boatArrivalSignal", boat.GetComponent<BoatArrivalSignal>());
                typeof(TouristVisualSpawner).GetMethod("BindToGameplay", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(spawner, null);

                boat.GetComponent<BoatArrivalSignal>().NotifyArrived();
                typeof(TouristVisualSpawner).GetMethod("HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

                var routine = ((IList)GetPrivateField(spawner, "touristRoutines"))[0];
                var route = (IList)GetPrivateField(routine, "Route");
                Assert.That(Vector2.Distance((Vector2)GetPrivateField(routine, "PathPosition"), boatRect.anchoredPosition),
                    Is.LessThan(1f));
                Assert.That(Vector2.Distance((Vector2)route[1], spawnPoint.anchoredPosition), Is.LessThan(1f));
            }
            finally
            {
                Object.DestroyImmediate(boat);
            }
        }

        [Test]
        public void TouristsHaveMovementAwayFromSpawnAfterArrival()
        {
            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var routine = routines[0];
            var move = typeof(TouristVisualSpawner).GetMethod(
                "MoveAlongRoutine", BindingFlags.Instance | BindingFlags.NonPublic);
            var tourist = (GameObject)GetPrivateField(routine, "Tourist");
            var startPosition = tourist.GetComponent<RectTransform>().anchoredPosition;

            SetPrivateField(routine, "StartDelayRemaining", 0f);
            move.Invoke(spawner, new[] { routine, (object)1f });

            Assert.That(Vector2.Distance(tourist.GetComponent<RectTransform>().anchoredPosition,
                startPosition), Is.GreaterThan(1f), "Tourist remained at its spawn point instead of following its route.");
        }

        [Test]
        public void IndividualTouristWalksThroughPortalBeforeReappearing()
        {
            FindPrivateMethod("SetWaveVisibility", 1).Invoke(spawner, new object[] { true });
            var routine = ((IList)GetPrivateField(spawner, "touristRoutines"))[0];
            var entrance = new Vector2(10f, 50f);
            var exit = new Vector2(100f, 50f);
            SetLastLeg(routine, entrance, entrance);
            ((IList)GetPrivateField(routine, "Route")).Add(exit);
            ((IList)GetPrivateField(routine, "Route")).Add(exit + Vector2.right * 20f);
            SetPrivateField(routine, "TouristId", 1);
            SetPrivateField(routine, "PortalEntryRouteIndex", 0);
            SetPrivateField(routine, "PortalExitRouteIndex", 1);
            var guest = (GameObject)GetPrivateField(routine, "Tourist");
            var step = FindPrivateMethod("MoveAlongRoutine", 2);
            step.Invoke(spawner, new[] { routine, (object)0.1f });
            var position = (Vector2)GetPrivateField(routine, "PathPosition");
            Assert.That(position.x, Is.GreaterThan(entrance.x).And.LessThan(exit.x));
            Assert.That(guest.activeSelf, Is.False);
            step.Invoke(spawner, new[] { routine, (object)5f });
            Assert.That(GetPrivateField(routine, "PathPosition"), Is.EqualTo(exit));
            Assert.That(guest.activeSelf, Is.True);
        }

        [Test]
        public void TouristUsesItsWholeWalkingStepAcrossWaypointsWithoutBobbingOffThePath()
        {
            FindPrivateMethod("SetWaveVisibility", 1).Invoke(spawner, new object[] { true });
            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var routine = routines[0];
            var start = new Vector2(10f, 50f);
            SetLastLeg(routine, start, new Vector2(14f, 50f));
            ((IList)GetPrivateField(routine, "Route")).Add(new Vector2(100f, 50f));
            var speed = (float)GetPrivateField(spawner, "walkSpeed");

            FindPrivateMethod("MoveAlongRoutine", 2).Invoke(spawner, new[] { routine, (object)0.25f });

            var pathPosition = (Vector2)GetPrivateField(routine, "PathPosition");
            var guest = ((GameObject)GetPrivateField(routine, "Tourist")).transform;
            Assert.That(pathPosition.x, Is.EqualTo(start.x + speed * 0.25f).Within(0.001f));
            Assert.That(pathPosition.y, Is.EqualTo(start.y));
            Assert.That(Vector2.Distance(guest.position, containerObject.transform.TransformPoint(pathPosition)), Is.LessThan(0.001f));
        }

        [Test]
        public void WalkingGuestsAreSortedByDepthWithoutReorderingAuthoredMarkers()
        {
            FindPrivateMethod("SetWaveVisibility", 1).Invoke(spawner, new object[] { true });
            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var first = ((GameObject)GetPrivateField(routines[0], "Tourist")).GetComponent<RectTransform>();
            var second = ((GameObject)GetPrivateField(routines[1], "Tourist")).GetComponent<RectTransform>();
            var draw = FindPrivateMethod("SetWalkingPosition", 2);
            var markerOrder = spawnPoint.GetSiblingIndex();

            draw.Invoke(spawner, new object[] { first, new Vector2(0f, 0f) });
            draw.Invoke(spawner, new object[] { second, new Vector2(0f, 20f) });
            Assert.That(first.GetSiblingIndex(), Is.GreaterThan(second.GetSiblingIndex()));

            draw.Invoke(spawner, new object[] { first, new Vector2(0f, 40f) });
            Assert.That(first.GetSiblingIndex(), Is.LessThan(second.GetSiblingIndex()));
            Assert.That(spawnPoint.GetSiblingIndex(), Is.EqualTo(markerOrder));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BarApproachRendersBetweenBarAndReception(bool obstacleIsChildOfBuilding)
        {
            containerObject.transform.SetParent(islandBaseObject.transform, false);
            var barVisual = new GameObject("BeachBarVisual", typeof(RectTransform)).GetComponent<RectTransform>();
            barVisual.SetParent(islandBaseObject.transform, false);
            var barSprite = new GameObject("BeachBarSprite", typeof(RectTransform)).GetComponent<RectTransform>();
            barSprite.SetParent(barVisual, false);
            SetPrivateField(spawner, "barNavigationObstacle", barSprite);
            var receptionVisual = new GameObject("ReceptionVisual", typeof(RectTransform)).transform;
            receptionVisual.SetParent(islandBaseObject.transform, false);
            barSeatOverlay.SetParent(islandBaseObject.transform, false);
            var roofObstacle = new GameObject("Reception", typeof(RectTransform)).GetComponent<RectTransform>();
            roofObstacle.SetParent(receptionVisual, false);

            boatArrivalSignal.NotifyArrived();
            FindPrivateMethod("HandleStateChanged", 2).Invoke(spawner,
                new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });
            SetPrivateField(spawner, "receptionNavigationObstacle", obstacleIsChildOfBuilding ? roofObstacle : (RectTransform)receptionVisual);
            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var atDoor = routines[0];
            var atBar = routines[1];
            var behindRoof = routines[2];
            SetLastLeg(atDoor, new Vector2(105f, 40f), new Vector2(120f, 40f));
            SetLastLeg(behindRoof, new Vector2(-80f, 120f), new Vector2(120f, 120f));
            SetPrivateField(behindRoof, "RoutineIndex", 0);
            var aisle = new Vector2(260f, 20f);
            SetLastLeg(atBar, new Vector2(230f, 20f), aisle);
            ((IList)GetPrivateField(atBar, "Route")).Add(new Vector2(260f, 120f));

            var advance = FindPrivateMethod("AdvanceTourists", 1);
            advance.Invoke(spawner, new object[] { 0.05f });

            var lead = (GameObject)GetPrivateField(atDoor, "Tourist");
            var barGuest = (GameObject)GetPrivateField(atBar, "Tourist");
            var other = (GameObject)GetPrivateField(behindRoof, "Tourist");
            var entryLayer = islandBaseObject.transform.Find("TouristEntryLayer");
            Assert.That(entryLayer, Is.Not.Null);
            Assert.That(lead.transform.parent, Is.SameAs(entryLayer));
            Assert.That(barGuest.transform.parent, Is.SameAs(containerObject.transform));
            Assert.That(entryLayer.GetSiblingIndex(), Is.GreaterThan(receptionVisual.GetSiblingIndex()));
            Assert.That(entryLayer.GetSiblingIndex(), Is.LessThan(barSeatOverlay.GetSiblingIndex()));
            Assert.That(other.transform.parent, Is.SameAs(containerObject.transform));
            Assert.That(containerObject.transform.GetSiblingIndex(), Is.LessThan(receptionVisual.GetSiblingIndex()));

            SetPrivateField(atBar, "RouteIndex", 1);
            SetPrivateField(atBar, "PathPosition", aisle);
            advance.Invoke(spawner, new object[] { 0.05f });

            var barApproachLayer = islandBaseObject.transform.Find("TouristBarApproachLayer");
            Assert.That(barApproachLayer, Is.Not.Null);
            Assert.That(barGuest.transform.parent, Is.SameAs(barApproachLayer));
            Assert.That(barApproachLayer.GetSiblingIndex(), Is.GreaterThan(barVisual.GetSiblingIndex()));
            Assert.That(barApproachLayer.GetSiblingIndex(), Is.LessThan(receptionVisual.GetSiblingIndex()));
            Assert.That(barGuest.activeSelf, Is.True);
            Assert.That(other.transform.parent, Is.SameAs(containerObject.transform));
        }

        [Test]
        public void IndividualReceptionGuestUsesForegroundOnlyOnTheDoorstep()
        {
            containerObject.transform.SetParent(islandBaseObject.transform, false);
            var reception = new GameObject("Reception", typeof(RectTransform)).transform;
            reception.SetParent(islandBaseObject.transform, false);
            SetPrivateField(spawner, "receptionNavigationObstacle", reception);
            ((RectTransform)GetPrivateField(spawner, "receptionExitPoint")).anchoredPosition = new Vector2(190f, 20f);
            FindPrivateMethod("SetWaveVisibility", 1).Invoke(spawner, new object[] { true });
            var routine = ((IList)GetPrivateField(spawner, "touristRoutines"))[0];
            var tourist = (GameObject)GetPrivateField(routine, "Tourist");
            var move = FindPrivateMethod("MoveAlongRoutine", 2);
            var door = receptionEntryPoint.anchoredPosition;
            SetPrivateField(routine, "TouristId", 1);
            SetLastLeg(routine, door + Vector2.up * 15f, door);
            move.Invoke(spawner, new[] { routine, (object)0.05f });
            Assert.That(tourist.transform.parent, Is.SameAs(containerObject.transform));
            Assert.That(tourist.activeSelf, Is.True);

            ((RectTransform)GetPrivateField(spawner, "receptionPoint")).anchoredPosition = door + new Vector2(20f, -100f);
            SetLastLeg(routine, door + Vector2.up * 15f, door);
            move.Invoke(spawner, new[] { routine, (object)0.05f });
            Assert.That(tourist.transform.parent, Is.SameAs(containerObject.transform));

            SetLastLeg(routine, door + new Vector2(11f, -55f), door + new Vector2(6f, -32f));
            ((IList)GetPrivateField(routine, "Route")).Add(door);
            move.Invoke(spawner, new[] { routine, (object)0.05f });
            Assert.That((int)GetPrivateField(routine, "RouteIndex"), Is.Zero);
            Assert.That(tourist.transform.parent.name, Is.EqualTo("TouristEntryLayer"));
            Assert.That(tourist.activeSelf, Is.True);

            SetLastLeg(routine, door + Vector2.down * 15f, door);
            move.Invoke(spawner, new[] { routine, (object)0.05f });
            Assert.That(tourist.transform.parent.name, Is.EqualTo("TouristEntryLayer"));
            Assert.That(tourist.transform.parent.GetSiblingIndex(), Is.GreaterThan(reception.GetSiblingIndex()));
            Assert.That(tourist.activeSelf, Is.True);
            move.Invoke(spawner, new[] { routine, (object)1f });
            Assert.That(GetPrivateField(routine, "PathPosition"), Is.EqualTo(door));
            Assert.That(tourist.activeSelf, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReceptionPortalExitRevealsOnTheAuthoredSide(bool front)
        {
            containerObject.transform.SetParent(islandBaseObject.transform, false);
            var reception = new GameObject("Reception", typeof(RectTransform)).transform;
            reception.SetParent(islandBaseObject.transform, false);
            SetPrivateField(spawner, "receptionNavigationObstacle", reception);
            var frontDoor = new Vector2(190f, -45f);
            var rearDoor = new Vector2(190f, 20f);
            ((RectTransform)GetPrivateField(spawner, "receptionPoint")).anchoredPosition = frontDoor;
            ((RectTransform)GetPrivateField(spawner, "receptionExitPoint")).anchoredPosition = rearDoor;
            FindPrivateMethod("SetWaveVisibility", 1).Invoke(spawner, new object[] { true });
            var routine = ((IList)GetPrivateField(spawner, "touristRoutines"))[0];
            var tourist = (GameObject)GetPrivateField(routine, "Tourist");
            var entry = front ? rearDoor : frontDoor;
            var exit = front ? frontDoor : rearDoor;
            SetLastLeg(routine, entry, entry);
            var route = (IList)GetPrivateField(routine, "Route");
            route.Add(exit);
            route.Add(exit + (front ? Vector2.down : Vector2.up) * 70f);
            SetPrivateField(routine, "TouristId", 1);
            SetPrivateField(routine, "PortalEntryRouteIndex", 0);
            SetPrivateField(routine, "PortalExitRouteIndex", 1);
            var move = FindPrivateMethod("MoveAlongRoutine", 2);
            move.Invoke(spawner, new[] { routine, (object)0.1f });
            Assert.That(tourist.activeSelf, Is.False);
            move.Invoke(spawner, new[] { routine, (object)5f });
            Assert.That(tourist.activeSelf, Is.True);
            Assert.That(GetPrivateField(routine, "PathPosition"), Is.EqualTo(exit));
            Assert.That(tourist.transform.parent.name, Is.EqualTo(front ? "TouristEntryLayer" : "TouristContainer"));
            move.Invoke(spawner, new[] { routine, (object)0.1f });
            Assert.That(tourist.transform.parent.name, Is.EqualTo(front ? "TouristEntryLayer" : "TouristContainer"));
            move.Invoke(spawner, new[] { routine, (object)0.8f });
            Assert.That(tourist.transform.parent, Is.SameAs(containerObject.transform));
        }

        private static void SetLastLeg(object routine, Vector2 position, Vector2 door)
        {
            var route = (IList)GetPrivateField(routine, "Route");
            route.Clear();
            route.Add(door);
            SetPrivateField(routine, "RouteIndex", 0);
            SetPrivateField(routine, "PathPosition", position);
            SetPrivateField(routine, "StartDelayRemaining", 0f);
            SetPrivateField(routine, "PortalExitRouteIndex", -1);
        }

        [TestCase("PalmObstacle")]
        [TestCase("RestaurantSupportPostsNavigationObstacle")]
        public void HardNavigationObstaclesKeepTouristSpriteClear(string obstacleName)
        {
            var obstacleObject = new GameObject(obstacleName);
            try
            {
                var obstacleTransform = obstacleObject.AddComponent<RectTransform>();
                obstacleTransform.SetParent(islandBaseObject.transform, false);
                obstacleTransform.sizeDelta = new Vector2(100f, 40f);

                var buildObstacle = typeof(TouristVisualSpawner).GetMethod(
                    "BuildNavigationObstacle", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(buildObstacle, Is.Not.Null);
                var obstacle = (IslandNavigationMap.NavigationObstacle)buildObstacle.Invoke(
                    spawner,
                    new object[] { obstacleTransform });

                Assert.That(
                    obstacle.IntersectsSegment(new Vector2(-120f, 25f), new Vector2(120f, 25f)),
                    Is.True,
                    "The visible tourist footprint must not overlap a hard scene blocker.");
            }
            finally
            {
                Object.DestroyImmediate(obstacleObject);
            }
        }

        [Test]
        public void TouristAdvancesToNextDestinationInsteadOfCompleting()
        {
            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routinesField = typeof(TouristVisualSpawner).GetField(
                "touristRoutines", BindingFlags.Instance | BindingFlags.NonPublic);
            var routines = (IList)routinesField.GetValue(spawner);
            var barRoutine = routines[1];
            SetPrivateField(barRoutine, "AtDestination", true);
            SetPrivateField(barRoutine, "DwellRemaining", 0f);

            var tourist = (GameObject)GetPrivateField(barRoutine, "Tourist");
            var animate = typeof(TouristVisualSpawner).GetMethod(
                "AnimateTourists", BindingFlags.Instance | BindingFlags.NonPublic);
            animate.Invoke(spawner, null);

            Assert.That(GetPrivateField(barRoutine, "Completed"), Is.EqualTo(false));
            Assert.That(GetPrivateField(barRoutine, "RoutineIndex"), Is.EqualTo(2));
            Assert.That(GetPrivateField(barRoutine, "AtDestination"), Is.EqualTo(false));
            Assert.That(tourist.gameObject.activeSelf, Is.True);
            Assert.That(((IList)GetPrivateField(barRoutine, "Route")).Count, Is.GreaterThan(1));
        }

        [Test]
        public void RestaurantGuestUsesReceptionExitBeforeRestaurantApproach()
        {
            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var restaurantRoutine = routines[2];
            var route = (IList)GetPrivateField(restaurantRoutine, "Route");
            var passesReceptionExit = false;
            foreach (Vector2 point in route)
                passesReceptionExit |= Vector2.Distance(point, new Vector2(100f, 20f)) < 0.01f;

            Assert.That(
                passesReceptionExit,
                Is.True,
                "Restaurant guests must use the authored route behind Reception.");
        }

        [TestCase(1, 4, 0)]
        [TestCase(1, 4, 1)]
        [TestCase(1, 4, 2)]
        [TestCase(1, 4, 3)]
        [TestCase(2, 6, 0)]
        [TestCase(2, 6, 1)]
        [TestCase(2, 6, 2)]
        [TestCase(2, 6, 3)]
        [TestCase(2, 6, 4)]
        [TestCase(2, 6, 5)]
        [TestCase(3, 7, -1)]
        public void BarOnlyReservesStoolsAvailableToGuests(int level, int stoolCount, int catSeatIndex)
        {
            ConfigureBarStools(2, 6);
            ConfigureBarStools(3, 7);
            ConfigureBarCat();
            if (catSeatIndex >= 0)
                ((int[])GetPrivateField(spawner, "barCatSeatIndices"))[level - 1] = catSeatIndex;
            SetBarLevel(level);

            var guestCapacity = stoolCount - (catSeatIndex >= 0 ? 1 : 0);
            Assert.That(FindPrivateMethod("CountBarStools", 1).Invoke(spawner, new object[] { level }),
                Is.EqualTo(stoolCount));
            Assert.That(FindPrivateMethod("GetBarSeatCapacity", 0).Invoke(spawner, null), Is.EqualTo(guestCapacity));
            Assert.That(barSeatOverlay.Find("SleepingBarCat")?.gameObject.activeSelf ?? false,
                Is.EqualTo(catSeatIndex >= 0));

            var reserve = FindPrivateMethod("TryReserveBarSeat", 1);
            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            for (var index = 0; index < guestCapacity; index++)
            {
                var routine = System.Activator.CreateInstance(reserve.GetParameters()[0].ParameterType, true);
                SetPrivateField(routine, "SpawnSlot", index);
                Assert.That(reserve.Invoke(spawner, new[] { routine }), Is.True);
                routines.Add(routine);
            }

            var reservedSeats = routines.Cast<object>().Select(routine => (int)GetPrivateField(routine, "BarSeatIndex"));
            Assert.That(reservedSeats, Is.EquivalentTo(Enumerable.Range(0, stoolCount).Where(seat => seat != catSeatIndex)));

            var overflow = System.Activator.CreateInstance(reserve.GetParameters()[0].ParameterType, true);
            SetPrivateField(overflow, "BarSeatIndex", catSeatIndex >= 0 ? catSeatIndex : stoolCount);
            Assert.That(reserve.Invoke(spawner, new[] { overflow }), Is.False);
            Assert.That(GetPrivateField(overflow, "BarSeatIndex"), Is.EqualTo(-1));
            routines.Clear();
        }

        [TestCase(1, 4)]
        [TestCase(2, 6)]
        public void BarWithoutCatSpriteIgnoresCachedCatSeat(int level, int stoolCount)
        {
            ConfigureBarStools(2, 6);
            ((int[])GetPrivateField(spawner, "barCatSeatIndices"))[level - 1] = 0;
            SetBarLevel(level);

            Assert.That(barSeatOverlay.Find("SleepingBarCat"), Is.Null);
            Assert.That(FindPrivateMethod("GetBarSeatCapacity", 0).Invoke(spawner, null), Is.EqualTo(stoolCount));
        }

        [Test]
        public void BarLevelChangesMoveOneCatAndKeepEachLevelsSeatAcrossWaves()
        {
            ConfigureBarStools(2, 6);
            ConfigureBarStools(3, 7);
            ConfigureBarCat();
            var catSeats = (int[])GetPrivateField(spawner, "barCatSeatIndices");
            catSeats[0] = 3;
            catSeats[1] = 6;
            SetBarLevel(1);
            var cat = barSeatOverlay.Find("SleepingBarCat");
            var levelOnePosition = cat.localPosition;

            boatArrivalSignal.NotifyArrived();
            var stateChanged = FindPrivateMethod("HandleStateChanged", 2);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });
            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var guest = routines[1];
            SetPrivateField(guest, "AtDestination", true);
            FindPrivateMethod("PlaceRoutineAtBarSeat", 1).Invoke(spawner, new[] { guest });

            SetBarLevel(2);
            Assert.That(catSeats[1], Is.InRange(0, 5));
            Assert.That(barSeatOverlay.Find("SleepingBarCat"), Is.SameAs(cat));
            Assert.That(cat.localPosition, Is.Not.EqualTo(levelOnePosition));
            Assert.That(GetPrivateField(guest, "BarSeatIndex"), Is.Not.EqualTo(catSeats[1]));
            var levelTwoPosition = cat.localPosition;
            var levelTwoSeat = catSeats[1];

            SetBarLevel(3);
            Assert.That(cat.gameObject.activeSelf, Is.False);
            SetBarLevel(2);
            Assert.That(cat.gameObject.activeSelf, Is.True);
            Assert.That(cat.localPosition, Is.EqualTo(levelTwoPosition));

            stateChanged.Invoke(spawner, new object[] { GamePhase.WAVE_ACTIVE, GamePhase.WAVE_COMPLETE });
            stateChanged.Invoke(spawner, new object[] { GamePhase.WAVE_INCOMING, GamePhase.WAVE_ACTIVE });
            Assert.That(catSeats[1], Is.EqualTo(levelTwoSeat));
            SetBarLevel(1);
            Assert.That(catSeats[0], Is.EqualTo(3));
            Assert.That(cat.localPosition, Is.EqualTo(levelOnePosition));

            FindPrivateMethod("OnDisable", 0).Invoke(spawner, null);
            Assert.That(cat.gameObject.activeSelf, Is.False);
            ResortDebugLevelOverride.SetLevel(2);
            FindPrivateMethod("OnEnable", 0).Invoke(spawner, null);
            Assert.That(barSeatOverlay.Find("SleepingBarCat"), Is.SameAs(cat));
            Assert.That(cat.gameObject.activeSelf, Is.True);
            Assert.That(cat.localPosition, Is.EqualTo(levelTwoPosition));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void BarGuestsReachTheAisleBelowTheirOwnStoolBeforeSitting(int level)
        {
            spawnPoint.anchoredPosition = new Vector2(240f, 260f);
            var bar = new GameObject("BeachBarSprite").AddComponent<RectTransform>();
            bar.SetParent(islandBaseObject.transform, false);
            bar.anchoredPosition = new Vector2(240f, 120f);
            bar.sizeDelta = new Vector2(200f, 160f);
            SetPrivateField(spawner, "barNavigationObstacle", bar);

            if (level > 1)
            {
                var stool = CreateDestination($"BarSeatEntry_Lvl{level}_01", new Vector2(240f, 86f));
                ((IList)GetPrivateField(spawner, "barSeatEntryPoints")).Add(stool);
            }
            ResortDebugLevelOverride.SetLevel(level);

            boatArrivalSignal.NotifyArrived();
            FindPrivateMethod("HandleStateChanged", 2).Invoke(
                spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var barRoutine = routines[1];
            var route = (IList)GetPrivateField(barRoutine, "Route");
            var aisle = (Vector2)route[route.Count - 2];
            var stoolPosition = (Vector2)route[route.Count - 1];
            var barEntrance = (RectTransform)GetPrivateField(spawner, "barSeatPoint");

            Assert.That(aisle.x, Is.EqualTo(stoolPosition.x).Within(0.01f));
            Assert.That(aisle.y, Is.EqualTo(barEntrance.anchoredPosition.y).Within(0.01f));
            Assert.That(stoolPosition.y, Is.GreaterThan(aisle.y));

            var obstacle = (IslandNavigationMap.NavigationObstacle)FindPrivateMethod(
                "BuildNavigationObstacle", 1).Invoke(spawner, new object[] { bar });
            for (var index = 0; index < route.Count - 2; index++)
            {
                Assert.That(obstacle.IntersectsSegment((Vector2)route[index], (Vector2)route[index + 1]),
                    Is.False, "The walk to the aisle must go around the bar.");
            }
        }

        [Test]
        public void BarGuestLeavesVisualSeatThroughWalkableAnchorBeforeRestaurantRoute()
        {
            containerObject.transform.SetParent(islandBaseObject.transform, false);
            var barVisual = new GameObject("BeachBarVisual", typeof(RectTransform)).GetComponent<RectTransform>();
            barVisual.SetParent(islandBaseObject.transform, false);
            var barSprite = new GameObject("BeachBarSprite", typeof(RectTransform)).GetComponent<RectTransform>();
            barSprite.SetParent(barVisual, false);
            barSprite.anchoredPosition = new Vector2(-500f, 450f);
            SetPrivateField(spawner, "barNavigationObstacle", barSprite);
            barSeatOverlay.SetParent(islandBaseObject.transform, false);
            var receptionVisual = new GameObject("ReceptionVisual", typeof(RectTransform)).GetComponent<RectTransform>();
            receptionVisual.SetParent(islandBaseObject.transform, false);
            SetPrivateField(spawner, "receptionNavigationObstacle", receptionVisual);
            var realMap = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/_ResortEmpire/Art/Shared/WorldAndUI/Island/Navigation/island-walkable.png");
            Assert.That(realMap, Is.Not.Null);
            SetPrivateField(spawner, "navigationMapTexture", realMap);
            spawnPoint.anchoredPosition = new Vector2(102f, -311f);
            ((RectTransform)GetPrivateField(spawner, "receptionPoint")).anchoredPosition =
                new Vector2(76f, -265f);
            ((RectTransform)GetPrivateField(spawner, "receptionExitPoint")).anchoredPosition =
                new Vector2(-74f, -37f);
            ((RectTransform)GetPrivateField(spawner, "barSeatPoint")).anchoredPosition =
                new Vector2(26f, -25f);
            ((RectTransform)GetPrivateField(spawner, "restaurantPoint")).anchoredPosition =
                new Vector2(480f, -100f);

            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var barRoutine = routines[1];
            var enter = typeof(TouristVisualSpawner).GetMethod(
                "EnterDestination", BindingFlags.Instance | BindingFlags.NonPublic);
            enter.Invoke(spawner, new[] { barRoutine });
            SetPrivateField(barRoutine, "DwellRemaining", 0f);

            var advance = typeof(TouristVisualSpawner).GetMethod(
                "AdvanceRoutine", BindingFlags.Instance | BindingFlags.NonPublic);
            advance.Invoke(spawner, new[] { barRoutine });

            Assert.That(GetPrivateField(barRoutine, "Completed"), Is.EqualTo(false),
                "A bar guest should not be dropped when its visual stool is inside blocked art.");
            Assert.That(GetPrivateField(barRoutine, "RoutineIndex"), Is.EqualTo(2));
            Assert.That(GetPrivateField(barRoutine, "AtDestination"), Is.EqualTo(false));
            var tourist = (GameObject)GetPrivateField(barRoutine, "Tourist");
            var barApproachLayer = islandBaseObject.transform.Find("TouristBarApproachLayer");
            Assert.That(barApproachLayer, Is.Not.Null);
            Assert.That(tourist.transform.parent, Is.SameAs(barApproachLayer),
                "A guest leaving the stool must be in front of the bar and behind Reception.");
            Assert.That(barApproachLayer.GetSiblingIndex(), Is.GreaterThan(barVisual.GetSiblingIndex()));
            Assert.That(barApproachLayer.GetSiblingIndex(), Is.LessThan(receptionVisual.GetSiblingIndex()));

            var route = (IList)GetPrivateField(barRoutine, "Route");
            Assert.That(route.Count, Is.GreaterThan(2));
            Assert.That(Vector2.Distance((Vector2)route[0], new Vector2(4.63f, 95.99f)), Is.LessThan(0.01f));
            Assert.That(Vector2.Distance((Vector2)route[1], new Vector2(4.63f, -25f)), Is.LessThan(0.01f));
            var passedReceptionExit = false;
            foreach (Vector2 point in route)
                passedReceptionExit |= Vector2.Distance(point, new Vector2(-74f, -37f)) < 16f;
            Assert.That(
                passedReceptionExit,
                Is.True,
                "A bar guest must leave through the ReceptionExitPoint before continuing to the Restaurant.");
        }

        [Test]
        public void BarGuestsAnimateWhileTalking()
        {
            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var barRoutine = routines[1];
            var enter = typeof(TouristVisualSpawner).GetMethod(
                "EnterDestination", BindingFlags.Instance | BindingFlags.NonPublic);
            var animateConversation = typeof(TouristVisualSpawner).GetMethod(
                "AnimateBarConversation", BindingFlags.Instance | BindingFlags.NonPublic);
            var tourist = (GameObject)GetPrivateField(barRoutine, "Tourist");

            enter.Invoke(spawner, new[] { barRoutine });
            var before = tourist.GetComponent<RectTransform>().anchoredPosition;
            animateConversation.Invoke(spawner, new[] { barRoutine, (object)0.25f });
            var afterFirstStep = tourist.GetComponent<RectTransform>().anchoredPosition;
            animateConversation.Invoke(spawner, new[] { barRoutine, (object)0.25f });
            var afterSecondStep = tourist.GetComponent<RectTransform>().anchoredPosition;

            Assert.That(Vector2.Distance(afterFirstStep, before), Is.GreaterThan(0.1f));
            Assert.That(Vector2.Distance(afterSecondStep, afterFirstStep), Is.GreaterThan(0.1f));
        }

        [Test]
        public void BuildingGuestsEnterBuildingsAndBarGuestsOccupySeparateStools()
        {
            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var enter = typeof(TouristVisualSpawner).GetMethod(
                "EnterDestination", BindingFlags.Instance | BindingFlags.NonPublic);
            var complete = typeof(TouristVisualSpawner).GetMethod(
                "CompleteRoutine", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var routine in routines)
            {
                enter.Invoke(spawner, new[] { routine });
                var tourist = (GameObject)GetPrivateField(routine, "Tourist");
                var routineIndex = (int)GetPrivateField(routine, "RoutineIndex");
                Assert.That(tourist.activeSelf, Is.EqualTo(routineIndex == 1),
                    "Only Bar guests should remain visible after reaching their destination.");
                complete.Invoke(spawner, new[] { routine });
                Assert.That(tourist.activeSelf, Is.EqualTo(routineIndex == 1),
                    "Reception and Restaurant guests should stay hidden inside the building.");
            }

            var firstBarGuest = (GameObject)GetPrivateField(routines[1], "Tourist");
            var secondBarGuest = (GameObject)GetPrivateField(routines[4], "Tourist");
            Assert.That(Vector2.Distance(firstBarGuest.GetComponent<RectTransform>().anchoredPosition,
                new Vector2(228.63f, 130.99f)), Is.LessThan(0.01f));
            Assert.That(Vector2.Distance(secondBarGuest.GetComponent<RectTransform>().anchoredPosition,
                new Vector2(197.54f, 146.11f)), Is.LessThan(0.01f));
            Assert.That(firstBarGuest.GetComponent<RectTransform>().localScale.y, Is.EqualTo(1.2f).Within(0.001f));
            Assert.That(secondBarGuest.GetComponent<RectTransform>().localScale.y, Is.EqualTo(1.2f).Within(0.001f));
            Assert.That(firstBarGuest.GetComponent<RectTransform>().localScale.x, Is.LessThan(0f));
            Assert.That(secondBarGuest.GetComponent<RectTransform>().localScale.x, Is.GreaterThan(0f));
            Assert.That(secondBarGuest.transform.GetSiblingIndex(), Is.LessThan(firstBarGuest.transform.GetSiblingIndex()),
                "The left stool must draw behind its right neighbor even if the left guest arrives later.");
        }

        [Test]
        public void BuildingGuestsHideAtTheirConfiguredEntranceMarkers()
        {
            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var enter = typeof(TouristVisualSpawner).GetMethod(
                "EnterDestination", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var index in new[] { 0, 2 })
            {
                var routine = routines[index];
                enter.Invoke(spawner, new[] { routine });
                var tourist = (GameObject)GetPrivateField(routine, "Tourist");
                var expectedEntry = index == 0 ? receptionEntryPoint : restaurantEntryPoint;
                Assert.That(tourist.activeSelf, Is.False);
                Assert.That(tourist.GetComponent<RectTransform>().anchoredPosition,
                    Is.EqualTo(expectedEntry.anchoredPosition));
            }
        }

        [Test]
        public void BuildingEntrySmokeStartsAtEachEntranceAndReusesFinishedPuffs()
        {
            var smoke = ConfigureEntranceSmoke();
            var setWaveVisibility = FindPrivateMethod("SetWaveVisibility", 1);
            setWaveVisibility.Invoke(spawner, new object[] { true });
            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var enter = FindPrivateMethod("EnterDestination", 1);

            enter.Invoke(spawner, new[] { routines[0] });
            enter.Invoke(spawner, new[] { routines[1] });
            enter.Invoke(spawner, new[] { routines[2] });
            enter.Invoke(spawner, new[] { routines[2] });

            var images = smoke.GetComponentsInChildren<Image>();
            Assert.That(images, Has.Length.EqualTo(6));
            Assert.That(images[1].rectTransform.anchoredPosition.x, Is.EqualTo(receptionEntryPoint.anchoredPosition.x));
            Assert.That(images[4].rectTransform.anchoredPosition.x, Is.EqualTo(restaurantEntryPoint.anchoredPosition.x));
            foreach (var image in images)
                Assert.That(image.raycastTarget, Is.False);

            var initialOpacity = images[1].color.a;
            var initialSize = images[1].rectTransform.sizeDelta;
            smoke.Advance(0.2f);
            Assert.That(images[1].color.a, Is.LessThan(initialOpacity));
            Assert.That(images[1].rectTransform.sizeDelta.x, Is.GreaterThan(initialSize.x));
            smoke.Advance(0.5f);
            Assert.That(smoke.GetComponentsInChildren<Image>(), Is.Empty);

            enter.Invoke(spawner, new[] { routines[3] });
            Assert.That(smoke.GetComponentsInChildren<Image>(), Has.Length.EqualTo(3));
            Assert.That(smoke.transform.childCount, Is.EqualTo(6));
            setWaveVisibility.Invoke(spawner, new object[] { false });
            Assert.That(smoke.GetComponentsInChildren<Image>(), Is.Empty);
        }

        [TestCase(1, 766, 696)]
        [TestCase(2, 820, 751)]
        [TestCase(3, 881, 801)]
        public void RestaurantGuestsVisitTheTableBetweenClimbingAndDescendingTheStairs(
            int level, int landingPixelY, int diningSeatPixelY)
        {
            const string root = "Assets/_ResortEmpire/";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(root + "Prefabs/Buildings/Restaurant.prefab");
            var restaurant = Object.Instantiate(prefab, islandBaseObject.transform, false);
            var stairs = restaurant.GetComponentInChildren<RestaurantStairRoutes>();
            var restaurantImage = stairs.GetComponent<Image>();
            Assert.That(restaurant.GetComponentsInChildren<RestaurantDiningVisual>(), Is.Empty);
            var touristSprites = AssetDatabase.LoadAllAssetRepresentationsAtPath(
                    root + "Art/Shared/WorldAndUI/Characters/Tourists/tourists-atlas.png")
                .OfType<Sprite>()
                .ToArray();
            Assert.That(touristSprites.Length, Is.GreaterThan(3));
            var restaurantApproach = (RectTransform)GetPrivateField(spawner, "restaurantPoint");
            restaurantApproach.anchoredPosition = new Vector2(480f, -100f);
            touristPrefab.GetComponent<RectTransform>().sizeDelta = new Vector2(40f, 48f);
            SetPrivateField(spawner, "restaurantStairRoutes", stairs);
            SetPrivateField(spawner, "touristCount", 6);
            SetPrivateField(spawner, "touristSprites", touristSprites);

            var setWaveVisibility = FindPrivateMethod("SetWaveVisibility", 1);
            var move = FindPrivateMethod("MoveAlongRoutine", 2);
            var advance = FindPrivateMethod("AdvanceRoutine", 1);
            var tickDining = typeof(RestaurantDiningVisual).GetMethod("Advance", BindingFlags.Instance | BindingFlags.NonPublic);

            // Start and clean up a wave at the prefab's initial level. The next
            // wave must use the sprite now shown by the same restaurant instance.
            setWaveVisibility.Invoke(spawner, new object[] { true });
            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            Assert.That(routines.Count, Is.EqualTo(6));
            var pooledGuest = (GameObject)GetPrivateField(routines[2], "Tourist");
            setWaveVisibility.Invoke(spawner, new object[] { false });
            Assert.That(pooledGuest.activeSelf, Is.False);
            if (level > 1)
            {
                restaurantImage.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                    root + $"Art/UI/HomeIsland/Buildings/Starting/restaurant-level-0{level}.png");
                Assert.That(restaurantImage.sprite, Is.Not.Null);
            }
            setWaveVisibility.Invoke(spawner, new object[] { true });
            Assert.That(routines.Count, Is.EqualTo(6));
            Assert.That(GetPrivateField(routines[2], "Tourist"), Is.SameAs(pooledGuest));

            foreach (var index in new[] { 2, 5 })
            {
                var routine = routines[index];
                var tourist = (GameObject)GetPrivateField(routine, "Tourist");
                var rect = tourist.GetComponent<RectTransform>();
                var route = (List<Vector2>)GetPrivateField(routine, "Route");
                var stairStart = (int)GetPrivateField(routine, "StairStartIndex");
                Assert.That(stairStart, Is.GreaterThan(0));
                Assert.That(route[stairStart - 1], Is.EqualTo(restaurantApproach.anchoredPosition));
                var ascent = route.GetRange(stairStart, route.Count - stairStart);
                Assert.That(ascent.Count, Is.GreaterThan(2));
                for (var step = 1; step < ascent.Count; step++)
                {
                    Assert.That(ascent[step].y, Is.GreaterThan(ascent[step - 1].y));
                    Assert.That(ascent[step].x, Is.LessThan(ascent[step - 1].x));
                }

                SetPrivateField(routine, "StartDelayRemaining", 0f);
                for (var frame = 0; frame < 400 && tourist.activeSelf; frame++)
                {
                    var before = (Vector2)GetPrivateField(routine, "PathPosition");
                    var routeIndex = (int)GetPrivateField(routine, "RouteIndex");
                    move.Invoke(spawner, new[] { routine, (object)0.05f });
                    if (routeIndex < stairStart)
                        continue;

                    var after = (Vector2)GetPrivateField(routine, "PathPosition");
                    Assert.That(Vector2.Distance(before, after), Is.LessThanOrEqualTo(5.25f));
                    Assert.That(tourist.transform.parent, Is.SameAs(stairs.transform));
                    if (routeIndex < route.Count - 1)
                        Assert.That(tourist.activeSelf, Is.True);
                }

                Assert.That(GetPrivateField(routine, "AtDestination"), Is.EqualTo(true));
                Assert.That(GetPrivateField(routine, "DwellRemaining"),
                    Is.EqualTo(GetPrivateField(spawner, "insideDwellSeconds")));
                Assert.That(tourist.activeSelf, Is.False);
                var top = ascent[ascent.Count - 1];
                var foot = rect.TransformPoint(new Vector3(0f, rect.rect.yMin, 0f));
                var localFoot = restaurantImage.rectTransform.InverseTransformPoint(foot);
                var spriteRect = restaurantImage.rectTransform.rect;
                var footPixelY = (spriteRect.yMax - localFoot.y) / spriteRect.height * restaurantImage.sprite.rect.height;
                Assert.That(footPixelY, Is.EqualTo(landingPixelY).Within(0.01f));

                var dining = restaurant.GetComponentsInChildren<RestaurantDiningVisual>().Single();
                var portrait = (Image)GetPrivateField(dining, "portrait");
                var cue = (Image)GetPrivateField(dining, "mealCue");
                Assert.That(portrait.GetComponentInParent<RectMask2D>(true), Is.Not.Null);
                Assert.That(portrait.sprite, Is.SameAs(tourist.GetComponent<Image>().sprite));
                Assert.That(cue.gameObject.activeSelf, Is.True);
                var seat = restaurantImage.rectTransform.InverseTransformPoint(dining.transform.position);
                var seatPixelY = (spriteRect.yMax - seat.y) / spriteRect.height * restaurantImage.sprite.rect.height;
                if (index == 2)
                    Assert.That(seatPixelY, Is.EqualTo(diningSeatPixelY).Within(0.01f));

                var portraitHeight = portrait.rectTransform.anchoredPosition.y;
                tickDining.Invoke(dining, new object[] { 0.7f });
                Assert.That(portrait.rectTransform.anchoredPosition.y, Is.LessThan(portraitHeight));
                tickDining.Invoke(dining, new object[] { 0.3f });
                Assert.That(cue.gameObject.activeSelf, Is.False);

                advance.Invoke(spawner, new[] { routine });
                Assert.That(dining.gameObject.activeSelf, Is.False);
                Assert.That(tourist.activeSelf, Is.True);
                Assert.That(rect.localScale.x, Is.GreaterThan(0f));
                var departure = (Vector2)containerObject.transform.InverseTransformPoint(rect.position);
                Assert.That(Vector2.Distance(departure, top), Is.LessThan(0.001f));
                Assert.That(GetPrivateField(routine, "RoutineIndex"), Is.EqualTo(0));
                for (var step = 0; step < ascent.Count - 1; step++)
                    Assert.That(route[step], Is.EqualTo(ascent[ascent.Count - 2 - step]));
                Assert.That(route[ascent.Count - 1], Is.EqualTo(restaurantApproach.anchoredPosition));
                Assert.That(route.Count, Is.GreaterThan(ascent.Count));

                for (var frame = 0; frame < 150 && rect.parent == stairs.transform; frame++)
                {
                    var before = (Vector2)GetPrivateField(routine, "PathPosition");
                    move.Invoke(spawner, new[] { routine, (object)0.05f });
                    var after = (Vector2)GetPrivateField(routine, "PathPosition");
                    Assert.That(Vector2.Distance(before, after), Is.LessThanOrEqualTo(5.25f));
                    Assert.That(tourist.activeSelf, Is.True);
                }
                Assert.That(rect.parent, Is.SameAs(containerObject.transform));
            }

            setWaveVisibility.Invoke(spawner, new object[] { false });
            Assert.That(spawner.ActiveTouristCount, Is.Zero);
            Assert.That(routines, Is.Empty);
            foreach (var tourist in (IList)GetPrivateField(spawner, "pooledTourists"))
                Assert.That(((GameObject)tourist).activeSelf, Is.False);
        }

        [TestCase(1, 4, 2)]
        [TestCase(2, 5, 1)]
        [TestCase(3, 7, 2)]
        public void RestaurantFillsDistinctTablesAndReusesVacatedPlaces(int level, int tableCount, int facingLeft)
        {
            const string root = "Assets/_ResortEmpire/";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(root + "Prefabs/Buildings/Restaurant.prefab");
            var restaurant = Object.Instantiate(prefab, islandBaseObject.transform, false);
            var stairs = restaurant.GetComponentInChildren<RestaurantStairRoutes>();
            if (level > 1)
                stairs.GetComponent<Image>().sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                    root + $"Art/UI/HomeIsland/Buildings/Starting/restaurant-level-0{level}.png");

            var sprites = AssetDatabase.LoadAllAssetRepresentationsAtPath(
                    root + "Art/Shared/WorldAndUI/Characters/Tourists/tourists-atlas.png")
                .OfType<Sprite>()
                .Take(tableCount + 1)
                .ToArray();
            var guests = sprites.Select(sprite =>
            {
                var guest = Object.Instantiate(touristPrefab, containerObject.transform, false);
                guest.GetComponent<Image>().sprite = sprite;
                return guest;
            }).ToArray();
            Assert.That(guests.Length, Is.EqualTo(tableCount + 1));
            const BindingFlags methods = BindingFlags.Instance | BindingFlags.NonPublic;
            var show = typeof(RestaurantStairRoutes).GetMethod("ShowDiner", methods);
            var release = typeof(RestaurantStairRoutes).GetMethod("ReleaseDiner", methods);
            var clear = typeof(RestaurantStairRoutes).GetMethod("ClearDining", methods);

            foreach (var guest in guests)
            {
                show.Invoke(stairs, new object[] { guest, -1 });
                show.Invoke(stairs, new object[] { guest, -1 });
            }

            var occupied = restaurant.GetComponentsInChildren<RestaurantDiningVisual>();
            Assert.That(occupied, Has.Length.EqualTo(tableCount));
            Assert.That(occupied.Select(seat => seat.transform.position).Distinct().Count(), Is.EqualTo(tableCount));
            var portraits = occupied.Select(seat => (Image)GetPrivateField(seat, "portrait")).ToArray();
            Assert.That(portraits.Select(image => image.sprite), Is.EquivalentTo(sprites.Take(tableCount)));
            Assert.That(portraits.Count(image => image.rectTransform.localScale.x < 0f), Is.EqualTo(facingLeft));
            var freedSeat = occupied.Single(seat => ReferenceEquals(GetPrivateField(seat, "guest"), guests[0]));
            release.Invoke(stairs, new object[] { guests[0] });
            Assert.That(restaurant.GetComponentsInChildren<RestaurantDiningVisual>(), Has.Length.EqualTo(tableCount - 1));
            show.Invoke(stairs, new object[] { guests[tableCount], -1 });
            Assert.That(GetPrivateField(freedSeat, "guest"), Is.SameAs(guests[tableCount]));
            Assert.That(restaurant.GetComponentsInChildren<RestaurantDiningVisual>(true), Has.Length.EqualTo(tableCount + 1));
            clear.Invoke(stairs, null);
            Assert.That(restaurant.GetComponentsInChildren<RestaurantDiningVisual>(), Is.Empty);
        }

        [Test]
        public void BarGuestDisappearsAtReceptionAndReappearsOnInnerPath()
        {
            var smoke = ConfigureEntranceSmoke();
            var realMap = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/_ResortEmpire/Art/Shared/WorldAndUI/Island/Navigation/island-walkable.png");
            Assert.That(realMap, Is.Not.Null);
            SetPrivateField(spawner, "navigationMapTexture", realMap);
            spawnPoint.anchoredPosition = new Vector2(102f, -311f);
            ((RectTransform)GetPrivateField(spawner, "receptionPoint")).anchoredPosition =
                new Vector2(76f, -265f);
            ((RectTransform)GetPrivateField(spawner, "receptionExitPoint")).anchoredPosition =
                new Vector2(-74f, -37f);
            ((RectTransform)GetPrivateField(spawner, "barSeatPoint")).anchoredPosition =
                new Vector2(26f, -25f);
            ((RectTransform)GetPrivateField(spawner, "restaurantPoint")).anchoredPosition =
                new Vector2(480f, -100f);

            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            Assert.That(routines.Count, Is.EqualTo(5));
            var barRoutine = routines[1];
            var portalEntry = (int)GetPrivateField(barRoutine, "PortalEntryRouteIndex");
            var portalExit = (int)GetPrivateField(barRoutine, "PortalExitRouteIndex");
            Assert.That(portalEntry, Is.GreaterThan(0));
            Assert.That(portalExit, Is.EqualTo(portalEntry + 1));

            var route = (IList)GetPrivateField(barRoutine, "Route");
            var tourist = (GameObject)GetPrivateField(barRoutine, "Tourist");
            SetPrivateField(barRoutine, "StartDelayRemaining", 0f);
            SetPrivateField(barRoutine, "RouteIndex", portalEntry);
            SetPrivateField(barRoutine, "PathPosition", (Vector2)route[portalEntry]);
            var move = typeof(TouristVisualSpawner).GetMethod(
                "MoveAlongRoutine", BindingFlags.Instance | BindingFlags.NonPublic);
            move.Invoke(spawner, new[] { barRoutine, (object)0.1f });
            Assert.That(tourist.activeSelf, Is.False);
            var portalSmoke = smoke.GetComponentsInChildren<Image>();
            Assert.That(portalSmoke, Has.Length.EqualTo(3));
            Assert.That(portalSmoke[1].rectTransform.anchoredPosition.x,
                Is.EqualTo(((Vector2)route[portalEntry]).x).Within(0.01f),
                "Smoke belongs at the visible entrance before the guest is moved to the portal exit.");
            Assert.That(tourist.GetComponent<RectTransform>().anchoredPosition,
                Is.EqualTo((Vector2)route[portalExit]),
                "A hidden tourist must be positioned at the portal exit before reactivation.");

            move.Invoke(spawner, new[] { barRoutine, (object)1f });
            Assert.That(tourist.activeSelf, Is.True);
            Assert.That(smoke.GetComponentsInChildren<Image>(), Has.Length.EqualTo(3));
            Assert.That(tourist.GetComponent<RectTransform>().anchoredPosition,
                Is.EqualTo((Vector2)route[portalExit]));
        }

        [Test]
        public void RestaurantGuestUsesReceptionPortalAndAllConfiguredTouristsRemainActive()
        {
            var realMap = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/_ResortEmpire/Art/Shared/WorldAndUI/Island/Navigation/island-walkable.png");
            Assert.That(realMap, Is.Not.Null);
            SetPrivateField(spawner, "navigationMapTexture", realMap);
            spawnPoint.anchoredPosition = new Vector2(102f, -311f);
            ((RectTransform)GetPrivateField(spawner, "receptionPoint")).anchoredPosition =
                new Vector2(76f, -265f);
            ((RectTransform)GetPrivateField(spawner, "receptionExitPoint")).anchoredPosition =
                new Vector2(-74f, -37f);
            ((RectTransform)GetPrivateField(spawner, "barSeatPoint")).anchoredPosition =
                new Vector2(26f, -25f);
            ((RectTransform)GetPrivateField(spawner, "restaurantPoint")).anchoredPosition =
                new Vector2(480f, -100f);

            boatArrivalSignal.NotifyArrived();
            var stateChanged = typeof(TouristVisualSpawner).GetMethod(
                "HandleStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            stateChanged.Invoke(spawner, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_ACTIVE });

            Assert.That(spawner.ActiveTouristCount, Is.EqualTo(5),
                "A disconnected restaurant region must not skip a configured tourist when the reception portal is valid.");

            var routines = (IList)GetPrivateField(spawner, "touristRoutines");
            var restaurantRoutine = routines[2];
            var portalEntry = (int)GetPrivateField(restaurantRoutine, "PortalEntryRouteIndex");
            var portalExit = (int)GetPrivateField(restaurantRoutine, "PortalExitRouteIndex");
            Assert.That(portalEntry, Is.GreaterThan(0));
            Assert.That(portalExit, Is.EqualTo(portalEntry + 1));
        }

        private void SetBarLevel(int level)
        {
            ResortDebugLevelOverride.SetLevel(level);
            FindPrivateMethod("RefreshBarSeatAssignments", 0).Invoke(spawner, null);
        }

        private void ConfigureBarCat()
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/_ResortEmpire/Art/Shared/WorldAndUI/Characters/sleeping-bar-cat.png");
            Assert.That(sprite, Is.Not.Null);
            SetPrivateField(spawner, "sleepingBarCatSprite", sprite);
        }

        private void ConfigureBarStools(int level, int count)
        {
            var entries = (IList)GetPrivateField(spawner, "barSeatEntryPoints");
            for (var index = 0; index < count; index++)
            {
                entries.Add(CreateDestination($"BarSeatEntry_Lvl{level}_{index + 1:D2}",
                    new Vector2(240f + 32f * index, 86f)));
            }
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(target, value);
        }

        private RectTransform CreateDestination(string name, Vector2 position)
        {
            var gameObject = new GameObject(name);
            var rect = gameObject.AddComponent<RectTransform>();
            rect.SetParent(containerObject.transform, false);
            rect.anchoredPosition = position;
            return rect;
        }

        private TouristEntranceSmoke ConfigureEntranceSmoke()
        {
            var overlay = CreateDestination("TouristEntranceEffects", Vector2.zero);
            var smoke = overlay.gameObject.AddComponent<TouristEntranceSmoke>();
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/_ResortEmpire/Art/Shared/UI/VFX/tourist-entrance-smoke.png");
            Assert.That(sprite, Is.Not.Null);
            SetPrivateField(smoke, "puffSprite", sprite);
            SetPrivateField(spawner, "entranceSmoke", smoke);
            return smoke;
        }

        private static object GetPrivateField(object target, string fieldName)
        {
            var field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(field, Is.Not.Null, fieldName);
            return field.GetValue(target);
        }

        private static MethodInfo FindPrivateMethod(string methodName, int parameterCount)
        {
            var methods = typeof(TouristVisualSpawner).GetMethods(
                BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var method in methods)
            {
                if (method.Name == methodName
                    && method.GetParameters().Length == parameterCount)
                {
                    return method;
                }
            }

            Assert.Fail($"Missing {methodName} overload with {parameterCount} parameters.");
            return null;
        }

        private sealed class TestDependencies : IResortGameplayDependencySource
        {
            public IBuildingSnapshotProvider BuildingProvider { get; } = new TestBuildingProvider();
            public IWaveDefinitionProvider WaveDefinitionProvider { get; } = new TestWaveDefinitionProvider();
            public WaveSimulationConfig SimulationConfig { get; } = new WaveSimulationConfig(0d, 1d, 0.5d);
            public IReadOnlyList<BuildingId> InitialWorkerAssignments { get; } =
                new[] { BuildingId.Reception, BuildingId.Restaurant };
        }

        private sealed class TestWaveDefinitionProvider : IWaveDefinitionProvider
        {
            public WaveDefinition GetNextWave()
            {
                return new WaveDefinition(
                    1,
                    10d,
                    new[]
                    {
                        new NeedDemandDefinition(NeedType.Rooms, 1),
                        new NeedDemandDefinition(NeedType.Food, 1),
                        new NeedDemandDefinition(NeedType.Drinks, 1)
                    });
            }
        }
    }
}
