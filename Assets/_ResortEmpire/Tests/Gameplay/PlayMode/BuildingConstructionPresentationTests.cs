#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class BuildingConstructionPresentationTests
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
            Assert.That(reception.sprite, Is.SameAs(levelTwo));
            Assert.That(HammerActive(reception), Is.True);
            yield return new WaitForSecondsRealtime(2.4f);
            Assert.That(HammerActive(reception), Is.False);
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
}
#endif
