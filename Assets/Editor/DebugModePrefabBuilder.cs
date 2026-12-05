#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

internal static class DebugModePrefabBuilder
{
    [MenuItem("Resort Empire/Debug/Open Debug Panel Prefab")]
    private static void Open()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/DebugModePanel.prefab");
        if (prefab == null)
        {
            Debug.LogWarning("DebugModePanel.prefab was not found in Assets/Resources.");
            return;
        }

        AssetDatabase.OpenAsset(prefab);
    }
}
#endif
