using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    // Objects with no asset GUID (runtime-created assets, in-scene templates) are referenced by an index that only means
    // something in the play session that wrote it; captures record their session so stale indices are never followed.
    internal sealed class SessionObjects
    {
        private readonly List<Object> _objects = new();
        private readonly Dictionary<Object, int> _indices = new(ReferenceComparer.Instance);

        public int Register(Object obj)
        {
            if (_indices.TryGetValue(obj, out var index))
                return index;
            index = _objects.Count;
            _objects.Add(obj);
            _indices.Add(obj, index);
            return index;
        }

        public Object Get(int index) => index >= 0 && index < _objects.Count ? _objects[index] : null;
    }
}
