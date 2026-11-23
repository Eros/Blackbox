using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox
{
    // Objects with no asset GUID (runtime-created assets, in-scene templates) are referenced by an index that only means
    // something in the play session that wrote it; captures record their session so stale indices are never followed.
    internal static class SessionObjects
    {
        static readonly List<Object> Objects = new();
        static readonly Dictionary<Object, int> Indices = new(ReferenceComparer.Instance);

        public static int Register(Object obj)
        {
            if (Indices.TryGetValue(obj, out var index))
                return index;
            index = Objects.Count;
            Objects.Add(obj);
            Indices.Add(obj, index);
            return index;
        }

        public static Object Get(int index) => index >= 0 && index < Objects.Count ? Objects[index] : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            Objects.Clear();
            Indices.Clear();
        }
    }
}
