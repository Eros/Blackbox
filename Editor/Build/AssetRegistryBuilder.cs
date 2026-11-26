using System.IO;
using System.Linq;
using Nerdova.Blackbox.Capture;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.Build
{
    // A temporary registry lets build captures refer to assets by GUID, as editor captures do. Scenes come from the
    // build options because scripted builds often set them instead of the Build Settings list.
    internal sealed class AssetRegistryBuilder : BuildPlayerProcessor, IPostprocessBuildWithReport
    {
        private const string Folder = "Assets/BlackboxGenerated";
        private const string ResourcesFolder = Folder + "/Resources";

        public override int callbackOrder => 0;

        public override void PrepareForBuild(BuildPlayerContext context)
        {
            Remove();
            var options = context.BuildPlayerOptions;
            if ((options.options & BuildOptions.Development) == 0)
                return;

            var scenes = options.scenes is { Length: > 0 }
                ? options.scenes
                : EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            var used = AssetDatabase.GetDependencies(scenes, true)
                .Concat(AssetDatabase.FindAssets("t:Prefab").Select(AssetDatabase.GUIDToAssetPath).Where(path => path.Contains("/Resources/")))
                .Distinct()
                .ToList();

            var registry = ScriptableObject.CreateInstance<AssetRegistry>();
            foreach (var path in used)
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                var include = asset is GameObject prefab && prefab.GetComponent<SnapshotId>() != null || asset is ScriptableObject && asset is not AssetRegistry;
                if (include && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out var guid, out long localId))
                    registry.Add(guid, localId, asset);
            }

            Directory.CreateDirectory(ResourcesFolder);
            AssetDatabase.CreateAsset(registry, $"{ResourcesFolder}/{AssetRegistry.ResourceName}.asset");
            AssetDatabase.SaveAssets();
            Debug.Log($"Blackbox added an asset registry of {registry.Count} prefabs and ScriptableObjects to this development build.");
        }

        public void OnPostprocessBuild(BuildReport report) => Remove();

        private static void Remove()
        {
            if (AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.DeleteAsset(Folder);
        }
    }
}
