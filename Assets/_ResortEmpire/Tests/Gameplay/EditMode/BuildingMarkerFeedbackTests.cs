using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class BuildingMarkerFeedbackTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject root;
        private ResortGameplayBootstrap game;
        private TestProgressionPersistence save;
        private Component home;
        private Component needs;
        private Button marker;
        private TextMeshProUGUI occupancy;
        private TextMeshProUGUI workers;
        private RectTransform badge;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Building marker test");
            game = root.AddComponent<ResortGameplayBootstrap>();
            save = new TestProgressionPersistence();
            Assert.That(game.TryConfigureProgression(EconomyTestFixtures.Config(coins: 1000), save), Is.True);
            home = root.AddComponent(UiType("HomeIslandPresenter"));
            needs = root.AddComponent(UiType("WaveNeedsPresenter"));
            var middle = new GameObject("Middle", typeof(RectTransform)).transform;
            middle.SetParent(root.transform, false);
            var markers = new Button[3];
            for (var i = 0; i < markers.Length; i++)
            {
                var obj = new GameObject("Marker " + i, typeof(RectTransform), typeof(Image), typeof(Button));
                obj.transform.SetParent(middle, false);
                markers[i] = obj.GetComponent<Button>();
                markers[i].targetGraphic = obj.GetComponent<Image>();
                var text = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                text.transform.SetParent(obj.transform, false);
            }
            marker = markers[(int)BuildingId.BeachBar];
            occupancy = marker.GetComponentInChildren<TextMeshProUGUI>();
            Set(home, "gameplay", game);
            Set(home, "buildingMarkers", markers);
            Call(home, "InitializeBuildingIndicators");
            // Drive the same subscription as OnEnable without using an open scene's tablet.
            Set(home, "waveNeeds", needs);
            game.WorkerAssignmentChanged += change => Call(home, "HandleWorkerAssignmentChanged", change);
            Call(home, "RefreshBuildingIndicators");
            badge = (RectTransform)marker.transform.Find("Worker Badge Footprint/Worker Badge");
            workers = badge.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        [Test]
        public void ShowsActualOccupancyCapacityAndStaffingAndOnlyPulsesAfterTransfer()
        {
            Assert.That(occupancy.text, Is.EqualTo("0/3"));
            Assert.That(workers.text, Is.EqualTo("0"));
            Assert.That(game.TryReassignWorker(BuildingId.BeachBar, BuildingId.Reception).Succeeded, Is.False);
            Tick(.1f);
            Assert.That(badge.localScale.x, Is.EqualTo(1f));

            var originalScale = marker.transform.localScale;
            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Assert.That(workers.text, Is.EqualTo("1"));
            Tick(.1f);
            Assert.That(badge.localScale.x, Is.EqualTo(1.28f).Within(.001f));
            Assert.That(marker.transform.localScale, Is.EqualTo(originalScale));

            // A second valid transfer to the same building starts from its current scale.
            Assert.That(game.TryReassignWorker(BuildingId.BeachBar, BuildingId.Reception).Succeeded, Is.True);
            Assert.That(game.TryReassignWorker(BuildingId.Restaurant, BuildingId.BeachBar).Succeeded, Is.True);
            Tick(.1f);
            Assert.That(badge.localScale.x, Is.EqualTo(1.28f).Within(.001f));
            Tick(.43f);
            Assert.That(badge.localScale.x, Is.EqualTo(1f).Within(.001f));

            Assert.That(game.TryUpgradeBuilding(BuildingId.BeachBar).Succeeded, Is.True);
            Call(home, "RefreshBuildingIndicators");
            Assert.That(occupancy.text, Is.EqualTo("0/5"));
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(3d);
            var tracker = new WaveNeedStatusTracker();
            Sample(tracker, 1, 0, true, 0, 5);
            Assert.That(occupancy.text, Is.EqualTo("1/5"));
        }

        [Test]
        public void WorkerMoveShowsBothBuildingFeedbacksAndFinishesAfterTheRise()
        {
            var destination = marker.transform.Find("Worker Assignment Feedback") as RectTransform;
            var source = root.transform.Find("Middle/Marker 0/Worker Assignment Feedback") as RectTransform;
            Assert.That(destination, Is.Not.Null);
            Assert.That(source, Is.Not.Null);
            Assert.That(destination.gameObject.activeSelf, Is.False);
            Assert.That(source.gameObject.activeSelf, Is.False);

            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Assert.That(destination.GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("+1"));
            Assert.That(source.GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("-1"));
            Assert.That(destination.GetComponentsInChildren<Image>(), Is.Empty);
            Assert.That(source.GetComponentsInChildren<Image>(), Is.Empty);
            Assert.That(destination.gameObject.activeSelf, Is.True);
            Assert.That(source.gameObject.activeSelf, Is.True);
            Assert.That(destination.GetComponent<CanvasGroup>().blocksRaycasts, Is.False);

            var startY = destination.anchoredPosition.y;
            TickFeedback(.4f);
            Assert.That(destination.anchoredPosition.y, Is.GreaterThan(startY));
            Assert.That(destination.GetComponent<CanvasGroup>().alpha, Is.LessThan(1f));
            TickFeedback(.8f);
            Assert.That(destination.gameObject.activeSelf, Is.False);
            Assert.That(source.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void WorkerMoveWaitsForAllocationWindowToClose()
        {
            var navigation = root.AddComponent<ResortUiStateCoordinator>();
            var window = new GameObject("Worker allocation");
            window.transform.SetParent(root.transform, false);
            Set(navigation, "workerAllocationWindow", window);
            Set(home, "navigation", navigation);

            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            var feedback = marker.transform.Find("Worker Assignment Feedback");
            Assert.That(feedback.gameObject.activeSelf, Is.False);

            window.SetActive(false);
            Call(home, "Update");
            Assert.That(feedback.gameObject.activeSelf, Is.True);
        }

        [Test]
        public void BottleneckPulsesOnlyTheMarkerFaceAndRecoveryRestoresItsScale()
        {
            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(3d);
            var tracker = new WaveNeedStatusTracker();
            Sample(tracker, 3, 0, true, 0);
            Assert.That(occupancy.text, Is.EqualTo("3/3"));
            Assert.That(Status(), Is.EqualTo("Full"));
            var face = (RectTransform)marker.transform.Find("Building Marker Face");
            Assert.That(face, Is.Not.Null);
            Assert.That(marker.targetGraphic.transform, Is.SameAs(face));
            var rim = face.GetComponent<Outline>();
            var steady = rim.effectColor;
            var faceCenter = face.position;
            var markerScale = marker.transform.localScale;
            var markerPosition = ((RectTransform)marker.transform).anchoredPosition;
            var labelScale = occupancy.transform.lossyScale;
            var labelPosition = occupancy.transform.position;
            Tick(.5f);
            Assert.That(face.localScale, Is.EqualTo(Vector3.one));
            Assert.That(rim.effectColor, Is.EqualTo(steady));

            Assert.That(game.TryReassignWorker(BuildingId.BeachBar, BuildingId.Reception).Succeeded, Is.True);
            Sample(tracker, 3, 3, false, 1);
            Sample(tracker, 3, 4, false, 3);
            Sample(tracker, 3, 6, false, 6);
            Assert.That(Status(), Is.EqualTo("Bottleneck"));
            var warning = rim.effectColor;
            var warningWidth = rim.effectDistance;
            Assert.That(warning, Is.Not.EqualTo(steady));
            Assert.That(face.localScale, Is.EqualTo(Vector3.one));
            Tick(.25f);
            Assert.That(face.localScale.x, Is.EqualTo(1.06f).Within(.001f));
            Tick(.5f);
            Assert.That(face.localScale.x, Is.EqualTo(1.12f).Within(.001f));
            Assert.That(rim.effectColor, Is.EqualTo(warning));
            Assert.That(rim.effectDistance, Is.EqualTo(warningWidth));
            Assert.That(face.position, Is.EqualTo(faceCenter));
            Assert.That(marker.transform.localScale, Is.EqualTo(markerScale));
            Assert.That(((RectTransform)marker.transform).anchoredPosition, Is.EqualTo(markerPosition));
            Assert.That(occupancy.transform.lossyScale, Is.EqualTo(labelScale));
            Assert.That(occupancy.transform.position, Is.EqualTo(labelPosition));
            Tick(.75f);
            Assert.That(face.localScale.x, Is.EqualTo(1.06f).Within(.001f));
            Tick(1f);
            Assert.That(face.localScale.x, Is.EqualTo(1f).Within(.001f));
            Tick(.5f, reducedMotion: true);
            Assert.That(face.localScale, Is.EqualTo(Vector3.one));
            Assert.That(rim.effectColor, Is.EqualTo(warning));

            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Sample(tracker, 3, 6, true, 7);
            Assert.That(Status(), Is.EqualTo("Recovering"));
            Assert.That(rim.effectColor, Is.EqualTo(steady));
            Tick(.5f);
            Assert.That(face.localScale, Is.EqualTo(Vector3.one));
        }

        [Test]
        public void RestoredWaveShowsFrozenOccupancyBeforeTheTabletOpens()
        {
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(15d);
            Assert.That(game.TrySaveProgress().Succeeded, Is.True);
            Assert.That(game.TryReloadProgression(save), Is.True);
            Assert.That(game.IsAwaitingWaveResume, Is.True);

            var bar = game.CurrentWaveSnapshot.Needs.Single(need => need.BuildingId == BuildingId.BeachBar);
            Assert.That(bar.ActiveServiceCount, Is.GreaterThan(0));
            Call(home, "RefreshBuildingIndicators");
            Assert.That(occupancy.text, Is.EqualTo(bar.ActiveServiceCount + "/" + bar.Capacity));
            Assert.That(workers.text, Is.EqualTo("0"));
        }

        private string Status() => Indicator().GetType().GetField("Status").GetValue(Indicator()).ToString();

        private void Sample(WaveNeedStatusTracker tracker, int inService, int queue, bool staffed, double time, int capacity = 3)
        {
            var snapshot = tracker.Update(game.CurrentWaveId, false, new[]
            {
                new NeedQueueObservation(NeedType.Drinks, 0, 12, queue, inService, capacity, staffed)
            }, time);
            Call(needs, "PublishIslandWaveProgress", snapshot);
            Call(home, "RefreshBuildingIndicators");
        }

        private void Tick(float offset, bool reducedMotion = false)
        {
            home.GetType().GetMethod("AnimateBuildingIndicator", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { Indicator(), Time.unscaledTime + offset, reducedMotion });
        }

        private void TickFeedback(float offset)
        {
            var indicators = (System.Collections.IDictionary)home.GetType().GetField("buildingIndicators", Instance).GetValue(home);
            var animate = home.GetType().GetMethod("AnimateWorkerFeedback", BindingFlags.Static | BindingFlags.NonPublic);
            foreach (var indicator in indicators.Values)
                animate.Invoke(null, new object[] { indicator, Time.unscaledTime + offset, false });
        }

        private object Indicator() =>
            ((System.Collections.IDictionary)home.GetType().GetField("buildingIndicators", Instance).GetValue(home))[BuildingId.BeachBar];

        private static System.Type UiType(string name) =>
            System.Type.GetType("ResortEmpire.UI." + name + ", Assembly-CSharp", true);

        private static void Set(Component component, string field, object value) =>
            component.GetType().GetField(field, Instance).SetValue(component, value);

        private static void Call(Component component, string method, params object[] args) =>
            component.GetType().GetMethod(method, Instance).Invoke(component, args);
    }
}
