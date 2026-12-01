using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Progression;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class TutorialPresentationTests
    {
        private GameObject instance;

        [SetUp]
        public void SetUp()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_ResortEmpire/Prefabs/UI/Tutorial/ResortLearningUI.prefab");
            Assert.That(asset, Is.Not.Null);
            instance = UnityEngine.Object.Instantiate(asset);
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(instance);

        [Test]
        public void TabletCueUsesRioAndLetsPointerInputPassThrough()
        {
            var overlay = View("TutorialOverlayView");
            var area = (RectTransform)Child("Safe Area");
            var target = new GameObject("Live Indicator", typeof(RectTransform)).GetComponent<RectTransform>();
            target.SetParent(area, false);
            target.sizeDelta = new Vector2(100, 200);
            Assert.That(Invoke(overlay, "ShowTabletCue", (object)null), Is.False);
            Assert.That(Invoke(overlay, "ShowTabletCue", target), Is.True);

            var cue = Child("Wave Needs Hint");
            Assert.That(cue.gameObject.activeInHierarchy, Is.True);
            Assert.That(cue.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
            Assert.That(Child("Rio").GetComponent<Image>().sprite, Is.Not.Null);
            Invoke(overlay, "Hide");
            Assert.That(cue.gameObject.activeInHierarchy, Is.False);
        }

        [Test]
        public void LiveIntroductionPointsAtTheHudWithoutInterceptingTaps()
        {
            var overlay = View("TutorialOverlayView");
            var target = new GameObject("Live Indicator", typeof(RectTransform)).GetComponent<RectTransform>();
            target.SetParent(Child("Safe Area"), false);
            Assert.That(Invoke(overlay, "ShowTapCue", target, true, null, "Tutorial Live Tablet Hand", false, true), Is.True);
            Assert.That(Invoke(overlay, "ShowLiveTabletIntroduction", target), Is.True);
            var hand = Child("Tutorial Live Tablet Hand").GetComponent<Image>();
            Assert.That(hand.isActiveAndEnabled, Is.True);
            Assert.That(hand.sprite, Is.Not.Null);
            Assert.That(hand.raycastTarget, Is.False);
            var advice = Child("Rio Tablet Introduction");
            var label = advice.Find("Rio Instruction").GetComponent("TextMeshProUGUI");
            Assert.That(label.GetType().GetProperty("text").GetValue(label),
                Is.EqualTo("Tap LIVE to see how well your resort is serving guests."));
            Assert.That(advice.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
            Invoke(overlay, "Hide");
            Assert.That(hand.gameObject.activeInHierarchy, Is.False);
        }

        [Test]
        public void SummerLessonIsImmediatelyVisibleInReducedMotionWithTheStartButtonHidden()
        {
            var overlay = View("TutorialOverlayView");
            var target = new GameObject("Start Wave", typeof(RectTransform)).GetComponent<RectTransform>();
            target.SetParent(Child("Safe Area"), false);
            target.gameObject.SetActive(false);

            Assert.That(Invoke(overlay, "ShowSummerLesson", target, "Tap a building.", (Action)(() => { }), true, false,
                "Skip"), Is.True);
            var card = Child("Summer Worker Advice").GetComponent<CanvasGroup>();
            Assert.That(card.gameObject.activeInHierarchy, Is.True);
            Assert.That(card.alpha, Is.EqualTo(1f));
            Assert.That(card.blocksRaycasts, Is.True);
        }

        [Test]
        public void GuideOpensAndClosesWithoutAffectingTheProfileCheckpoint()
        {
            var persistence = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), persistence);
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Forecast), Is.True);
            var checkpoint = JsonUtility.ToJson(persistence.Data);
            var guide = View("HowToPlayView");
            Invoke(guide, "Open", (Action)(() => Invoke(guide, "Close")), null);
            Assert.That(Child("How To Play Guide").gameObject.activeInHierarchy, Is.True);
            Child("NextGuidePageButton").GetComponent<Button>().onClick.Invoke();
            Child("CloseGuideButton").GetComponent<Button>().onClick.Invoke();

            Assert.That(Child("How To Play Guide").gameObject.activeInHierarchy, Is.False);
            Assert.That(JsonUtility.ToJson(persistence.Data), Is.EqualTo(checkpoint));
            Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
        }

        private MonoBehaviour View(string name) => instance.GetComponents<MonoBehaviour>().Single(view => view.GetType().Name == name);
        private Transform Child(string name) => instance.GetComponentsInChildren<Transform>(true).Single(child => child.name == name);

        private static object Invoke(MonoBehaviour view, string name, params object[] arguments) =>
            view.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(view, arguments);
    }
}
