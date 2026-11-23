using Unity.Entities;
using UnityEngine;
using Hash128 = UnityEngine.Hash128;

namespace Nerdova.Blackbox.Entities
{
    /// <summary>A stable key baked onto every authored entity and prefab, so captures match entities across sessions.</summary>
    public struct BlackboxEntityId : IComponentData
    {
        public Hash128 Value;
    }
}
