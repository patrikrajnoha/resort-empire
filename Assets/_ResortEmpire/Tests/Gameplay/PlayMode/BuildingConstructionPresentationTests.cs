#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using Object = UnityEngine.Object;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.UI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class BuildingConstructionPresentationTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator CommittedTransactionsDriveConstructionAndInterruptionRestoresArtwork()
        {
            var root = Path.Combine(Path.GetTempPath(), "resort-construction-" + Guid.NewGuid().ToString("N"));
            using (ResortSaveLocation.Redirect(root))
            {
                SceneManager.LoadScene("Resort");
                yield return null;
                var game = UnityEngine.Object.FindAnyObjectByType<ResortGameplayBootstrap>();
                var presenter = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
                    .Single(component => component.GetType().Name == "ResortIslandPresenter");
                Assert.That(game, Is.Not.Null);
                Assert.That(presenter, Is.Not.Null);
                var config = game.ProgressionConfiguration;
                var save = ResortProgressionRuntime.CreateDebugWavePreset(config, 7);
                save.Coins = 10000;
                var persistence = new JsonFileProgressionPersistence(Path.Combine(root, "construction.json"));
                persistence.Save(save);
                Assert.That(game.TryReloadProgression(persistence), Is.True);
                yield return null;
                Assert.That(ActiveEffects(presenter), Is.Zero, "Loading eligible plots must not animate construction.");

                var reception = Visual(presenter, BuildingId.Reception);
                var images = (Image[])reception.GetType().GetField("Images").GetValue(reception);
                var old = images[0].sprite;
                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception).Succeeded, Is.True);
                Assert.That(ActiveEffects(presenter), Is.EqualTo(1));
                Assert.That(images[0].sprite, Is.EqualTo(old), "Previous art remains at the start.");
                // A second transaction interrupts the first and must leave the latest level visible.
                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception).Succeeded, Is.True);
                Assert.That(ActiveEffects(presenter), Is.EqualTo(1));
                presenter.enabled = false;
                var sprites = (Sprite[])reception.GetType().GetField("LevelSprites").GetValue(reception);
                Assert.That(images.All(image => image == null || image.sprite == sprites[2]), Is.True);
                presenter.enabled = true;
                Assert.That(ActiveEffects(presenter), Is.Zero);
                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception).Succeeded, Is.False);
                Assert.That(ActiveEffects(presenter), Is.Zero);

                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.True);
                Assert.That(GameObject.Find("PoolButton"), Is.Null);
                Assert.That(GameObject.Find("BungalowsButton"), Is.Null);
                Assert.That(ActiveEffects(presenter), Is.EqualTo(2));
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.False);
                Assert.That(ActiveEffects(presenter), Is.EqualTo(2));
                presenter.enabled = false;
                AssertPurchasedArtAndMarker(presenter, BuildingId.Pool, "PoolButton");
                AssertPurchasedArtAndMarker(presenter, BuildingId.Bungalows, "BungalowsButton");
                presenter.enabled = true;
                Assert.That(ActiveEffects(presenter), Is.Zero);

                // Reopen the same profile while the purchase is still animating.
                persistence.Save(save);
                Assert.That(game.TryReloadProgression(persistence), Is.True);
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                Assert.That(GameObject.Find("PoolButton"), Is.Null);
                Assert.That(game.TryReloadProgression(persistence), Is.True);
                Assert.That(ActiveEffects(presenter), Is.Zero, "Loading purchased buildings must not animate.");
                AssertPurchasedArtAndMarker(presenter, BuildingId.Pool, "PoolButton");

                var tablet = (ResponsiveEdgePanel)presenter.GetType().GetField("tablet", Private).GetValue(presenter);
                Assert.That(tablet, Is.Not.Null);
                Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.True);
                Assert.That(GameObject.Find("BungalowsButton"), Is.Null);
                typeof(ResponsiveEdgePanel).GetField("reducedMotion", Private).SetValue(tablet, true);
                yield return null;
                yield return null;
                Assert.That(ActiveEffects(presenter), Is.Zero);
                AssertPurchasedArtAndMarker(presenter, BuildingId.Bungalows, "BungalowsButton");

                persistence.Save(save);
                Assert.That(game.TryReloadProgression(persistence), Is.True);
                Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.True);
                Assert.That(ActiveEffects(presenter), Is.Zero);
                AssertPurchasedArtAndMarker(presenter, BuildingId.Bungalows, "BungalowsButton");
                Assert.That(game.TryUpgradeBuilding(BuildingId.Restaurant).Succeeded, Is.True);
                Assert.That(ActiveEffects(presenter), Is.Zero);
                var restaurant = Visual(presenter, BuildingId.Restaurant);
                var restaurantImages = (Image[])restaurant.GetType().GetField("Images").GetValue(restaurant);
                var restaurantSprites = (Sprite[])restaurant.GetType().GetField("LevelSprites").GetValue(restaurant);
                Assert.That(restaurantImages.All(image => image == null || image.sprite == restaurantSprites[1]), Is.True);
                typeof(ResponsiveEdgePanel).GetField("reducedMotion", Private).SetValue(tablet, false);
                SceneManager.LoadScene("MainMenu");
                yield return null;
            }
        }

        private static void AssertPurchasedArtAndMarker(MonoBehaviour presenter, BuildingId id, string marker)
        {
            var visual = Visual(presenter, id);
            var images = (Image[])visual.GetType().GetField("Images").GetValue(visual);
            var sprites = (Sprite[])visual.GetType().GetField("LevelSprites").GetValue(visual);
            Assert.That(images.All(image => image == null || image.sprite == sprites[0]), Is.True, id.ToString());
            Assert.That(GameObject.Find(marker), Is.Not.Null);
        }

        private static object[] Visuals(MonoBehaviour presenter) =>
            ((Array)presenter.GetType().GetField("buildings", Private).GetValue(presenter)).Cast<object>().ToArray();
        private static object Visual(MonoBehaviour presenter, BuildingId id) =>
            Visuals(presenter).Single(v => (BuildingId)v.GetType().GetField("Building").GetValue(v) == id);
        private static int ActiveEffects(MonoBehaviour presenter) =>
            Visuals(presenter).Count(v => v.GetType().GetField("UpgradeEffect").GetValue(v) != null);
    }

    public sealed class BuildingConstructionFixtureTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject root;
        private GameObject island;
        private ResortGameplayBootstrap game;
        private Sprite plot;
        private Sprite levelOne;
        private Sprite levelTwo;
        private Image pool;
        private Image bungalows;
        private Image reception;
        private MemorySave save;
        private ProgressionConfig config;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            root = new GameObject("Construction presentation test");
            game = root.AddComponent<ResortGameplayBootstrap>();
            config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
            config.InitialCoins = 10000;
            save = new MemorySave { Data = ResortProgressionRuntime.CreateDebugWavePreset(config, 7) };
            Assert.That(game.TryConfigureProgression(config, save), Is.True);
            plot = MakeSprite("Construction Plot");
            levelOne = MakeSprite("Level One");
            levelTwo = MakeSprite("Level Two");
            CreateIsland();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(root);
            DestroySprite(plot);
            DestroySprite(levelOne);
            DestroySprite(levelTwo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PurchasesRevealEachPlotOnceAndUpgradesStillAnimate()
        {
            Assert.That(pool.sprite, Is.SameAs(plot));
            Assert.That(bungalows.sprite, Is.SameAs(plot));
            Assert.That(HammerActive(pool), Is.False, "An eligible plot has not been purchased.");

            var coins = game.Resources.Coins;
            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
            Assert.That(game.Resources.Coins, Is.EqualTo(coins - config.PurchaseCosts[(int)BuildingId.Pool]));
            Assert.That(HammerActive(pool), Is.True);
            Assert.That(pool.sprite, Is.SameAs(plot));
            Assert.That(HammerActive(bungalows), Is.False);
            yield return new WaitForSecondsRealtime(2.4f);
            Assert.That(pool.sprite, Is.SameAs(levelOne));
            Assert.That(HammerActive(pool), Is.False);

            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.False);
            Assert.That(HammerActive(pool), Is.False, "A rejected repeat must not restart the effect.");
            Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.True);
            Assert.That(HammerActive(bungalows), Is.True);
            Assert.That(HammerActive(pool), Is.False);
            yield return new WaitForSecondsRealtime(2.4f);
            Assert.That(bungalows.sprite, Is.SameAs(levelOne));

            Assert.That(game.TryUpgradeBuilding(BuildingId.Reception).Succeeded, Is.True);
            Assert.That(reception.sprite, Is.SameAs(levelOne), "Previous art stays visible while smoke gathers.");
            Assert.That(HammerActive(reception), Is.True);
            yield return new WaitForSecondsRealtime(2.4f);
            Assert.That(HammerActive(reception), Is.False);
            Assert.That(reception.sprite, Is.SameAs(levelTwo));
            Assert.That(reception.rectTransform.localScale, Is.EqualTo(Vector3.one));
        }

        [UnityTest]
        public IEnumerator CancellingOrFailingAPurchaseKeepsThePlotAndLoadingOwnershipSkipsTheEffect()
        {
            var window = new GameObject("Area offer");
            window.transform.SetParent(root.transform, false);
            window.SetActive(false);
            var offer = window.AddComponent(UiType("AreaUnlockPresenter"));
            var later = new GameObject("Later", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            later.transform.SetParent(window.transform, false);
            Set(offer, "gameplay", game);
            Set(offer, "laterButton", later);
            var contentType = offer.GetType().GetNestedType("AreaContent", BindingFlags.NonPublic);
            var contents = Array.CreateInstance(contentType, 1);
            var offeredPool = Activator.CreateInstance(contentType, true);
            contentType.GetField("Building").SetValue(offeredPool, BuildingId.Pool);
            contents.SetValue(offeredPool, 0);
            Set(offer, "areas", contents);
            window.SetActive(true);
            later.onClick.Invoke();
            Assert.That(window.activeSelf, Is.False);
            Assert.That(pool.sprite, Is.SameAs(plot));
            Assert.That(HammerActive(pool), Is.False);

            var poor = new MemorySave { Data = save.Load() };
            poor.Data.Coins = 0;
            Assert.That(game.TryReloadProgression(poor), Is.True);
            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.False);
            Assert.That(pool.sprite, Is.SameAs(plot));
            Assert.That(HammerActive(pool), Is.False);

            using (var offline = new ResortProgressionRuntime(config, save))
                Assert.That(offline.TryPurchaseBuilding(BuildingId.Pool), Is.True, offline.LastCommandError);
            Assert.That(game.TryReloadProgression(save), Is.True);
            yield return null;
            Assert.That(pool.sprite, Is.SameAs(levelOne));
            Assert.That(HammerActive(pool), Is.False, "Loading a Level 1 building must not play construction.");
        }

        private void CreateIsland()
        {
            island = new GameObject("Island Art");
            island.transform.SetParent(root.transform, false);
            island.SetActive(false);
            var presenter = island.AddComponent(UiType("ResortIslandPresenter"));
            Set(presenter, "gameplay", game);
            Set(presenter, "upgradeSmokeSprite", plot);
            Set(presenter, "upgradeHammerSprite", plot);

            var visualType = presenter.GetType().GetNestedType("BuildingVisual", BindingFlags.NonPublic);
            var visuals = Array.CreateInstance(visualType, 3);
            reception = AddVisual(visuals, 0, BuildingId.Reception, false);
            pool = AddVisual(visuals, 1, BuildingId.Pool, true);
            bungalows = AddVisual(visuals, 2, BuildingId.Bungalows, true);
            Set(presenter, "buildings", visuals);
            island.SetActive(true);
        }

        private Image AddVisual(Array visuals, int index, BuildingId id, bool hasPlot)
        {
            var obj = new GameObject(id.ToString(), typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(island.transform, false);
            var image = obj.GetComponent<Image>();
            image.rectTransform.sizeDelta = new Vector2(280f, 260f);
            var type = visuals.GetType().GetElementType();
            var visual = Activator.CreateInstance(type, true);
            type.GetField("Building").SetValue(visual, id);
            type.GetField("Root").SetValue(visual, obj);
            type.GetField("Images").SetValue(visual, new[] { image });
            type.GetField("LevelSprites").SetValue(visual, new[] { levelOne, levelTwo });
            type.GetField("PlotSprite").SetValue(visual, hasPlot ? plot : null);
            visuals.SetValue(visual, index);
            return image;
        }

        private static Sprite MakeSprite(string name)
        {
            var sprite = Sprite.Create(new Texture2D(8, 8), new Rect(0, 0, 8, 8), Vector2.one * .5f);
            sprite.name = name;
            return sprite;
        }

        private static void DestroySprite(Sprite sprite)
        {
            if (sprite == null) return;
            Object.Destroy(sprite.texture);
            Object.Destroy(sprite);
        }

        private static bool HammerActive(Image image) =>
            image.transform.Find("Building Upgrade Effect/Upgrade Hammer")?.gameObject.activeSelf == true;

        private static Type UiType(string name) =>
            Type.GetType("ResortEmpire.UI." + name + ", Assembly-CSharp", true);

        private static void Set(Component component, string field, object value) =>
            component.GetType().GetField(field, Instance).SetValue(component, value);

        private sealed class MemorySave : IProgressionPersistence
        {
            public ProgressionSaveData Data;
            public ProgressionSaveData Load() => Data?.Copy();
            public void Save(ProgressionSaveData data) => Data = data.Copy();
        }
    }

    public sealed class ReputationHudPresentationTests
    {
        private GameObject root;
        private ResortGameplayBootstrap game;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            root = new GameObject("Reputation HUD test");
            game = root.AddComponent<ResortGameplayBootstrap>();
            var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
            config.InitialCoins = 10000;
            config.InitialReputation = 7;
            config.SuccessfulVipReputationReward = 4;
            config.ReputationMilestones = new[]
            {
                new ReputationMilestone { Id = "pool", Label = "Pool", Threshold = 10 },
                new ReputationMilestone { Id = "next", Label = "Next unlock", Threshold = 14 }
            };
            var save = new MemorySave { Data = ResortProgressionRuntime.CreateDebugWavePreset(config, 7) };
            Assert.That(game.TryConfigureProgression(config, save), Is.True);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(root);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ExistingIslandHudUpdatesReputationAndNextMilestoneAsSoonAsARewardCommits()
        {
            var text = CreateHud();
            yield return null;

            Assert.That(text.text, Does.Contain("Resort Value: 0").And.Contain("Reputation: 7 / 10"));
            var firstVisit = Guid.NewGuid();
            Assert.That(game.TryClaimVipReward(game.ProfileId, firstVisit, true).Succeeded, Is.True);
            Assert.That(text.text, Does.Contain("Resort Value: 0").And.Contain("Reputation: 11 / 14"));
            Assert.That(game.TryClaimVipReward(game.ProfileId, firstVisit, true).Succeeded, Is.False);
            Assert.That(text.text, Does.Contain("Reputation: 11 / 14"));
            Assert.That(game.TryClaimVipReward(game.ProfileId, Guid.NewGuid(), true).Succeeded, Is.True);
            Assert.That(text.text, Does.Contain("Reputation: 15").And.Not.Contain(" / "));
            Canvas.ForceUpdateCanvases();
            text.ForceMeshUpdate();
            Assert.That(text.textInfo.lineCount, Is.EqualTo(2));
            Assert.That(text.isTextOverflowing, Is.False);
        }

        [UnityTest]
        public IEnumerator ReputationDeveloperCommandsUpdateIslandHudAndReloadCheckpoint()
        {
            var text = CreateHud();
            yield return null;
            var commands = new DebugCommandManager(game);
            Run("reputation_preset 10");
            Assert.That(text.text, Does.Contain("Reputation: 0 / 10"));
            Run("add_reputation 9");
            Assert.That(text.text, Does.Contain("Reputation: 9 / 10"));
            Run("reputation_reload");
            Assert.That(text.text, Does.Contain("Reputation: 9 / 10"));
            Run("add_reputation 1");
            Assert.That(text.text, Does.Contain("Reputation: 10").And.Not.Contain(" / "));
            Assert.That(commands.Execute("reputation_status"), Does.Contain("Pool: eligible"));

            void Run(string command)
            {
                var result = commands.ExecuteResult(command);
                Assert.That(result.Succeeded, Is.True, result.Message);
            }
        }

        private TextMeshProUGUI CreateHud()
        {
            var canvas = new GameObject("Island HUD Canvas", typeof(RectTransform), typeof(Canvas));
            canvas.transform.SetParent(root.transform, false);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_ResortEmpire/Prefabs/UI/HomeIslandView.prefab");
            var hud = Object.Instantiate(prefab, canvas.transform);
            hud.SetActive(false);
            var text = hud.transform.Find("Top/ResourcesBar/ResortValueCard/ResortValueText").GetComponent<TextMeshProUGUI>();
            var presenterType = Type.GetType("ResortEmpire.UI.HomeIslandPresenter, Assembly-CSharp", true);
            var presenter = hud.AddComponent(presenterType);
            presenterType.GetField("gameplay", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(presenter, game);
            presenterType.GetField("resortValueText", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(presenter, text);
            hud.SetActive(true);
            return text;
        }

        private sealed class MemorySave : IProgressionPersistence
        {
            public ProgressionSaveData Data;
            public ProgressionSaveData Load() => Data?.Copy();
            public void Save(ProgressionSaveData data) => Data = data.Copy();
        }
    }
}
#endif
