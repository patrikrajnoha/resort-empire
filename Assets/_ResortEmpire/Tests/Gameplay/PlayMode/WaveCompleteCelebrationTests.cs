using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class WaveCompleteCelebrationTests
    {
        private GameObject root;
        private Texture2D texture;
        private Sprite filled;
        private Sprite empty;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (root != null) Object.Destroy(root);
            if (filled != null) Object.Destroy(filled);
            if (empty != null) Object.Destroy(empty);
            if (texture != null) Object.Destroy(texture);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayRequestedBeforeEnableRevealsOnlyEarnedStarsAndReplaysOnReopen()
        {
            root = new GameObject("Wave Complete", typeof(RectTransform));
            root.SetActive(false);
            texture = new Texture2D(2, 2);
            filled = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.one * .5f);
            empty = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.one * .5f);

            var ratingType = Type.GetType("ResortEmpire.UI.StarRatingView, Assembly-CSharp", true);
            var celebrationType = Type.GetType("ResortEmpire.UI.WaveCompleteCelebration, Assembly-CSharp", true);
            var ratingObject = new GameObject("Rating", typeof(RectTransform));
            ratingObject.transform.SetParent(root.transform, false);
            var rating = ratingObject.AddComponent(ratingType);
            ratingType.GetField("Filled").SetValue(rating, filled);
            ratingType.GetField("Empty").SetValue(rating, empty);
            var stars = new Image[5];
            for (var index = 0; index < stars.Length; index++)
            {
                var star = new GameObject("Star", typeof(RectTransform), typeof(Image));
                star.transform.SetParent(ratingObject.transform, false);
                stars[index] = star.GetComponent<Image>();
            }
            ratingType.GetField("Stars").SetValue(rating, stars);
            ratingType.GetMethod("SetRating").Invoke(rating, new object[] { 3 });

            var celebration = root.AddComponent(celebrationType);
            celebrationType.GetField("Rating").SetValue(celebration, rating);
            celebrationType.GetMethod("Play").Invoke(celebration, null);
            root.SetActive(true);
            AssertStars(stars, 0);

            yield return new WaitForSecondsRealtime(.35f);
            AssertStars(stars, 1);
            yield return new WaitForSecondsRealtime(.7f);
            AssertStars(stars, 3);

            root.SetActive(false);
            celebrationType.GetMethod("Play").Invoke(celebration, null);
            root.SetActive(true);
            AssertStars(stars, 0);
            yield return new WaitForSecondsRealtime(.35f);
            AssertStars(stars, 1);
        }

        private void AssertStars(Image[] stars, int shown)
        {
            for (var index = 0; index < stars.Length; index++)
                Assert.That(stars[index].sprite, Is.SameAs(index < shown ? filled : empty),
                    "Star " + (index + 1));
        }
    }
}
