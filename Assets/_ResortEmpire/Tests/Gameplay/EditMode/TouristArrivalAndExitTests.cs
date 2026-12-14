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
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    /// <summary>
    /// Individual tourists in the real Resort scene, Wave 1 then Wave 2 in one session as a player
    /// plays them. A tourist leaves the boat with somewhere to go, so nobody stands idle at a door
    /// waiting for demand that has not released, and a Reception guest comes back out of the front
    /// door instead of appearing beside the palm behind the building.
    /// </summary>
    public sealed class TouristArrivalAndExitTests
    {
        private const float Frame = 0.05f;
        private static readonly BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private GameObject bootstrapObject;
        private ResortGameplayBootstrap bootstrap;
        private GameObject boatObject;
        private BoatArrivalSignal boat;
        private UnityEngine.SceneManagement.Scene scene;
        private TouristVisualSpawner spawner;
        private GuestQueueVisualizer queues;
        private MethodInfo spawnerStep;
        private MethodInfo queueStep;

        [SetUp]
        public void SetUp()
        {
            ResortDebugLevelOverride.Clear();
            bootstrapObject = new GameObject("ArrivalAndExitBootstrap");
            bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            boatObject = new GameObject("BoatArrivalSignal");
            boat = boatObject.AddComponent<BoatArrivalSignal>();
            scene = EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            var nodes = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RectTransform>(true)).ToArray();
            spawner = nodes.Single(node => node.name == "TouristVisuals").GetComponent<TouristVisualSpawner>();
            queues = spawner.GetComponent<GuestQueueVisualizer>();
            Assert.That(Get(spawner, "individualTouristLifecycle"), Is.True, "The Resort scene drives individual tourists.");
            Set(spawner, "gameplayBootstrap", bootstrap);
            Set(spawner, "boatArrivalSignal", boat);
            Set(spawner, "receptionEntryPoint", nodes.Single(node => node.name == "ReceptionEntrancePoint"));
            Set(spawner, "restaurantEntryPoint", nodes.Single(node => node.name == "RestaurantEntrancePoint"));
            Set(spawner, "receptionNavigationObstacle", nodes.FirstOrDefault(node => node.name == "Reception"));
            Set(spawner, "barNavigationObstacle", nodes.FirstOrDefault(node => node.name == "BeachBarSprite"));
            Set(queues, "gameplayBootstrap", bootstrap);
            typeof(TouristVisualSpawner).GetMethod("BindToGameplay", Any).Invoke(spawner, null);
            spawnerStep = typeof(TouristVisualSpawner).GetMethod("Step", Any);
            queueStep = typeof(GuestQueueVisualizer).GetMethod("Step", Any);
        }

        [TearDown]
        public void TearDown()
        {
            if (spawner != null)
                typeof(TouristVisualSpawner).GetMethod("UnbindFromGameplay", Any).Invoke(spawner, null);
            if (queues != null)
                typeof(GuestQueueVisualizer).GetMethod("Unbind", Any).Invoke(queues, null);
            if (scene.IsValid())
                EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(boatObject);
            Object.DestroyImmediate(bootstrapObject);
            ResortDebugLevelOverride.Clear();
        }

        [Test]
        public void TouristsOfWavesOneAndTwoLandWithAVisitAndLeaveReceptionByTheFrontDoor()
        {
            var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
            var save = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWavePreset(config, 1) };
            Assert.That(bootstrap.TryConfigureProgression(config, save), Is.True, bootstrap.ConfigurationDiagnostic);

            foreach (var (wave, tourists) in new[] { (1, 12), (2, 18) })
            {
                Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
                boat.BeginArrival();
                Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
                for (var frame = 0; frame < 40; frame++)
                    Step();
                boat.NotifyArrived();

                var probe = RunWave();

                TestContext.WriteLine($"Wave {wave}: {probe}");
                Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE), $"Wave {wave} finishes.");
                Assert.That(probe.Landed, Has.Count.EqualTo(tourists), $"Every Wave {wave} tourist leaves the boat.");
                Assert.That(probe.LandingStarts[0], Is.LessThanOrEqualTo(Frame), "The first tourist starts at docking.");
                Assert.That(probe.ShortestLandingGap, Is.GreaterThanOrEqualTo(2.5f));
                Assert.That(probe.TransparentArrivals, Is.Empty, $"Wave {wave}: pooled tourists are opaque on arrival.");
                Assert.That(probe.LandedWithoutVisit, Is.Empty,
                    $"Wave {wave}: tourists land with a released visit and do not wait at a door for it.");
                Assert.That(probe.IdleAtPierApproach, Is.LessThanOrEqualTo(1f),
                    $"Wave {wave}: nobody stands idle at a building near the pier before their visit exists.");
                Assert.That(probe.ReceptionExits, Is.Positive, $"Wave {wave} has Reception guests to watch.");
                Assert.That(probe.ExitsBehindReception, Is.Empty,
                    $"Wave {wave}: Reception guests do not reappear at the marker behind the building.");
                Assert.That(probe.ExitsAwayFromDoor, Is.Empty, $"Wave {wave}: Reception guests reappear at its front door.");
                Assert.That(probe.ExitsBehindArtwork, Is.Zero, $"Wave {wave}: guests are drawn in front of the steps.");

                Assert.That(bootstrap.TryClaimWaveReward(bootstrap.CurrentWaveResult.RewardId).Succeeded, Is.True);
                Assert.That(bootstrap.TryContinueAfterResults().Succeeded, Is.True);
                for (var frame = 0; frame < 20; frame++)
                    Step();
            }
        }

        private Probe RunWave()
        {
            var probe = new Probe();
            var spawn = Local((RectTransform)Get(spawner, "spawnPoint"));
            var behind = Local((RectTransform)Get(spawner, "receptionExitPoint"));
            var visible = new Dictionary<int, bool>();
            var phases = new Dictionary<int, TouristVisitPhase>();
            var idle = new Dictionary<int, float>();
            var last = new Dictionary<int, Vector2>();
            for (var time = 0f; time < 900f; time += Frame)
            {
                Step();
                var door = Local((RectTransform)typeof(TouristVisualSpawner).GetMethod("GetReceptionEntryPoint", Any)
                    .Invoke(spawner, null));
                foreach (var routine in ((IList)Get(spawner, "touristRoutines")).Cast<object>())
                {
                    var id = (int)Get(routine, "TouristId");
                    var tourist = (GameObject)Get(routine, "Tourist");
                    var position = (Vector2)Get(routine, "PathPosition");
                    var phase = (TouristVisitPhase)Get(routine, "VisitPhase");
                    var shown = tourist.activeSelf;

                    if (!phases.ContainsKey(id) && phase == TouristVisitPhase.Disembarking)
                    {
                        probe.LandingStarts.Add(time);
                        if (!shown || (tourist.TryGetComponent<CanvasGroup>(out var visibility) && visibility.alpha < 1f))
                            probe.TransparentArrivals.Add(id);
                    }
                    if (phases.TryGetValue(id, out var before) && before == TouristVisitPhase.Disembarking
                        && phase != TouristVisitPhase.Disembarking)
                    {
                        probe.Landed.Add(id);
                        if ((long)Get(routine, "NeedUnitId") == 0)
                            probe.LandedWithoutVisit.Add(id);
                    }
                    phases[id] = phase;

                    // A guest who finished at Reception becomes visible again when leaving.
                    visible.TryGetValue(id, out var wasShown);
                    if (shown && !wasShown && (position - spawn).magnitude > 80f
                        && phase == TouristVisitPhase.InService && (BuildingId)Get(routine, "AssignedBuilding") == BuildingId.Reception)
                    {
                        probe.ReceptionExits++;
                        if ((position - behind).magnitude < 60f)
                            probe.ExitsBehindReception.Add($"{id} at {position}");
                        // Seen after the first walking step of that frame.
                        if ((position - door).magnitude > 10f)
                            probe.ExitsAwayFromDoor.Add($"{id} at {position}, door {door}");
                        if (!(bool)Get(routine, "LeavingReceptionFrontDoor"))
                            probe.ExitsBehindArtwork++;
                    }
                    visible[id] = shown;

                    var still = last.TryGetValue(id, out var previous) && (previous - position).sqrMagnitude < 0.01f;
                    last[id] = position;
                    var waitingForRelease = shown && still && phase == TouristVisitPhase.Traveling
                        && (bool)Get(routine, "AtDestination") && (long)Get(routine, "NeedUnitId") == 0
                        && (position - spawn).magnitude < 120f;
                    idle[id] = waitingForRelease ? (idle.TryGetValue(id, out var seconds) ? seconds + Frame : Frame) : 0f;
                    probe.IdleAtPierApproach = Mathf.Max(probe.IdleAtPierApproach, idle[id]);
                }
                if (bootstrap.CurrentPhase == GamePhase.WAVE_COMPLETE && spawner.ActiveTouristCount == 0)
                    break;
            }
            return probe;
        }

        private void Step()
        {
            bootstrap.AdvanceSimulation(Frame);
            spawnerStep.Invoke(spawner, new object[] { Frame });
            queueStep.Invoke(queues, new object[] { Frame });
        }

        private Vector2 Local(RectTransform point) =>
            ((RectTransform)Get(spawner, "touristContainer")).InverseTransformPoint(point.position);

        private static object Get(object target, string name)
        {
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, Any);
                if (field != null)
                    return field.GetValue(target);
            }
            Assert.Fail($"{target.GetType().Name}.{name} is missing.");
            return null;
        }

        private static void Set(object target, string name, object value) =>
            target.GetType().GetField(name, Any).SetValue(target, value);

        private sealed class Probe
        {
            public readonly HashSet<int> Landed = new HashSet<int>();
            public readonly List<float> LandingStarts = new List<float>();
            public readonly List<int> TransparentArrivals = new List<int>();
            public float ShortestLandingGap => LandingStarts.Zip(LandingStarts.Skip(1), (a, b) => b - a).Min();
            public readonly List<int> LandedWithoutVisit = new List<int>();
            public readonly List<string> ExitsBehindReception = new List<string>();
            public readonly List<string> ExitsAwayFromDoor = new List<string>();
            public int ReceptionExits;
            public int ExitsBehindArtwork;
            public float IdleAtPierApproach;

            public override string ToString() =>
                $"landed {Landed.Count}, landed without a visit [{string.Join(",", LandedWithoutVisit)}], " +
                $"longest idle at a pier-side approach {IdleAtPierApproach:F1}s, Reception exits {ReceptionExits}, " +
                $"behind [{string.Join("; ", ExitsBehindReception)}], away from door [{string.Join("; ", ExitsAwayFromDoor)}], " +
                $"behind artwork {ExitsBehindArtwork}";
        }
    }
}
