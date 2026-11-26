using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    internal sealed class RootRecord
    {
        public Hash128 Key { get; set; }

        public string Name { get; set; }

        public bool Embedded { get; set; }

        public Object Prefab { get; set; }

        public string ScenePath { get; set; }

        public string SceneName { get; set; }

        public bool HasParent { get; set; }

        public Hash128 ParentKey { get; set; }

        public string ParentPath { get; set; }

        public List<NodeRecord> Nodes { get; } = new();
    }

    internal sealed class NodeRecord
    {
        public string Path { get; set; }

        public bool Active { get; set; }

        public List<ComponentRecord> Components { get; } = new();
    }

    internal sealed class ComponentRecord
    {
        public string TypeName { get; set; }

        public int Occurrence { get; set; }

        public byte Enabled { get; set; }

        public SerializerKind Kind { get; set; }

        public byte Version { get; set; }

        public long Start { get; set; }

        public long CustomStart { get; set; }

        public Component Target { get; set; }
    }
}
