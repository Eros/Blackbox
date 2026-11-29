using System.Collections.Generic;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;
using UnityEngine;

namespace Nerdova.Blackbox
{
    /// <summary>
    /// Gives a GameObject hierarchy a key that stays the same across sessions. Everything below it, down to the next
    /// SnapshotId, is captured with it. The editor adds one to every scene root and prefab root when they are saved.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-32000)]
    public sealed class SnapshotId : MonoBehaviour
    {
        internal const string SceneKeyField = nameof(_sceneKey);
        internal const string PrefabGuidField = nameof(_prefabGuid);
        internal const string EmbeddedField = nameof(_embedded);

        private const uint SpawnKeyTag = 0x424C4B42;

        [SerializeField] private Hash128 _sceneKey;
        [SerializeField] private string _prefabGuid;
        [SerializeField] private bool _embedded;

        private Hash128 _key;
        private bool _hasKey;
        private bool _claimedSceneKey;

        public Hash128 Key
        {
            get
            {
                if (!_hasKey)
                    ResolveKey();
                return _key;
            }
        }

        internal bool IsEmbedded => _embedded;

        internal string PrefabGuid => _prefabGuid;

        internal GameObject SourcePrefab { get; set; }

        internal CapturePlan CapturePlan { get; set; }

        internal static uint SpawnSequence
        {
            get => State.SpawnSequence;
            set => State.SpawnSequence = value;
        }

        // Enabled objects, kept so the recorder can walk them every frame without searching the scene or allocating.
        internal static List<SnapshotId> Active => State.Active;

        private static SessionState State => BlackboxSession.Current.SnapshotIdState;

        private void Awake()
        {
            if (!_hasKey)
                ResolveKey();
        }

        private int _activeIndex = -1;

        private void OnEnable()
        {
            _activeIndex = Active.Count;
            Active.Add(this);
        }

        private void OnDisable()
        {
            var last = Active[^1];
            Active[_activeIndex] = last;
            last._activeIndex = _activeIndex;
            Active.RemoveAt(Active.Count - 1);
            _activeIndex = -1;
        }

        private void OnDestroy()
        {
            if (_claimedSceneKey)
                State.ClaimedSceneKeys.Remove(_key);
        }

        internal void AssignKey(Hash128 key)
        {
            ReleaseSceneKey();
            SetKey(key);
            foreach (var child in GetComponentsInChildren<SnapshotId>(true))
                if (child != this && child._embedded && child.TryGetOwner(out var owner))
                    child.SetKey(child.Derive(owner));
        }

        private void ResolveKey()
        {
            if (_embedded && TryGetOwner(out var owner))
            {
                SetKey(Derive(owner));
                return;
            }

            if (_sceneKey.isValid && State.ClaimedSceneKeys.Add(_sceneKey))
            {
                _claimedSceneKey = true;
                SetKey(_sceneKey);
                return;
            }

            SetKey(new Hash128(SpawnKeyTag, ++State.SpawnSequence, 0u, 0u));
        }

        private void SetKey(Hash128 key)
        {
            _key = key;
            _hasKey = true;
        }

        private void ReleaseSceneKey()
        {
            if (!_claimedSceneKey)
                return;
            State.ClaimedSceneKeys.Remove(_key);
            _claimedSceneKey = false;
        }

        private Hash128 Derive(SnapshotId owner)
        {
            var key = owner.Key;
            key.Append(HierarchyPath.From(owner.transform, transform));
            return key;
        }

        private bool TryGetOwner(out SnapshotId owner)
        {
            var parent = transform.parent;
            owner = parent != null ? parent.GetComponentInParent<SnapshotId>(true) : null;
            return owner != null;
        }

        internal sealed class SessionState
        {
            public readonly List<SnapshotId> Active = new();
            public readonly HashSet<Hash128> ClaimedSceneKeys = new();
            public uint SpawnSequence;
        }
    }
}
