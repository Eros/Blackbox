using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using Hash128 = UnityEngine.Hash128;

namespace Nerdova.Blackbox.Entities
{
    // Keys for one world. Entity index and version change across sessions, so keys live in a side table: baked keys for
    // authored entities and prefabs, sequence keys for runtime entities, assigned the first time a capture sees them.
    internal sealed class WorldIds
    {
        private const uint RuntimeKeyTag = 0x454E5459;

        private Dictionary<Entity, Hash128> _keys = new();

        public uint Sequence { get; set; }

        public IReadOnlyDictionary<Entity, Hash128> Keys => _keys;

        // Entities with no known or baked key get a new sequence key, or are listed in unbound when it is given, so a
        // restore can pair them with captured entities instead of trusting sequence numbers from another session.
        public Dictionary<Hash128, Entity> Resolve(EntityManager entityManager, NativeArray<Entity> entities, List<Entity> unbound = null)
        {
            var byKey = new Dictionary<Hash128, Entity>();
            var keys = new Dictionary<Entity, Hash128>();

            foreach (var entity in entities)
                if (_keys.TryGetValue(entity, out var key) && byKey.TryAdd(key, entity))
                    keys.Add(entity, key);

            // Prefabs claim their baked key before instances, which carry a copy of it.
            foreach (var prefabs in new[] { true, false })
            {
                foreach (var entity in entities)
                {
                    if (keys.ContainsKey(entity) || entityManager.HasComponent<Prefab>(entity) != prefabs || !entityManager.HasComponent<BlackboxEntityId>(entity))
                        continue;
                    var key = entityManager.GetComponentData<BlackboxEntityId>(entity).Value;
                    if (byKey.TryAdd(key, entity))
                        keys.Add(entity, key);
                }
            }

            foreach (var entity in entities)
            {
                if (keys.ContainsKey(entity))
                    continue;
                if (unbound != null)
                {
                    unbound.Add(entity);
                    continue;
                }

                var key = new Hash128(RuntimeKeyTag, ++Sequence, 0u, 0u);
                byKey.Add(key, entity);
                keys.Add(entity, key);
            }

            _keys = keys;
            return byKey;
        }

        public void Set(Entity entity, Hash128 key) => _keys[entity] = key;

        public void Remove(Entity entity) => _keys.Remove(entity);
    }
}
