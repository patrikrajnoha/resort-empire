#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class OceanEditPreviewTests
    {
        private const string PrefabPath = "Assets/_ResortEmpire/Prefabs/World/OceanBackground.prefab";
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator PreviewMaterialIsReplacedWhenSwitchingToVideoFallback()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(prefab, Is.Not.Null);
            var instance = Object.Instantiate(prefab);
            try
            {
                yield return null;
                var raw = instance.GetComponentInChildren<RawImage>(true);
                var image = raw.GetComponent<Image>();
                var controller = FindController(instance);
                Assert.That(raw.enabled, Is.True);
                Assert.That(raw.material.shader.name, Is.EqualTo("ResortEmpire/UI/Ocean Waves"));
                Assert.That(raw.texture, Is.EqualTo(raw.material.mainTexture));
                Assert.That(image.enabled, Is.False);

                instance.SetActive(false);
                SetFlag(controller, "useShaderOcean", false);
                SetFlag(controller, "playOnEnable", false);
                instance.SetActive(true);
                yield return null;
                Assert.That(raw.enabled, Is.False);
                Assert.That(image.enabled, Is.True);
                Assert.That(raw.material.shader.name, Is.Not.EqualTo("ResortEmpire/UI/Ocean Waves"));
            }
            finally { Object.Destroy(instance); }
        }

        [UnityTest]
        public IEnumerator ColdStartWithShaderDisabledKeepsFallbackAndDefaultUiMaterial()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(prefab, Is.Not.Null);
            var parent = new GameObject("Inactive ocean preview test");
            parent.SetActive(false);
            var instance = Object.Instantiate(prefab, parent.transform);
            try
            {
                var controller = FindController(instance);
                SetFlag(controller, "useShaderOcean", false);
                SetFlag(controller, "playOnEnable", false);
                parent.SetActive(true);
                yield return null;
                var raw = instance.GetComponentInChildren<RawImage>(true);
                Assert.That(raw.enabled, Is.False);
                Assert.That(raw.GetComponent<Image>().enabled, Is.True);
                Assert.That(raw.material.shader.name, Is.Not.EqualTo("ResortEmpire/UI/Ocean Waves"));
            }
            finally { Object.Destroy(parent); }
        }

        private static MonoBehaviour FindController(GameObject instance)
        {
            foreach (var component in instance.GetComponents<MonoBehaviour>())
                if (component.GetType().Name == "OceanVideoBackground") return component;
            Assert.Fail("OceanVideoBackground component not found");
            return null;
        }

        private static void SetFlag(MonoBehaviour controller, string field, bool value)
        {
            var info = controller.GetType().GetField(field, PrivateInstance);
            Assert.That(info, Is.Not.Null);
            info.SetValue(controller, value);
        }
    }
}
#endif
