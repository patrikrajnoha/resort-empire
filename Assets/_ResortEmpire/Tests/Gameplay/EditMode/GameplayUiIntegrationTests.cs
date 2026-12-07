using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class IslandMarkerPlacementTests
    {
        private static readonly Rect Island = new(0, 0, 480, 270);
        private static readonly Rect Home = new(180, 90, 75, 58);

        [Test]
        public void KeepsAnUnobstructedBuildingAtItsAnchor()
        {
            Assert.That(Place(Home, System.Array.Empty<Rect>(), System.Array.Empty<Rect>(), out var offset), Is.True);
            Assert.That(offset, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void RepositionsAnOverlappingNeighborWithoutCoveringTheHud()
        {
            var hud = new Rect(0, 155, 480, 115);
            var neighbor = new Rect(172, 92, 75, 58);
            Assert.That(Place(Home, new[] { hud }, new[] { neighbor }, out var offset), Is.True);
            Assert.That(offset, Is.Not.EqualTo(Vector2.zero));
            var relocated = Home;
            relocated.position += offset;
            Assert.That(relocated.Overlaps(hud) || relocated.Overlaps(neighbor), Is.False);
            Assert.That(Island.Contains(relocated.min) && Island.Contains(relocated.max), Is.True);
        }

        [Test]
        public void MovesAnAnchorOutFromUnderTheHud()
        {
            var hud = new Rect(0, 140, 480, 130);
            Assert.That(Place(Home, new[] { hud }, System.Array.Empty<Rect>(), out var offset), Is.True);
            var relocated = Home;
            relocated.position += offset;
            Assert.That(relocated.Overlaps(hud), Is.False);
        }

        [Test]
        public void PrefersAReachableCrowdedSpotToHidingTheBuilding()
        {
            Assert.That(Place(Home, System.Array.Empty<Rect>(), new[] { Island }, out var offset), Is.True);
            Assert.That(offset, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void DoesNotPullAnOffscreenBuildingIntoTheHud()
        {
            Assert.That(Place(new Rect(-100, 90, 75, 58), System.Array.Empty<Rect>(), System.Array.Empty<Rect>(), out _), Is.False);
        }

        private static bool Place(Rect home, Rect[] controls, Rect[] neighbors, out Vector2 offset)
        {
            var marker = System.Type.GetType("ResortEmpire.UI.WorldAnchoredUiMarker, Assembly-CSharp", true);
            var method = marker.GetMethod("TryPlace", BindingFlags.Static | BindingFlags.NonPublic);
            var arguments = new object[] { home, Island, controls, neighbors, Vector2.zero };
            var visible = (bool)method.Invoke(null, arguments);
            offset = (Vector2)arguments[4];
            return visible;
        }
    }

    public sealed class WaveNeedsPanelSceneTests
    {
        [Test]
        public void ResortSceneS2BindsOrderedCardsHidesLiveSatisfactionAndKeepsTheIslandVisible()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                var gameUi = scene.GetRootGameObjects().Single(x => x.name == "GameUI");
                var s2 = gameUi.transform.Find("SafeArea/HomeIslandViewCanvas/WaveNeedsPanel");
                Assert.That(s2, Is.Not.Null);
                var presenter = new SerializedObject(s2.GetComponent("WaveNeedsPresenter"));

                var cards = presenter.FindProperty("cards");
                Assert.That(cards.arraySize, Is.EqualTo(5), "Three base needs plus Pool and Bungalows.");
                for (var i = 0; i < cards.arraySize; i++)
                {
                    var card = cards.GetArrayElementAtIndex(i);
                    Assert.That(card.FindPropertyRelative("Need").intValue, Is.EqualTo(i), "Cards keep NeedType order.");
                    foreach (var field in new[] { "Root", "Name", "Service", "Count", "Detail", "Status", "StatusIndicator",
                                 "ProgressFill", "Button", "SpeedUpButton", "SpeedUpLabel", "BoostTimer" })
                        Assert.That(card.FindPropertyRelative(field).objectReferenceValue, Is.Not.Null, "Card " + i + " " + field);

                    // Tapping a card must open S3 for its own need: the Button lives on that card, with no stale scene listeners.
                    var cardRoot = (RectTransform)card.FindPropertyRelative("Root").objectReferenceValue;
                    var button = (UnityEngine.UI.Button)card.FindPropertyRelative("Button").objectReferenceValue;
                    Assert.That(cardRoot.name, Is.EqualTo(((NeedType)i) + "Card"));
                    Assert.That(button.gameObject, Is.SameAs(cardRoot.gameObject));
                    Assert.That(button.onClick.GetPersistentEventCount(), Is.Zero, cardRoot.name);
                    var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(cardRoot.gameObject);
                    Assert.That(AssetDatabase.GetAssetPath(source), Does.EndWith("/WaveNeedCard.prefab"));
                }

                // Build IV: no live numeric Wave Satisfaction during a wave.
                foreach (var name in new[] { "RatingStars", "RatingValue", "SatisfactionBar", "SatisfactionThresholds" })
                    Assert.That(s2.GetComponentsInChildren<RectTransform>(true).Any(rect => rect.name == name), Is.False, name);

                foreach (var field in new[] { "gameplay", "navigation", "heading", "waveStatus", "guests", "guestProgressFill",
                             "needsScroll", "rushNotification", "moveWorkerButton", "energyBoostButton", "ignoreRushButton" })
                    Assert.That(presenter.FindProperty(field).objectReferenceValue, Is.Not.Null, field);

                var toast = (CanvasGroup)presenter.FindProperty("feedbackToast").objectReferenceValue;
                Assert.That(toast, Is.Not.Null);
                Assert.That(toast.gameObject.activeSelf, Is.False);
                Assert.That(toast.blocksRaycasts, Is.False, "Feedback never interrupts play.");
                Assert.That(presenter.FindProperty("feedbackText").objectReferenceValue, Is.Not.Null);

                var panel = (RectTransform)s2.Find("Panel");
                Assert.That(panel.anchorMin.x, Is.EqualTo(1f), "S2 docks to the right edge.");
                Assert.That(panel.sizeDelta.x / 2340f, Is.LessThan(0.4f), "Most of the island stays visible.");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void ForecastAndLiveUseTheSameInactiveTabletInTheResortScene()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                var gameUi = scene.GetRootGameObjects().Single(x => x.name == "GameUI");
                var coordinator = new SerializedObject(gameUi.GetComponent<ResortUiStateCoordinator>());
                var panel = (GameObject)coordinator.FindProperty("waveNeedsPanel").objectReferenceValue;
                Assert.That(panel, Is.Not.Null);
                Assert.That(panel.transform.parent.name, Is.EqualTo("HomeIslandViewCanvas"));
                Assert.That(panel.activeSelf, Is.False);
                var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(panel);
                Assert.That(AssetDatabase.GetAssetPath(source), Does.EndWith("/WaveNeedsPanel.prefab"));
                Assert.That(panel.transform.parent.Find("WaveForecastPanel"), Is.Null);
                var tablets = gameUi.GetComponentsInChildren<ResortEmpire.UI.ResponsiveEdgePanel>(true);
                Assert.That(tablets, Has.Length.EqualTo(1));
                Assert.That(coordinator.FindProperty("waveNeedsEdgePanel").objectReferenceValue, Is.SameAs(tablets[0]));
                Assert.That(panel.GetComponentsInChildren<UnityEngine.UI.Button>(true)
                    .Any(button => button.name == "CloseTabletButton"), Is.False);

                var view = new SerializedObject(panel.GetComponent("WaveNeedsPresenter"));
                var cards = view.FindProperty("cards");
                for (var i = 0; i < cards.arraySize; i++)
                {
                    var card = (RectTransform)cards.GetArrayElementAtIndex(i).FindPropertyRelative("Root").objectReferenceValue;
                    var icon = card.GetComponentsInChildren<UnityEngine.UI.Image>(true).Single(image => image.name == "CategoryIcon");
                    Assert.That(icon.sprite, Is.Not.Null, card.name);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [TestCase(0, 24, 0f)]
        [TestCase(12, 24, 0.5f)]
        [TestCase(24, 24, 1f)]
        [TestCase(8, 8, 1f)]
        [TestCase(4, 8, 0.5f)]
        [TestCase(2, 6, 1f / 3f)]
        [TestCase(5, 0, 0f)]
        [TestCase(-1, 8, 0f)]
        [TestCase(12, 8, 1f)]
        public void NeedProgressFillClampsToItsTrack(int served, int total, float expected)
        {
            var component = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_ResortEmpire/Prefabs/UI/WaveNeedsPanel.prefab")
                .GetComponent("WaveNeedsPresenter");
            var setProgress = component.GetType().GetMethod("SetProgress", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(setProgress, Is.Not.Null);
            var go = new GameObject("Progress Test", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            try
            {
                var fill = go.GetComponent<UnityEngine.UI.Image>();
                setProgress.Invoke(null, new object[] { fill, served, total });
                Assert.That(fill.rectTransform.anchorMax.x, Is.EqualTo(expected).Within(0.0001f));
                Assert.That(fill.enabled, Is.EqualTo(expected > 0f));
            }
            finally { Object.DestroyImmediate(go); }
        }
    }

    public sealed class GameplayUiNavigationTests
    {
        private GameObject root;
        private ResortGameplayBootstrap bootstrap;
        private ResortUiStateCoordinator coordinator;
        private GameObject needs;
        private GameObject results;
        private GameObject upgrade;
        private GameObject workers;
        private GameObject unlock;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("NavigationTest");
            bootstrap = root.AddComponent<ResortGameplayBootstrap>();
            Assert.That(bootstrap.TryConfigureProgression(EconomyTestFixtures.Config(coins: 1000), new TestProgressionPersistence()), Is.True);
            coordinator = root.AddComponent<ResortUiStateCoordinator>();
            needs = Window("WaveNeeds");
            results = Window("WaveComplete");
            upgrade = Window("UpgradeSuggestion");
            workers = Window("WorkerAllocation");
            unlock = Window("AreaUnlock");
            Set("gameplayBootstrap", bootstrap);
            Set("homeIslandView", Window("HomeIsland"));
            Set("waveNeedsPanel", needs);
            Set("waveCompleteWindow", results);
            Set("upgradeSuggestionWindow", upgrade);
            Set("workerAllocationWindow", workers);
            Set("areaUnlockWindow", unlock);
            // Edit Mode does not run OnEnable; bind exactly as the component does at runtime.
            typeof(ResortUiStateCoordinator).GetMethod("BindToGameplay", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(coordinator, null);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
        }

        [Test]
        public void ForecastDescribesTheNextScriptedWaveWithoutStartingIt()
        {
            var forecast = bootstrap.NextWaveForecast;
            Assert.That(forecast.WaveId, Is.EqualTo(1));
            Assert.That(forecast.DemandTotal, Is.EqualTo(36));
            Assert.That(forecast.Demand.Select(row => (row.NeedType, row.BuildingId, row.DemandTotal)),
                Is.EquivalentTo(new[]
                {
                    (NeedType.Rooms, BuildingId.Reception, 12),
                    (NeedType.Food, BuildingId.Restaurant, 12),
                    (NeedType.Drinks, BuildingId.BeachBar, 12)
                }));
            Assert.That(bootstrap.TotalWaves, Is.EqualTo(8));
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
        }

        [Test]
        public void WaveOneCollectClosesResultsAndReturnsToTheIslandWithoutAnUpgradeOffer()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            Assert.That(needs.activeSelf, Is.True);
            Assert.That(coordinator.OpenWorkerAllocation(), Is.True);

            bootstrap.AdvanceSimulation(10000);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            Assert.That(needs.activeSelf, Is.False);
            Assert.That(workers.activeSelf, Is.False, "S3 closes once the wave is over.");
            Assert.That(results.activeSelf, Is.True);

            Assert.That(bootstrap.TryClaimWaveReward(bootstrap.CurrentWaveResult.RewardId).Succeeded, Is.True);
            Assert.That(results.activeSelf, Is.False);
            Assert.That(upgrade.activeSelf, Is.False);
            Assert.That(coordinator.OpenWorkerAllocation(), Is.False);

            typeof(ResortUiStateCoordinator).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(coordinator, null);
            Assert.That(upgrade.activeSelf, Is.False);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            Assert.That(bootstrap.CompletedWaves, Is.EqualTo(1));
            Assert.That(bootstrap.NextWaveForecast.WaveId, Is.EqualTo(2));
        }

        [Test]
        public void ForecastReadsPreserveServiceDebutAndUseOnlyOwnedBaseDemand()
        {
            FinishWave();
            var second = bootstrap.NextWaveForecast;
            Assert.That(second.WaveId, Is.EqualTo(2));
            Assert.That(second.Demand.Select(row => row.DemandTotal), Is.EqualTo(new[] { 15, 15, 15 }));
            Assert.That(second.DemandTotal, Is.EqualTo(45));
            FinishWave();
            FinishWave();

            var locked = bootstrap.NextWaveForecast;
            Assert.That(locked.WaveId, Is.EqualTo(4));
            Assert.That(locked.Demand.All(row => row.BuildingId != BuildingId.Pool && row.BuildingId != BuildingId.Bungalows), Is.True);
            Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
            var resources = bootstrap.Resources;
            var debut = bootstrap.NextWaveForecast;
            Assert.That(debut.Demand.Single(row => row.BuildingId == BuildingId.Pool).DemandTotal, Is.EqualTo(9));
            Assert.That(debut.DemandTotal, Is.EqualTo(63));
            Assert.That(bootstrap.NextWaveForecast.Demand, Is.EqualTo(debut.Demand));
            Assert.That(bootstrap.Resources, Is.EqualTo(resources));
            Assert.That(bootstrap.CompletedWaves, Is.EqualTo(3));
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));

            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(10000);
            Assert.That(bootstrap.CurrentWaveResult.ServedUnits, Is.EqualTo(debut.DemandTotal));
            Assert.That(bootstrap.TryClaimWaveReward(bootstrap.CurrentWaveResult.RewardId).Succeeded, Is.True);
            Assert.That(bootstrap.TryContinueAfterResults().Succeeded, Is.True);
            Assert.That(bootstrap.NextWaveForecast.Demand.Single(row => row.BuildingId == BuildingId.Pool).DemandTotal,
                Is.EqualTo(21));
        }

        private void FinishWave()
        {
            if (unlock.activeSelf) unlock.SetActive(false);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(10000);
            Assert.That(bootstrap.TryClaimWaveReward(bootstrap.CurrentWaveResult.RewardId).Succeeded, Is.True);
            Assert.That(bootstrap.TryContinueAfterResults().Succeeded, Is.True);
        }

        [Test]
        public void NeedCardOpensWorkerAllocationForItsServiceAndClosingReturnsToS2()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            Assert.That(needs.activeSelf, Is.True, "S2 opens automatically when the wave starts.");

            Assert.That(coordinator.OpenWorkerAllocationForService(BuildingId.BeachBar), Is.True);
            Assert.That(workers.activeSelf, Is.True);
            Assert.That(coordinator.IsWorkerAllocationOpen, Is.True);
            Assert.That(needs.activeSelf, Is.True, "S2 stays active underneath S3.");
            Assert.That(coordinator.WorkerAllocationFocus, Is.EqualTo(BuildingId.BeachBar));
            Assert.That(coordinator.WorkerAllocationTarget, Is.EqualTo(BuildingId.BeachBar), "A vacant service is the move destination.");

            Assert.That(coordinator.OpenWorkerAllocationForService(BuildingId.Reception), Is.True);
            Assert.That(coordinator.WorkerAllocationFocus, Is.EqualTo(BuildingId.Reception));
            Assert.That(coordinator.WorkerAllocationTarget, Is.Null, "A staffed service can still give its Worker away.");

            workers.SetActive(false);
            Assert.That(coordinator.IsWorkerAllocationOpen, Is.False);
            Assert.That(needs.activeSelf, Is.True, "Closing S3 returns to S2.");

            bootstrap.AdvanceSimulation(5);
            Assert.That(needs.activeSelf, Is.True, "S2 remains visible while the wave runs.");
        }

        [Test]
        public void NeedCardForAnUnpurchasedServiceDoesNotOpenWorkerAllocation()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            Assert.That(coordinator.OpenWorkerAllocationForService(BuildingId.Pool), Is.False);
            Assert.That(workers.activeSelf, Is.False);
        }

        [Test]
        public void NewlyEligibleAreaIsAnnouncedOnceAndCanBeReopened()
        {
            for (var wave = 1; wave <= 3; wave++)
            {
                Assert.That(unlock.activeSelf, Is.False);
                Assert.That(coordinator.OpenAreaUnlock(), Is.False);
                Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
                bootstrap.AdvanceSimulation(10000);
                Assert.That(bootstrap.TryClaimWaveReward(bootstrap.CurrentWaveResult.RewardId).Succeeded, Is.True);
                Assert.That(bootstrap.TryContinueAfterResults().Succeeded, Is.True);
            }

            Assert.That(unlock.activeSelf, Is.True, "Pool becomes eligible after Wave 3.");
            unlock.SetActive(false);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            Assert.That(coordinator.OpenAreaUnlock(), Is.False, "No purchases during a wave.");
            bootstrap.AdvanceSimulation(10000);
            Assert.That(bootstrap.TryClaimWaveReward(bootstrap.CurrentWaveResult.RewardId).Succeeded, Is.True);
            Assert.That(bootstrap.TryContinueAfterResults().Succeeded, Is.True);
            Assert.That(unlock.activeSelf, Is.False, "Later is respected; the plot marker reopens S9.");
            Assert.That(coordinator.OpenAreaUnlock(), Is.True);
        }

        private GameObject Window(string name)
        {
            var window = new GameObject(name);
            window.transform.SetParent(root.transform);
            window.SetActive(false);
            return window;
        }

        private void Set(string field, object value)
        {
            var info = typeof(ResortUiStateCoordinator).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(info, Is.Not.Null, field);
            info.SetValue(coordinator, value);
        }
    }
}
