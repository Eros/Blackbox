using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Nerdova.Blackbox.Editor
{
    // Scene roots and prefab roots get a SnapshotId when saved. Scene objects get a unique scene key; a SnapshotId below
    // another one is embedded and derives its key from its owner, so instances of a prefab never share keys.
    [InitializeOnLoad]
    internal static class SnapshotIdAssigner
    {
        static SnapshotIdAssigner() => EditorSceneManager.sceneSaving += (scene, _) => AssignScene(scene);

        public static void AssignScene(Scene scene)
        {
            var usedKeys = new HashSet<Hash128>();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (!root.TryGetComponent<SnapshotId>(out _))
                    root.AddComponent<SnapshotId>();
                foreach (var id in root.GetComponentsInChildren<SnapshotId>(true))
                    AssignSceneObject(id, usedKeys);
            }
        }

        public static void AssignPrefab(string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (asset == null || !SyncPrefab(asset, guid, false))
                return;

            using var scope = new PrefabUtility.EditPrefabContentsScope(path);
            SyncPrefab(scope.prefabContentsRoot, guid, true);
        }

        public static void AssignAllPrefabs()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    AssignPrefab(path);
            }
        }

        static void AssignSceneObject(SnapshotId id, HashSet<Hash128> usedKeys)
        {
            var serialized = new SerializedObject(id);
            var parent = id.transform.parent;
            var embedded = parent != null && parent.GetComponentInParent<SnapshotId>(true) != null;
            serialized.FindProperty(SnapshotId.EmbeddedField).boolValue = embedded;

            var key = serialized.FindProperty(SnapshotId.SceneKeyField);
            if (embedded)
            {
                key.hash128Value = default;
            }
            else if (!key.hash128Value.isValid || !usedKeys.Add(key.hash128Value))
            {
                key.hash128Value = Hash128.Parse(Guid.NewGuid().ToString("N"));
                usedKeys.Add(key.hash128Value);
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        // Returns whether the prefab needed changes. The check runs on the asset itself and only opens the prefab
        // contents when something changes, so saving a prefab does not trigger an endless reimport.
        static bool SyncPrefab(GameObject root, string guid, bool apply)
        {
            if (!root.TryGetComponent<SnapshotId>(out _))
            {
                if (!apply)
                    return true;
                root.AddComponent<SnapshotId>();
            }

            var changed = false;
            foreach (var id in root.GetComponentsInChildren<SnapshotId>(true))
            {
                var serialized = new SerializedObject(id);
                var isRoot = id.gameObject == root;
                changed |= Set(serialized.FindProperty(SnapshotId.EmbeddedField), !isRoot);
                changed |= Set(serialized.FindProperty(SnapshotId.SceneKeyField), default(Hash128));
                if (isRoot)
                    changed |= Set(serialized.FindProperty(SnapshotId.PrefabGuidField), guid);
                if (apply)
                    serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            return changed;
        }

        static bool Set(SerializedProperty property, bool value)
        {
            if (property.boolValue == value)
                return false;
            property.boolValue = value;
            return true;
        }

        static bool Set(SerializedProperty property, string value)
        {
            if (property.stringValue == value)
                return false;
            property.stringValue = value;
            return true;
        }

        static bool Set(SerializedProperty property, Hash128 value)
        {
            if (property.hash128Value == value)
                return false;
            property.hash128Value = value;
            return true;
        }
    }
}
