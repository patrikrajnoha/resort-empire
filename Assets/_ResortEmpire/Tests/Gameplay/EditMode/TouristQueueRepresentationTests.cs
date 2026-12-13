using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Waves;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    /// <summary>
    /// SCRUM-139: a real FIFO need that waits between scheduled boardings, or during drain, has a
    /// visible representative in its line. Runs the real Resort scene at normal speed: the
    /// simulation and the island visuals advance by the same frame time.
    /// </summary>
    public sealed class TouristQueueRepresentationTests
    {
        private const float Frame = 0.05f;
        // Synchronization runs every 0.25 s; a waiting front unit may be unrepresented briefly
        // while the line advances, but never for a whole stretch between boardings.
        private const double MaxUnrepresentedFrontSeconds = 1d;

        private static readonly BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private GameObject bootstrapObject;
        private ResortGameplayBootstrap bootstrap;
        private GameObject boatSignalObject;
        private BoatArrivalSignal boatArrivalSignal;
        private UnityEngine.SceneManagement.Scene scene;
        private TouristVisualSpawner spawner;
        private GuestQueueVisualizer queues;
        private RectTransform[] nodes;

        [SetUp]
        public void SetUp()
        {
            ResortDebugLevelOverride.Clear();
            OpenResort();
        }

        [TearDown]
        public void TearDown()
        {
            ResortDebugLevelOverride.Clear();
            CloseResort();
        }

        /// <summary>Loads the real Resort scene with a fresh bootstrap and boat, like entering the scene.</summary>
        private void OpenResort()
        {
            bootstrapObject = new GameObject("QueueRepresentationBootstrap");
            bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            boatSignalObject = new GameObject("BoatArrivalSignal");
            boatArrivalSignal = boatSignalObject.AddComponent<BoatArrivalSignal>();

            scene = EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            nodes = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RectTransform>(true)).ToArray();
            spawner = nodes.Single(node => node.name == "TouristVisuals").GetComponent<TouristVisualSpawner>();
            queues = spawner.GetComponent<GuestQueueVisualizer>();
            // These characterize the representative mode used by older active saves.
            Set(spawner, "individualTouristLifecycle", false);
            Set(spawner, "gameplayBootstrap", bootstrap);
            Set(spawner, "boatArrivalSignal", boatArrivalSignal);
            Set(spawner, "receptionEntryPoint", nodes.Single(node => node.name == "ReceptionEntrancePoint"));
            Set(spawner, "restaurantEntryPoint", nodes.Single(node => node.name == "RestaurantEntrancePoint"));
            Set(spawner, "receptionNavigationObstacle", nodes.FirstOrDefault(node => node.name == "Reception"));
            Set(spawner, "barNavigationObstacle", nodes.FirstOrDefault(node => node.name == "BeachBarSprite"));
            Set(queues, "gameplayBootstrap", bootstrap);
            typeof(TouristVisualSpawner).GetMethod("BindToGameplay", Any).Invoke(spawner, null);
        }

        private void CloseResort()
        {
            if (spawner != null)
                typeof(TouristVisualSpawner).GetMethod("UnbindFromGameplay", Any).Invoke(spawner, null);
            if (queues != null)
                typeof(GuestQueueVisualizer).GetMethod("Unbind", Any).Invoke(queues, null);
            if (scene.IsValid())
                EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(boatSignalObject);
            Object.DestroyImmediate(bootstrapObject);
            spawner = null;
            queues = null;
        }

        [Test]
        public void Wave1UnstaffedBeachBarFrontOfLineIsRepresentedBetweenBoardings()
        {
            var config = LoadConfig();
            Assert.That(config.InitialWorkers, Has.No.Member(BuildingId.BeachBar), "Wave 1 starts with the Beach Bar unstaffed.");
            Configure(config, ResortProgressionRuntime.CreateDebugWavePreset(config, 1));
            StartWave();

            var probe = RunWave(maxSeconds: 400f);

            TestContext.WriteLine(probe.Report());
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            Assert.That(probe.FrontWaits(BuildingId.BeachBar), Is.GreaterThan(0), "The unstaffed Beach Bar forms a real line.");
            probe.AssertInvariants(visualGuests: 12);
        }

        [Test]
        public void GuestsWaitingInARealLineCheckTheirPhoneAndTakePhotos()
        {
            var config = LoadConfig();
            config.InitialCoins = 100;
            // Wave 8 forms long real lines, so guests stand in them long enough to pass the time.
            Configure(config, ResortProgressionRuntime.CreateDebugWavePreset(config, 8));
            StartWave();

            var propsWhileWaiting = new HashSet<string>();
            var propsWhileWalking = 0;
            var waitingFrames = 0;
            var missingView = 0;
            var maxPropTime = 0f;
            for (var time = 0f; time < 120f && bootstrap.CurrentPhase != GamePhase.WAVE_COMPLETE; time += Frame)
            {
                bootstrap.AdvanceSimulation(Frame);
                Step();
                foreach (var routine in Routines())
                {
                    if (Flag(routine, "WaitingForService") && Flag(routine, "AtDestination"))
                    {
                        waitingFrames++;
                        if (Get(routine, "ActivityView") == null) missingView++;
                        maxPropTime = Mathf.Max(maxPropTime, (float)Get(routine, "WaitingPropTime"));
                    }
                    var prop = ((GameObject)Get(routine, "Tourist")).transform.Find("TouristProp")?.GetComponent<UnityEngine.UI.Image>();
                    if (prop == null || !prop.enabled || prop.sprite == null) continue;
                    if (Flag(routine, "WaitingForService") && Flag(routine, "AtDestination"))
                        propsWhileWaiting.Add(prop.sprite.name);
                    else if (!Flag(routine, "AtDestination") && prop.sprite.name != "tourist-drink")
                        propsWhileWalking++;
                }
            }

            var diagnostics = $"waiting frames {waitingFrames}, without view {missingView}, longest prop time {maxPropTime:0.00}";
            Assert.That(propsWhileWaiting, Has.Member("tourist-phone"), "Waiting guests check their phone. " + diagnostics);
            Assert.That(propsWhileWaiting, Has.Member("tourist-camera"), "Waiting guests take photos.");
            Assert.That(propsWhileWalking, Is.Zero, "Props are put away while walking.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Wave8DrainKeepsRealQueuesRepresentedWithoutExtraBoardings(bool purchaseOptionalBuildings)
        {
            var config = LoadConfig();
            config.InitialCoins = 100;
            Configure(config, ResortProgressionRuntime.CreateDebugWavePreset(config, 8));
            if (purchaseOptionalBuildings)
            {
                Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                Assert.That(bootstrap.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.True);
            }
            RenderOwnedBuildings();
            StartWave();

            var probe = RunWave(maxSeconds: 900f);

            TestContext.WriteLine(probe.Report());
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE), "Every arrived need finishes service.");
            Assert.That(probe.DrainFrontWaits, Is.GreaterThan(0), "Wave 8 drains real queues after the last boarding.");
            probe.AssertInvariants(visualGuests: 52);

            var rewardId = bootstrap.CurrentWaveResult.RewardId;
            Assert.That(bootstrap.TryClaimWaveReward(rewardId).Succeeded, Is.True);
            Assert.That(bootstrap.TryClaimWaveReward(rewardId).Succeeded, Is.False, "The reward is claimed once.");
        }

        [Test]
        public void Wave2SuddenRushAndWorkerTransferKeepTheFrontGuestUntilAdmission()
        {
            var config = LoadConfig();
            Configure(config, ResortProgressionRuntime.CreateDebugWavePreset(config, 2));
            StartWave();

            var probe = new QueueProbe(this);
            var sawRush = false;
            long front = 0;
            var frontInstance = 0;
            var admitted = false;
            for (var time = 0f; time < 600f && bootstrap.CurrentPhase != GamePhase.WAVE_COMPLETE; time += Frame)
            {
                bootstrap.AdvanceSimulation(Frame);
                Step();
                probe.Observe(Frame);
                sawRush |= bootstrap.CurrentSuddenRush.EventId != null;

                if (front == 0 && sawRush)
                {
                    var bar = BeachBarFront();
                    if (bar != null)
                    {
                        // Move a Worker to the unstaffed Beach Bar while its line is waiting.
                        front = UnitId(bar);
                        frontInstance = Instance(bar);
                        Assert.That(bootstrap.TryReassignWorker(BuildingId.Restaurant, BuildingId.BeachBar).Succeeded, Is.True);
                        Step();
                        Assert.That(Flag(bar, "WaitingForService") && UnitId(bar) == front, Is.True,
                            "Moving the Worker keeps the guest waiting until service admits the unit.");
                    }
                }
                else if (front != 0 && !admitted)
                {
                    var guest = Routines().FirstOrDefault(routine => UnitId(routine) == front);
                    if (guest != null && !Flag(guest, "WaitingForService"))
                    {
                        admitted = true;
                        Assert.That(Instance(guest), Is.EqualTo(frontInstance), "The front guest walks into its own seat.");
                    }
                }
            }

            TestContext.WriteLine(probe.Report());
            Assert.That(sawRush, Is.True, "Wave 2 has its Sudden Rush.");
            Assert.That(front, Is.Not.Zero, "The Beach Bar line formed after the rush began.");
            Assert.That(admitted, Is.True);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            probe.AssertInvariants(visualGuests: 18);
        }

        [Test]
        public void PauseAndAppBackgroundFreezeGuestsDuringArrivalsAndDrain()
        {
            var config = LoadConfig();
            config.InitialCoins = 100;
            Configure(config, ResortProgressionRuntime.CreateDebugWavePreset(config, 8));
            StartWave();
            var probe = new QueueProbe(this);

            RunUntil(probe, snapshot => snapshot.ArrivalElapsed >= 40d);
            AssertFrozenWhilePaused(() => bootstrap.TryPauseWave().Succeeded, () => bootstrap.TryResumeWave().Succeeded);

            RunUntil(probe, snapshot => snapshot.ArrivalElapsed >= snapshot.ArrivalDuration && snapshot.WaitingQueueLength > 0);
            AssertFrozenWhilePaused(() => SetApplicationPaused(true), () => SetApplicationPaused(false));

            RunUntil(probe, _ => false);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            probe.AssertInvariants(visualGuests: 52);
        }

        [TestCase(40d)]
        [TestCase(-1d)] // During drain, after all 52 boardings.
        public void ContinueAndResumeWaveRestoresWaitingAndSeatedGuestsInPlace(double saveAt)
        {
            var config = LoadConfig();
            config.InitialCoins = 100;
            var save = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWavePreset(config, 8) };
            Assert.That(bootstrap.TryConfigureProgression(config, save), Is.True);
            StartWave();
            var probe = new QueueProbe(this);
            RunUntil(probe, snapshot => saveAt >= 0d ? snapshot.ArrivalElapsed >= saveAt
                : snapshot.ArrivalElapsed >= snapshot.ArrivalDuration && snapshot.WaitingQueueLength >= 3);
            var before = ReadLiveSnapshot();
            var boardedBefore = (int)Get(spawner, "scriptedVisitorsArrived");
            Assert.That(bootstrap.TrySaveProgress().Succeeded, Is.True);

            // Continue loads the Resort scene again from the saved checkpoint.
            CloseResort();
            OpenResort();
            Assert.That(bootstrap.TryConfigureProgression(config, save), Is.True);
            Assert.That(bootstrap.IsAwaitingWaveResume, Is.True);
            Step();
            Assert.That(Routines(), Is.Empty, "Nobody is shown before Resume Wave.");

            Assert.That(bootstrap.TryResumeWave().Succeeded, Is.True);
            Step();
            Assert.That(Routines(), Is.Empty, "Docking gates the first boarding.");
            boatArrivalSignal.NotifyArrived(false);
            Step();

            var restored = Routines();
            var live = ReadLiveSnapshot();
            Assert.That(live.WaitingQueueLength, Is.EqualTo(before.WaitingQueueLength));
            Assert.That(live.ActiveServiceCount, Is.EqualTo(before.ActiveServiceCount));
            Assert.That(restored, Is.Not.Empty);
            Assert.That(restored.All(routine => Flag(routine, "AtDestination") && UnitId(routine) > 0), Is.True,
                "Waiting and seated guests appear in place; nobody walks from the boat.");
            Assert.That(restored.Select(UnitId), Is.Unique);
            var waitingIds = live.Needs.SelectMany(flow => flow.WaitingUnitIds).ToList();
            foreach (var routine in restored.Where(routine => Flag(routine, "WaitingForService")))
                Assert.That(waitingIds, Has.Member(UnitId(routine)));
            Assert.That(restored.Count(routine => Flag(routine, "WaitingForService")), Is.GreaterThan(0),
                "The restored real line is represented.");
            // The restored counter follows the saved schedule: boardings already due are not replayed,
            // and the next sync never adds one for them.
            Assert.That((int)Get(spawner, "scriptedVisitorsArrived"), Is.EqualTo(ScheduledBoardings(before)),
                "Completed boardings are not replayed.");
            Assert.That(ScheduledBoardings(before), Is.InRange(boardedBefore, boardedBefore + 1));

            var resumed = new QueueProbe(this);
            RunUntil(resumed, _ => false);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            resumed.AssertInvariants(visualGuests: 52, fromBoarded: ScheduledBoardings(before));
        }

        private void RunUntil(QueueProbe probe, System.Func<WaveSnapshot, bool> done, float maxSeconds = 900f)
        {
            for (var time = 0f; time < maxSeconds && bootstrap.CurrentPhase != GamePhase.WAVE_COMPLETE; time += Frame)
            {
                bootstrap.AdvanceSimulation(Frame);
                Step();
                probe.Observe(Frame);
                if (done(ReadLiveSnapshot()))
                    return;
            }
        }

        private void AssertFrozenWhilePaused(System.Func<bool> pause, System.Func<bool> resume)
        {
            var ids = Routines().Select(routine => (UnitId(routine), Instance(routine))).ToList();
            var positions = Routines().Select(routine => ((RectTransform)((GameObject)Get(routine, "Tourist")).transform).anchoredPosition).ToList();
            var boarded = (int)Get(spawner, "scriptedVisitorsArrived");
            Assert.That(ids.Count, Is.GreaterThan(0));
            Assert.That(pause(), Is.True);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_PAUSED));
            for (var frame = 0; frame < 60; frame++)
            {
                bootstrap.AdvanceSimulation(Frame);
                Step();
            }

            Assert.That(Routines().Select(routine => (UnitId(routine), Instance(routine))), Is.EqualTo(ids), "Pause neither adds nor removes guests.");
            Assert.That(Routines().Select(routine => ((RectTransform)((GameObject)Get(routine, "Tourist")).transform).anchoredPosition),
                Is.EqualTo(positions), "Guests freeze in place.");
            Assert.That((int)Get(spawner, "scriptedVisitorsArrived"), Is.EqualTo(boarded));
            Assert.That(resume(), Is.True);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
        }

        private bool SetApplicationPaused(bool paused)
        {
            typeof(ResortGameplayBootstrap).GetMethod("OnApplicationPause", Any).Invoke(bootstrap, new object[] { paused });
            return true;
        }

        private object BeachBarFront()
        {
            var snapshot = ReadLiveSnapshot();
            foreach (var flow in snapshot.Needs)
            {
                if (flow.BuildingId != BuildingId.BeachBar || flow.WaitingUnitIds.Count == 0 || flow.ActiveServiceCount < flow.Capacity)
                    continue;
                var front = flow.WaitingUnitIds[0];
                return Routines().FirstOrDefault(routine => UnitId(routine) == front && Flag(routine, "WaitingForService")
                    && Flag(routine, "AtDestination"));
            }

            return null;
        }

        private static long UnitId(object routine) => (long)Get(routine, "NeedUnitId");
        private static bool Flag(object routine, string field) => (bool)Get(routine, field);
        private static int Instance(object routine) => ((GameObject)Get(routine, "Tourist")).GetInstanceID();

        private QueueProbe RunWave(float maxSeconds)
        {
            var probe = new QueueProbe(this);
            for (var time = 0f; time < maxSeconds && bootstrap.CurrentPhase != GamePhase.WAVE_COMPLETE; time += Frame)
            {
                bootstrap.AdvanceSimulation(Frame);
                Step();
                probe.Observe(Frame);
            }

            return probe;
        }

        private void StartWave()
        {
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            boatArrivalSignal.NotifyArrived();
        }

        private void Step()
        {
            typeof(TouristVisualSpawner).GetMethod("Step", Any).Invoke(spawner, new object[] { Frame });
            typeof(GuestQueueVisualizer).GetMethod("Step", Any).Invoke(queues, new object[] { Frame });
        }

        private static ProgressionConfig LoadConfig() =>
            AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>("Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset")
                .CreateRuntimeConfig();

        private void Configure(ProgressionConfig config, ProgressionSaveData preset)
        {
            Assert.That(bootstrap.TryConfigureProgression(config, new TestProgressionPersistence { Data = preset }), Is.True);
        }

        private void RenderOwnedBuildings()
        {
            var presenter = nodes.SelectMany(node => node.GetComponents<MonoBehaviour>())
                .Single(component => component != null && component.GetType().Name == "ResortIslandPresenter");
            Set(presenter, "gameplay", bootstrap);
            presenter.GetType().GetMethod("Render", Any).Invoke(presenter, new object[] { bootstrap.Buildings });
        }

        private WaveSnapshot ReadLiveSnapshot() =>
            (WaveSnapshot)typeof(ResortGameplayBootstrap).GetMethod("ReadTouristWaveSnapshot", Any).Invoke(bootstrap, null);

        private bool HasQueueSlot(WaveSnapshot snapshot, BuildingId building, int rank)
        {
            var arguments = new object[] { snapshot, building, rank, null };
            return (bool)typeof(GuestQueueVisualizer).GetMethod("TryGetScriptedQueueSlot", Any).Invoke(queues, arguments);
        }

        /// <summary>Seats the island can show for a building (art seats; hidden buildings follow the simulation).</summary>
        private int ShowableSeats(BuildingId building)
        {
            var destination = (int)typeof(TouristVisualSpawner).GetMethod("ToDestinationIndex", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { building });
            var art = (int)typeof(TouristVisualSpawner).GetMethod("GetVisualCapacity", Any).Invoke(spawner, new object[] { destination });
            var representable = typeof(TouristVisualSpawner).GetField("representableSeats", Any)?.GetValue(spawner) as int[];
            return representable == null ? art : Mathf.Max(art, representable[(int)building]);
        }

        private List<object> Routines() =>
            ((IList)Get(spawner, "touristRoutines")).Cast<object>().Where(routine => !(bool)Get(routine, "Completed")).ToList();

        private static object Get(object target, string field) => target.GetType().GetField(field, Any).GetValue(target);

        private static void Set(object target, string field, object value)
        {
            var info = target.GetType().GetField(field, Any);
            Assert.That(info, Is.Not.Null, field);
            info.SetValue(target, value);
        }

        private static int ScheduledBoardings(WaveSnapshot snapshot) =>
            snapshot.ArrivalElapsed >= snapshot.ArrivalDuration ? snapshot.VisualGuestCount
                : 1 + (int)System.Math.Floor(snapshot.ArrivalElapsed * (snapshot.VisualGuestCount - 1) / snapshot.ArrivalDuration);

        /// <summary>Records the evidence the review asked for and checks the presentation invariants each frame.</summary>
        private sealed class QueueProbe
        {
            private readonly TouristQueueRepresentationTests owner;
            private readonly Dictionary<BuildingId, double> unrepresentedFront = new Dictionary<BuildingId, double>();
            private readonly Dictionary<BuildingId, int> frontWaits = new Dictionary<BuildingId, int>();
            private readonly Dictionary<long, int> waitingInstance = new Dictionary<long, int>();
            private readonly List<string> violations = new List<string>();
            private readonly StringBuilder timeline = new StringBuilder();
            private double longestGap;
            private readonly Dictionary<BuildingId, double> unrepresentedService = new Dictionary<BuildingId, double>();
            private double longestServiceGap;
            private string longestServiceGapEvidence = "none";
            private string longestGapEvidence = "none";
            private int lastBoarded;
            private int maxBoarded;
            private int boardingRegressions;
            private int identityChanges;
            private readonly List<string> identityEvidence = new List<string>();
            private int admittedWithSameInstance;
            private int lastLoggedSecond = -1;

            public QueueProbe(TouristQueueRepresentationTests owner)
            {
                this.owner = owner;
            }

            public int DrainFrontWaits { get; private set; }

            public int FrontWaits(BuildingId building) => frontWaits.TryGetValue(building, out var count) ? count : 0;

            public void Observe(float deltaTime)
            {
                var snapshot = owner.ReadLiveSnapshot();
                if (snapshot == null || snapshot.WaveId <= 0)
                    return;

                var routines = owner.Routines();
                var boarded = (int)Get(owner.spawner, "scriptedVisitorsArrived");
                var due = ScheduledBoardings(snapshot);
                if (boarded > due)
                    violations.Add($"t={snapshot.ArrivalElapsed:0.00}: boarded {boarded} > due {due}");
                if (boarded < lastBoarded)
                    boardingRegressions++;
                lastBoarded = boarded;
                maxBoarded = Mathf.Max(maxBoarded, boarded);
                if (routines.Count > Mathf.Max(boarded, 0))
                    violations.Add($"t={snapshot.ArrivalElapsed:0.00}: {routines.Count} figures on the island but only {boarded} boarded");

                var bound = routines.Select(UnitId).Where(id => id > 0).ToList();
                if (bound.Count != bound.Distinct().Count())
                    violations.Add($"t={snapshot.ArrivalElapsed:0.00}: duplicate NeedUnitId bindings {string.Join(",", bound)}");
                var queueTargets = routines.Where(r => (bool)Get(r, "WaitingForService"))
                    .Select(r => ((List<Vector2>)Get(r, "Route")).LastOrDefault()).ToList();
                for (var i = 0; i < queueTargets.Count; i++)
                    for (var j = i + 1; j < queueTargets.Count; j++)
                        if ((queueTargets[i] - queueTargets[j]).sqrMagnitude < 1f)
                            violations.Add($"t={snapshot.ArrivalElapsed:0.00}: two waiting figures share one queue slot");

                // Track visual identity from waiting to admission.
                foreach (var routine in routines)
                {
                    var id = UnitId(routine);
                    if (id <= 0) continue;
                    var instance = ((GameObject)Get(routine, "Tourist")).GetInstanceID();
                    if ((bool)Get(routine, "WaitingForService"))
                    {
                        if (waitingInstance.TryGetValue(id, out var previous) && previous != instance)
                        {
                            identityChanges++;
                            identityEvidence.Add($"t={snapshot.ArrivalElapsed:0.00} waiting unit {id} at {Get(routine, "AssignedBuilding")} moved from {previous} to {instance}");
                        }
                        waitingInstance[id] = instance;
                    }
                    else if (waitingInstance.TryGetValue(id, out var queued))
                    {
                        if (queued == instance) admittedWithSameInstance++;
                        else
                        {
                            identityChanges++;
                            identityEvidence.Add($"t={snapshot.ArrivalElapsed:0.00} unit {id} at {Get(routine, "AssignedBuilding")} admitted as {instance}, waited as {queued}");
                        }
                        waitingInstance.Remove(id);
                    }
                }

                var capacityAvailable = routines.Count < boarded
                    || routines.Any(r => (bool)Get(r, "Leaving") && !(bool)Get(r, "DepartureFeedbackAssigned"));
                foreach (var flow in snapshot.Needs)
                {
                    // Markers show the simulation's guests in service; the island shows as many as its art can seat.
                    var serviceShown = routines.Count(r => UnitId(r) > 0 && !(bool)Get(r, "WaitingForService")
                        && !(bool)Get(r, "Leaving") && (BuildingId)Get(r, "AssignedBuilding") == flow.BuildingId);
                    var serviceExpected = Mathf.Min(flow.ActiveServiceCount, owner.ShowableSeats(flow.BuildingId));
                    if (serviceShown >= serviceExpected || !capacityAvailable)
                        unrepresentedService[flow.BuildingId] = 0d;
                    else
                    {
                        var serviceGap = (unrepresentedService.TryGetValue(flow.BuildingId, out var open) ? open : 0d) + deltaTime;
                        unrepresentedService[flow.BuildingId] = serviceGap;
                        if (serviceGap > longestServiceGap)
                        {
                            longestServiceGap = serviceGap;
                            longestServiceGapEvidence = $"{flow.BuildingId}: in service {flow.ActiveServiceCount}, showable {serviceExpected}, shown {serviceShown}; "
                                + Describe(snapshot, flow, boarded, due, routines);
                        }
                    }
                }

                foreach (var flow in snapshot.Needs)
                {
                    var building = flow.BuildingId;
                    if (flow.WaitingUnitIds.Count == 0 || !owner.HasQueueSlot(snapshot, building, 0))
                    {
                        unrepresentedFront[building] = 0d;
                        continue;
                    }

                    frontWaits[building] = FrontWaits(building) + 1;
                    if (boarded >= snapshot.VisualGuestCount)
                        DrainFrontWaits++;
                    var front = flow.WaitingUnitIds[0];
                    var represented = bound.Contains(front);
                    if (represented || !capacityAvailable)
                    {
                        unrepresentedFront[building] = 0d;
                        continue;
                    }

                    var gap = (unrepresentedFront.TryGetValue(building, out var current) ? current : 0d) + deltaTime;
                    unrepresentedFront[building] = gap;
                    if (gap > longestGap)
                    {
                        longestGap = gap;
                        longestGapEvidence = Describe(snapshot, flow, boarded, due, routines);
                    }
                }

                var second = (int)snapshot.ArrivalElapsed;
                if (second % 5 == 0 && second != lastLoggedSecond)
                {
                    lastLoggedSecond = second;
                    timeline.AppendLine(Describe(snapshot, null, boarded, due, routines));
                }
            }

            public void AssertInvariants(int visualGuests, int fromBoarded = 0)
            {
                Assert.That(violations, Is.Empty, string.Join("\n", violations.Take(10)));
                Assert.That(longestServiceGap, Is.LessThanOrEqualTo(MaxUnrepresentedFrontSeconds),
                    "Guests in service are shown (up to the seats the art can show) whenever a figure is free.\n" + longestServiceGapEvidence);
                Assert.That(longestGap, Is.LessThanOrEqualTo(MaxUnrepresentedFrontSeconds),
                    "A real front-of-line unit with a reachable slot and a free figure must be represented.\n" + longestGapEvidence);
                Assert.That(boardingRegressions, Is.Zero, "The pier counter never goes back.");
                Assert.That(maxBoarded, Is.EqualTo(visualGuests), "Exactly the scheduled visitors board; queue assignment adds none.");
                Assert.That(identityChanges, Is.Zero, "A waiting NeedUnitId keeps the same visual instance into its seat.\n"
                    + string.Join("\n", identityEvidence.Take(8)));
                if (fromBoarded < visualGuests || DrainFrontWaits > 0)
                    Assert.That(admittedWithSameInstance, Is.GreaterThan(0), "Some represented queue guests step into service.");
            }

            public string Report() =>
                $"longest unrepresented front gap {longestGap:0.00}s; evidence: {longestGapEvidence}\n"
                + $"longest unshown service gap {longestServiceGap:0.00}s; evidence: {longestServiceGapEvidence}\n"
                + $"boarded {maxBoarded}; identity changes {identityChanges}; admitted with same instance {admittedWithSameInstance}; "
                + $"drain front observations {DrainFrontWaits}\n" + timeline;

            private string Describe(WaveSnapshot snapshot, NeedFlowSnapshot? focus, int boarded, int due, List<object> routines)
            {
                var text = new StringBuilder();
                text.Append($"ArrivalElapsed={snapshot.ArrivalElapsed:0.000} due={due} boarded={boarded}/{snapshot.VisualGuestCount} figures={routines.Count}");
                foreach (var flow in snapshot.Needs)
                {
                    if (focus.HasValue && flow.BuildingId != focus.Value.BuildingId) continue;
                    var slots = 0;
                    while (slots < 12 && owner.HasQueueSlot(snapshot, flow.BuildingId, slots)) slots++;
                    var figures = routines.Where(r => UnitId(r) > 0 && (BuildingId)Get(r, "AssignedBuilding") == flow.BuildingId)
                        .Select(r => $"{UnitId(r)}:{((GameObject)Get(r, "Tourist")).GetInstanceID()}{((bool)Get(r, "WaitingForService") ? "w" : "s")}");
                    text.Append($" | {flow.BuildingId}: waiting={flow.WaitingQueueLength} occupied={flow.ActiveServiceCount}/{flow.Capacity}"
                        + $" slots={slots} fifo=[{string.Join(",", flow.WaitingUnitIds.Take(6))}] figures=[{string.Join(",", figures)}]");
                }

                return text.ToString();
            }

            private static long UnitId(object routine) => (long)Get(routine, "NeedUnitId");
        }
    }
}
