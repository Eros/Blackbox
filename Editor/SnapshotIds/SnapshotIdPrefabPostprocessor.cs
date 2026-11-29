using System;
using System.Linq;
using UnityEditor;

namespace Nerdova.Blackbox.Editor.SnapshotIds
{
    internal sealed class SnapshotIdPrefabPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            var prefabs = importedAssets.Where(IsProjectPrefab).ToArray();
            if (prefabs.Length > 0)
                EditorApplication.delayCall += () => Array.ForEach(prefabs, SnapshotIdAssigner.AssignPrefab);
        }

        private static bool IsProjectPrefab(string path) =>
            path.StartsWith("Assets/", StringComparison.Ordinal) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
    }
}
