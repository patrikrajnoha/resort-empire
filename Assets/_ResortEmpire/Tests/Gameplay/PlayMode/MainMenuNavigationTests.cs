using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Tests
{
    /// <summary>
    /// Loads the real Main Menu and Resort scenes against a temporary save folder and taps buttons through the
    /// scene's EventSystem raycast, so a covered or non-raycastable button fails the test like a real tap would.
    /// </summary>
    public sealed class MainMenuNavigationTests
    {
        // Known Linux-Editor-only error: the ocean video does not import there (the static fallback shows).
        private const string AllowedError = "Ocean background video could not be prepared or played";
        private const float LoadTimeout = 30f;
        private const string LocalTestRunFlag = "RESORT_EMPIRE_LOCAL_PLAYMODE_TESTS";

        private string root;
        private IDisposable saveScope;
        private FirebaseTrackingService tracking;
        private bool trackingWasEnabled;
        private readonly List<string> errors = new List<string>();
        private int gameplayLoads;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void KeepLocalNavigationTestsOffline()
        {
            if (Environment.GetEnvironmentVariable(LocalTestRunFlag) != "1") return;
            var service = UnityEngine.Object.FindAnyObjectByType<FirebaseInitializationService>();
            if (service != null) service.gameObject.SetActive(false);
        }

        [OneTimeSetUp]
        public void DisableCloudTracking()
        {
            tracking = UnityEngine.Object.FindAnyObjectByType<FirebaseTrackingService>();
            if (Environment.GetEnvironmentVariable(LocalTestRunFlag) == "1")
                Assert.That(tracking, Is.Null, "The Firebase service must be disabled before starting the local navigation tests.");
            trackingWasEnabled = tracking != null && tracking.enabled;
            if (trackingWasEnabled) tracking.enabled = false;
        }

        [OneTimeTearDown]
        public void RestoreCloudTracking()
        {
            if (trackingWasEnabled && tracking != null) tracking.enabled = true;
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "resort-menu-playmode-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            saveScope = ResortSaveLocation.Redirect(root);
            errors.Clear();
            gameplayLoads = 0;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += CollectErrors;
            SceneManager.sceneLoaded += CountGameplayLoads;
            yield return LoadMainMenu();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            // Leave gameplay before the save folder disappears, so nothing saves into a deleted folder.
            if (SceneManager.GetActiveScene().name != GameSessionNavigator.MainMenuScene)
                yield return LoadMainMenu();
            SceneManager.sceneLoaded -= CountGameplayLoads;
            Application.logMessageReceived -= CollectErrors;
            LogAssert.ignoreFailingMessages = false;
            saveScope.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Assert.That(errors, Is.Empty, "Unexpected errors were logged.");
        }

        [UnityTest]
        public IEnumerator CharacterMessagesPauseForMenuWindowsAndFitBesideMenuArtwork()
        {
            var menu = Menu();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, Economy(), out var error), Is.True, error);
            menu.Refresh();
            var card = menu.GetComponentInChildren<CharacterMessageNotification>();
            Assert.That(card, Is.Not.Null);
            var group = card.GetComponent<CanvasGroup>();
            Assert.That(group.alpha, Is.Zero);
            Assert.That(group.blocksRaycasts, Is.False);
            Assert.That(card.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
            Assert.That(card.GetComponentsInChildren<Selectable>(), Is.Empty);

            Tap(menu.SettingsButton);
            yield return new WaitForSecondsRealtime(2.2f);
            Assert.That(group.alpha, Is.Zero);
            Tap(menu.SaveFilesButton);
            yield return new WaitForSecondsRealtime(2.2f);
            Assert.That(group.alpha, Is.Zero);
            Tap(SceneComponent<Button>("CloseX"));
            yield return null;
            Assert.That(group.alpha, Is.Zero, "Menu windows should not consume the first message delay.");
            yield return WaitUntil(() => group.alpha >= .999f, "a character message", 6f);

            var canvas = menu.GetComponent<Canvas>();
            var canvasScaler = menu.GetComponent<CanvasScaler>();
            var boat = (RectTransform)menu.transform.Find("ResortArrival/BoatArtBounds");
            var camera = new GameObject("CharacterMessageLayoutCamera").AddComponent<Camera>();
            try
            {
                foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(2340, 1080), new Vector2Int(1440, 1080) })
                {
                    using (new SaveManagerViewport(canvas, canvasScaler, camera, size))
                    {
                        yield return null;
                        Canvas.ForceUpdateCanvases();
                        var bounds = ScreenRect((RectTransform)card.transform, camera);
                        var viewport = new Rect(0, 0, size.x, size.y);
                        Assert.That(viewport.Contains(bounds.min) && viewport.Contains(bounds.max), Is.True, size.ToString());
                        Assert.That(bounds.Overlaps(ScreenRect(boat, camera)), Is.False, "Message covers the boat at " + size);
                        foreach (var button in new[] { menu.ContinueButton, menu.NewGameButton, menu.SettingsButton })
                            Assert.That(bounds.Overlaps(ScreenRect((RectTransform)button.transform, camera)), Is.False, button.name);
                        foreach (var label in card.GetComponentsInChildren<TextMeshProUGUI>())
                        {
                            label.ForceMeshUpdate();
                            Assert.That(label.textInfo.characterCount, Is.GreaterThan(0), label.name);
                            Assert.That(label.isTextOverflowing, Is.False, label.name + " clips at " + size);
                        }
                    }
                }
            }
            finally { UnityEngine.Object.Destroy(camera.gameObject); }

            yield return null;
            Tap(menu.NewGameButton);
            Assert.That(menu.IsConfirmationOpen, Is.True);
            yield return null;
            Assert.That(group.alpha, Is.Zero);
            Tap(menu.CancelButton);
            yield return null;
            Assert.That(group.alpha, Is.GreaterThan(0f), "Closing the modal resumes the same message.");
            menu.enabled = false;
            Assert.That(group.alpha, Is.Zero);
            menu.enabled = true;
            yield return null;
            Assert.That(group.alpha, Is.Zero, "Re-enabling the menu restarts the delay.");
        }

        [UnityTest]
        public IEnumerator SaveManagerCardsAndConfirmationFitLandscapeViewports()
        {
            var menu = Menu();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, Economy(), out var error), Is.True, error);
            WriteGarbage(3);
            menu.Refresh();
            var canvas = menu.GetComponent<Canvas>();
            var scaler = canvas.GetComponent<CanvasScaler>();
            var camera = new GameObject("SaveManagerLayoutCamera").AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.11f, .55f, .62f);
            try
            {
                foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(1920, 1080),
                    new Vector2Int(2400, 1080), new Vector2Int(2048, 1536) })
                {
                    using (var viewport = new SaveManagerViewport(canvas, scaler, camera, size))
                    {
                        yield return null;
                        Canvas.ForceUpdateCanvases();
                        CaptureSaveManager(camera, size, "main-menu");
                        Tap(menu.SettingsButton);
                        yield return null;
                        Tap(menu.SaveFilesButton);
                        yield return null;
                        var panel = GameObject.Find("SaveSlotsPanel").transform;
                        Button Action(string name) => panel.Find(name).GetComponent<Button>();
                        VerifySaveManagerLayout(panel, camera, size, "Slot1", "Slot2", "Slot3", "Back", "Delete", "Load", "NewGame", "RestoreCloud", "CloseX");
                        Assert.That(Action("RestoreCloud").GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("RESTORE CLOUD"));
                        CaptureSaveManager(camera, size, "save-manager");
                        Tap(Action("NewGame"));
                        yield return null;
                        VerifySaveManagerLayout(panel, camera, size, "Confirm", "Cancel");
                        var warning = ScreenRect((RectTransform)panel.Find("ConfirmationCard/DialogMessage"), camera);
                        Assert.That(warning.yMin, Is.GreaterThan(ScreenRect((RectTransform)Action("Confirm").transform, camera).yMax));
                        Assert.That(warning.yMin, Is.GreaterThan(ScreenRect((RectTransform)Action("Cancel").transform, camera).yMax));
                        CaptureSaveManager(camera, size, "overwrite-confirmation");
                        Tap(Action("Cancel"));
                        Tap(Action("Back"));
                    }
                }
            }
            finally { UnityEngine.Object.Destroy(camera.gameObject); }
        }

        private static void VerifySaveManagerLayout(Transform panel, Camera camera, Vector2Int size, params string[] actions)
        {
            Canvas.ForceUpdateCanvases();
            var screen = new Rect(0, 0, size.x, size.y);
            var previous = new List<Rect>();
            foreach (var name in actions)
            {
                var button = panel.Find(name).GetComponent<Button>();
                var rect = ScreenRect((RectTransform)button.transform, camera);
                Assert.That(screen.Contains(rect.min) && screen.Contains(rect.max), Is.True, name + " is clipped at " + size);
                Assert.That(Mathf.Min(rect.width, rect.height), Is.GreaterThanOrEqualTo(44), name + " has a small touch target at " + size);
                Assert.That(previous.Any(item => item.Overlaps(rect)), Is.False, name + " overlaps another action at " + size);
                if (button.interactable)
                    Assert.That(TopHandler(rect.center), Is.EqualTo(button.gameObject), name + " cannot be tapped at " + size);
                previous.Add(rect);
            }
            foreach (var label in panel.GetComponentsInChildren<TextMeshProUGUI>())
            {
                if (string.IsNullOrEmpty(label.text)) continue;
                label.ForceMeshUpdate();
                Assert.That(label.isTextOverflowing, Is.False, label.name + " clips at " + size);
            }
        }

        private sealed class SaveManagerViewport : IDisposable
        {
            private readonly Canvas canvas;
            private readonly CanvasScaler scaler;
            private readonly Camera camera;
            private readonly RenderTexture texture;
            private readonly RenderMode renderMode;
            private readonly Camera originalCamera;
            private readonly RenderTexture originalTarget;
            private readonly float scale, planeDistance;
            private readonly bool scalerEnabled;

            public SaveManagerViewport(Canvas canvas, CanvasScaler scaler, Camera camera, Vector2Int size)
            {
                this.canvas = canvas;
                this.scaler = scaler;
                this.camera = camera;
                renderMode = canvas.renderMode;
                originalCamera = canvas.worldCamera;
                originalTarget = camera.targetTexture;
                planeDistance = canvas.planeDistance;
                scale = canvas.scaleFactor;
                scalerEnabled = scaler.enabled;
                texture = new RenderTexture(size.x, size.y, 24);
                camera.targetTexture = texture;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1;
                scaler.enabled = false;
                canvas.scaleFactor = Mathf.Pow(2, Mathf.Lerp(Mathf.Log(size.x / scaler.referenceResolution.x, 2),
                    Mathf.Log(size.y / scaler.referenceResolution.y, 2), scaler.matchWidthOrHeight));
            }

            public void Dispose()
            {
                canvas.worldCamera = originalCamera;
                canvas.renderMode = renderMode;
                canvas.planeDistance = planeDistance;
                canvas.scaleFactor = scale;
                scaler.enabled = scalerEnabled;
                camera.targetTexture = originalTarget;
                texture.Release();
                UnityEngine.Object.Destroy(texture);
            }
        }

        private static IEnumerator CapturePauseMenu(Camera camera, Canvas canvas, string view)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RESORT_SAVE_LAYOUT_SCREENSHOTS")) ||
                camera == null || canvas == null) yield break;

            var size = new Vector2Int(1920, 1080);
            using (new SaveManagerViewport(canvas, canvas.GetComponent<CanvasScaler>(), camera, size))
            {
                yield return null;
                Canvas.ForceUpdateCanvases();
                CaptureSaveManager(camera, size, view);
            }
            yield return null;
        }
        private static void CaptureSaveManager(Camera camera, Vector2Int size, string view)
        {
            var directory = Environment.GetEnvironmentVariable("RESORT_SAVE_LAYOUT_SCREENSHOTS");
            if (string.IsNullOrEmpty(directory)) return;
            Directory.CreateDirectory(directory);
            var previous = RenderTexture.active;
            var image = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
            try
            {
                camera.Render();
                RenderTexture.active = camera.targetTexture;
                image.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                File.WriteAllBytes(Path.Combine(directory, $"{view}-{size.x}x{size.y}.png"), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(image);
            }
        }

        [UnityTest]
        public IEnumerator SaveFilesManagesThreeSlotsAndOpensTheSelectedSessionOnce()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            WriteGarbage(2);
            Menu().Refresh();
            Tap(Menu().SettingsButton);
            yield return null;
            Tap(Menu().SaveFilesButton);
            yield return null;
            var panel = GameObject.Find("SaveSlotsPanel").transform;
            Button Action(string name) => panel.Find(name).GetComponent<Button>();
            string Label(int slot) => string.Join(" ", Action("Slot" + slot).GetComponentsInChildren<TextMeshProUGUI>()
                .Select(label => label.text));
            Assert.That(Label(1), Does.Contain("ACTIVE").And.Contain("Coins").And.Contain("Resort Value"));
            Assert.That(Label(2), Does.Contain("Corrupted Save"));
            Assert.That(Label(3), Does.Contain("Empty Slot"));
            Tap(Action("Back"));
            yield return null;
            Tap(Menu().SettingsButton);
            yield return null;
            Assert.That(Menu().SaveFilesButton.interactable, Is.True);
            Tap(Menu().SaveFilesButton);
            yield return null;
            Tap(Action("Slot2"));
            Assert.That(Action("Load").interactable, Is.False);
            Tap(Action("Delete"));
            yield return null;
            Tap(Action("Cancel"));
            Assert.That(File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 2)), Is.EqualTo("not json"));
            Tap(Action("Delete"));
            yield return null;
            Tap(Action("Confirm"));
            Assert.That(Label(2), Does.Contain("Empty Slot"));
            var oldProfile = Profile(1);
            Tap(Action("Slot1"));
            Tap(Action("NewGame"));
            yield return null;
            Tap(Action("Cancel"));
            Assert.That(Profile(1), Is.EqualTo(oldProfile));
            Tap(Action("Slot3"));
            var create = Action("NewGame");
            Tap(create);
            create.onClick.Invoke();
            yield return WaitForGameplay();
            Assert.That(gameplayLoads, Is.EqualTo(1));
            Assert.That(SaveSlotStorage.GetActiveSlot(root), Is.EqualTo(3));
            Assert.That(Gameplay().ProfileId, Is.EqualTo(Profile(3)).And.Not.EqualTo(oldProfile));
            Assert.That(Profile(1), Is.EqualTo(oldProfile));
        }

        [UnityTest]
        public IEnumerator DeveloperPauseSavesAndLoadsWithoutLosingCheckpointOrDuplicatingTheSession()
        {
            var config = Economy();
            config.InitialCoins = 2000;
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 2, config, out var error), Is.True, error);
            var secondSlot = SaveSlotStorage.CreatePersistence(root, 2);
            using (var seed = new ResortProgressionRuntime(config, secondSlot))
            {
                Assert.That(seed.TryUpgradeBuilding(BuildingId.Reception), Is.True);
                Assert.That(seed.TryReassignWorker(BuildingId.Restaurant, BuildingId.BeachBar), Is.True);
                Assert.That(seed.TryStartWave(), Is.True);
                seed.Waves.Advance(10000d);
                Assert.That(seed.TryClaimWaveReward(seed.CurrentWaveResult.RewardId), Is.True);
                Assert.That(seed.TryContinueAfterResults(), Is.True);
            }
            var saved = secondSlot.Load();
            SaveSlotStorage.SetActiveSlot(root, 1);
            Menu().Refresh();
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return null;
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Assert.That(GameObject.Find("SaveGameButton"), Is.Null);
            Assert.That(GameObject.Find("LoadGameButton"), Is.Null);
            yield return CapturePauseMenu(Camera.main, SceneComponent<Button>("ResumeButton").GetComponentInParent<Canvas>().rootCanvas, "pause-menu");
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            yield return CapturePauseMenu(Camera.main, SceneComponent<Button>("DeveloperModeButton").GetComponentInParent<Canvas>().rootCanvas, "settings");
            Tap(SceneComponent<Button>("DeveloperModeButton"));
            yield return null;
            Tap(UnityEngine.Object.FindAnyObjectByType<DebugModePanel>().closeButton);
            Tap(SceneComponent<Button>("BackButton"));
            yield return null;
            Tap(SceneComponent<Button>("SaveGameButton"));
            Assert.That(Gameplay().ProfileId, Is.EqualTo(Profile(1)));
            Tap(SceneComponent<Button>("LoadGameButton"));
            yield return null;
            var panel = GameObject.Find("SaveSlotsPanel").transform;
            yield return CapturePauseMenu(Camera.main, panel.GetComponentInParent<Canvas>().rootCanvas, "pause-save-manager");
            Tap(panel.Find("Back").GetComponent<Button>());
            Assert.That(SceneComponent<Button>("ResumeButton").gameObject.activeInHierarchy, Is.True);
            Assert.That(Time.timeScale, Is.Zero);
            Assert.That(SaveSlotStorage.GetActiveSlot(root), Is.EqualTo(1));
            Tap(SceneComponent<Button>("ResumeButton"));
            Assert.That(Gameplay().TryStartWave().Succeeded, Is.True);
            Gameplay().AdvanceSimulation(20d);
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("LoadGameButton"));
            yield return null;
            Tap(panel.Find("Slot2").GetComponent<Button>());
            var load = panel.Find("Load").GetComponent<Button>();
            Tap(load);
            yield return null;
            yield return CapturePauseMenu(Camera.main, panel.GetComponentInParent<Canvas>().rootCanvas, "load-confirmation");
            Tap(panel.Find("Cancel").GetComponent<Button>());
            Assert.That(SaveSlotStorage.GetActiveSlot(root), Is.EqualTo(1));
            Assert.That(Time.timeScale, Is.Zero);
            Tap(load);
            yield return null;
            Tap(panel.Find("Confirm").GetComponent<Button>());
            load.onClick.Invoke();
            yield return WaitUntil(() => gameplayLoads == 2 && !GameSessionNavigator.IsTransitioning, "the selected save to load once");
            var restored = Gameplay();
            Assert.That(restored.ProfileId, Is.EqualTo(saved.ProfileId));
            Assert.That(restored.Resources.Coins, Is.EqualTo(saved.Coins));
            Assert.That(restored.Resources.Energy, Is.EqualTo(saved.Energy));
            Assert.That(restored.Resources.ResortValue, Is.EqualTo(saved.ResortValue));
            Assert.That(restored.CompletedWaves, Is.EqualTo(saved.ClaimedWaves));
            Assert.That(restored.Buildings.Select(b => b.Level), Is.EqualTo(saved.Buildings.Select(b => b.Level)));
            Assert.That(restored.CurrentWorkerAssignments.Select(w => w.BuildingId), Is.EquivalentTo(saved.Workers.Select(w => w.BuildingId)));
            Assert.That(secondSlot.Load().ClaimedRewardIds, Is.EqualTo(saved.ClaimedRewardIds));
            Assert.That(SaveSlotStorage.CreatePersistence(root, 1).Load().ActiveWave, Is.Not.Null);
            Assert.That(SaveSlotStorage.GetActiveSlot(root), Is.EqualTo(2));
            Assert.That(UnityEngine.Object.FindObjectsByType<ResortGameplayBootstrap>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
            var restoredPause = SceneComponent<Button>("PauseButton");
            yield return WaitUntil(() => TopHandler(Centre(restoredPause)) == restoredPause.gameObject,
                "the restored scene's Pause button to receive taps");
            Tap(restoredPause);
            yield return null;
            Assert.That(GameObject.Find("SaveGameButton"), Is.Null);
            Assert.That(GameObject.Find("LoadGameButton"), Is.Null);
        }

        [UnityTest]
        public IEnumerator NewGameFromAFreshProfileStartsWaveOneAndMenuReturnsToTheMainMenu()
        {
            IgnoreKnownErrors();
            var menu = Menu();
            Assert.That(menu.ContinueButton.interactable, Is.False);
            Assert.That(menu.ContinueDetail, Is.EqualTo("No saved resort yet"));
            Assert.That(menu.Message, Is.Null);
            Assert.That(menu.NewGameButton.interactable, Is.True);
            Assert.That(menu.NewGameButton.transform.parent.name, Is.EqualTo("PrimaryAction"));
            Assert.That(menu.ContinueButton.transform.parent.name, Is.EqualTo("SecondaryAction"));

            Tap(menu.NewGameButton);
            Assert.That(menu.IsConfirmationOpen, Is.False, "Without a save there is nothing to confirm.");
            yield return WaitForGameplay();

            var game = Gameplay();
            Assert.That(game.IsConfigured, Is.True);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            Assert.That(game.CompletedWaves, Is.EqualTo(0));
            Assert.That(game.NextWaveForecast.WaveId, Is.EqualTo(1));
            Assert.That(game.Resources.Coins, Is.EqualTo(0));
            Assert.That(File.Exists(SaveSlotStorage.GetSlotPath(root, 1)), Is.True, "The new game is saved straight away.");

            yield return FinishSummerIntroduction();
            Tap(MenuButton());
            yield return WaitForMainMenu();

            menu = Menu();
            Assert.That(menu.ContinueButton.interactable, Is.True);
            Assert.That(menu.ContinueDetail, Does.StartWith("Wave 1"));
            Assert.That(menu.ContinueButton.transform.parent.name, Is.EqualTo("PrimaryAction"));
            Assert.That(menu.NewGameButton.transform.parent.name, Is.EqualTo("SecondaryAction"));
            Assert.That(gameplayLoads, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DeveloperFinishWaveButtonWaitsForResume()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            var commands = new DebugCommandManager(game);
            Assert.That(commands.ExecuteResult("set_wave 2").Succeeded, Is.True);
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(3d);
            yield return null;

            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            var overlay = SceneComponent<Image>("PauseOverlay");
            var hits = new List<RaycastResult>();
            foreach (var corner in new[]
            {
                new Vector2(1, 1), new Vector2(Screen.width - 1, 1),
                new Vector2(1, Screen.height - 1), new Vector2(Screen.width - 1, Screen.height - 1)
            })
            {
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = corner }, hits);
                Assert.That(hits, Is.Not.Empty);
                Assert.That(hits[0].gameObject, Is.SameAs(overlay.gameObject), $"Pause must block the island at {corner}.");
            }
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            Tap(SceneComponent<Button>("DeveloperModeButton"));
            yield return null;
            var panel = UnityEngine.Object.FindAnyObjectByType<DebugModePanel>();
            Tap(SceneComponent<Button>("FinishOnResume"));
            Assert.That(panel.output.text, Does.Contain("Wave finish queued"));
            var frozenTime = game.SimulationTime;
            yield return null;
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_PAUSED));
            Assert.That(game.SimulationTime, Is.EqualTo(frozenTime));
            Tap(panel.closeButton);
            Tap(SceneComponent<Button>("BackButton"));
            yield return null;
            Tap(SceneComponent<Button>("ResumeButton"));
            Assert.That(overlay.gameObject.activeInHierarchy, Is.False);
            yield return WaitUntil(() => game.CurrentPhase == GamePhase.WAVE_COMPLETE, "the wave result after Resume");
            Assert.That(game.CurrentWaveResult.Claimed, Is.False);
            panel.ShowWaveReport();
            Assert.That(panel.output.text, Does.Contain("Wave 2"));

            var previousClipboard = GUIUtility.systemCopyBuffer;
            try
            {
                panel.OpenFromSettings();
                yield return null;
                Tap(SceneComponent<Button>("TabResults"));
                yield return null;
                Tap(SceneComponent<Button>("CopyJson"));
                var json = JsonUtility.FromJson<ClipboardWaveReport>(GUIUtility.systemCopyBuffer);
                Assert.That(json.waveId, Is.EqualTo(game.CurrentWaveResult.WaveId));
                Assert.That(json.outcome.servedNeeds, Is.EqualTo(game.CurrentWaveResult.ServedUnits));
                Assert.That(panel.output.text, Is.EqualTo("Wave 2 JSON copied."));
            }
            finally { GUIUtility.systemCopyBuffer = previousClipboard; }
        }

        [Serializable]
        private sealed class ClipboardWaveReport
        {
            public int waveId;
            public ClipboardWaveOutcome outcome;
        }

        [Serializable]
        private sealed class ClipboardWaveOutcome
        {
            public int servedNeeds;
        }

        [UnityTest]
        public IEnumerator DeveloperConsoleShowsOfflineCloudDiagnosticResultsWithoutTouchingTheSave()
        {
            if (Environment.GetEnvironmentVariable(LocalTestRunFlag) != "1")
                Assert.Ignore("This check uses the isolated offline Play Mode run.");

            Assert.That(UnityEngine.Object.FindAnyObjectByType<FirebaseInitializationService>(), Is.Null);
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return null;
            var slot = SaveSlotStorage.GetSlotPath(root, 1);
            var original = File.ReadAllText(slot);
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            Tap(SceneComponent<Button>("DeveloperModeButton"));
            yield return null;
            Tap(SceneComponent<Button>("TabDiagnostics"));
            yield return null;
            Tap(SceneComponent<Button>("ConsoleToggle"));
            yield return null;

            var panel = UnityEngine.Object.FindAnyObjectByType<DebugModePanel>();
            var capture = Environment.GetEnvironmentVariable("RESORT_CLOUD_CONSOLE_CAPTURE");
            var expected = new (string Input, string State)[]
            {
                ("cloud_recovery_status", "ready"),
                ("cloud_conflict identical", "Identical"),
                ("cloud_conflict local_ahead", "Local ahead"),
                ("cloud_conflict cloud_ahead", "Cloud ahead"),
                ("cloud_conflict divergent", "Divergent"),
                ("cloud_conflict invalid", "Invalid checkpoint"),
                ("cloud_conflict interrupted", "Interrupted acknowledgement"),
                ("cloud_conflict unauthorized", "Unauthorized owner"),
                ("cloud_conflict missing", "Known cloud checkpoint missing"),
                ("cloud_conflict deleted", "Deleted cloud checkpoint"),
                ("cloud_conflict stale", "Stale recovery"),
            };

            foreach (var (command, state) in expected)
            {
                panel.input.text = command;
                if (command.EndsWith("identical", StringComparison.Ordinal))
                    panel.input.onSubmit.Invoke(panel.input.text);
                else
                    Tap(panel.executeButton);
                yield return null;

                Assert.That(panel.output.isActiveAndEnabled, Is.True, command);
                var output = panel.output.text;
                Assert.That(output, Does.StartWith("SIMULATED ").And.Contain(" - PASS").And.Contain("State: " + state), command);
                Assert.That(output, Does.Contain("Revisions: local ").And.Contain(" | cloud "), command);
                Assert.That(output, Does.Contain("Decision: ").And.Contain("Local preserved: yes").And.Contain("Sync/recovery blocked: "), command);
                Assert.That(File.ReadAllText(slot), Is.EqualTo(original), command);

                if (capture != null)
                {
                    var name = command.Replace("cloud_conflict ", "").Replace("cloud_recovery_status", "status");
                    File.WriteAllText(Path.Combine(capture, name + ".txt"), output);
                    if (name == "divergent")
                    {
                        var ready = Path.Combine(capture, "mcp-ready");
                        File.WriteAllText(ready, output);
                        var deadline = Time.realtimeSinceStartup + 50f;
                        while (!File.Exists(ready + ".done") && Time.realtimeSinceStartup < deadline) yield return null;
                    }
                    ScreenCapture.CaptureScreenshot(Path.Combine(capture, name + ".png"));
                    for (var i = 0; i < 4; i++) yield return null;
                }
            }

            panel.input.text = "cloud_conflict";
            Tap(panel.executeButton);
            Assert.That(panel.output.text, Does.Contain("FAIL").And.Contain("Usage: cloud_conflict <scenario>"));
            panel.input.text = "cloud_conflict unknown";
            Tap(panel.executeButton);
            Assert.That(panel.output.text, Does.Contain("FAIL").And.Contain("Unknown scenario"));
            panel.input.text = "cloud_recovery_status";
            Tap(panel.executeButton);
            Assert.That(panel.output.text, Does.Contain("SIMULATED unknown - FAIL").And.Contain("Offline, in-memory only"));
            Assert.That(File.ReadAllText(slot), Is.EqualTo(original));
        }

        [UnityTest]
        public IEnumerator DeveloperPerformanceReadoutCanBeToggledAndStaysVisibleAfterClosing()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return null;
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            Tap(SceneComponent<Button>("DeveloperModeButton"));
            yield return null;

            var panel = UnityEngine.Object.FindAnyObjectByType<DebugModePanel>();
            Assert.That(panel.transform.Find("PerformanceReadout"), Is.Null);
            Tap(SceneComponent<Button>("TabDiagnostics"));
            yield return null;
            Tap(SceneComponent<Button>("FpsRam"));
            var readout = panel.transform.Find("PerformanceReadout").GetComponent<TextMeshProUGUI>();
            Assert.That(readout.gameObject.activeInHierarchy, Is.True);
            Assert.That(readout.raycastTarget, Is.False);
            Assert.That(Time.timeScale, Is.Zero);
            yield return WaitUntil(() => int.TryParse(readout.text.Substring("FPS: ".Length), out var fps) && fps > 0,
                "an FPS sample while gameplay is paused");
            Tap(panel.closeButton);
            Assert.That(readout.gameObject.activeInHierarchy, Is.True);
            panel.TogglePerformanceMetrics();
            Assert.That(readout.gameObject.activeInHierarchy, Is.False);
            Assert.That(panel.IsQaSession, Is.False);
        }

        [UnityTest]
        public IEnumerator DeveloperPanelReopensByTouchAndQaExitPreservesTheSave()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            var slot = SaveSlotStorage.GetSlotPath(root, 1);
            var original = File.ReadAllBytes(slot);
            var profile = game.ProfileId;
            yield return null;

            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            var entry = SceneComponent<Button>("DeveloperModeButton");
            Tap(entry);
            yield return null;
            var panel = UnityEngine.Object.FindAnyObjectByType<DebugModePanel>();
            Assert.That(panel.panel.activeInHierarchy, Is.True);
            Tap(panel.closeButton);
            yield return null;
            Tap(entry);
            Assert.That(panel.panel.activeInHierarchy, Is.True, "One tap reopens the panel before a preset is selected.");
            yield return null;
            Assert.That(panel.IsQaSession, Is.False);
            Assert.That(game.ProfileId, Is.EqualTo(profile));
            Assert.That(File.ReadAllBytes(slot), Is.EqualTo(original));
            Tap(SceneComponent<Button>("Speed2"));
            Assert.That(game.DebugSimulationSpeed, Is.EqualTo(2));
            Assert.That(Time.timeScale, Is.Zero);

            Tap(SceneComponent<Button>("TabResort"));
            yield return null;
            var coinsBefore = game.Resources.Coins;
            ScrollDeveloperControl("QuickCoins");
            Tap(SceneComponent<Button>("QuickCoins"));
            Assert.That(game.Resources.Coins, Is.EqualTo(coinsBefore + 100));
            original = File.ReadAllBytes(slot);
            Tap(SceneComponent<Button>("TabWave"));
            yield return null;

            Tap(SceneComponent<Button>("Wave7"));
            Assert.That(panel.IsQaSession, Is.False, "Selecting a tile does not load it.");
            Tap(SceneComponent<Button>("LoadPreset"));
            Assert.That(panel.IsQaSession, Is.True);
            Assert.That(game.DebugSimulationSpeed, Is.EqualTo(1));
            Assert.That(panel.output.text, Does.Contain("QA Wave 7"));
            Tap(panel.closeButton);
            yield return null;
            Tap(entry);
            Assert.That(panel.panel.activeInHierarchy, Is.True);
            yield return null;

            Tap(SceneComponent<Button>("TabResort"));
            yield return null;
            ScrollDeveloperControl("Level3");
            Tap(SceneComponent<Button>("Level3"));
            SceneComponent<TMPro.TMP_InputField>("ResourceAmount").text = "25";
            ScrollDeveloperControl("CustomCoins");
            Tap(SceneComponent<Button>("CustomCoins"));
            Assert.That(panel.output.text, Does.Contain("25 Coins"));
            Tap(SceneComponent<Button>("TabWave"));
            yield return null;
            Tap(SceneComponent<Button>("Speed3"));
            Assert.That(panel.Coins, Is.EqualTo(25));
            Assert.That(game.Buildings[0].Level, Is.EqualTo(3));
            Assert.That(game.DebugSimulationSpeed, Is.EqualTo(3));
            Assert.That(Time.timeScale, Is.Zero);

            Tap(panel.closeButton);
            Tap(SceneComponent<Button>("BackButton"));
            yield return null;
            Tap(SceneComponent<Button>("ResumeButton"));
            yield return null;
            Tap(SceneComponent<Button>("StartWaveButton"));
            yield return null;
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            Tap(entry);
            yield return null;
            Tap(SceneComponent<Button>("FinishOnResume"));
            var frozenTime = game.SimulationTime;
            Tap(panel.closeButton);
            Tap(entry);
            yield return null;
            Assert.That(SceneComponent<TMPro.TMP_Text>("FinishState").text, Is.EqualTo("Wave finish queued"));
            Assert.That(game.SimulationTime, Is.EqualTo(frozenTime));
            Tap(panel.closeButton);
            Tap(SceneComponent<Button>("BackButton"));
            yield return null;
            Tap(SceneComponent<Button>("ResumeButton"));
            yield return WaitUntil(() => game.CurrentPhase == GamePhase.WAVE_COMPLETE, "the Wave 7 result");
            yield return WaitUntil(() => CanTapNamed("ClaimRewardsButton"), "the Claim button to finish opening");
            Tap(SceneComponent<Button>("ClaimRewardsButton"));
            yield return WaitUntil(() => game.CurrentPhase == GamePhase.AWAITING_WAVE || CanTapNamed("LaterButton"),
                "Continue or the automatic return to the island");
            if (game.CurrentPhase == GamePhase.UPGRADE && CanTapNamed("LaterButton"))
            {
                Tap(SceneComponent<Button>("LaterButton"));
                yield return WaitUntil(() => game.CurrentPhase == GamePhase.AWAITING_WAVE, "the island after Continue");
            }
            yield return WaitUntil(() => CanTapNamed("PauseButton") || CanTapNamed("LaterButton"),
                "the island or the area unlock prompt");
            if (!CanTapNamed("PauseButton"))
                Tap(SceneComponent<Button>("LaterButton"));
            yield return WaitUntil(() => CanTapNamed("PauseButton"), "the Pause button");
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            Tap(entry);
            yield return null;
            Tap(SceneComponent<Button>("TabResults"));
            Assert.That(SceneComponent<TMPro.TMP_Text>("ReportSummary").text, Does.StartWith("Wave 7"));
            Tap(panel.closeButton);
            Tap(SceneComponent<Button>("BackButton"));
            yield return null;
            Assert.That(GameObject.Find("SaveGameButton"), Is.Null);
            Assert.That(GameObject.Find("LoadGameButton"), Is.Null);
            var pausePanel = GameObject.Find("PausePanel");
            Tap(pausePanel.GetComponentsInChildren<Button>().Single(button => button.name == "MainMenuButton"));
            yield return WaitForMainMenu();
            Assert.That(File.ReadAllBytes(slot), Is.EqualTo(original));
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().ProfileId, Is.EqualTo(profile));
            Assert.That(Gameplay().IsDebugSession, Is.False);
            Assert.That(Gameplay().DebugSimulationSpeed, Is.EqualTo(1));
        }

        private static void ScrollDeveloperControl(string name)
        {
            var scroll = SceneComponent<ScrollRect>("Pages");
            var target = SceneComponent<RectTransform>(name);
            Canvas.ForceUpdateCanvases();
            var range = scroll.content.rect.height - scroll.viewport.rect.height;
            if (range <= 0f) return;
            var center = scroll.content.InverseTransformPoint(target.TransformPoint(target.rect.center));
            scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((-center.y - scroll.viewport.rect.height / 2f) / range);
            Canvas.ForceUpdateCanvases();
        }

        private static bool CanTapNamed(string name)
        {
            var target = GameObject.Find(name);
            var button = target != null ? target.GetComponent<Button>() : null;
            return button != null && button.IsInteractable() && TopHandler(Centre(button)) == target;
        }

        [UnityTest]
        public IEnumerator ReplayingTheSameQaWaveResetsTabletProgressAndWarnings()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            var commands = new DebugCommandManager(game);
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            Assert.That(commands.ExecuteResult("set_wave 2").Succeeded, Is.True);
            Assert.That(commands.ExecuteResult("next_wave").Succeeded, Is.True);
            game.AdvanceSimulation(2d);
            yield return null;
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Tap(TabletButton());
            yield return WaitUntil(() => tablet.IsFullyOpen, "the first QA wave tablet");
            StopAutomaticWaveAdvance(game);
            for (var step = 0; step < 220 && !TabletShows(tablet, "COMPLETE")
                && (game.CurrentPhase == GamePhase.WAVE_INCOMING || game.CurrentPhase == GamePhase.WAVE_ACTIVE); step++)
            {
                game.AdvanceSimulation(game.CurrentWaveSnapshot.ArrivalsClosed ? 4d : 1d);
                yield return new WaitForSecondsRealtime(0.11f);
            }
            var firstAttempt = game.CurrentWaveSnapshot;
            Assert.That(TabletShows(tablet, "COMPLETE"), Is.True,
                $"A service finishes while the wave drains. Phase {game.CurrentPhase}, " +
                $"served {firstAttempt.CompletedUnits}/{firstAttempt.DemandTotal}, elapsed {firstAttempt.ArrivalElapsed:0.0}s. " +
                string.Join(", ", firstAttempt.Needs.Select(n =>
                    $"{n.BuildingId} served {n.CompletedUnits}/{n.DemandTotal}, queued {n.WaitingQueueLength}, in service {n.ActiveServiceCount}")));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

            Assert.That(commands.ExecuteResult("complete_wave").Succeeded, Is.True);
            Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId).Succeeded, Is.True);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            Assert.That(commands.ExecuteResult("set_wave 2").Succeeded, Is.True);
            Assert.That(commands.ExecuteResult("next_wave").Succeeded, Is.True);
            game.AdvanceSimulation(2d);
            yield return null;
            if (!tablet.IsOpen) Tap(TabletButton());
            yield return WaitUntil(() => tablet.IsFullyOpen, "the replayed QA wave tablet");
            Assert.That(TabletShows(tablet, "SERVED 0/38"), Is.True);
            Assert.That(TabletShows(tablet, "COMPLETE"), Is.False);

            for (var step = 0; step < 43 && !TabletShows(tablet, "BOTTLENECK"); step++)
            {
                game.AdvanceSimulation(2d);
                yield return new WaitForSecondsRealtime(0.11f);
            }
            Assert.That(TabletShows(tablet, "BOTTLENECK"), Is.True, "The replay must show fresh queue warnings.");
        }

        [UnityTest]
        public IEnumerator ContinueReopensTheMostRecentSavedResort()
        {
            IgnoreKnownErrors();
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            var profile = Profile(1);
            var persistence = SaveSlotStorage.CreatePersistence(root, 1);
            var checkpoint = persistence.Load();
            checkpoint.Coins = 300;
            persistence.Save(checkpoint);
            Assert.That(game.TryReloadProgression(persistence), Is.True);
            Assert.That(game.TryUpgradeBuilding(BuildingId.Reception).Succeeded, Is.True, "Upgrades save their checkpoint.");

            yield return FinishSummerIntroduction();
            Tap(MenuButton());
            yield return WaitForMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();

            game = Gameplay();
            Assert.That(game.IsConfigured, Is.True);
            Assert.That(Profile(1), Is.EqualTo(profile));
            Assert.That(game.Resources.Coins, Is.EqualTo(100));
            Assert.That(game.Buildings[(int)BuildingId.Reception].Level, Is.EqualTo(2));
            Assert.That(GameObject.Find("Summer Worker Advice"), Is.Null);
            yield return WaitUntil(() => GameObject.Find("Tutorial Forecast Hand") != null, "the resumed Forecast lesson");
            Assert.That(GameObject.Find("StartWaveButton"), Is.Null);
            Assert.That(UnityEngine.Object.FindObjectsByType<ResortGameplayBootstrap>(FindObjectsInactive.Include).Length, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator RepeatedTapsStartOnlyOneGameplaySession()
        {
            IgnoreKnownErrors();
            var menu = Menu();
            Tap(menu.NewGameButton);
            Assert.That(menu.IsBusy, Is.True);
            Assert.That(menu.NewGameButton.interactable, Is.False);
            Assert.That(menu.ContinueButton.interactable, Is.False);
            TapIgnoringResult(menu.NewGameButton);
            TapIgnoringResult(menu.ContinueButton);
            Assert.That(GameSessionNavigator.TryEnterGameplay(), Is.False);

            yield return WaitForGameplay();
            for (var frame = 0; frame < 10; frame++) yield return null;

            Assert.That(gameplayLoads, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<ResortGameplayBootstrap>(FindObjectsInactive.Include).Length, Is.EqualTo(1));
            Assert.That(Gameplay().IsConfigured, Is.True);

            yield return FinishSummerIntroduction();
            var menuButton = MenuButton();
            Tap(menuButton);
            TapIgnoringResult(menuButton);
            yield return WaitForMainMenu();
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator NewGameOverAnExistingResortAsksFirstAndCancelKeepsIt()
        {
            IgnoreKnownErrors();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, Economy(), out var error), Is.True, error);
            var original = File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 1));
            yield return LoadMainMenu();
            var menu = Menu();

            Tap(menu.NewGameButton);
            Assert.That(menu.IsConfirmationOpen, Is.True);
            Assert.That(menu.ContinueButton.interactable, Is.False, "The menu behind the dialog is locked.");
            Assert.That(menu.NewGameButton.interactable, Is.False);
            yield return null;
            Assert.That(TopHandler(Centre(menu.ContinueButton)), Is.Not.EqualTo(menu.ContinueButton.gameObject), "The dialog covers the menu.");
            Tap(menu.CancelButton);
            Assert.That(menu.IsConfirmationOpen, Is.False);
            Assert.That(File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 1)), Is.EqualTo(original));
            Assert.That(menu.ContinueButton.interactable, Is.True);

            Tap(menu.NewGameButton);
            yield return null;
            Tap(menu.ConfirmButton);
            yield return WaitForGameplay();

            Assert.That(Gameplay().IsConfigured, Is.True);
            Assert.That(Profile(1), Is.Not.EqualTo(ProfileOf(original)), "Confirming replaces the resort with a new one.");
        }

        [UnityTest]
        public IEnumerator AnUnreadableSaveDisablesContinueAndNewGameReplacesItAfterConfirmation()
        {
            IgnoreKnownErrors();
            WriteGarbage(1);
            yield return LoadMainMenu();
            var menu = Menu();

            Assert.That(menu.ContinueButton.interactable, Is.False);
            Assert.That(menu.Message, Is.EqualTo(MainMenuSaves.UnreadableNotice));
            Assert.That(menu.NewGameButton.interactable, Is.True);

            Tap(menu.NewGameButton);
            Assert.That(menu.IsConfirmationOpen, Is.True);
            yield return null;
            Tap(menu.ConfirmButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().IsConfigured, Is.True);
        }

        [UnityTest]
        public IEnumerator ASaveThatCannotBeLoadedReturnsToAUsableMainMenu()
        {
            IgnoreKnownErrors();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, Economy(), out var error), Is.True, error);
            yield return LoadMainMenu();
            var menu = Menu();
            Assert.That(menu.ContinueButton.interactable, Is.True);

            // The file breaks after the menu checked it, e.g. a failed write by another process.
            WriteGarbage(1);
            Tap(menu.ContinueButton);
            yield return WaitUntil(() => gameplayLoads == 1, "the gameplay scene to load");
            yield return WaitForMainMenu();

            menu = Menu();
            Assert.That(menu.Message, Is.EqualTo(GameSessionNavigator.LoadFailedMessage));
            Assert.That(menu.ContinueButton.interactable, Is.False);
            Assert.That(menu.NewGameButton.interactable, Is.True);
            Assert.That(File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 1)), Is.EqualTo("not json"), "The broken save is kept.");

            Tap(menu.NewGameButton);
            yield return null;
            Tap(menu.ConfirmButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().IsConfigured, Is.True);
        }

        [UnityTest]
        public IEnumerator TheMenuButtonIsOnlyOfferedBetweenWaves()
        {
            IgnoreKnownErrors();
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var button = MenuButton();
            Assert.That(button.GetComponent<ReturnToMainMenuButton>().IsAvailable, Is.True);

            Assert.That(Gameplay().TryStartWave().Succeeded, Is.True);
            yield return null;

            var group = button.GetComponent<CanvasGroup>();
            Assert.That(button.GetComponent<ReturnToMainMenuButton>().IsAvailable, Is.False);
            Assert.That(group.alpha, Is.EqualTo(0f));
            Assert.That(group.blocksRaycasts, Is.False);
            Assert.That(group.interactable, Is.False);
        }

        [UnityTest]
        public IEnumerator ResortWaveOneShowsServiceNeedsAndClaimsRewardsOnceThroughTheUi()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(game.IsConfigured, Is.True);
            var initialResources = game.Resources;

            yield return TapStartWave();
            game.AdvanceSimulation(2d);
            yield return null;

            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            var needs = SceneComponent<RectTransform>("WaveNeedsPanel");
            Assert.That(needs.gameObject.activeInHierarchy, Is.True);
            var tablet = needs.GetComponent<ResortEmpire.UI.ResponsiveEdgePanel>();
            Tap(TabletButton());
            yield return WaitUntil(() => tablet.IsFullyOpen, "the LIVE indicator to open the tablet");
            Assert.That(needs.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text),
                Does.Contain("SERVED 0/22"));
            var rooms = needs.GetComponentsInChildren<Button>().Single(button => button.name == "RoomsCard");
            Assert.That(rooms.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text),
                Does.Contain("0/8"));

            // Run the same scene simulation to completion without a real-time wait for service.
            game.AdvanceSimulation(10000d);
            yield return null;
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            Assert.That(needs.gameObject.activeInHierarchy, Is.False);
            var result = game.CurrentWaveResult;
            Assert.That(result, Is.Not.Null);
            Assert.That(result.WaveId, Is.EqualTo(1));
            Assert.That(result.ServedUnits, Is.EqualTo(22));
            Assert.That(result.Claimed, Is.False);
            Assert.That(game.Resources, Is.EqualTo(initialResources));
            var results = SceneComponent<RectTransform>("WaveComplete");
            var claim = results.GetComponentsInChildren<Button>().Single(button => button.name == "ClaimRewardsButton");
            Assert.That(results.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text),
                Does.Contain("22/22"));
            var claimPosition = Centre(claim);
            Assert.That(results.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text),
                Does.Contain("Needs served"));
            var walletUpdates = new List<ResourceSnapshot>();
            game.ResourcesChanged += walletUpdates.Add;

            Tap(claim);
            Click(claimPosition);
            yield return null;

            yield return WaitUntil(() => game.CurrentPhase == GamePhase.AWAITING_WAVE,
                "the island to return after an unstaffed queue");
            Assert.That(GameObject.Find("UpgradeSuggestionPanel"), Is.Null);
            Assert.That(claim.gameObject.activeInHierarchy, Is.False);
            Assert.That(game.CompletedWaves, Is.EqualTo(1));
            var expected = new ResourceSnapshot(initialResources.Coins + result.Rewards.Coins,
                initialResources.Energy + result.Rewards.Energy, initialResources.ResortValue + result.Rewards.ResortValue);
            Assert.That(walletUpdates, Is.EqualTo(new[] { expected }));
            Assert.That(game.Resources, Is.EqualTo(expected));
            Assert.That(SceneComponent<TextMeshProUGUI>("CoinsText").text, Is.EqualTo(expected.Coins.ToString()));
            Assert.That(SceneComponent<TextMeshProUGUI>("EnergyText").text, Is.EqualTo(expected.Energy.ToString()));
            Assert.That(SceneComponent<TextMeshProUGUI>("ResortValueText").text,
                Does.StartWith("Resort Value: " + expected.ResortValue + "\n").And.Contain("Reputation: " + expected.Reputation));
            var save = SaveSlotStorage.CreateActivePersistence(root).Load();
            Assert.That(save.ClaimedRewardIds, Is.EqualTo(new[] { result.RewardId }));
            Assert.That(new ResourceSnapshot(save.Coins, save.Energy, save.ResortValue), Is.EqualTo(expected));
        }

        [UnityTest]
        public IEnumerator SummerIntroducesTheIslandAndPointsToTheRealStartWaveButton()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var tutorial = Gameplay().GetComponents<MonoBehaviour>()
                .Single(component => component.GetType().Name == "TutorialController");
            var home = tutorial.GetType().GetField("home", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            tutorial.enabled = false;
            home.SetValue(tutorial, null);
            tutorial.enabled = true;
            yield return null;
            Assert.That(home.GetValue(tutorial), Is.Not.Null, "Play Mode can bind the island HUD when the scene reference is missing.");

            var card = SceneComponent<RectTransform>("Captain Summer Introduction");
            var text = card.Find("Rio Instruction").GetComponent<TextMeshProUGUI>();
            var portrait = card.Find("Summer").GetComponent<Image>();
            var opacity = card.GetComponent<CanvasGroup>();
            var welcomeY = card.anchoredPosition.y;
            Assert.That(opacity.alpha, Is.LessThan(1f));
            var arrowNames = new[] { "Summer Arrow Reception", "Summer Arrow Restaurant", "Summer Arrow BeachBar" };
            Assert.That(arrowNames.All(name => GameObject.Find(name) == null), Is.True);
            var hud = SceneComponent<RectTransform>("HomeIslandView").GetComponent<CanvasGroup>();
            var resourcesBar = hud.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "ResourcesBar");
            Assert.That(hud.alpha, Is.Zero);
            Assert.That(resourcesBar.gameObject.activeSelf, Is.False);
            Assert.That(hud.blocksRaycasts, Is.False);
            Assert.That(GameObject.Find("Summer Island Dim"), Is.Not.Null);
            var first = portrait.sprite;
            Assert.That(first, Is.Not.Null);
            Assert.That(text.text, Does.Contain("I'm Summer, your ship captain."));
            Assert.That(GameObject.Find("StartWaveButton"), Is.Null);
            text.ForceMeshUpdate();
            Assert.That(text.isTextOverflowing, Is.False);
            var camera = Camera.main;
            var overviewPosition = camera.transform.position;
            var overviewZoom = camera.orthographicSize;

            yield return WaitUntil(() => opacity.alpha == 1f && card.anchoredPosition.y > welcomeY + 40f,
                "Summer's welcome card to rise from the bottom and fade in");
            yield return TapSummerNext();
            Assert.That(text.text, Does.Contain("resort empire"));
            Assert.That(SceneComponent<Button>("Summer Next Button").IsInteractable(), Is.False);
            var second = portrait.sprite;
            Assert.That(second, Is.Not.Null.And.Not.SameAs(first));
            Assert.That(hud.alpha, Is.Zero);
            Assert.That(GameObject.Find("StartWaveButton"), Is.Null);
            text.ForceMeshUpdate();
            Assert.That(text.isTextOverflowing, Is.False);
            var sprites = new HashSet<Sprite>();
            foreach (var arrowName in arrowNames)
            {
                yield return WaitUntil(() => GameObject.Find(arrowName) != null, arrowName, timeout: 4f);
                var arrow = SceneComponent<Image>(arrowName);
                Assert.That(arrow.sprite, Is.Not.Null);
                Assert.That(arrow.raycastTarget, Is.False);
                Assert.That(sprites.Add(arrow.sprite), Is.True);
                Assert.That(arrowNames.Count(name => GameObject.Find(name) != null), Is.EqualTo(1));
                yield return WaitUntil(() => camera.orthographicSize < overviewZoom * .88f,
                    "the camera to zoom towards the buildings", timeout: 2f);
            }
            yield return WaitUntil(() => SceneComponent<Button>("Summer Next Button").IsInteractable(),
                "the camera tour to finish", timeout: 4f);
            Assert.That(Vector3.Distance(camera.transform.position, overviewPosition), Is.LessThan(.04f));
            Assert.That(camera.orthographicSize, Is.EqualTo(overviewZoom).Within(.02f));

            yield return TapSummerNext();
            Assert.That(text.text, Is.EqualTo("This tablet helps you prepare for upcoming waves and manage your resort."));
            Assert.That(arrowNames.All(name => GameObject.Find(name) == null), Is.True);
            Assert.That(portrait.sprite, Is.Not.Null.And.Not.SameAs(second).And.Not.SameAs(first));
            Assert.That(hud.alpha, Is.EqualTo(1f));
            Assert.That(hud.blocksRaycasts, Is.True);
            Assert.That(GameObject.Find("StartWaveButton"), Is.Null);
            var forecastHand = SceneComponent<Image>("Tutorial Forecast Hand");
            Assert.That(GameObject.Find("Summer Next Button"), Is.Null);
            Assert.That(forecastHand.raycastTarget, Is.False);
            Assert.That(ScreenRect(forecastHand.rectTransform, null).center.y,
                Is.LessThan(ScreenRect(SceneComponent<RectTransform>("ReadyForGuestsButton"), null).center.y));
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            yield return TapSummerNext();
            yield return WaitUntil(() => GameObject.Find("Summer Worker Advice") != null, "Summer's practice prompt");
            Assert.That(text.text, Does.Contain("its Worker to Beach Bar"));
            yield return WaitUntil(() => !resourcesBar.gameObject.activeSelf,
                "the resources bar to hide behind Summer's Worker prompt");
            Assert.That(TabletButton().gameObject.activeInHierarchy, Is.True);
            Assert.That(GameObject.Find("StartWaveButton"), Is.Null);
            Assert.That(SceneComponent<Button>("Summer Next Button").GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("Skip"));
            yield return TapSummerNext();
            yield return WaitUntil(() => text.text.Contains("Tap Start Wave"), "the start-wave prompt after skipping practice");
            yield return WaitUntil(() => GameObject.Find("StartWaveButton") != null, "Start Wave to appear after Summer's prompt");
            yield return WaitUntil(() => resourcesBar.gameObject.activeSelf, "the resources bar to return after worker practice");
            var start = SceneComponent<Button>("StartWaveButton");
            Assert.That(start.GetComponent<CanvasGroup>().alpha, Is.LessThan(1f));
            Assert.That(Gameplay().TutorialWorkerPracticed, Is.False);
            Assert.That(GameObject.Find("Summer Next Button"), Is.Null);
            yield return WaitUntil(() => GameObject.Find("Start Wave Hand") != null, "the hand pointing to Start Wave");
            var hand = SceneComponent<Image>("Start Wave Hand");
            Assert.That(GameObject.Find("Summer Island Dim"), Is.Null);
            Assert.That(hand.sprite.name, Is.EqualTo("SwipeHand"));
            Assert.That(hand.raycastTarget, Is.False);
            Assert.That(hand.rectTransform.rect.height, Is.GreaterThanOrEqualTo(110f));
            var startRect = (RectTransform)start.transform;
            Assert.That(ScreenRect(hand.rectTransform, null).center.y, Is.LessThan(ScreenRect(startRect, null).yMin));
            Assert.That(ScreenRect(hand.rectTransform, null).Overlaps(ScreenRect(card, null)), Is.False);
            Assert.That(TopHandler(Centre(start)), Is.EqualTo(start.gameObject));
            Assert.That(card.gameObject.activeInHierarchy, Is.True);
            Assert.That(card.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
            Assert.That(Gameplay().Tutorial, Is.EqualTo(TutorialMilestone.Forecast));
            var startScale = startRect.localScale.x;
            var captionCentre = ScreenRect(card, null).center;
            var buttonRect = ScreenRect(startRect, null);
            var fingertipAtRest = RectTransformUtility.WorldToScreenPoint(null, hand.rectTransform.position);
            yield return WaitUntil(() => RectTransformUtility.WorldToScreenPoint(null, hand.rectTransform.position).y
                    >= buttonRect.yMin + buttonRect.height * .20f && startRect.localScale.x < startScale * .985f,
                "the swipe hand to press and depress the button", timeout: 2f);
            Assert.That(RectTransformUtility.WorldToScreenPoint(null, hand.rectTransform.position).y,
                Is.GreaterThan(fingertipAtRest.y + 5f));
            Assert.That(Gameplay().CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            yield return WaitUntil(() => startRect.localScale.x > startScale * 1.02f,
                "Start Wave to release and pulse", timeout: 2f);
            Assert.That(Vector2.Distance(ScreenRect(card, null).center, captionCentre), Is.LessThan(.25f));

            Tap(start);
            Assert.That(Gameplay().CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
            Assert.That(hand.gameObject.activeInHierarchy, Is.False);
        }

        [UnityTest]
        public IEnumerator IslandHudExplainsResourcesAndOpensTheLiveTabletFromTheIndicator()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            yield return FinishSummerIntroduction();
            yield return TapSummerNext();
            yield return WaitUntil(() => GameObject.Find("Summer Worker Advice") != null, "Summer's practice prompt");
            yield return TapSummerNext();
            yield return WaitUntil(() => GameObject.Find("ResourcesBar") != null, "the Resources bar to return after worker practice");
            var game = Gameplay();
            var resources = game.Resources;
            var resourcesBar = SceneComponent<RectTransform>("ResourcesBar");
            var indicator = (RectTransform)TabletButton().transform;
            var pause = (RectTransform)SceneComponent<Button>("PauseButton").transform;
            Assert.That(ScreenRect(indicator, null).xMin, Is.EqualTo(ScreenRect(resourcesBar, null).xMin).Within(1f));
            Assert.That(ScreenRect(indicator, null).yMax, Is.LessThan(ScreenRect(resourcesBar, null).yMin));
            Assert.That(pause.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(pause.anchorMax, Is.EqualTo(Vector2.zero));
            foreach (var (resourceLabel, expected) in new[]
            {
                ("CoinsText", "Coins pay for building upgrades and new areas."),
                ("EnergyText", "Spend Energy to briefly speed up one building during a wave."),
                ("ResortValueText", "Resort Value measures resort progress. Reputation unlocks content eligibility.")
            })
            {
                var button = SceneComponent<TextMeshProUGUI>(resourceLabel).GetComponentInParent<Button>();
                Assert.That(button.transform.parent, Is.SameAs(resourcesBar));
                Tap(button);
                AssertHudHelp(expected);
            }

            var vip = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include)
                .Single(button => button.name == "VipNotificationButton");
            Assert.That(vip.gameObject.activeInHierarchy, Is.False);
            vip.gameObject.SetActive(true);
            yield return null;
            var vipRect = ScreenRect((RectTransform)vip.transform, null);
            var indicatorRect = ScreenRect(indicator, null);
            Assert.That(vipRect.xMin, Is.EqualTo(indicatorRect.xMin).Within(1f));
            Assert.That(vipRect.yMax, Is.LessThan(indicatorRect.yMin));
            Tap(vip);
            AssertHudHelp("VIP visits are planned for a later version.");
            vip.onClick.Invoke();
            Assert.That(GameObject.Find("Rio HUD Advice"), Is.Null);
            vip.gameObject.SetActive(false);
            Assert.That(game.Resources, Is.EqualTo(resources));
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Forecast));

            yield return TapStartWave();
            game.AdvanceSimulation(3d);
            yield return null;
            var label = SceneComponent<TextMeshProUGUI>("ReadyForGuestsText");
            Assert.That(label.text, Is.EqualTo("LIVE: 0/22 SERVED"));
            label.ForceMeshUpdate();
            Assert.That(label.isTextOverflowing, Is.False);
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Assert.That(tablet.transform.Find("Panel").gameObject.activeSelf, Is.False);
            using (var input = new SimulatedTouchscreen())
            {
                yield return SwipeFromRightEdge(input.Device);
                Assert.That(tablet.IsOpen, Is.False);
                yield return Touch(input.Device, TabletButton());
            }
            yield return WaitUntil(() => tablet.IsFullyOpen, "the LIVE indicator to open the tablet");
            var tabletRect = ScreenRect(tablet.VisibleTablet, null);
            Assert.That(tabletRect.xMin, Is.GreaterThan(ScreenRect(indicator, null).xMax));
            Assert.That(tabletRect.yMax, Is.GreaterThan(ScreenRect(indicator, null).yMax));
            Assert.That(TopHandler(Centre(TabletButton())), Is.SameAs(indicator.gameObject));
            Assert.That(GameObject.Find("Rio HUD Advice"), Is.Null);
            Assert.That(tablet.IsForecast, Is.False);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            game.AdvanceSimulation(27d);
            Assert.That(game.CurrentWaveSnapshot.CompletedUnits, Is.GreaterThan(0));
            yield return WaitUntil(() => label.text == $"LIVE: {game.CurrentWaveSnapshot.CompletedUnits}/22 SERVED",
                "the live counter to update");
            Tap(TabletButton());
            yield return WaitUntil(() => !tablet.transform.Find("Panel").gameObject.activeSelf, "the tablet to finish closing");
            Tap(TabletButton());
            yield return WaitUntil(() => tablet.IsFullyOpen, "the same LIVE indicator to reopen the tablet");
        }

        [UnityTest]
        public IEnumerator LiveButtonPulsesAfterArrivalUntilTabletOpensAndResetsForNextWave()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return null;

            var button = TabletButton();
            var restScale = button.transform.localScale;
            var boat = UnityEngine.Object.FindAnyObjectByType<BoatArrivalSignal>();
            yield return TapStartWave();
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Assert.That(boat.HasArrived, Is.False);
            Assert.That(tablet.IsOpen, Is.False, "S2 remains a manual action.");
            Assert.That(button.transform.localScale, Is.EqualTo(restScale));
            yield return WaitUntil(() => boat.HasArrived, "the boat to arrive");
            yield return new WaitForSecondsRealtime(.35f);
            Assert.That(button.transform.localScale.x, Is.GreaterThan(restScale.x * 1.01f)
                .And.LessThanOrEqualTo(restScale.x * 1.08f));
            Assert.That(tablet.IsOpen, Is.False);

            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Assert.That(button.transform.localScale, Is.EqualTo(restScale));
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(button.transform.localScale, Is.EqualTo(restScale));
            Tap(SceneComponent<Button>("ResumeButton"));
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(button.transform.localScale.x, Is.GreaterThan(restScale.x));

            Tap(button);
            Assert.That(button.transform.localScale, Is.EqualTo(restScale), "Opening S2 stops the cue immediately.");
            yield return WaitUntil(() => tablet.IsFullyOpen, "the LIVE tablet to open");
            tablet.CloseImmediate();
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.That(button.transform.localScale, Is.EqualTo(restScale), "Closing S2 does not restart this wave's cue.");

            game.AdvanceSimulation(10000d);
            yield return null;
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            Assert.That(button.transform.localScale, Is.EqualTo(restScale));
            Tap(SceneComponent<Button>("ClaimRewardsButton"));
            yield return WaitUntil(() => game.CurrentPhase == GamePhase.AWAITING_WAVE, "Wave 2 preparation");
            yield return TapStartWave();
            Assert.That(boat.HasArrived, Is.False);
            Assert.That(button.transform.localScale, Is.EqualTo(restScale));
            yield return WaitUntil(() => boat.HasArrived, "the next boat to arrive");
            yield return new WaitForSecondsRealtime(.35f);
            Assert.That(button.transform.localScale.x, Is.GreaterThan(restScale.x * 1.01f));
            Assert.That(tablet.IsOpen, Is.False);
        }

        [UnityTest]
        public IEnumerator OpeningLiveTabletBeforeArrivalPreventsPulseForThatWave()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return null;
            var button = TabletButton();
            var restScale = button.transform.localScale;
            var boat = UnityEngine.Object.FindAnyObjectByType<BoatArrivalSignal>();

            yield return TapStartWave();
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Assert.That(boat.HasArrived, Is.False);
            Tap(button);
            yield return WaitUntil(() => tablet.IsFullyOpen, "the manually opened LIVE tablet");
            yield return WaitUntil(() => boat.HasArrived, "the boat to arrive after opening S2");
            tablet.CloseImmediate();
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.That(button.transform.localScale, Is.EqualTo(restScale));
        }

        [UnityTest]
        public IEnumerator WaveForecastOpensAndClosesWithTouchAndContinuesSummerTutorial()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            yield return FinishSummerIntroduction();
            var game = Gameplay();
            var resources = game.Resources;
            var savePath = SaveSlotStorage.GetSlotPath(root, 1);
            var savedBefore = JsonUtility.FromJson<ProgressionSaveData>(File.ReadAllText(savePath));
            Assert.That(savedBefore.TutorialTabletStarted, Is.False);
            var start = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include)
                .Single(button => button.name == "StartWaveButton");
            Assert.That(start.gameObject.activeInHierarchy, Is.False);
            Assert.That(SummerInstruction().text,
                Is.EqualTo("This tablet helps you prepare for upcoming waves and manage your resort."));
            var forecastLabel = SceneComponent<TextMeshProUGUI>("ReadyForGuestsText");
            Assert.That(forecastLabel.text, Is.EqualTo("NEXT: 22 NEEDS"));
            forecastLabel.ForceMeshUpdate();
            Assert.That(forecastLabel.isTextOverflowing, Is.False);
            var resourcesBar = UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include)
                .Single(rect => rect.name == "ResourcesBar");
            Assert.That(resourcesBar.gameObject.activeSelf, Is.False, "The resource bar stays hidden during the guided Forecast prompt.");

            using (var input = new SimulatedTouchscreen())
            {
                var touchscreen = input.Device;
                yield return null;
                yield return Touch(touchscreen, forecastLabel.GetComponentInParent<Button>());
                var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
                Assert.That(GameObject.Find("TabletStartup"), Is.Not.Null);
                Assert.That(GameObject.Find("Summer Next Button"), Is.Null);
                yield return WaitUntil(() => tablet.IsFullyOpen, "the Forecast tablet to open");
                var openedAt = Time.unscaledTime;
                Assert.That(TopHandler(Centre(SceneComponent<Button>("RoomsCard"))), Is.Not.EqualTo(GameObject.Find("RoomsCard")));
                yield return WaitUntil(() => GameObject.Find("TabletStartup") == null, "the tablet startup to finish");
                var panel = AssertForecast(1, 22, (NeedType.Rooms, 8), (NeedType.Food, 6), (NeedType.Drinks, 8));
                var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
                var repeatedOpenEvents = 0;
                navigation.WaveForecastOpened += () => repeatedOpenEvents++;
                Assert.That(navigation.OpenWaveForecast(), Is.True);
                Assert.That(repeatedOpenEvents, Is.Zero);
                Assert.That(tablet.VisibleTablet, Is.SameAs(panel));
                Assert.That(GameObject.Find("Captain Summer Introduction"), Is.Null);
                Assert.That(GameObject.Find("Rio HUD Advice"), Is.Null);
                Assert.That(GameObject.Find("HomeIslandView"), Is.Not.Null);
                Assert.That(GameObject.Find("Rio Tablet Introduction"), Is.Null);
                Assert.That(GameObject.Find("Tutorial Close Tablet Hand"), Is.Null);
                Assert.That(start.gameObject.activeInHierarchy, Is.False);
                start.onClick.Invoke();
                Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
                yield return WaitUntil(() => GameObject.Find("Tutorial Close Tablet Hand") != null, "the delayed Forecast closing cue");
                Assert.That(Time.unscaledTime - openedAt, Is.GreaterThanOrEqualTo(2f));
                Assert.That(SummerLessonText("Rio Close Tablet Advice"), Is.EqualTo("Tap NEXT again to hide the tablet."));
                var closeHand = SceneComponent<Image>("Tutorial Close Tablet Hand");
                var indicator = TabletButton();
                Assert.That(closeHand.raycastTarget, Is.False);
                Assert.That(ScreenRect(closeHand.rectTransform, null).center.y,
                    Is.LessThan(ScreenRect((RectTransform)indicator.transform, null).center.y));
                Assert.That(TopHandler(Centre(indicator)), Is.EqualTo(indicator.gameObject));
                yield return Touch(touchscreen, TabletButton());
                yield return WaitUntil(() => !tablet.gameObject.activeSelf, "the Forecast tablet to finish closing");
                Assert.That(GameObject.Find("Tutorial Close Tablet Hand"), Is.Null);
                Assert.That(GameObject.Find("Rio Close Tablet Advice"), Is.Null);

                yield return Touch(touchscreen, TabletButton());
                yield return WaitUntil(() => tablet.IsFullyOpen, "the Forecast tablet to reopen");
                Assert.That(GameObject.Find("TabletStartup"), Is.Null);
                yield return Touch(touchscreen, TabletButton());
                yield return WaitUntil(() => !tablet.gameObject.activeSelf, "the reopened Forecast tablet to close");
            }

            Assert.That(GameObject.Find("WaveNeedsPanel"), Is.Null);
            yield return WaitUntil(() => GameObject.Find("Tutorial Worker Building Hand") != null, "the Worker practice target");
            var navigationAfterForecast = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            var chosen = GuidedBuilding("guidedWorkerSource");
            Assert.That(chosen.HasValue, Is.True);
            var allocation = navigationAfterForecast.CaptureWorkerAllocationContext();
            Assert.That(allocation.CanMoveFrom(chosen.Value), Is.True);
            var sourceName = WorkerBuildingLabel(chosen.Value);
            var destinationName = WorkerBuildingLabel(allocation.Destination.Value);
            Assert.That(SummerLessonText("Summer Worker Advice"), Is.EqualTo($"Tap {sourceName} to move its Worker to {destinationName}."));
            Assert.That(SceneComponent<Image>("Tutorial Worker Building Hand").raycastTarget, Is.False);
            Assert.That(game.Resources, Is.EqualTo(resources));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            var savedAfter = JsonUtility.FromJson<ProgressionSaveData>(File.ReadAllText(savePath));
            savedBefore.TutorialTabletStarted = true;
            Assert.That(JsonUtility.ToJson(savedAfter), Is.EqualTo(JsonUtility.ToJson(savedBefore)));
            Assert.That(game.TutorialWorkerPracticed, Is.False);
            Assert.That(start.gameObject.activeInHierarchy, Is.False);
            yield return TapSummerNext();
            yield return WaitUntil(() => start.gameObject.activeInHierarchy && TopHandler(Centre(start)) == start.gameObject,
                "Start Wave to become available");
            Tap(start);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
        }

        [UnityTest]
        public IEnumerator MultipleWorkerAllocationShowsSlotsAndMovesWorkersIntoAStaffedService()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            var commands = new DebugCommandManager(game);
            var preset = commands.ExecuteResult("worker_preset");
            Assert.That(preset.Succeeded, Is.True, preset.Message);
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            Assert.That(navigation.OpenWorkerAllocationForService(BuildingId.Reception), Is.True);
            yield return null;
            var sheet = SceneComponent<RectTransform>("AssignStaffRestaurant");
            var texts = sheet.GetComponentsInChildren<TextMeshProUGUI>().ToArray();
            Assert.That(texts.Select(text => text.text), Does.Contain("1/3 Workers").And.Contain("1/2 Workers"));
            var save = SaveSlotStorage.CreateActivePersistence(root).Load();
            var resources = game.Resources;
            Tap(MoveButton(sheet, BuildingId.Pool));
            yield return null;
            Assert.That(texts.Select(text => text.text), Does.Contain("2/3 Workers").And.Contain("0/1 Workers"));
            Assert.That(texts.Select(text => text.text), Does.Contain("Move worker to Reception"));
            yield return CaptureWorkerAllocationForQa("worker-allocation-2-of-3");
            Tap(MoveButton(sheet, BuildingId.Bungalows));
            yield return null;
            Assert.That(texts.Select(text => text.text), Does.Contain("3/3 Workers"));
            yield return CaptureWorkerAllocationForQa("worker-allocation-3-of-3");
            Assert.That(navigation.CaptureWorkerAllocationContext().Destination, Is.Null);
            Assert.That(game.CurrentWorkerAssignments.Count(worker => worker.BuildingId == BuildingId.Reception), Is.EqualTo(3));
            Assert.That(game.Resources, Is.EqualTo(resources));
            var reload = commands.ExecuteResult("worker_reload");
            Assert.That(reload.Succeeded, Is.True, reload.Message);
            Assert.That(game.CurrentWorkerAssignments.Count(worker => worker.BuildingId == BuildingId.Reception), Is.EqualTo(3));
            Assert.That(SaveSlotStorage.CreateActivePersistence(root).Load().ProfileId, Is.EqualTo(save.ProfileId));
            Assert.That(commands.Execute("worker_status"), Does.Contain("Reception Lv5: 3/3"));

            Tap(sheet.GetComponentsInChildren<Button>().Single(button => button.name == "CloseButton"));
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(10d);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(navigation.OpenWorkerAllocationForNeed(NeedType.Food), Is.True);
            yield return null;
            Tap(MoveButton(sheet, BuildingId.Reception));
            yield return null;
            Assert.That(texts.Select(text => text.text), Does.Contain("2/3 Workers").And.Contain("2/2 Workers"));
            Assert.That(game.Resources, Is.EqualTo(resources));
            reload = commands.ExecuteResult("worker_reload");
            Assert.That(reload.Succeeded, Is.True, reload.Message);
            Assert.That(game.IsAwaitingWaveResume, Is.True);
            Assert.That(game.CurrentWorkerAssignments.Count(worker => worker.BuildingId == BuildingId.Restaurant), Is.EqualTo(2));
        }

        private static IEnumerator CaptureWorkerAllocationForQa(string name)
        {
            var directory = Environment.GetEnvironmentVariable("RESORT_WORKER_QA_CAPTURE");
            if (string.IsNullOrEmpty(directory)) yield break;
            var camera = Camera.main;
            if (camera == null) yield break;
            // Batch Mode has no Game window render target. Render the same UI through its scene camera.
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>()
                .Where(canvas => canvas.isRootCanvas && canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                .Select(canvas => (Canvas: canvas, Camera: canvas.worldCamera, Distance: canvas.planeDistance))
                .ToArray();
            try
            {
                foreach (var target in canvases)
                {
                    target.Canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    target.Canvas.worldCamera = camera;
                    target.Canvas.planeDistance = camera.nearClipPlane + .1f;
                }
                yield return null;
                Canvas.ForceUpdateCanvases();
                var result = Path.Combine(directory, name + ".png");
                File.WriteAllText(Path.Combine(directory, name + ".ready"), camera.name);
                var deadline = Time.realtimeSinceStartup + 25f;
                while (!File.Exists(result) && Time.realtimeSinceStartup < deadline) yield return null;
            }
            finally
            {
                foreach (var target in canvases)
                {
                    target.Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    target.Canvas.worldCamera = target.Camera;
                    target.Canvas.planeDistance = target.Distance;
                }
                Canvas.ForceUpdateCanvases();
            }
        }

        [UnityTest]
        public IEnumerator MovingAWorkerFromForecastRefreshesTheSameTabletAndCompletesSummerPractice()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            yield return FinishSummerIntroduction();
            var game = Gameplay();
            var forecast = SceneComponent<TextMeshProUGUI>("ReadyForGuestsText").GetComponentInParent<Button>();
            Tap(forecast);
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            yield return WaitUntil(() => tablet.IsFullyOpen, "the Forecast tablet");
            yield return WaitUntil(() => GameObject.Find("TabletStartup") == null, "the tablet startup to finish");
            var panel = tablet.VisibleTablet;
            var card = SceneComponent<Button>("RoomsCard");
            Assert.That(TabletShows(tablet, "0 Workers assigned"), Is.True);
            Assert.That(TopHandler(Centre(card)), Is.EqualTo(card.gameObject));
            Tap(card);

            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            Assert.That(navigation.WorkerAllocationFocus, Is.EqualTo(BuildingId.Reception));
            Assert.That(navigation.CaptureWorkerAllocationContext().Destination, Is.EqualTo(BuildingId.BeachBar));
            Assert.That(tablet.VisibleTablet, Is.SameAs(panel));
            yield return WaitUntil(() => GameObject.Find("Tutorial Move Worker Hand") != null, "Summer's Move Worker cue");
            var sheet = SceneComponent<RectTransform>("AssignStaffRestaurant");
            Tap(MoveButton(sheet, BuildingId.Reception));
            yield return null;
            Assert.That(game.TutorialWorkerPracticed, Is.True);
            Assert.That(card.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text == "0 Workers assigned"), Is.True);
            Assert.That(SceneComponent<Button>("DrinksCard").GetComponentsInChildren<TextMeshProUGUI>()
                .Any(label => label.text == "1 Worker assigned"), Is.True);
            yield return WaitUntil(() => !navigation.IsWorkerAllocationOpen, "the Worker sheet to close automatically");
            Assert.That(navigation.IsWaveForecastOpen, Is.True);
            Assert.That(tablet.VisibleTablet, Is.SameAs(panel));
            Assert.That(SummerLessonText("Summer Worker Advice"), Is.Empty);
            Tap(TabletButton());
            yield return WaitUntil(() => SummerLessonText("Summer Worker Advice").StartsWith("Moving Workers"),
                "Summer to recognize the Forecast transfer");
            Assert.That(GameObject.Find("Tutorial Worker Building Hand"), Is.Null);
            yield return WaitUntil(() => GameObject.Find("Start Wave Hand") != null, "the first wave cue after returning from Forecast");
        }

        [UnityTest]
        public IEnumerator ContinueAfterSavedWorkerMoveOffersTheFirstWave()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            using (var saved = new ResortProgressionRuntime(config, SaveSlotStorage.CreatePersistence(root, 1)))
                Assert.That(saved.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar), Is.True);

            Menu().Refresh();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();

            var game = Gameplay();
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            Assert.That(game.CurrentWorkerAssignments.Any(worker => worker.BuildingId == BuildingId.BeachBar), Is.True);
            yield return WaitUntil(() => GameObject.Find("Start Wave Hand") != null, "the wave cue from the saved Worker move");
            Assert.That(GameObject.Find("Summer Worker Advice"), Is.Null);
            yield return TapStartWave();
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
        }

        [UnityTest]
        public IEnumerator GuidedWorkerCanRetryAndMoveAnotherWorkerThenRestoresCamera()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            yield return FinishSummerIntroduction();
            var game = Gameplay();
            var camera = Camera.main;
            var overviewPosition = camera.transform.position;
            var overviewZoom = camera.orthographicSize;
            yield return OpenAndCloseForecast();
            yield return WaitUntil(() => GameObject.Find("Tutorial Worker Building Hand") != null, "a guided Worker building");
            var source = GuidedBuilding("guidedWorkerSource").Value;
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            var context = navigation.CaptureWorkerAllocationContext();
            var alternate = context.OwnedBuildings.Single(building => building != source && context.CanMoveFrom(building));
            Assert.That(context.CanMoveFrom(source), Is.True);
            Assert.That(camera.orthographicSize, Is.LessThan(overviewZoom * .95f));
            var position = BuildingPoint(source);
            var hand = SceneComponent<Image>("Tutorial Worker Building Hand");
            Assert.That(hand.raycastTarget, Is.False);
            Assert.That(Mathf.Abs(ScreenRect(hand.rectTransform, null).center.x - position.x), Is.LessThan(32f));

            using (var input = new SimulatedTouchscreen())
            {
                yield return null;
                yield return Touch(input.Device, position);
                yield return WaitUntil(() => GameObject.Find("Tutorial Move Worker Hand") != null, "the hand on the selected Worker");
                Assert.That(navigation.WorkerAllocationFocus, Is.EqualTo(source));
                var sheet = SceneComponent<RectTransform>("AssignStaffRestaurant");
                var move = MoveButton(sheet, source);
                var moveHand = SceneComponent<Image>("Tutorial Move Worker Hand");
                Assert.That(moveHand.raycastTarget, Is.False);
                Assert.That(ScreenRect(moveHand.rectTransform, null).center.x, Is.EqualTo(Centre(move).x).Within(1f));
                var close = sheet.GetComponentsInChildren<Button>().Single(button => button.name == "CloseButton");
                yield return WaitUntil(() => TopHandler(Centre(close)) == close.gameObject, "the Worker sheet close action");
                Tap(close);
                yield return WaitUntil(() => GameObject.Find("Tutorial Worker Building Hand") != null, "the same building after closing");
                Assert.That(GuidedBuilding("guidedWorkerSource"), Is.EqualTo(source));
                Assert.That(game.TutorialWorkerPracticed, Is.False);

                yield return Touch(input.Device, BuildingPoint(source));
                yield return WaitUntil(() => navigation.IsWorkerAllocationOpen, "the reopened Worker sheet");
                var otherMove = MoveButton(sheet, alternate);
                yield return WaitUntil(() => TopHandler(Centre(otherMove)) == otherMove.gameObject, "the alternate Worker button");
                Tap(otherMove);
                yield return WaitUntil(() => SummerLessonText("Summer Worker Advice").StartsWith("Moving Workers"),
                    "Summer's explanation after a valid alternate move");
                Assert.That(SummerLessonText("Summer Worker Advice"), Is.EqualTo(
                    "Moving Workers changes how quickly your buildings serve guests."));
                Assert.That(GameObject.Find("Tutorial Move Worker Hand"), Is.Null);
                Assert.That(game.TutorialWorkerPracticed, Is.True);
                Assert.That(game.CurrentWorkerAssignments.Any(item => item.BuildingId == alternate), Is.False);
                Assert.That(SaveSlotStorage.CreateActivePersistence(root).Load().TutorialWorkerPracticed, Is.True);
                Assert.That(navigation.IsWorkerAllocationOpen, Is.False);
            }

            yield return WaitUntil(() => GameObject.Find("Start Wave Hand") != null, "the start cue after returning to the island");
            Assert.That(camera.orthographicSize, Is.EqualTo(overviewZoom).Within(.02f));
            Assert.That(Vector3.Distance(camera.transform.position, overviewPosition), Is.LessThan(.04f));
            var control = camera.GetComponents<MonoBehaviour>().Single(item => item.GetType().Name == "ResortTouchCameraController");
            Assert.That(PrivateField<Enum>(control, "cameraSequence").ToString(), Is.EqualTo("None"));
        }

        [UnityTest]
        public IEnumerator GuidedWorkerSkipsWhenMovingWouldLeaveMoreDemandUnstaffed()
        {
            var config = Economy();
            config.InitialCoins = 500;
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
            {
                var staffed = config.InitialWorkers;
                var vacancy = seeded.Buildings.States.Single(building => building.IsOwned && !staffed.Contains(building.BuildingId));
                Assert.That(seeded.TryUpgradeBuilding(vacancy.BuildingId), Is.True);
            }
            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            yield return FinishSummerIntroduction();
            yield return OpenAndCloseForecast();
            yield return WaitUntil(() => GameObject.Find("Start Wave Hand") != null, "skip to Start Wave when no suitable source exists");
            Assert.That(GameObject.Find("Tutorial Worker Building Hand"), Is.Null);
            Assert.That(GameObject.Find("Summer Worker Advice"), Is.Null);
            Assert.That(Gameplay().TutorialWorkerPracticed, Is.False);
        }

        private static IEnumerator OpenAndCloseForecast()
        {
            var indicator = TabletButton();
            Tap(indicator);
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            yield return WaitUntil(() => tablet.IsFullyOpen, "the Forecast tablet to open");
            Tap(indicator);
            yield return WaitUntil(() => !tablet.gameObject.activeSelf, "the Forecast tablet to finish closing");
        }

        private static BuildingId? GuidedBuilding(string field)
        {
            var tutorial = Gameplay().GetComponents<MonoBehaviour>().Single(item => item.GetType().Name == "TutorialController");
            return PrivateField<BuildingId?>(tutorial, field);
        }

        private static T PrivateField<T>(MonoBehaviour owner, string field) =>
            (T)owner.GetType().GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(owner);

        private static string SummerLessonText(string name) =>
            GameObject.Find(name)?.transform.Find("Rio Instruction").GetComponent<TextMeshProUGUI>().text ?? "";

        private static string WorkerBuildingLabel(BuildingId building) =>
            building == BuildingId.BeachBar ? "Beach Bar" : building.ToString();

        private static Button MoveButton(RectTransform sheet, BuildingId source)
        {
            var buildingName = source == BuildingId.BeachBar ? "Beach Bar" : source.ToString();
            return sheet.GetComponentsInChildren<Button>()
                .Where(button => button.name == "SelectButton" && button.IsInteractable())
                .Single(button => button.transform.parent.GetComponentsInChildren<TextMeshProUGUI>()
                    .Any(label => label.text == buildingName));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [UnityTest]
        public IEnumerator F8EnablesBuildingDoubleTapDuringAnActiveWave()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seed = new ResortProgressionRuntime(config, slot))
                Assert.That(seed.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(2d);
            yield return null;
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

            var coins = game.Resources.Coins;
            using var input = new SimulatedTouchscreen();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F8));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(GameObject.Find("BuildingInfoPanel"), Is.Null, "F8 only enables the gesture.");

                yield return Touch(input.Device, BuildingPoint(BuildingId.Reception));
                Assert.That(navigation.IsWorkerAllocationOpen, Is.False);
                Assert.That(GameObject.Find("BuildingInfoPanel"), Is.Null);
                yield return Touch(input.Device, BuildingPoint(BuildingId.Reception));
                yield return WaitUntil(() => GameObject.Find("BuildingInfoPanel")?.GetComponent<CanvasGroup>().interactable == true,
                    "the reception upgrade window from a double tap during the wave");
                Assert.That(SceneComponent<TextMeshProUGUI>("Building Name").text, Is.EqualTo("Reception"));
                Assert.That(SceneComponent<Button>("UpgradeButton").IsInteractable(), Is.False);

                var close = SceneComponent<Button>("CancelButton");
                yield return Touch(input.Device, close);
                yield return Touch(input.Device, BuildingPoint(BuildingId.Restaurant));
                yield return Touch(input.Device, BuildingPoint(BuildingId.Restaurant));
                yield return WaitUntil(() => GameObject.Find("BuildingInfoPanel")?.GetComponent<CanvasGroup>().interactable == true,
                    "the restaurant upgrade window from a double tap during the wave");
                Assert.That(SceneComponent<TextMeshProUGUI>("Building Name").text, Is.EqualTo("Restaurant"));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F8));
                yield return WaitUntil(() => GameObject.Find("BuildingInfoPanel") == null, "F8 to turn off inspection");
                yield return Touch(input.Device, BuildingPoint(BuildingId.Reception));
                yield return WaitUntil(() => navigation.IsWorkerAllocationOpen, "the Worker sheet from a normal wave tap");
                Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                Assert.That(game.Resources.Coins, Is.EqualTo(coins));
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
            }
        }
#endif

        [UnityTest]
        public IEnumerator PurchasedPoolAndBungalowsSupportPopupUpgradesAndWorkerMoves()
        {
            var config = Economy();
            config.InitialCoins = 3000;
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(seeded.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
                FinishUntilPoolIsOffered(seeded, config);
                Assert.That(seeded.TryPurchaseBuilding(BuildingId.Pool), Is.True);
                for (var wave = config.UnlockWaves[(int)BuildingId.Pool];
                     wave < config.UnlockWaves[(int)BuildingId.Bungalows]; wave++)
                {
                    Assert.That(seeded.TryStartWave(), Is.True);
                    seeded.Waves.Advance(10000d);
                    Assert.That(seeded.TryClaimWaveReward(seeded.CurrentWaveResult.RewardId), Is.True);
                    Assert.That(seeded.TryContinueAfterResults(), Is.True);
                }
                Assert.That(seeded.TryPurchaseBuilding(BuildingId.Bungalows), Is.True);
            }

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            using (var input = new SimulatedTouchscreen())
            {
                var point = BuildingPoint(BuildingId.Pool, out var artwork);
                yield return Touch(input.Device, point);
                yield return Touch(input.Device, point);
                yield return WaitUntil(() => GameObject.Find("BuildingInfoPanel")?.GetComponent<CanvasGroup>().interactable == true,
                    "the owned Pool to open its upgrade popup");
                var popup = SceneComponent<CanvasGroup>("BuildingInfoPanel");

                foreach (var building in new[] { BuildingId.Pool, BuildingId.Bungalows })
                {
                    if (building == BuildingId.Bungalows)
                    {
                        point = BuildingPoint(building, out artwork);
                        yield return Touch(input.Device, point);
                    }

                    var name = building == BuildingId.Pool ? "Pool" : "Bungalows";
                    var spritePrefix = name.ToLowerInvariant() + "-level-";
                    Assert.That(SceneComponent<CanvasGroup>("BuildingInfoPanel"), Is.SameAs(popup));
                    Assert.That(SceneComponent<TextMeshProUGUI>("Building Name").text, Is.EqualTo(name));
                    Assert.That(SceneComponent<TextMeshProUGUI>("Worker Count").text, Is.EqualTo("1 / 1"));
                    Assert.That(SceneComponent<Image>("Next Level Sprite").sprite.name, Does.StartWith(spritePrefix + "02"));
                    yield return WaitUntil(() => popup.interactable, "the " + name + " upgrade to receive taps");
                    var before = game.Buildings.Single(state => state.BuildingId == building);
                    var coins = game.Resources.Coins;
                    yield return Touch(input.Device, SceneComponent<Button>("UpgradeButton"));
                    var after = game.Buildings.Single(state => state.BuildingId == building);
                    Assert.That(after.Level, Is.EqualTo(2));
                    Assert.That(after.Capacity, Is.EqualTo(before.NextCapacity));
                    Assert.That(game.Resources.Coins, Is.EqualTo(coins - before.UpgradeCost));
                    if (building == BuildingId.Pool)
                    {
                        var effect = GameObject.Find("Coin Spend Effect");
                        Assert.That(effect, Is.Not.Null,
                            "A successful upgrade animates coins leaving the HUD.");
                        var coin = effect.transform.GetChild(0);
                        var start = coin.position;
                        yield return new WaitForSecondsRealtime(.15f);
                        Assert.That(Vector3.Distance(coin.position, start), Is.GreaterThan(5f));
                        yield return new WaitForSecondsRealtime(.3f);
                        Assert.That(coin.position.y, Is.LessThan(start.y - 20f),
                            "Coins should visibly fall away from the HUD.");
                        Assert.That(coin.GetComponent<Image>().color.a, Is.GreaterThan(.9f),
                            "Coins stay visible during most of their fall.");
                        yield return WaitUntil(() => effect == null, "the spend effect to clean itself up");
                    }
                    Assert.That(SceneComponent<Image>("Next Level Sprite").sprite.name, Does.StartWith(spritePrefix + "03"));

                    yield return WaitUntil(() => artwork.GetComponent<Image>().sprite.name.StartsWith(spritePrefix + "02"),
                        "the upgraded " + name + " artwork on the island");
                }

                yield return Touch(input.Device, SceneComponent<Button>("CancelButton"));
            }

            foreach (var source in new[] { BuildingId.Pool, BuildingId.Bungalows })
            {
                Assert.That(navigation.OpenWorkerAllocation(source), Is.True);
                var sheet = SceneComponent<RectTransform>("AssignStaffRestaurant");
                var context = navigation.CaptureWorkerAllocationContext();
                Assert.That(context.Focus, Is.EqualTo(source));
                Assert.That(context.CanMoveFrom(source), Is.True);
                var destination = context.Destination.Value;
                var move = MoveButton(sheet, source);
                yield return WaitUntil(() => TopHandler(Centre(move)) == move.gameObject,
                    source + " move button to receive taps");
                Tap(move);
                yield return null;
                Assert.That(game.CurrentWorkerAssignments.Count(worker => worker.BuildingId == source), Is.Zero);
                Assert.That(game.CurrentWorkerAssignments.Count(worker => worker.BuildingId == destination), Is.EqualTo(1));
                Tap(sheet.GetComponentsInChildren<Button>().Single(button => button.name == "CloseButton"));
                yield return WaitUntil(() => !navigation.IsWorkerAllocationOpen, "close Worker sheet");
            }
            Assert.That(game.CurrentWorkerAssignments, Has.Count.EqualTo(4));
        }

        [UnityTest]
        public IEnumerator WaveForecastRefreshesWhenAnEligibleBuildingIsPurchasedAndClosesOnWaveStart()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
                FinishUntilPoolIsOffered(seeded, config);

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            yield return WaitUntil(() => GameObject.Find("AreaUnlockPanel") != null, "the Pool offer");
            Tap(SceneComponent<RectTransform>("AreaUnlockPanel").GetComponentsInChildren<Button>()
                .Single(button => button.name == "LaterButton"));
            var forecastButton = SceneComponent<TextMeshProUGUI>("ReadyForGuestsText").GetComponentInParent<Button>();
            Tap(forecastButton);
            var panel = AssertForecast(4, 48, (NeedType.Rooms, 16), (NeedType.Food, 14), (NeedType.Drinks, 18));

            var game = Gameplay();
            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
            Assert.That(GameObject.Find("Coin Spend Effect"), Is.Not.Null);
            Assert.That(AssertForecast(4, 56,
                (NeedType.Rooms, 16), (NeedType.Food, 14), (NeedType.Drinks, 18), (NeedType.Relax, 8)), Is.SameAs(panel));
            StringAssert.Contains("56 NEEDS", forecastButton.GetComponentInChildren<TextMeshProUGUI>().text);
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            var tablet = panel.GetComponentInParent<ResortEmpire.UI.ResponsiveEdgePanel>();
            yield return WaitUntil(() => !tablet.IsForecast, "the tablet to switch to Live after closing");
            Assert.That(tablet.IsOpen, Is.False);
            Assert.That(tablet.gameObject.activeSelf, Is.True);
            Assert.That(tablet.transform.Find("Panel"), Is.SameAs(panel));
            Assert.That(UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>().OpenWaveForecast(), Is.False);
            Tap(forecastButton);
            yield return WaitUntil(() => tablet.IsFullyOpen, "the LIVE indicator to reopen the same tablet");
            Assert.That(TabletShows(tablet, "WAVE 4 PROGRESS"), Is.True);
            Assert.That(TabletShows(tablet, "ACTIVE WAVE"), Is.False);
        }

        [UnityTest]
        public IEnumerator ForecastShowsFiveOwnedServicesAndFitsTheCompactTablet()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
            {
                FinishUntilPoolIsOffered(seeded, config);
                Assert.That(seeded.TryPurchaseBuilding(BuildingId.Pool), Is.True);
                for (var wave = config.UnlockWaves[(int)BuildingId.Pool];
                     wave < config.UnlockWaves[(int)BuildingId.Bungalows]; wave++)
                {
                    Assert.That(seeded.TryStartWave(), Is.True);
                    seeded.Waves.Advance(10000d);
                    Assert.That(seeded.TryClaimWaveReward(seeded.CurrentWaveResult.RewardId), Is.True);
                    Assert.That(seeded.TryContinueAfterResults(), Is.True);
                }
                Assert.That(seeded.TryPurchaseBuilding(BuildingId.Bungalows), Is.True);
            }

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Tap(SceneComponent<TextMeshProUGUI>("ReadyForGuestsText").GetComponentInParent<Button>());
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            yield return WaitUntil(() => tablet.IsFullyOpen, "the five-service Forecast");
            var forecast = Gameplay().NextWaveForecast;
            Assert.That(forecast.Demand, Has.Count.EqualTo(5));
            var panel = AssertForecast(forecast.WaveId, forecast.DemandTotal,
                forecast.Demand.Select(demand => (demand.NeedType, demand.DemandTotal)).ToArray());
            Assert.That(TabletShows(tablet, "Ocean View"), Is.True);

            var width = panel.rect.width;
            try
            {
                foreach (var compactWidth in new[] { 345f, 380f, 480f, 600f })
                {
                    panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, compactWidth);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
                    AssertForecastTextFits(panel);
                    var indicator = TabletButton();
                    Assert.That(TopHandler(Centre(indicator)), Is.SameAs(indicator.gameObject),
                        $"The HUD indicator remains tappable at tablet width {compactWidth}.");
                }
            }
            finally { panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width); }
        }

        private static TextMeshProUGUI SummerInstruction() =>
            SceneComponent<RectTransform>("Captain Summer Introduction").Find("Rio Instruction").GetComponent<TextMeshProUGUI>();

        private static RectTransform AssertForecast(int wave, int total, params (NeedType Need, int Demand)[] expectations)
        {
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Assert.That(tablet.IsForecast, Is.True);
            var panel = tablet.VisibleTablet;
            Canvas.ForceUpdateCanvases();
            Assert.That(TabletShows(tablet, $"WAVE {wave} FORECAST"), Is.True);
            var guests = UnityEngine.Resources.FindObjectsOfTypeAll<ResortEconomyConfig>().First()
                .CreateRuntimeConfig().ScriptedWaves[wave - 1].Guests;
            Assert.That(TabletShows(tablet, $"EXPECTED GUESTS  {guests}  \u2022  EXPECTED NEEDS  {total}"), Is.True);
            Assert.That(TabletShows(tablet, "Review your Workers before starting the wave."), Is.True);
            Assert.That(TabletShows(tablet, "ACTIVE WAVE"), Is.False);
            Assert.That(tablet.transform.Find("Panel/Display/Header/ProgressTrack").gameObject.activeSelf, Is.False);
            var rows = panel.GetComponentsInChildren<Button>().Where(row => row.name.EndsWith("Card")).ToArray();
            Assert.That(rows.Length, Is.EqualTo(expectations.Length));
            var maxDemand = expectations.Max(item => item.Demand);
            foreach (var (need, amount) in expectations)
            {
                var row = rows.Single(item => item.name == need + "Card");
                Assert.That(LayoutUtility.GetPreferredHeight((RectTransform)row.transform), Is.LessThan(180f));
                Assert.That(row.GetComponentsInChildren<Image>().Single(image => image.name == "CategoryIcon").sprite, Is.Not.Null);
                var labels = row.GetComponentsInChildren<TextMeshProUGUI>();
                Assert.That(labels.Single(label => label.name == "Count").text, Is.EqualTo(amount.ToString()));
                var fill = row.GetComponentsInChildren<Image>().Single(image => image.name == "ProgressFill");
                Assert.That(fill.rectTransform.anchorMax.x, Is.EqualTo((float)amount / maxDemand).Within(.001f));
                Assert.That(labels.Any(label => label.text.ToLowerInvariant().Contains("waiting")), Is.False);
            }
            AssertForecastTextFits(panel);
            return panel;
        }

        private static void AssertForecastTextFits(RectTransform panel)
        {
            Canvas.ForceUpdateCanvases();
            foreach (var text in panel.GetComponentsInChildren<TextMeshProUGUI>())
            {
                text.ForceMeshUpdate();
                Assert.That(text.isTextOverflowing, Is.False,
                    $"{text.name} ('{text.text}') overflows {text.rectTransform.rect.size}.");
            }
        }

        private sealed class SimulatedTouchscreen : IDisposable
        {
            private readonly InputSettings previousSettings = InputSystem.settings;
            private readonly InputSettings testSettings;
            public Touchscreen Device { get; }

            public SimulatedTouchscreen()
            {
                testSettings = UnityEngine.Object.Instantiate(previousSettings);
                testSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                testSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                InputSystem.settings = testSettings;
                Device = InputSystem.AddDevice<Touchscreen>();
            }

            public void Dispose()
            {
                InputSystem.RemoveDevice(Device);
                InputSystem.settings = previousSettings;
                UnityEngine.Object.Destroy(testSettings);
            }
        }

        private static IEnumerator Touch(Touchscreen device, Button button)
        {
            var position = Centre(button);
            Assert.That(TopHandler(position), Is.EqualTo(button.gameObject), button.name);
            return Touch(device, position);
        }

        private static IEnumerator Touch(Touchscreen device, Vector2 position)
        {
            InputSystem.QueueStateEvent(device, new TouchState
            {
                touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = position
            });
            yield return null;
            Assert.That(device.primaryTouch.press.isPressed, Is.True, "The virtual touch press reached the Input System.");
            InputSystem.QueueStateEvent(device, new TouchState
            {
                touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = position
            });
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator WorldBuildingSingleAndDoubleTapOpenTheirOwnWindows()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return null;
            var building = BuildingId.Reception;
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            using (var input = new SimulatedTouchscreen())
            {
                yield return null;
                var buildingPoint = BuildingPoint(building);
                yield return Touch(input.Device, buildingPoint);
                yield return WaitUntil(() => navigation.IsWorkerAllocationOpen, "the Worker sheet from a world tap");
                Assert.That(navigation.WorkerAllocationFocus, Is.EqualTo(building));
                Assert.That(GameObject.Find("UpgradeButton"), Is.Null);
                var close = SceneComponent<RectTransform>("AssignStaffRestaurant").GetComponentsInChildren<Button>()
                    .Single(button => button.name == "CloseButton");
                yield return WaitUntil(() => TopHandler(Centre(close)) == close.gameObject, "the Worker sheet close button");
                Tap(close);
                yield return null;
                buildingPoint = BuildingPoint(building, out var receptionArtwork);
                var zoomBefore = Camera.main.orthographicSize;
                yield return Touch(input.Device, buildingPoint);
                Assert.That(navigation.IsWorkerAllocationOpen, Is.False);
                yield return Touch(input.Device, buildingPoint);
                yield return WaitUntil(() => GameObject.Find("UpgradeButton") != null, "the upgrade window from a world double-tap");
                Assert.That(GameObject.Find("StartWaveButton"), Is.Null,
                    "Start Wave is hidden while building details are open.");
                Assert.That(navigation.IsWorkerAllocationOpen, Is.False);
                Assert.That(Camera.main.orthographicSize, Is.EqualTo(zoomBefore).Within(.01f));

                var popup = SceneComponent<CanvasGroup>("BuildingInfoPanel");
                var original = SceneComponent<TextMeshProUGUI>("Building Name").text;
                var previousPreview = SceneComponent<Image>("Next Level Sprite").sprite;
                var restaurantPoint = BuildingPoint(BuildingId.Restaurant, out var restaurantArtwork);
                yield return Touch(input.Device, restaurantPoint);
                Assert.That(SceneComponent<CanvasGroup>("BuildingInfoPanel"), Is.SameAs(popup));
                Assert.That(SceneComponent<TextMeshProUGUI>("Building Name").text, Is.EqualTo("Restaurant").And.Not.EqualTo(original));
                Assert.That(SceneComponent<Image>("Next Level Sprite").sprite, Is.Not.Null.And.Not.SameAs(previousPreview));
                yield return WaitUntil(() => popup.interactable, "the popup to finish moving");
                Assert.That(restaurantArtwork.GetComponent<Outline>()?.isActiveAndEnabled ?? false,
                    Is.False, "Selecting a building must not draw offset copies of its artwork.");
                Assert.That(receptionArtwork.GetComponent<Outline>()?.isActiveAndEnabled ?? false, Is.False);
                var art = SceneComponent<Image>("Next Level Sprite");
                yield return Touch(input.Device, ScreenRect(art.rectTransform, null).center);
                Assert.That(popup.gameObject.activeSelf, Is.True, "Tapping preview art does not click through to the island.");

                var closePopup = SceneComponent<Button>("CancelButton");
                yield return Touch(input.Device, closePopup);
                Assert.That(popup.gameObject.activeSelf, Is.False);
                Assert.That(GameObject.Find("StartWaveButton"), Is.Not.Null,
                    "Start Wave returns as soon as the upgrade window closes.");
                yield return Touch(input.Device, BuildingPoint(building));
                yield return Touch(input.Device, BuildingPoint(building));
                yield return WaitUntil(() => popup.interactable, "the popup to reopen");
                yield return Touch(input.Device, Screen.safeArea.min + new Vector2(30f, 30f));
                Assert.That(popup.gameObject.activeSelf, Is.False, "An empty island tap closes the popup.");

                yield return Touch(input.Device, BuildingPoint(building));
                yield return Touch(input.Device, BuildingPoint(building));
                yield return WaitUntil(() => popup.interactable, "the popup before the next wave");
                Assert.That(Gameplay().TryStartWave().Succeeded, Is.True);
                Assert.That(popup.gameObject.activeSelf, Is.False, "An incoming wave closes the popup.");
            }
        }

        private static Vector2 BuildingPoint(BuildingId building) => BuildingPoint(building, out _);

        private static Vector2 BuildingPoint(BuildingId building, out RectTransform image)
        {
            var behaviour = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
                .Single(item => item.GetType().Name == "BuildingSelectionController");
            var arguments = new object[] { building, null, Vector2.zero };
            var method = behaviour.GetType().GetMethod("TryGetTutorialTarget",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(method.Invoke(behaviour, arguments), Is.True, "Find a visible point on the building itself.");
            image = (RectTransform)arguments[1];
            return RectTransformUtility.WorldToScreenPoint(Camera.main, image.TransformPoint((Vector2)arguments[2]));
        }

        private static IEnumerator DoubleTapBuildingMarker(string markerName)
        {
            var marker = SceneComponent<Button>(markerName);
            Tap(marker);
            yield return null;
            Assert.That(GameObject.Find("AssignStaffRestaurant"), Is.Null);
            Tap(marker);
            yield return WaitUntil(() => GameObject.Find("BuildingInfoPanel")?.GetComponent<CanvasGroup>().interactable == true,
                "the contextual popup entrance");
        }

        private static void AssertHudHelp(string expected)
        {
            var advice = SceneComponent<RectTransform>("Rio HUD Advice");
            var label = advice.GetComponentInChildren<TextMeshProUGUI>();
            Assert.That(label.text, Is.EqualTo(expected));
            label.ForceMeshUpdate();
            Assert.That(label.isTextOverflowing, Is.False);
            Assert.That(advice.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
        }

        [UnityTest]
        public IEnumerator FirstWaveTutorialUsesRealWorkersServicesAndRewardsThenRetires()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(GameObject.Find("Tutorial Card"), Is.Null);
            Assert.That(GameObject.Find("Wave Needs Hint"), Is.Null);
            Assert.That(GameObject.Find("Tutorial Live Tablet Hand"), Is.Null);
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Welcome));
            var lesson = game.GetComponents<MonoBehaviour>()
                .Single(component => component.GetType().Name == "TutorialController");
            var canDoubleTap = lesson.GetType().GetMethod("AllowsBuildingDoubleTap",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(canDoubleTap.Invoke(lesson, new object[] { BuildingId.Reception }), Is.False,
                "Double-tap stays unavailable before its tutorial lesson.");

            var staffed = game.CurrentWorkerAssignments.Select(worker => worker.BuildingId).ToArray();
            var vacant = new[] { BuildingId.Reception, BuildingId.Restaurant, BuildingId.BeachBar }
                .Single(building => !staffed.Contains(building));
            var markerNames = new[] { "HotelButton", "RestaurantButton", "BarButton" };
            yield return FinishSummerIntroduction();
            yield return OpenAndCloseForecast();
            yield return WaitUntil(() => GameObject.Find("Tutorial Worker Building Hand") != null, "the selected Worker building");
            var source = GuidedBuilding("guidedWorkerSource").Value;
            Tap(SceneComponent<Button>(markerNames[(int)source]));
            yield return WaitUntil(() => GameObject.Find("Tutorial Move Worker Hand") != null, "the single-tap Worker sheet and cue");
            Assert.That(GameObject.Find("UpgradeButton"), Is.Null);
            var sheet = SceneComponent<RectTransform>("AssignStaffRestaurant");
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            Assert.That(navigation.WorkerAllocationFocus, Is.EqualTo(source));
            Assert.That(navigation.CaptureWorkerAllocationContext().Destination, Is.EqualTo(vacant));
            var sourceName = WorkerBuildingLabel(source);
            var destinationName = WorkerBuildingLabel(vacant);
            Assert.That(sheet.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text == $"{sourceName} to {destinationName}"), Is.True);
            var move = MoveButton(sheet, source);
            yield return WaitUntil(() => TopHandler(Centre(move)) == move.gameObject, "the Worker sheet to receive taps");
            Tap(move);
            yield return null;
            Assert.That(game.CurrentWorkerAssignments.Any(worker => worker.BuildingId == vacant), Is.True);
            Assert.That(sheet.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text.Contains("speeds up")));
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            Tap(sheet.GetComponentsInChildren<Button>().Single(button => button.name == "CloseButton"));
            Assert.That(navigation.IsWorkerAllocationOpen, Is.False);
            yield return WaitUntil(() => SummerLessonText("Summer Worker Advice").StartsWith("Moving Workers"),
                "Summer's explanation after manually closing the Worker sheet");
            yield return WaitUntil(() => GameObject.Find("Start Wave Hand") != null, "the Start Wave hand after practice");

            Assert.That(game.Resources.Energy, Is.Zero);
            yield return TapStartWave();
            yield return null;
            var boat = UnityEngine.Object.FindAnyObjectByType<BoatArrivalSignal>();
            Assert.That(boat.HasArrived, Is.False);
            Assert.That(GameObject.Find("Tutorial Live Tablet Hand"), Is.Not.Null, "Point to LIVE as soon as Wave 1 starts.");
            Assert.That(SummerLessonText("Rio Tablet Introduction"),
                Is.EqualTo("Tap LIVE to see how well your resort is serving guests."));
            game.AdvanceSimulation(9d);
            yield return null;
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

            yield return FinishSummerIntroduction();
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Assert.That(GameObject.Find("Tutorial Live Tablet Hand"), Is.Null);
            Tap(SceneComponent<Button>("ResumeButton"));
            yield return WaitUntil(() => GameObject.Find("Tutorial Live Tablet Hand") != null, "the LIVE hand to return after pausing");
            var hand = SceneComponent<Image>("Tutorial Live Tablet Hand");
            Assert.That(hand.sprite, Is.Not.Null);
            Assert.That(hand.raycastTarget, Is.False);
            Assert.That(ScreenRect(hand.rectTransform, null).center.y,
                Is.LessThan(ScreenRect((RectTransform)TabletButton().transform, null).center.y));
            var panel = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Tap(TabletButton());
            yield return WaitUntil(() => panel.IsFullyOpen && panel.GetComponentsInChildren<TextMeshProUGUI>()
                .Any(label => label.text == "Served counts completed needs."), "the explanation below the guest needs");
            Assert.That(GameObject.Find("Tutorial Live Tablet Hand"), Is.Null);
            panel.CloseImmediate();
            yield return null;
            Assert.That(GameObject.Find("Tutorial Live Tablet Hand"), Is.Null, "The demo runs once.");

            // The walkthrough finishes independently of the physical queue timing.
            game.AdvanceSimulation(45d);
            yield return null;
            Assert.That(game.CurrentWaveSnapshot.CompletedUnits, Is.Positive);
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            Assert.That(Time.timeScale, Is.EqualTo(1f));

            var energyBefore = game.Resources.Energy;
            game.AdvanceSimulation(10000d);
            yield return null;
            var result = game.CurrentWaveResult;
            Assert.That(result.WaveId, Is.EqualTo(1));
            Assert.That(game.Resources.Energy, Is.EqualTo(energyBefore));
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            var claim = SceneComponent<Button>("ClaimRewardsButton");
            var position = Centre(claim);
            Tap(claim);
            Click(position);
            yield return null;
            Assert.That(game.CompletedWaves, Is.EqualTo(1));
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Completed));
            Assert.That(SaveSlotStorage.CreateActivePersistence(root).Load().ClaimedRewardIds, Is.EqualTo(new[] { result.RewardId }));
            Assert.That(GameObject.Find("Tutorial Card"), Is.Null);
            yield return WaitUntil(() => game.CurrentPhase == GamePhase.AWAITING_WAVE,
                "the island to return after an unstaffed queue");
            Assert.That(game.NextWaveForecast.WaveId, Is.EqualTo(2));
            yield return WaitUntil(() => GameObject.Find("Summer Upgrade Advice") != null, "Summer's one-time building lesson");
            Assert.That(SummerLessonText("Summer Upgrade Advice"), Is.EqualTo(
                "Great job! Your first upgrade is free. Double-tap a building to open its upgrade panel."));
            Assert.That(game.SeenIslandTutorialTips.HasFlag(IslandTutorialTip.UpgradeLocation), Is.False);
            Assert.That(GameObject.Find("WaveComplete"), Is.Null);
            Assert.That(GameObject.Find("UpgradeSuggestionPanel"), Is.Null);
            var taughtBuilding = GuidedBuilding("guidedUpgradeBuilding").Value;
            var tutorialController = game.GetComponents<MonoBehaviour>()
                .Single(component => component.GetType().Name == "TutorialController");
            var allowsDoubleTap = tutorialController.GetType().GetMethod("AllowsBuildingDoubleTap",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(allowsDoubleTap.Invoke(tutorialController, new object[] { taughtBuilding }), Is.True);
            Assert.That(allowsDoubleTap.Invoke(tutorialController, new object[] { BuildingId.Pool }), Is.False,
                "Only the building in the double-tap lesson may open upgrade details.");
            var marker = taughtBuilding == BuildingId.Reception ? "HotelButton"
                : taughtBuilding == BuildingId.Restaurant ? "RestaurantButton" : "BarButton";
            var balance = game.Resources.Coins;
            var building = game.Buildings.Single(x => x.BuildingId == taughtBuilding);
            yield return DoubleTapBuildingMarker(marker);
            Assert.That(GameObject.Find("StartWaveButton"), Is.Null);
            Assert.That(SceneComponent<Button>("UpgradeButton").IsInteractable(), Is.EqualTo(balance >= building.UpgradeCost.Value));
            Assert.That(game.SeenIslandTutorialTips.HasFlag(IslandTutorialTip.UpgradeLocation), Is.True);
            Assert.That(SaveSlotStorage.CreateActivePersistence(root).Load().SeenIslandTutorialTips
                .HasFlag(IslandTutorialTip.UpgradeLocation), Is.True);
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            var tutorial = game.GetComponents<MonoBehaviour>().Single(component => component.GetType().Name == "TutorialController");
            var details = PrivateField<MonoBehaviour>(tutorial, "buildingInfo");
            Tap(details.GetComponentsInChildren<Button>().Single(button => button.name == "CancelButton"));
            Assert.That(GameObject.Find("StartWaveButton"), Is.Not.Null);
            Assert.That(game.Resources.Coins, Is.EqualTo(balance));
            yield return GuideRoundTrip();
            Tap(SceneComponent<TextMeshProUGUI>("ReadyForGuestsText").GetComponentInParent<Button>());
            var forecast = AssertForecast(2, 38, (NeedType.Rooms, 12), (NeedType.Food, 10), (NeedType.Drinks, 16));
            Assert.That(forecast, Is.SameAs(panel.transform.Find("Panel")));
            Tap(TabletButton());
            yield return WaitUntil(() => !forecast.gameObject.activeInHierarchy, "the Forecast tablet to finish closing");
            yield return TapStartWave();
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
            Assert.That(GameObject.Find("Wave Needs Hint"), Is.Null);
        }

        [UnityTest]
        public IEnumerator ClosingFreeUpgradeWithTooFewCoinsPreservesItAcrossReload()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seed = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(seed.TryStartWave(), Is.True);
                seed.Waves.Advance(10000d);
            }
            var save = slot.Load();
            save.Result.Coins = 70;
            slot.Save(save);

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Tap(SceneComponent<Button>("ClaimRewardsButton"));
            yield return WaitUntil(() => GameObject.Find("Summer Upgrade Advice") != null, "Summer's upgrade lesson");
            var target = GuidedBuilding("guidedUpgradeBuilding").Value;
            var marker = new[] { "HotelButton", "RestaurantButton", "BarButton" }[(int)target];
            Assert.That(Gameplay().Resources.Coins, Is.EqualTo(70));
            yield return DoubleTapBuildingMarker(marker);
            Assert.That(SceneComponent<Button>("UpgradeButton").IsInteractable(), Is.True);
            Assert.That(SceneComponent<TextMeshProUGUI>("Upgrade Price").text, Is.EqualTo("FREE"));
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            Assert.That(slot.Load().SeenIslandTutorialTips.HasFlag(IslandTutorialTip.UpgradeLocation), Is.True);
            var tutorial = Gameplay().GetComponents<MonoBehaviour>().Single(component => component.GetType().Name == "TutorialController");
            var details = PrivateField<MonoBehaviour>(tutorial, "buildingInfo");
            Tap(details.GetComponentsInChildren<Button>().Single(button => button.name == "CancelButton"));
            Assert.That(slot.Load().TutorialUpgradeConsumed, Is.False);
            yield return WaitUntil(() => MenuButton().IsInteractable(), "Menu after closing Building Info");
            Tap(MenuButton());
            yield return WaitForMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            Assert.That(Gameplay().Resources.Coins, Is.EqualTo(70));
            yield return DoubleTapBuildingMarker(marker);
            Assert.That(SceneComponent<TextMeshProUGUI>("Upgrade Price").text, Is.EqualTo("FREE"));
            using (var input = new SimulatedTouchscreen())
                yield return Touch(input.Device, SceneComponent<Button>("UpgradeButton"));
            Assert.That(Gameplay().Resources.Coins, Is.EqualTo(70));
            Assert.That(slot.Load().TutorialUpgradeConsumed, Is.True);
            Assert.That(GameObject.Find("Coin Spend Effect"), Is.Null);
            Assert.That(SceneComponent<TextMeshProUGUI>("Upgrade Label").text, Is.EqualTo("Not enough coins"));
        }

        [UnityTest]
        public IEnumerator WaveTwoOfferCanBeDeclinedAndStaysClosedOnReload() => ResolveWaveTwoOffer(accept: false);

        [UnityTest]
        public IEnumerator WaveTwoOfferCanBePurchasedExactlyOnce() => ResolveWaveTwoOffer(accept: true);

        private IEnumerator ResolveWaveTwoOffer(bool accept)
        {
            var config = Economy();
            config.InitialCoins = 1000;
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seed = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(seed.TryStartWave(), Is.True);
                seed.Waves.Advance(10000d);
                Assert.That(seed.TryClaimWaveReward(seed.CurrentWaveResult.RewardId), Is.True);
                Assert.That(seed.TryContinueAfterResults(), Is.True);
                Assert.That(seed.TryStartWave(), Is.True);
                seed.Waves.Advance(10000d);
            }
            var save = slot.Load();
            foreach (var wait in save.Result.Waiting)
            {
                var reception = wait.BuildingId == BuildingId.Reception;
                wait.TotalWait = wait.CapacityWait = reception ? 100 : 0;
                wait.MaxWait = reception ? 10 : 0;
                wait.UnstaffedWait = 0;
            }
            slot.Save(save);

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(GameObject.Find("UpgradeSuggestionPanel"), Is.Null);
            var afterReward = game.Resources.Coins + game.CurrentWaveResult.Rewards.Coins;
            Tap(SceneComponent<Button>("ClaimRewardsButton"));
            var offer = SceneComponent<RectTransform>("UpgradeSuggestionPanel");
            Assert.That(GameObject.Find("WaveComplete"), Is.Null);
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            Assert.That(game.Resources.Coins, Is.EqualTo(afterReward));
            var button = offer.GetComponentsInChildren<Button>().Single(item => item.name == (accept ? "UpgradeNowButton" : "LaterButton"));
            yield return WaitUntil(() => TopHandler(Centre(button)) == button.gameObject, "the Wave 2 offer button to receive taps");
            var position = Centre(button);
            Tap(button);
            Click(position);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            Assert.That(offer.gameObject.activeInHierarchy, Is.False);
            Assert.That(game.Resources.Coins, Is.EqualTo(afterReward - (accept ? config.UpgradeCosts[0] : 0)));
            Assert.That(UnityEngine.Object.FindObjectsByType<Canvas>()
                .Count(canvas => canvas.name == "Coin Spend Effect"), Is.EqualTo(accept ? 1 : 0));
            Assert.That(game.Buildings.Single(x => x.BuildingId == BuildingId.Reception).Level, Is.EqualTo(accept ? 2 : 1));
            yield return WaitUntil(() => MenuButton().IsInteractable(), "Menu after dismissing the Wave 2 offer");
            Tap(MenuButton());
            yield return WaitForMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().CompletedWaves, Is.EqualTo(2));
            Assert.That(GameObject.Find("UpgradeSuggestionPanel"), Is.Null);
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
        }

        [UnityTest]
        public IEnumerator AStaffedQueueTeachesTheSameBuildingAndUpgradeRevealsItsNewSprite()
        {
            var config = Economy();
            config.InitialCoins = 1000;
            config.InitialWorkers = new[] { BuildingId.Reception, BuildingId.BeachBar };
            config.ServiceDurations = new[] { 1d, 1d, 40d, 12d, 12d };
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(seeded.TryStartWave(), Is.True);
                seeded.Waves.Advance(10000d);
                Assert.That(seeded.CurrentWaveResult.MainQueue.Value.BuildingId, Is.EqualTo(BuildingId.BeachBar));
                Assert.That(seeded.CurrentWaveResult.MainQueue.Value.CapacityWait, Is.GreaterThan(0d));
                Assert.That(seeded.CurrentWaveResult.MainQueue.Value.UnstaffedWait, Is.Zero);
            }

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(SceneComponent<RectTransform>("WaveComplete").GetComponentsInChildren<TextMeshProUGUI>()
                .Any(label => label.text == "Beach Bar ran out of seats"), Is.True);
            Assert.That(GameObject.Find("Rio Upgrade Advice"), Is.Null);
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            var collect = SceneComponent<Button>("ClaimRewardsButton");
            Assert.That(collect.GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("CLAIM REWARDS"));
            Tap(collect);
            Assert.That(GameObject.Find("UpgradeSuggestionPanel"), Is.Null);
            yield return WaitUntil(() => game.CurrentPhase == GamePhase.AWAITING_WAVE, "the island after collecting Wave 1");
            Assert.That(game.NextWaveForecast.WaveId, Is.EqualTo(2));
            yield return WaitUntil(() => GameObject.Find("Tutorial Building Hand") != null, "the upgrade double-tap demonstration");
            Assert.That(SceneComponent<Image>("Tutorial Building Hand").raycastTarget, Is.False);
            Assert.That(GuidedBuilding("guidedUpgradeBuilding"), Is.EqualTo(BuildingId.BeachBar));
            var tutorial = game.GetComponents<MonoBehaviour>()
                .Single(component => component.GetType().Name == "TutorialController");
            var panelPresenter = PrivateField<MonoBehaviour>(tutorial, "buildingInfo");
            var overlay = PrivateField<MonoBehaviour>(tutorial, "overlay");
            var islandImage = PrivateField<RectTransform>(overlay, "handle").GetComponent<Image>();
            Assert.That(PrivateField<bool>(overlay, "showingDoubleTap"), Is.True);

            yield return DoubleTapBuildingMarker("BarButton");
            Assert.That(panelPresenter.isActiveAndEnabled, Is.True);
            Assert.That(GameObject.Find("AssignStaffRestaurant"), Is.Null);
            Assert.That(GameObject.Find("Tutorial Building Hand"), Is.Null);
            Assert.That(GameObject.Find("Rio Upgrade Advice"), Is.Null);
            var upgrade = panelPresenter.GetComponentsInChildren<Button>().Single(button => button.name == "UpgradeButton");
            Assert.That(GameObject.Find("Tutorial Upgrade Hand"), Is.Null);
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            Assert.That(slot.Load().SeenIslandTutorialTips.HasFlag(IslandTutorialTip.UpgradeLocation), Is.True);
            var current = islandImage.sprite;
            var next = SceneComponent<Image>("Next Level Sprite").sprite;
            Assert.That(next, Is.Not.Null.And.Not.SameAs(current));

            var before = game.Buildings.Single(item => item.BuildingId == BuildingId.BeachBar);
            var coins = game.Resources.Coins;
            Assert.That(SceneComponent<TextMeshProUGUI>("Upgrade Price").text, Is.EqualTo("FREE"));
            using (var input = new SimulatedTouchscreen())
            {
                var press = Centre(upgrade);
                InputSystem.QueueStateEvent(input.Device, new TouchState
                    { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = press });
                yield return null;
                InputSystem.QueueStateEvent(input.Device, new TouchState
                    { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = press + Vector2.right * 30f });
                yield return null;
                InputSystem.QueueStateEvent(input.Device, new TouchState
                    { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = press + Vector2.right * 30f });
                yield return null;
                Assert.That(game.Resources.Coins, Is.EqualTo(coins), "Dragging across Upgrade must not purchase it.");
                yield return Touch(input.Device, upgrade);
                yield return Touch(input.Device, upgrade);
            }
            Assert.That(GameObject.Find("Tutorial Upgrade Hand"), Is.Null);
            Assert.That(game.Buildings.Single(item => item.BuildingId == BuildingId.BeachBar).Capacity,
                Is.EqualTo(before.NextCapacity.Value));
            Assert.That(game.Resources.Coins, Is.EqualTo(coins));
            Assert.That(slot.Load().TutorialUpgradeConsumed, Is.True);
            Assert.That(islandImage.sprite, Is.SameAs(current), "The previous artwork remains while smoke gathers.");
            Assert.That(GameObject.Find("Upgrade Progress"), Is.Not.Null);
            Assert.That(SceneComponent<RectTransform>("Upgrade Progress")
                .GetComponent<Image>().sprite.name, Does.StartWith("progress-bar-container"));
            Assert.That(SceneComponent<RectTransform>("Upgrade Progress Fill")
                .GetComponent<Image>().sprite.name, Does.StartWith("progress-fill"));
            Assert.That(GameObject.Find("Smoke Puff"), Is.Not.Null);
            yield return new WaitForSecondsRealtime(.8f);
            Assert.That(islandImage.sprite, Is.SameAs(next),
                "The upgraded artwork stays visible during the effect.");
            Assert.That(GameObject.Find("Upgrade Progress"), Is.Not.Null);
            Assert.That(GameObject.Find("Smoke Puff"), Is.Not.Null,
                "Fresh smoke remains over the building while construction continues.");
            Assert.That(SceneComponent<Image>("Upgrade Hammer").sprite.name, Is.EqualTo("upgrade-hammer"));
            yield return WaitUntil(() => islandImage.sprite == next && GameObject.Find("Upgrade Progress") == null,
                "the upgraded sprite and completed animation");
            Assert.That(GameObject.Find("Upgrade Hammer"), Is.Null);
            Assert.That(GameObject.Find("Upgrade Completion Glow"), Is.Not.Null);
            Assert.That(SceneComponent<Image>("Next Level Sprite").sprite, Is.Not.SameAs(next));
            yield return WaitUntil(() => upgrade.IsInteractable(), "the next upgrade after feedback");
            Assert.That(SceneComponent<TextMeshProUGUI>("Upgrade Price").text,
                Is.EqualTo(config.UpgradeCosts[1].ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            using (var input = new SimulatedTouchscreen())
                yield return Touch(input.Device, upgrade);
            Assert.That(game.Resources.Coins, Is.EqualTo(coins - config.UpgradeCosts[1]));
            Assert.That(upgrade.IsInteractable(), Is.False);
            Assert.That(SceneComponent<TextMeshProUGUI>("Upgrade Label").text, Is.EqualTo("Fully upgraded"));
            Assert.That(GameObject.Find("CapacityGainBadge"), Is.Null);
            Assert.That(GameObject.Find("UpgradePriceGroup"), Is.Null);
            Assert.That(SceneComponent<Image>("Next Level Sprite").sprite, Is.Not.Null);
            Tap(panelPresenter.GetComponentsInChildren<Button>().Single(button => button.name == "CancelButton"));
            yield return null;
            Assert.That(slot.Load().SeenIslandTutorialTips.HasFlag(IslandTutorialTip.UpgradeLocation), Is.True);
            Tap(MenuButton());
            yield return WaitForMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().CompletedWaves, Is.EqualTo(1));
            Assert.That(GameObject.Find("Summer Upgrade Advice"), Is.Null);
            Assert.That(Gameplay().Buildings.Single(item => item.BuildingId == BuildingId.Reception).UpgradeCost,
                Is.EqualTo(config.UpgradeCosts[0]));
        }

        [UnityTest]
        public IEnumerator RioShowsTheNewPoolPlotOnceAndLaterLeavesThePlotAvailable()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
            {
                FinishUntilPoolIsOffered(seeded, config);
                Assert.That(seeded.TryMarkIslandTutorialTip(IslandTutorialTip.UpgradeLocation), Is.True);
            }

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            yield return WaitUntil(() => GameObject.Find("Rio Plot Advice") != null, "the Pool plot tip");
            var game = Gameplay();
            var tip = SceneComponent<RectTransform>("Rio Plot Advice");
            Assert.That(tip.GetComponentInChildren<TextMeshProUGUI>().text, Does.Contain("Pool"));
            Assert.That(slot.Load().SeenIslandTutorialTips.HasFlag(IslandTutorialTip.PoolPlot), Is.True);

            var panel = SceneComponent<RectTransform>("AreaUnlockPanel");
            Tap(panel.GetComponentsInChildren<Button>().Single(button => button.name == "LaterButton"));
            yield return null;
            Assert.That(GameObject.Find("Rio Plot Advice"), Is.Null);
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            Assert.That(navigation.OpenAreaUnlock(), Is.True);
            yield return null;
            Assert.That(GameObject.Find("Rio Plot Advice"), Is.Null, "Reopening the same plot does not repeat the tip.");
        }

        [UnityTest]
        public IEnumerator BuildingMarkerStaysAtItsWorldAnchorUnderHudAndTablet()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return null;

            var hotel = SceneComponent<Button>("HotelButton");
            var marker = hotel.GetComponent("WorldAnchoredUiMarker");
            var markerType = marker.GetType();
            var camera = (Camera)markerType.GetField("worldCamera").GetValue(marker);
            var target = (Transform)markerType.GetField("worldTarget").GetValue(marker);
            var worldPoint = target.position + (Vector3)markerType.GetField("worldOffset").GetValue(marker);
            Assert.That(Vector2.Distance(Centre(hotel), camera.WorldToScreenPoint(worldPoint)), Is.LessThan(1f));

            Tap(TabletButton());
            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            yield return WaitUntil(() => tablet.IsFullyOpen, "the forecast tablet");
            var canvas = hotel.GetComponentInParent<Canvas>().rootCanvas;
            var uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var tabletCentre = ScreenRect(tablet.VisibleTablet, uiCamera).center;
            tablet.CloseImmediate();

            // Pan the camera so the building projects under the tablet when it is reopened.
            ((Behaviour)camera.GetComponent("ResortTouchCameraController")).enabled = false;
            var depth = camera.WorldToScreenPoint(worldPoint).z;
            camera.transform.position += worldPoint - camera.ScreenToWorldPoint(
                new Vector3(tabletCentre.x, tabletCentre.y, depth));
            yield return null;
            var anchor = (Vector2)camera.WorldToScreenPoint(worldPoint);
            Assert.That(Vector2.Distance(Centre(hotel), anchor), Is.LessThan(1f));

            var start = SceneComponent<RectTransform>("StartWaveButton");
            Assert.That(RectTransformUtility.ScreenPointToWorldPointInRectangle(start, anchor, uiCamera, out var hudPoint), Is.True);
            start.position += hudPoint - start.TransformPoint(start.rect.center);
            yield return null;
            Assert.That(ScreenRect(start, uiCamera).Contains(anchor), Is.True);
            Assert.That(Vector2.Distance(Centre(hotel), anchor), Is.LessThan(1f));
            Assert.That(hotel.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
            start.gameObject.SetActive(false);
            yield return null;
            Assert.That(Vector2.Distance(Centre(hotel), anchor), Is.LessThan(1f));

            Tap(TabletButton());
            yield return WaitUntil(() => tablet.IsFullyOpen, "the reopened forecast tablet");
            Assert.That(tablet.VisibleTablet.gameObject.activeInHierarchy, Is.True);
            Assert.That(ScreenRect(tablet.VisibleTablet, uiCamera).Contains(anchor), Is.True);
            Assert.That(Vector2.Distance(Centre(hotel), anchor), Is.LessThan(1f));
            Assert.That(hotel.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
            tablet.CloseImmediate();
            yield return null;
            Assert.That(Vector2.Distance(Centre(hotel), anchor), Is.LessThan(1f));
        }

        [UnityTest]
        public IEnumerator BuildingIndicatorReflectsStaffingCapacityAndWavePhase()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            var hotel = SceneComponent<Button>("HotelButton");
            var bar = SceneComponent<Button>("BarButton");
            var hotelOccupancy = hotel.GetComponentsInChildren<TextMeshProUGUI>(true).Single(label => label.name == "HotelLabel");
            var hotelBadge = (RectTransform)hotel.transform.Find("Worker Badge Footprint/Worker Badge");
            var hotelWorkers = hotelBadge.GetComponentInChildren<TextMeshProUGUI>(true);
            var barWorkers = bar.GetComponentsInChildren<TextMeshProUGUI>(true).Single(label => label.name == "Building Worker Count");
            Assert.That(hotelBadge.GetComponent<Image>().sprite, Is.SameAs(((Image)hotel.targetGraphic).sprite));
            Assert.That(hotelOccupancy.text, Is.EqualTo("0/3"));
            Assert.That(hotelWorkers.text, Is.EqualTo("1"));
            Assert.That(barWorkers.text, Is.EqualTo("0"));
            Assert.That(hotel.transform.parent.GetSiblingIndex(), Is.Zero, "The marker group should draw before the HUD.");
            Assert.That(hotelBadge.gameObject.activeInHierarchy, Is.False, "Overview shows occupancy only.");
            Assert.That(hotelOccupancy.isActiveAndEnabled, Is.True);

            var camera = Camera.main;
            var cameraController = camera.GetComponent("ResortTouchCameraController");
            var zoom = cameraController.GetType().GetMethod("ZoomAroundScreenPoint");
            var center = new Vector2(Screen.width * .5f, Screen.height * .5f);
            zoom.Invoke(cameraController, new object[] { 2.5f, center });
            yield return WaitUntil(() => hotelBadge.gameObject.activeInHierarchy, "the worker badge to appear at close zoom");
            Assert.That(hotelOccupancy.isActiveAndEnabled, Is.True);
            zoom.Invoke(cameraController, new object[] { .35f, center });
            yield return WaitUntil(() => !hotelBadge.gameObject.activeInHierarchy, "the worker badge to hide at overview zoom");
            Assert.That(hotelOccupancy.isActiveAndEnabled, Is.True);

            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Assert.That(hotelWorkers.text, Is.EqualTo("0"));
            Assert.That(barWorkers.text, Is.EqualTo("1"));
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(15d);
            yield return WaitUntil(() =>
            {
                var inService = game.CurrentWaveSnapshot?.Needs.FirstOrDefault(need => need.BuildingId == BuildingId.Reception);
                return inService.HasValue && inService.Value.ActiveServiceCount > 0
                    && hotelOccupancy.text == inService.Value.ActiveServiceCount + "/3";
            }, "occupancy from the wave simulation");
            Assert.That(hotelBadge.GetComponent<Image>().raycastTarget, Is.False);
            Assert.That(hotelWorkers.raycastTarget, Is.False);

            game.AdvanceSimulation(10000d);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            yield return WaitUntil(() => hotelOccupancy.text == "0/3", "the between-wave occupancy");
        }

        [UnityTest]
        public IEnumerator NewGameAndReloadHideLockedPlots()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            AssertLockedPlotsHidden();

            Assert.That(Gameplay().TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            var menuButton = MenuButton();
            yield return WaitUntil(() => menuButton.interactable && TopHandler(Centre(menuButton)) == menuButton.gameObject,
                "the Main Menu button to accept taps after leaving the tutorial");
            Tap(menuButton);
            yield return WaitForMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            AssertLockedPlotsHidden();
        }

        private static void AssertLockedPlotsHidden()
        {
            Assert.That(GameObject.Find("PoolLockedSprite"), Is.Null);
            Assert.That(GameObject.Find("BungalowsLockedSprite"), Is.Null);
            Assert.That(GameObject.Find("Pool Purchase Marker"), Is.Null);
            Assert.That(GameObject.Find("Bungalows Purchase Marker"), Is.Null);
        }

        [UnityTest]
        public IEnumerator UnlockingEachPlotZoomsInAndRevealsItThroughSmokeBeforeTheOffer()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(seeded.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
                for (var wave = 1; wave <= 2; wave++)
                {
                    Assert.That(seeded.TryStartWave(), Is.True);
                    seeded.Waves.Advance(10000d);
                    Assert.That(seeded.TryClaimWaveReward(seeded.CurrentWaveResult.RewardId), Is.True);
                    Assert.That(seeded.TryContinueAfterResults(), Is.True);
                }
            }

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            AssertLockedPlotsHidden();

            var game = Gameplay();
            var camera = Camera.main;
            var navigation = UnityEngine.Object.FindAnyObjectByType<ResortUiStateCoordinator>();
            for (var wave = 3; wave <= 6; wave++)
            {
                var plot = wave == 3 ? "PoolLockedSprite" : wave == 6 ? "BungalowsLockedSprite" : null;
                Assert.That(game.TryStartWave().Succeeded, Is.True, game.PersistenceDiagnostic);
                game.AdvanceSimulation(10000d);
                Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
                Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId).Succeeded, Is.True, game.PersistenceDiagnostic);
                if (plot != null) Assert.That(GameObject.Find(plot), Is.Null);
                var overviewZoom = camera.orthographicSize;
                Assert.That(game.TryContinueAfterResults().Succeeded, Is.True, game.PersistenceDiagnostic);
                if (plot == null) continue;

                Assert.That(GameObject.Find(plot), Is.Null, "The shot approaches while the plot is still hidden.");
                yield return WaitUntil(() => GameObject.Find("Plot Reveal Smoke") != null, "construction smoke");
                var art = SceneComponent<Image>(plot);
                Assert.That(art.enabled, Is.False);
                Assert.That(camera.orthographicSize, Is.LessThan(overviewZoom));
                Assert.That(navigation.IsAreaUnlockOpen, Is.False);

                yield return WaitUntil(() => art.isActiveAndEnabled, "the construction sprite");
                Assert.That(art.sprite.name, Does.Contain("construction-site"));
                Assert.That(navigation.IsAreaUnlockOpen, Is.False);
                yield return WaitUntil(() => navigation.IsAreaUnlockOpen, "the offer after the cutscene");
                Assert.That(camera.orthographicSize, Is.EqualTo(overviewZoom).Within(.02f));
                Assert.That(GameObject.Find("Plot Reveal Smoke"), Is.Null);
                Assert.That(GameObject.Find("Building Upgrade Effect"), Is.Null, "Unlocking a plot must not start purchase construction.");
                var later = SceneComponent<Button>("LaterButton");
                yield return WaitUntil(() => later.IsInteractable() && TopHandler(Centre(later)) == later.gameObject,
                    "the Later button after the purchase offer opens");
                Tap(later);
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator DeferredPoolAndBungalowsHaveSeparateMarkersAndRestoreTheirOwnVisuals()
        {
            var config = Economy();
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, config, out var error), Is.True, error);
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var seeded = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(seeded.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
                for (var wave = 0; wave < 6; wave++)
                {
                    Assert.That(seeded.TryStartWave(), Is.True);
                    seeded.Waves.Advance(10000d);
                    Assert.That(seeded.TryClaimWaveReward(seeded.CurrentWaveResult.RewardId), Is.True);
                    Assert.That(seeded.TryContinueAfterResults(), Is.True);
                }
            }

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            yield return WaitUntil(() => GameObject.Find("AreaUnlockPanel") != null, "the initial purchase offer");
            Assert.That(GameObject.Find("Plot Reveal Smoke"), Is.Null, "Already eligible plots load without a cutscene.");
            Tap(SceneComponent<Button>("LaterButton"));
            yield return null;

            var pool = SceneComponent<Button>("Pool Purchase Marker");
            var bungalows = SceneComponent<Button>("Bungalows Purchase Marker");
            Assert.That(GameObject.Find("Locked Plot Decorations"), Is.Null);
            Assert.That(pool.transform.position, Is.Not.EqualTo(bungalows.transform.position));
            Tap(bungalows);
            Assert.That(SceneComponent<RectTransform>("AreaUnlockPanel").GetComponentsInChildren<TextMeshProUGUI>()
                .Any(label => label.text == "Ocean View Bungalows"), Is.True);
            Tap(SceneComponent<Button>("LaterButton"));
            yield return null;
            Assert.That(bungalows.isActiveAndEnabled, Is.True);
            Tap(bungalows);
            var purchase = SceneComponent<Button>("UnlockExpandButton");
            yield return WaitUntil(() => purchase.interactable && TopHandler(Centre(purchase)) == purchase.gameObject,
                "the Bungalows purchase button to accept taps");
            var bungalowArt = SceneComponent<Image>("BungalowsLockedSprite");
            var plotSprite = bungalowArt.sprite;
            var sceneCamera = Camera.main;
            ((Behaviour)sceneCamera.GetComponent("ResortTouchCameraController")).enabled = false;
            sceneCamera.orthographicSize = 3f;
            var bungalowMarker = Resources.FindObjectsOfTypeAll<Button>().Single(button =>
                button.gameObject.scene == SceneManager.GetActiveScene() && button.name == "BungalowsButton");
            var workerBadge = bungalowMarker.transform.Find("Worker Badge Footprint").gameObject;

            Tap(purchase);
            yield return null;

            var game = Gameplay();
            Assert.That(game.Buildings.Single(state => state.BuildingId == BuildingId.Bungalows).IsOwned, Is.True);
            Assert.That(game.Buildings.Single(state => state.BuildingId == BuildingId.Pool).IsOwned, Is.False);
            Assert.That(pool.isActiveAndEnabled, Is.True);
            Assert.That(bungalows.isActiveAndEnabled, Is.False);
            Assert.That(bungalowArt.sprite, Is.SameAs(plotSprite), "The site stays visible while construction starts.");
            Assert.That(bungalowMarker.gameObject.activeInHierarchy, Is.False, "The marker follows the construction reveal.");
            Assert.That(workerBadge.activeSelf, Is.False, "Close zoom cannot show the worker badge during construction.");
            yield return WaitUntil(() => bungalowArt.sprite.name.StartsWith("bungalows-level-01") && bungalowMarker.isActiveAndEnabled,
                "the purchased Bungalows and marker to finish construction");
            Assert.That(workerBadge.activeInHierarchy, Is.True, "The worker badge returns with the marker at close zoom.");
            var markerLabels = bungalowMarker.GetComponentsInChildren<TextMeshProUGUI>(true);
            Assert.That(markerLabels.Select(label => label.text), Is.EquivalentTo(new[] { "0/3", "1" }));
            Assert.That(game.TryUpgradeBuilding(BuildingId.Bungalows).Succeeded, Is.True);
            Assert.That(bungalowArt.sprite.name, Does.StartWith("bungalows-level-01"), "The previous art stays visible as the upgrade begins.");

            yield return WaitUntil(() => bungalowArt.sprite.name.StartsWith("bungalows-level-02"),
                "the Bungalows upgrade to reveal its artwork");
            Tap(MenuButton());
            yield return WaitForMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(SceneComponent<Button>("Pool Purchase Marker").isActiveAndEnabled, Is.True);
            Assert.That(GameObject.Find("Bungalows Purchase Marker"), Is.Null);
            Assert.That(SceneComponent<Image>("BungalowsLockedSprite").sprite.name, Does.StartWith("bungalows-level-02"));
        }

        [UnityTest]
        public IEnumerator OfflineCloudRecoveryKeepsTheNumberedLocalSaveLoadable()
        {
            if (!Application.isBatchMode || Environment.GetEnvironmentVariable(LocalTestRunFlag) != "1")
                Assert.Ignore("This check uses the isolated offline Play Mode run.");
            Assert.That(MainMenuSaves.TryCreateNewGame(root, 1, Economy(), out var error), Is.True, error);
            yield return LoadMainMenu();
            var path = SaveSlotStorage.GetSlotPath(root, 1);
            var original = File.ReadAllText(path);
            Tap(Menu().SettingsButton);
            yield return null;
            Tap(Menu().SaveFilesButton);
            yield return null;
            Tap(SceneComponent<Button>("RestoreCloud"));
            Assert.That(SceneComponent<TextMeshProUGUI>("Message").text, Does.Contain("Cloud saves are unavailable"));
            Assert.That(File.ReadAllText(path), Is.EqualTo(original));
            Assert.That(SceneComponent<Button>("Load").IsInteractable(), Is.True);
            var capture = Environment.GetEnvironmentVariable("RESORT_CLOUD_QA_SIGNAL");
            if (!string.IsNullOrEmpty(capture))
            {
                File.WriteAllText(capture, "Offline Save Manager retains the local Load action.");
                var deadline = Time.realtimeSinceStartup + 20f;
                while (!File.Exists(capture + ".done") && Time.realtimeSinceStartup < deadline) yield return null;
            }
            Tap(SceneComponent<Button>("Load"));
            yield return WaitForGameplay();
            Assert.That(Gameplay().ProfileId, Is.EqualTo(JsonUtility.FromJson<ProgressionSaveData>(original).ProfileId));
        }

        [UnityTest]
        public IEnumerator SaveV2ContinueMigratesAndRestoresAnOfflineActiveWave()
        {
            var config = Economy();
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            string profile;
            using (var seed = new ResortProgressionRuntime(config, slot))
            {
                profile = seed.ProfileId;
                Assert.That(seed.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True, seed.LastCommandError);
                Assert.That(seed.TryStartWave(), Is.True, seed.LastCommandError);
                seed.Waves.Advance(10d);
                Assert.That(seed.TrySaveProgress(), Is.True, seed.LastCommandError);
            }
            var legacy = slot.Load();
            legacy.Version = ProgressionSaveData.LegacyVersion;
            legacy.Reputation = 7;
            var legacyJson = JsonUtility.ToJson(legacy, true);
            File.WriteAllText(slot.FilePath, legacyJson);

            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().ProfileId, Is.EqualTo(profile));
            Assert.That(Gameplay().Resources.Reputation, Is.EqualTo(7));
            Assert.That(Gameplay().IsAwaitingWaveResume, Is.True);
            var restored = slot.Load();
            Assert.That(restored.Version, Is.EqualTo(ProgressionSaveData.CurrentVersion));
            Assert.That(restored.ActiveWave.ArrivalElapsed, Is.EqualTo(legacy.ActiveWave.ArrivalElapsed));
            Assert.That(File.ReadAllText(slot.FilePath + ".v1-backup"), Is.EqualTo(legacyJson));
            Assert.That(File.Exists(SaveSlotStorage.GetSlotPath(root, 2)), Is.False);
        }

        private static void FinishUntilPoolIsOffered(ResortProgressionRuntime game, ProgressionConfig config)
        {
            for (var wave = 0; wave < config.UnlockWaves[(int)BuildingId.Pool]; wave++)
            {
                Assert.That(game.TryStartWave(), Is.True, game.PersistenceDiagnostic);
                game.Waves.Advance(10000d);
                Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.True, game.PersistenceDiagnostic);
                Assert.That(game.TryContinueAfterResults(), Is.True, game.PersistenceDiagnostic);
            }
        }

        [UnityTest]
        public IEnumerator TurningOffHintsInTheGuidePersistsAcrossContinue()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            yield return TurnOffHints();
            Assert.That(Gameplay().Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
            yield return GuideRoundTrip();
            yield return FinishSummerIntroduction();
            Tap(MenuButton());
            yield return WaitForMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
            Assert.That(GameObject.Find("Wave Needs Hint"), Is.Null);
            yield return GuideRoundTrip();
        }

        [UnityTest]
        public IEnumerator TurningOffHintsDuringAWaveKeepsTheLiveState()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            yield return TapStartWave();
            game.AdvanceSimulation(9d);
            yield return WaitUntil(() => GameObject.Find("Tutorial Live Tablet Hand") != null, "the LIVE hand after starting Wave 1");
            var snapshot = game.CurrentWaveSnapshot;
            var workers = game.CurrentWorkerAssignments.ToArray();
            var resources = game.Resources;
            yield return TurnOffHints();
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(game.CurrentWaveSnapshot.CompletedUnits, Is.EqualTo(snapshot.CompletedUnits));
            Assert.That(game.CurrentWorkerAssignments, Is.EqualTo(workers));
            Assert.That(game.Resources, Is.EqualTo(resources));
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
            Assert.That(GameObject.Find("Wave Needs Hint"), Is.Null);
            Assert.That(GameObject.Find("Tutorial Live Tablet Hand"), Is.Null);
        }

        [UnityTest]
        public IEnumerator WaveOneRioExplainsTheWorkerActionForTheFirstWaitingGuest()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            yield return TapStartWave();
            var game = Gameplay();
            game.AdvanceSimulation(9d);
            yield return null;
            var panel = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Tap(TabletButton());
            yield return WaitUntil(() => panel.IsFullyOpen, "the tablet to open");
            Assert.That(game.TutorialWorkerPracticed, Is.False);
            Assert.That(WorkerHint(panel), Is.Null);
            yield return WaitUntil(() => TabletShows(panel, "Served counts completed needs."), "the Served lesson before a queue");

            var drinksBackground = SceneComponent<Image>("DrinksCard");
            var normalColor = drinksBackground.color;

            // Keep the initial roster and wait for a tourist to reach the full Bar.
            Assert.That(game.CurrentWorkerAssignments.Any(worker => worker.BuildingId == BuildingId.BeachBar), Is.False);
            StopAutomaticWaveAdvance(game);
            yield return WaitForQueue(game, () => HasFullDrinksQueue(game));
            Assert.That(game.CurrentWaveSnapshot.Needs.Single(need => need.BuildingId == BuildingId.BeachBar).WaitingQueueLength,
                Is.EqualTo(1));
            yield return WaitUntil(() => WorkerHint(panel) != null, "the real unstaffed Drinks queue to show its Worker hint");
            Assert.That(GameObject.Find("Wave Needs Hint"), Is.Null, "The open tablet already shows the problem.");
            var hint = WorkerHint(panel);
            Assert.That(hint.text, Is.EqualTo("1 waiting · Tap to move a Worker"));
            hint.ForceMeshUpdate();
            Assert.That(hint.isTextOverflowing, Is.False,
                $"The queue instruction fits its {hint.rectTransform.rect.size} label at {Screen.width}x{Screen.height}.");
            AssertQueueLayoutAtTabletWidths(panel.VisibleTablet, hint);
            var service = hint.GetComponentInParent<Button>();
            Assert.That(service.image, Is.SameAs(drinksBackground));
            Assert.That(drinksBackground.color, Is.Not.EqualTo(normalColor), "The full waiting card is amber.");
            Assert.That(service.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text == "WAITING"),
                Is.True, "A guest can receive help before the service becomes a bottleneck.");
            yield return WaitUntil(() => GameObject.Find("Rio Queue Advice") != null, "Rio's advice beside the open tablet");
            var advice = SceneComponent<RectTransform>("Rio Queue Advice");
            var instruction = advice.Find("Rio Instruction").GetComponent<TextMeshProUGUI>();
            Assert.That(instruction.text, Is.EqualTo("Tap Drinks to move a Worker."));
            Assert.That(advice.Find("Rio").GetComponent<Image>().sprite, Is.Not.Null);
            Assert.That(advice.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
            instruction.ForceMeshUpdate();
            Assert.That(instruction.isTextOverflowing, Is.False);
            yield return new WaitForSecondsRealtime(.25f);
            Assert.That(advice.gameObject.activeInHierarchy, Is.True);
            Tap(service);
            Assert.That(advice.gameObject.activeInHierarchy, Is.False);
            yield return null;
            var sheet = SceneComponent<RectTransform>("AssignStaffRestaurant");
            var selection = sheet.GetComponentsInChildren<Button>().First(button => button.name == "SelectButton" && button.IsInteractable());
            yield return WaitUntil(() => TopHandler(Centre(selection)) == selection.gameObject,
                "the Worker sheet to receive touches");
            Tap(selection);
            yield return null;
            Assert.That(game.TutorialWorkerPracticed, Is.True);
            Assert.That(sheet.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text.Contains("speeds up")));
            Assert.That(hint.text, Does.Not.Contain("Tap to move a Worker"));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

            game.AdvanceSimulation(10000d);
            yield return null;
            Assert.That(drinksBackground.color, Is.EqualTo(normalColor), "A finished wave cannot leave a tint on the next card.");
        }

        [UnityTest]
        public IEnumerator OpeningTabletWithExistingQueueShowsServedThenWaitingThenWorkerAdvice()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            yield return TapStartWave();
            var game = Gameplay();
            game.AdvanceSimulation(9d);
            yield return null;
            StopAutomaticWaveAdvance(game);
            yield return WaitForQueue(game, () => HasFullDrinksQueue(game));

            var panel = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            Assert.That(panel.IsOpen, Is.False);
            Tap(TabletButton());
            yield return WaitUntil(() => panel.IsFullyOpen && TabletShows(panel, "Served counts completed needs."),
                "the Served lesson despite the existing queue");
            Assert.That(WorkerHint(panel), Is.Not.Null, "The queue warning stays visible in its card.");
            Assert.That(GameObject.Find("Rio Queue Advice"), Is.Null);

            panel.CloseImmediate();
            yield return new WaitForSecondsRealtime(3.2f);
            Tap(TabletButton());
            yield return WaitUntil(() => panel.IsFullyOpen && TabletShows(panel, "Served counts completed needs."),
                "the Served lesson to resume after the tablet closes");
            yield return WaitUntil(() =>
            {
                Assert.That(GameObject.Find("Tutorial Close Tablet Hand"), Is.Null);
                Assert.That(GameObject.Find("Rio Close Tablet Advice"), Is.Null);
                return TabletShows(panel, "Waiting shows the line. Long lines signal overload.");
            }, "the Waiting lesson without a second tablet closing tip");
            Assert.That(GameObject.Find("Rio Queue Advice"), Is.Null);
            yield return WaitUntil(() => TabletShows(panel, "Workers speed up service.")
                && GameObject.Find("Rio Queue Advice") != null, "the contextual Worker advice after both lessons");
            Assert.That(GameObject.Find("Tutorial Close Tablet Hand"), Is.Null);
            Tap(TabletButton());
            Assert.That(panel.IsOpen, Is.False);
        }

        [UnityTest]
        public IEnumerator OptionalEnergyVideoCancelsAndClaimsThroughWaveTablet()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var game = Gameplay();
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped).Succeeded, Is.True);
            yield return TapStartWave();
            game.AdvanceSimulation(3d);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

            var tablet = SceneComponent<ResortEmpire.UI.ResponsiveEdgePanel>("WaveNeedsPanel");
            if (!tablet.IsOpen) Tap(TabletButton());
            yield return WaitUntil(() => tablet.IsFullyOpen && TabletShows(tablet, "Earn\nEnergy"), "the Energy offer");
            var offer = SceneComponent<Image>("DrinksCard").GetComponentsInChildren<Button>()
                .Single(button => button.name == "SpeedUpButton");
            var initial = game.Resources.Energy;
            Tap(offer);
            yield return null;
            var claim = SceneComponent<Button>("Claim Energy");
            Assert.That(GameObject.Find("HotelButton"), Is.Null);
            Assert.That(claim.IsInteractable(), Is.False);
            var elapsed = game.ActiveWaveElapsed;
            game.AdvanceSimulation(5d);
            Assert.That(game.ActiveWaveElapsed, Is.EqualTo(elapsed), "The video must pause wave simulation.");
            Tap(SceneComponent<Button>("Cancel Video"));
            Assert.That(GameObject.Find("Energy Video Overlay"), Is.Null);
            Assert.That(game.Resources.Energy, Is.EqualTo(initial));
            Assert.That(GameObject.Find("HotelButton"), Is.Not.Null);

            Tap(offer);
            yield return WaitUntil(() => claim.IsInteractable(), "the video to finish", 15f);
            Tap(claim);
            Assert.That(GameObject.Find("Energy Video Overlay"), Is.Null);
            Assert.That(GameObject.Find("HotelButton"), Is.Not.Null);
            var expected = initial + game.OptionalEnergyReward;
            Assert.That(game.Resources.Energy, Is.EqualTo(expected));
            Assert.That(SceneComponent<TextMeshProUGUI>("EnergyText").text, Is.EqualTo(expected.ToString()));
            var save = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            Assert.That(save.Load().Energy, Is.EqualTo(expected));
            claim.onClick.Invoke();
            Assert.That(game.Resources.Energy, Is.EqualTo(expected), "The same video can pay only once.");
            Assert.That(offer.GetComponentInChildren<TextMeshProUGUI>().text, Does.StartWith("Boost"));
        }

        private static void AssertQueueLayoutAtTabletWidths(RectTransform tablet, TextMeshProUGUI hint)
        {
            var originalWidth = tablet.rect.width;
            try
            {
                foreach (var width in new[] { 380f, 480f, 600f })
                {
                    tablet.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(tablet);
                    Canvas.ForceUpdateCanvases();
                    hint.ForceMeshUpdate();
                    Assert.That(hint.isTextOverflowing, Is.False,
                        $"Queue instruction at tablet width {width}, text area {hint.rectTransform.rect.size}.");
                    var hintBounds = ScreenRect(hint.rectTransform, null);
                    var card = hint.GetComponentInParent<Button>();
                    var status = card.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == "Status");
                    var boost = card.GetComponentsInChildren<Button>().Single(button => button.name == "SpeedUpButton");
                    Assert.That(hintBounds.Overlaps(ScreenRect(status.rectTransform, null)), Is.False);
                    Assert.That(hintBounds.Overlaps(ScreenRect((RectTransform)boost.transform, null)), Is.False);
                }
            }
            finally
            {
                tablet.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, originalWidth);
                LayoutRebuilder.ForceRebuildLayoutImmediate(tablet);
                Canvas.ForceUpdateCanvases();
            }
        }

        private static bool TabletShows(ResortEmpire.UI.ResponsiveEdgePanel panel, string copy) =>
            panel.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text == copy);

        private static TextMeshProUGUI WorkerHint(ResortEmpire.UI.ResponsiveEdgePanel panel) =>
            panel.GetComponentsInChildren<TextMeshProUGUI>().FirstOrDefault(label => label.text.Contains("Tap to move a Worker"));

        private static IEnumerator WaitForQueue(ResortGameplayBootstrap game, Func<bool> cueVisible)
        {
            for (var i = 0; i < 120 && !cueVisible(); i++)
            {
                Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                game.AdvanceSimulation(1.1);
                yield return new WaitForSecondsRealtime(.12f);
            }
            Assert.That(cueVisible(), Is.True, "Expected a hint when guests wait at a service that needs attention.");
            Assert.That(game.CurrentWaveSnapshot.Needs.Any(need => need.WaitingQueueLength > 0), Is.True);
        }

        private static bool HasFullDrinksQueue(ResortGameplayBootstrap game) =>
            game.CurrentWaveSnapshot.Needs.Any(need => need.NeedType == NeedType.Drinks
                && need.ActiveServiceCount == need.Capacity && need.WaitingQueueLength > 0);

        private static void StopAutomaticWaveAdvance(ResortGameplayBootstrap game) =>
            typeof(ResortGameplayBootstrap).GetField("advanceSimulation",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(game, false);

        private static IEnumerator TurnOffHints()
        {
            yield return FinishSummerIntroduction();
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Assert.That(GameObject.Find("Wave Needs Hint"), Is.Null);
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            Tap(SceneComponent<Button>("HowToPlayButton"));
            yield return null;
            Tap(SceneComponent<Button>("TurnOffHintsButton"));
            Assert.That(GameObject.Find("TurnOffHintsButton"), Is.Null);
            Tap(SceneComponent<Button>("CloseGuideButton"));
            yield return null;
            Tap(SceneComponent<Button>("BackButton"));
            yield return null;
            Tap(SceneComponent<Button>("ResumeButton"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator WaveTwoLegacySaveOpensWithoutOnboardingAndCanReadTheGuide()
        {
            var config = Economy();
            var slot = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 1));
            using (var old = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(old.TryStartWave(), Is.True);
                old.Waves.Advance(10000d);
                Assert.That(old.TryClaimWaveReward(old.CurrentWaveResult.RewardId), Is.True);
                Assert.That(old.TryContinueAfterResults(), Is.True);
            }
            var legacyJson = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(slot.FilePath),
                @",\s*""Tutorial""\s*:\s*\d+", "");
            File.WriteAllText(slot.FilePath, legacyJson);
            yield return LoadMainMenu();
            Tap(Menu().ContinueButton);
            yield return WaitForGameplay();
            Assert.That(Gameplay().NextWaveForecast.WaveId, Is.EqualTo(2));
            Assert.That(GameObject.Find("Wave Needs Hint"), Is.Null);
            yield return GuideRoundTrip();
        }

        [UnityTest]
        public IEnumerator LearningUiFitsAConstrainedLandscapeSafeAreaWithReadableRaycastableActions()
        {
            Tap(Menu().NewGameButton);
            yield return WaitForGameplay();
            var safeArea = GameObject.Find("ResortLearningUI").transform.Find("Safe Area") as RectTransform;
            safeArea.GetComponent<ScreenSafeAreaFitter>().enabled = false;
            var viewport = (RectTransform)safeArea.parent;
            var usableWidth = Mathf.Min(0.70f, 1280f / viewport.rect.width);
            var leftCutout = (1f - usableWidth) * 0.56f;
            safeArea.anchorMin = new Vector2(leftCutout, 0.09f);
            safeArea.anchorMax = new Vector2(leftCutout + usableWidth, 0.89f);
            yield return null;
            Canvas.ForceUpdateCanvases();

            yield return FinishSummerIntroduction();
            yield return OpenAndCloseForecast();
            yield return WaitUntil(() => GameObject.Find("Tutorial Worker Building Hand") != null, "the Worker cue in a constrained safe area");
            var skip = SceneComponent<Button>("Summer Next Button");
            yield return WaitUntil(() => TopHandler(Centre(skip)) == skip.gameObject, "Summer's Skip button after the transition");
            AssertLearningLayout(safeArea, "Summer Worker Advice", "Summer Next Button");
            var safe = ScreenRect(safeArea, null);
            var hand = ScreenRect(SceneComponent<Image>("Tutorial Worker Building Hand").rectTransform, null);
            Assert.That(safe.Contains(hand.min) && safe.Contains(hand.max), Is.True);
            yield return TapSummerNext();
            yield return WaitUntil(() => GameObject.Find("Start Wave Hand") != null, "the start cue after skipping");
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;
            Tap(SceneComponent<Button>("HowToPlayButton"));
            yield return null;
            for (var page = 0; page < 7; page++)
            {
                AssertLearningLayout(safeArea, "How To Play Guide", "CloseGuideButton", "TurnOffHintsButton");
                if (page == 6) break;
                Tap(SceneComponent<Button>("NextGuidePageButton"));
                yield return null;
            }
            Tap(SceneComponent<Button>("CloseGuideButton"));
        }

        private static void AssertLearningLayout(RectTransform area, string section, params string[] actions)
        {
            var safe = ScreenRect(area, null);
            foreach (var action in actions)
            {
                var button = SceneComponent<Button>(action);
                var rect = ScreenRect((RectTransform)button.transform, null);
                Assert.That(safe.Contains(rect.min) && safe.Contains(rect.max), Is.True, action + " is in the safe area.");
                Assert.That(TopHandler(rect.center), Is.EqualTo(button.gameObject));
                var hitPadding = button.image.raycastPadding;
                Assert.That(rect.height - (hitPadding.y + hitPadding.w) * button.image.canvas.scaleFactor,
                    Is.GreaterThanOrEqualTo(Screen.height * 0.132f), "The hit target spans at least 48 dp on a 360 dp-tall phone.");
            }
            foreach (var label in GameObject.Find(section).GetComponentsInChildren<TextMeshProUGUI>())
            {
                if (string.IsNullOrEmpty(label.text)) continue;
                label.ForceMeshUpdate();
                Assert.That(label.isTextOverflowing, Is.False, label.name + " fits the constrained layout: " + label.text);
            }
        }

        private static IEnumerator GuideRoundTrip()
        {
            var game = Gameplay();
            var previousPhase = game.CurrentPhase;
            yield return FinishSummerIntroduction();
            Tap(SceneComponent<Button>("PauseButton"));
            yield return null;
            Tap(SceneComponent<Button>("SettingsButton"));
            yield return null;

            var phase = game.CurrentPhase;
            var resources = game.Resources;
            var assignments = game.CurrentWorkerAssignments.ToArray();
            var time = game.SimulationTime;
            var milestone = game.Tutorial;
            var waves = game.CompletedWaves;
            Tap(SceneComponent<Button>("HowToPlayButton"));
            yield return null;
            Assert.That(Time.timeScale, Is.Zero);
            var page = SceneComponent<TextMeshProUGUI>("Page title");
            Assert.That(page.text, Is.EqualTo("Your Resort"));
            Assert.That(SceneComponent<Button>("PreviousGuidePageButton").IsInteractable(), Is.False);
            for (var i = 0; i < 6; i++)
            {
                Tap(SceneComponent<Button>("NextGuidePageButton"));
                yield return null;
            }
            Assert.That(page.text, Is.EqualTo("Rewards and Resort Growth"));
            Assert.That(SceneComponent<Button>("NextGuidePageButton").IsInteractable(), Is.False);
            Tap(SceneComponent<Button>("PreviousGuidePageButton"));
            yield return null;
            Assert.That(page.text, Is.EqualTo("Queues and Bottlenecks"));
            Tap(SceneComponent<Button>("CloseGuideButton"));
            yield return null;
            Assert.That(game.SimulationTime, Is.EqualTo(time));
            Assert.That(game.CurrentPhase, Is.EqualTo(phase));
            Assert.That(Time.timeScale, Is.Zero);
            Assert.That(game.Resources, Is.EqualTo(resources));
            Assert.That(game.CurrentWorkerAssignments, Is.EqualTo(assignments));
            Assert.That(game.Tutorial, Is.EqualTo(milestone));
            Assert.That(game.CompletedWaves, Is.EqualTo(waves));
            Tap(SceneComponent<Button>("BackButton"));
            yield return null;
            Tap(SceneComponent<Button>("ResumeButton"));
            Assert.That(game.CurrentPhase, Is.EqualTo(previousPhase));
        }

        private static Button TabletButton() =>
            SceneComponent<TextMeshProUGUI>("ReadyForGuestsText").GetComponentInParent<Button>();

        private static IEnumerator SwipeFromRightEdge(Touchscreen device)
        {
            var start = new Vector2(Screen.width - Mathf.Max(30f, Screen.width * .025f), Screen.height * .45f);
            var end = start - Vector2.right * (Screen.width * .22f);
            InputSystem.QueueStateEvent(device, new TouchState
                { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = start });
            yield return null;
            Assert.That(device.primaryTouch.press.isPressed, Is.True);
            InputSystem.QueueStateEvent(device, new TouchState
                { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = end, delta = end - start });
            yield return null;
            InputSystem.QueueStateEvent(device, new TouchState
                { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = end });
            yield return null;
        }

        [UnityTest]
        public IEnumerator LayoutIsReadableAndTappableOnAndroidLandscapeScreens()
        {
            IgnoreKnownErrors();
            var menu = Menu();
            var canvas = menu.GetComponent<Canvas>();
            var scaler = canvas.GetComponent<CanvasScaler>();
            var artwork = (RectTransform)menu.transform.Find("ResortArrival");
            var dialog = menu.transform.Find("SafeArea/NewGameConfirmation").gameObject;
            var warning = dialog.transform.Find("Dialog/Message").GetComponent<TextMeshProUGUI>();
            warning.text = "Your resort (All 8 waves) will be replaced.\nThis cannot be undone.";
            var messageRow = menu.transform.Find("SafeArea/MenuPanel/MessageRow").gameObject;
            messageRow.SetActive(true);
            messageRow.GetComponentInChildren<TextMeshProUGUI>().text = MainMenuSaves.UnreadableNotice;
            var sizes = new[]
            {
                new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(1920, 1080), new Vector2Int(2340, 1080),
                new Vector2Int(2400, 1080), new Vector2Int(3200, 1440), new Vector2Int(2048, 1536), new Vector2Int(2560, 1600)
            };
            var camera = new GameObject("LayoutCamera").AddComponent<Camera>();
            try
            {
                foreach (var size in sizes)
                foreach (var withDialog in new[] { false, true })
                {
                    dialog.SetActive(withDialog);
                    var texture = new RenderTexture(size.x, size.y, 24);
                    camera.targetTexture = texture;
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = 1;
                    scaler.enabled = false;
                    // The same factor CanvasScaler computes for this screen.
                    var scale = Mathf.Pow(2, Mathf.Lerp(Mathf.Log(size.x / scaler.referenceResolution.x, 2),
                        Mathf.Log(size.y / scaler.referenceResolution.y, 2), scaler.matchWidthOrHeight));
                    canvas.scaleFactor = scale;
                    yield return null;
                    Canvas.ForceUpdateCanvases();

                    var label = size.x + "x" + size.y + (withDialog ? " with dialog" : string.Empty);
                    var artworkBounds = ScreenRect(artwork, camera);
                    Assert.That(artworkBounds.xMin, Is.LessThanOrEqualTo(1f), "Artwork covers the left edge at " + label);
                    Assert.That(artworkBounds.xMax, Is.GreaterThanOrEqualTo(size.x - 1f), "Artwork covers the right edge at " + label);
                    Assert.That(artworkBounds.yMin, Is.LessThanOrEqualTo(1f), "Artwork covers the bottom edge at " + label);
                    Assert.That(artworkBounds.yMax, Is.GreaterThanOrEqualTo(size.y - 1f), "Artwork covers the top edge at " + label);
                    var buttons = withDialog ? new[] { menu.CancelButton, menu.ConfirmButton }
                        : new[] { menu.ContinueButton, menu.NewGameButton, menu.SettingsButton };
                    var rects = new List<Rect>();
                    foreach (var button in buttons)
                    {
                        var rect = ScreenRect((RectTransform)button.transform, camera);
                        if (withDialog)
                            Assert.That(ScreenRect(warning.rectTransform, camera).yMin, Is.GreaterThan(rect.yMax),
                                button.name + " leaves the complete warning visible at " + label);
                        Assert.That(new Rect(0, 0, size.x, size.y).Contains(rect.min) && new Rect(0, 0, size.x, size.y).Contains(rect.max),
                            Is.True, button.name + " is on screen at " + label);
                        // Android asks for 48 dp touch targets. Assume the smallest common density for the shape:
                        // a phone is about 360 dp tall in landscape, a 4:3 or 16:10 tablet about 600 dp.
                        var minimum = 48f * size.y / ((float)size.x / size.y >= 1.7f ? 360f : 600f);
                        Assert.That(rect.height, Is.GreaterThanOrEqualTo(minimum), button.name + " is 48 dp tall at " + label);
                        Assert.That(rect.width, Is.GreaterThanOrEqualTo(minimum), button.name + " is 48 dp wide at " + label);
                        Assert.That(rects.Any(r => r.Overlaps(rect)), Is.False, button.name + " overlaps another button at " + label);
                        rects.Add(rect);
                        var hit = TopHandler(rect.center);
                        Assert.That(hit, Is.EqualTo(button.gameObject), button.name + " receives a tap at its centre at " + label);
                    }

                    if (!withDialog)
                    {
                        Tap(menu.SettingsButton);
                        Assert.That(menu.IsSettingsOpen, Is.True);
                        yield return null;
                        Canvas.ForceUpdateCanvases();
                        foreach (var button in new[] { menu.SaveFilesButton, menu.SettingsCloseButton })
                        {
                            var rect = ScreenRect((RectTransform)button.transform, camera);
                            Assert.That(new Rect(0, 0, size.x, size.y).Contains(rect.min)
                                && new Rect(0, 0, size.x, size.y).Contains(rect.max), Is.True,
                                button.name + " is on screen at " + label);
                            Assert.That(TopHandler(rect.center), Is.EqualTo(button.gameObject),
                                button.name + " receives a tap in Settings at " + label);
                        }
                        Tap(menu.SettingsCloseButton);
                        Assert.That(menu.IsSettingsOpen, Is.False);
                    }

                    foreach (var text in menu.GetComponentsInChildren<TextMeshProUGUI>(false))
                    {
                        if (!text.gameObject.activeInHierarchy || string.IsNullOrEmpty(text.text)) continue;
                        text.ForceMeshUpdate();
                        Assert.That(text.isTextOverflowing, Is.False, text.name + " fits at " + label);
                        Assert.That(text.fontSize * scale, Is.GreaterThanOrEqualTo(size.y * 0.018f), text.name + " is readable at " + label);
                    }
                    camera.targetTexture = null;
                    texture.Release();
                    UnityEngine.Object.Destroy(texture);
                }
            }
            finally
            {
                dialog.SetActive(false);
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                scaler.enabled = true;
                UnityEngine.Object.Destroy(camera.gameObject);
            }
        }

        /// <summary>
        /// The test framework resets this flag per test; <see cref="CollectErrors"/> still fails on any unexpected error.
        /// </summary>
        private static void IgnoreKnownErrors() => LogAssert.ignoreFailingMessages = true;

        private static MainMenuController Menu()
        {
            var menu = UnityEngine.Object.FindAnyObjectByType<MainMenuController>();
            Assert.That(menu, Is.Not.Null, "The Main Menu is not loaded.");
            return menu;
        }

        private static ResortGameplayBootstrap Gameplay()
        {
            var game = UnityEngine.Object.FindAnyObjectByType<ResortGameplayBootstrap>();
            Assert.That(game, Is.Not.Null, "The gameplay scene is not loaded.");
            return game;
        }

        private static T SceneComponent<T>(string objectName) where T : Component
        {
            return SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(sceneRoot => sceneRoot.GetComponentsInChildren<T>())
                .Single(component => component.gameObject.activeInHierarchy && component.name == objectName);
        }

        private static Button MenuButton()
        {
            var menu = UnityEngine.Object.FindAnyObjectByType<ReturnToMainMenuButton>();
            Assert.That(menu, Is.Not.Null, "S1 has no MENU button.");
            return menu.GetComponent<Button>();
        }

        private static ProgressionConfig Economy() =>
            UnityEngine.Object.FindAnyObjectByType<MainMenuController>() != null
                ? UnityEngine.Resources.FindObjectsOfTypeAll<ResortEconomyConfig>().First().CreateRuntimeConfig()
                : throw new InvalidOperationException("Load the Main Menu first.");

        private string Profile(int slot) => new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, slot)).Load().ProfileId;
        private static string ProfileOf(string json) => JsonUtility.FromJson<ProgressionSaveData>(json).ProfileId;

        private void WriteGarbage(int slot)
        {
            var path = SaveSlotStorage.GetSlotPath(root, slot);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "not json");
        }

        private static void Tap(Button button)
        {
            Assert.That(button.gameObject.activeInHierarchy, Is.True, button.name + " is not visible.");
            Assert.That(button.IsInteractable(), Is.True, button.name + " is not interactable.");
            var target = Centre(button);
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = target }, hits);
            Assert.That(TopHandler(target), Is.EqualTo(button.gameObject),
                button.name + " does not receive a tap at its centre. Hits: " + string.Join(", ", hits.Select(hit => hit.gameObject.name)));
            Click(target);
        }

        private static void TapIgnoringResult(Button button) => Click(Centre(button));

        private static void Click(Vector2 position)
        {
            var data = new PointerEventData(EventSystem.current) { position = position, button = PointerEventData.InputButton.Left };
            var handler = TopHandler(position);
            if (handler == null) return;
            data.pointerPress = handler;
            data.pointerClick = handler;
            ExecuteEvents.Execute(handler, data, ExecuteEvents.pointerClickHandler);
        }

        private static GameObject TopHandler(Vector2 position)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
            return hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
        }

        private static Vector2 Centre(Button button)
        {
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return ScreenRect((RectTransform)button.transform, camera).center;
        }

        private static Rect ScreenRect(RectTransform rect, Camera camera)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
            var max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private IEnumerator LoadMainMenu()
        {
            SceneManager.LoadScene(GameSessionNavigator.MainMenuScene);
            yield return WaitForMainMenu();
        }

        private static IEnumerator WaitForMainMenu()
        {
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == GameSessionNavigator.MainMenuScene
                && UnityEngine.Object.FindAnyObjectByType<MainMenuController>() != null && !GameSessionNavigator.IsTransitioning,
                "the Main Menu");
            yield return null;
        }

        private static IEnumerator TapStartWave()
        {
            yield return FinishSummerIntroduction();
            if (GameObject.Find("StartWaveButton") == null && Gameplay().CurrentPhase == GamePhase.AWAITING_WAVE
                && Gameplay().CompletedWaves == 0)
            {
                if (GameObject.Find("Tutorial Forecast Hand") != null) yield return TapSummerNext();
                yield return WaitUntil(() => GameObject.Find("StartWaveButton") != null || GameObject.Find("Summer Worker Advice") != null,
                    "Summer's practice or the wave action");
                if (GameObject.Find("Summer Next Button") != null) yield return TapSummerNext();
            }
            yield return WaitUntil(() => GameObject.Find("StartWaveButton")?.GetComponent<Button>() is { } start
                && TopHandler(Centre(start)) == start.gameObject, "the wave action to receive taps");
            Tap(SceneComponent<Button>("StartWaveButton"));
        }

        private static IEnumerator FinishSummerIntroduction()
        {
            if (Gameplay().CurrentPhase != GamePhase.AWAITING_WAVE || Gameplay().CompletedWaves != 0)
                yield break;
            yield return WaitUntil(() => GameObject.Find("StartWaveButton") != null
                || GameObject.Find("Captain Summer Introduction") != null || GameObject.Find("Summer Worker Advice") != null,
                "the wave action or Summer's dialogue");
            for (var step = 0; step < 2 && GameObject.Find("Summer Next Button") != null
                && GameObject.Find("Tutorial Forecast Hand") == null && GameObject.Find("Summer Worker Advice") == null; step++)
            {
                yield return TapSummerNext();
                yield return null;
            }
        }

        private static IEnumerator TapSummerNext()
        {
            yield return WaitUntil(() => GameObject.Find("Summer Next Button")?.GetComponent<Button>() is Button next
                && next.IsInteractable() && TopHandler(Centre(next)) == next.gameObject,
                "Summer's Next button to receive taps");
            Tap(SceneComponent<Button>("Summer Next Button"));
        }

        private static IEnumerator WaitForGameplay()
        {
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == GameSessionNavigator.GameplayScene
                && !GameSessionNavigator.IsTransitioning, "the gameplay scene");
            yield return null;
        }

        private static IEnumerator WaitUntil(Func<bool> condition, string what, float timeout = LoadTimeout)
        {
            var deadline = Time.realtimeSinceStartup + timeout;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("Timed out waiting for " + what + ".");
                yield return null;
            }
        }

        private void CountGameplayLoads(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == GameSessionNavigator.GameplayScene) gameplayLoads++;
        }

        private void CollectErrors(string message, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (message.StartsWith(AllowedError, StringComparison.Ordinal)) return;
            errors.Add(type + ": " + message + "\n" + stackTrace);
        }
    }
}
