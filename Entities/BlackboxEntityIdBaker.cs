using Unity.Entities;
using UnityEngine;
using Hash128 = UnityEngine.Hash128;

namespace Nerdova.Blackbox.Entities
{
    // Every authored GameObject gets its entity keyed by the GameObject's GlobalObjectId, which survives editor restarts.
    // Prefab instances copy the prefab's key; WorldIds gives those instances runtime keys instead.
    internal sealed class BlackboxEntityIdBaker : Baker<Transform>
    {
        public override void Bake(Transform authoring)
        {
#if UNITY_EDITOR
            var id = UnityEditor.GlobalObjectId.GetGlobalObjectIdSlow(authoring.gameObject);
            AddComponent(GetEntity(TransformUsageFlags.None), new BlackboxEntityId { Value = Hash128.Compute(id.ToString()) });
#endif
        }
    }
}
