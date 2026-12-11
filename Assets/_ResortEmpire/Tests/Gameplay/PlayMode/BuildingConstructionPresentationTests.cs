using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.UI;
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
                var config = (ProgressionConfig)typeof(ResortGameplayBootstrap).GetField("progressionConfig", Private).GetValue(game);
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
                Assert.That(ActiveEffects(presenter), Is.EqualTo(2));
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.False);
                Assert.That(ActiveEffects(presenter), Is.EqualTo(2));
                presenter.enabled = false;
                presenter.enabled = true;
                Assert.That(ActiveEffects(presenter), Is.Zero);
                Assert.That(game.TryReloadProgression(persistence), Is.True);
                Assert.That(ActiveEffects(presenter), Is.Zero, "Loading purchased buildings must not animate.");

                var tablet = (ResponsiveEdgePanel)presenter.GetType().GetField("tablet", Private).GetValue(presenter);
                Assert.That(tablet, Is.Not.Null);
                typeof(ResponsiveEdgePanel).GetField("reducedMotion", Private).SetValue(tablet, true);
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

        private static object[] Visuals(MonoBehaviour presenter) =>
            ((Array)presenter.GetType().GetField("buildings", Private).GetValue(presenter)).Cast<object>().ToArray();
        private static object Visual(MonoBehaviour presenter, BuildingId id) =>
            Visuals(presenter).Single(v => (BuildingId)v.GetType().GetField("Building").GetValue(v) == id);
        private static int ActiveEffects(MonoBehaviour presenter) =>
            Visuals(presenter).Count(v => v.GetType().GetField("UpgradeEffect").GetValue(v) != null);
    }
}
