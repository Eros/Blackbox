using System.Collections.Generic;
using Nerdova.Blackbox.Core;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    internal sealed class RestoreScope
    {
        public RestoreScope(bool sameSession) => SameSession = sameSession;

        public bool SameSession { get; }

        public Dictionary<Hash128, SnapshotId> Ids { get; } = new();

        public void Refresh()
        {
            Ids.Clear();
            foreach (var id in SceneObjects.FindAll<SnapshotId>(FindObjectsInactive.Include))
                if (id.gameObject.scene.isLoaded)
                    Ids.TryAdd(id.Key, id);
        }

        public void Add(GameObject instance)
        {
            foreach (var id in instance.GetComponentsInChildren<SnapshotId>(true))
                Ids.TryAdd(id.Key, id);
        }

        public Object Find(Hash128 key, string path, string typeName, int occurrence)
        {
            if (!Ids.TryGetValue(key, out var id) || id == null)
                return null;

            var node = HierarchyPath.Find(id.transform, path);
            if (node == null)
                return null;
            if (typeName.Length == 0)
                return node.gameObject;

            var type = TypeNames.Resolve(typeName);
            return type == null ? null : ComponentLookup.Find(node.gameObject, type, occurrence);
        }
    }
}
