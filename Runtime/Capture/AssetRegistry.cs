using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Capture
{
    // Players cannot look up asset GUIDs, so development builds include this list of the assets captures refer to by GUID:
    // prefabs with a SnapshotId and ScriptableObjects the build uses. The editor writes it just before the build.
    // shortcut: other asset types (materials, meshes, clips) referenced from fields are captured as session references in
    // builds; add them here if restores in builds or bundles opened in the editor need them.
    internal sealed class AssetRegistry : ScriptableObject
    {
        public const string ResourceName = "BlackboxAssetRegistry";

        [SerializeField] private List<Entry> _entries = new();

        private static AssetRegistry _loaded;
        private static bool _searched;
        private Dictionary<Object, Entry> _byAsset;
        private Dictionary<(string, long), Object> _byId;

        internal static AssetRegistry Loaded
        {
            get
            {
                if (!_searched)
                {
                    _searched = true;
                    _loaded = Resources.Load<AssetRegistry>(ResourceName);
                }

                return _loaded;
            }
        }

        public int Count => _entries.Count;

        public static bool TryGetId(Object asset, out string guid, out long localId)
        {
            guid = null;
            localId = 0;
            var registry = Loaded;
            return registry != null && registry.TryFind(asset, out guid, out localId);
        }

        public static Object Find(string guid, long localId) => Loaded != null ? Loaded.FindAsset(guid, localId) : null;

        public void Add(string guid, long localId, Object asset)
        {
            _entries.Add(new Entry { guid = guid, localId = localId, asset = asset });
            _byAsset = null;
            _byId = null;
        }

        public bool TryFind(Object asset, out string guid, out long localId)
        {
            Index();
            if (asset == null || !_byAsset.TryGetValue(asset, out var entry))
            {
                guid = null;
                localId = 0;
                return false;
            }

            guid = entry.guid;
            localId = entry.localId;
            return true;
        }

        public Object FindAsset(string guid, long localId)
        {
            Index();
            if (_byId.TryGetValue((guid, localId), out var asset))
                return asset;
            // Prefab references written by GUID alone, from SnapshotId's stored prefab GUID, mean the main asset.
            return localId == 0 && _byId.TryGetValue((guid, -1), out asset) ? asset : null;
        }

        private void Index()
        {
            if (_byAsset != null)
                return;
            _byAsset = new Dictionary<Object, Entry>();
            _byId = new Dictionary<(string, long), Object>();
            foreach (var entry in _entries)
            {
                if (entry.asset == null)
                    continue;
                _byAsset[entry.asset] = entry;
                _byId[(entry.guid, entry.localId)] = entry.asset;
                _byId.TryAdd((entry.guid, -1), entry.asset);
            }
        }

        [Serializable]
        private struct Entry
        {
            public string guid;
            public long localId;
            public Object asset;
        }
    }
}
