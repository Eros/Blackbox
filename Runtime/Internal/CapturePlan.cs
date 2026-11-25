using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox
{
    // What a capture walks for one SnapshotId: its nodes, their paths and their components. Kept between captures and
    // checked cheaply each time, because collecting it again was a large share of every keyframe.
    // shortcut: a child SnapshotId that is removed at runtime, or renamed to match a sibling, is only noticed when
    // something else changes the plan; validate those siblings too if that turns up in real projects.
    internal sealed class CapturePlan
    {
        private static readonly Dictionary<Type, bool> NoSnapshotTypes = new();
        private static readonly List<Transform> CollectedNodes = new();
        private static readonly List<string> CollectedPaths = new();
        private static readonly List<Component> CollectedComponents = new();

        private readonly List<string> _names = new();
        private readonly List<int> _childCounts = new();
        private readonly List<int> _componentCounts = new();

        public List<GameObject> Nodes { get; } = new();

        public List<string> Paths { get; } = new();

        public List<Entry[]> Components { get; } = new();

        public static CapturePlan For(SnapshotId id)
        {
            var plan = id.CapturePlan ??= new CapturePlan();
            if (!plan.IsCurrent())
                plan.Build(id.transform);
            return plan;
        }

        private bool IsCurrent()
        {
            if (Nodes.Count == 0)
                return false;

            for (var i = 0; i < Nodes.Count; i++)
            {
                var node = Nodes[i];
                if (node == null)
                    return false;

                var transform = node.transform;
                if (transform.childCount != _childCounts[i] || node.GetComponentCount() != _componentCounts[i] || node.name != _names[i])
                    return false;

                foreach (var entry in Components[i])
                    if (entry.Component == null)
                        return false;
            }

            return true;
        }

        private void Build(Transform root)
        {
            Nodes.Clear();
            Paths.Clear();
            Components.Clear();
            _names.Clear();
            _childCounts.Clear();
            _componentCounts.Clear();

            CollectedNodes.Clear();
            CollectedPaths.Clear();
            HierarchyPath.Collect(root, CollectedNodes, CollectedPaths);
            Paths.AddRange(CollectedPaths);
            foreach (var node in CollectedNodes)
            {
                var gameObject = node.gameObject;
                Nodes.Add(gameObject);
                _names.Add(gameObject.name);
                _childCounts.Add(node.childCount);
                _componentCounts.Add(gameObject.GetComponentCount());
                Components.Add(EntriesOf(gameObject));
            }
        }

        private static Entry[] EntriesOf(GameObject gameObject)
        {
            gameObject.GetComponents(CollectedComponents);
            CollectedComponents.RemoveAll(component => component == null || component is SnapshotId || HasNoSnapshot(component.GetType()));

            var entries = new Entry[CollectedComponents.Count];
            for (var i = 0; i < entries.Length; i++)
            {
                var component = CollectedComponents[i];
                var type = component.GetType();
                var kind = Serializers.KindOf(component);
                var custom = component as ISnapshotable;
                entries[i] = new Entry(component, type, TypeNames.Of(type), kind, Occurrence(i, type), custom,
                    kind == SerializerKind.None && custom == null && !Serializers.IsStateless(component));
            }

            return entries;
        }

        // Matches ComponentLookup.Occurrence: everything removed above is a different type, so earlier components of the
        // same type are all still in the list. The capture filter also excludes whole types, so it can be applied later.
        private static int Occurrence(int index, Type type)
        {
            var occurrence = 0;
            for (var i = 0; i < index; i++)
                if (CollectedComponents[i].GetType() == type)
                    occurrence++;
            return occurrence;
        }

        private static bool HasNoSnapshot(Type type)
        {
            if (!NoSnapshotTypes.TryGetValue(type, out var excluded))
                NoSnapshotTypes[type] = excluded = type.IsDefined(typeof(NoSnapshotAttribute), true);
            return excluded;
        }

        public readonly struct Entry
        {
            public readonly Component Component;
            public readonly Type Type;
            public readonly string TypeName;
            public readonly SerializerKind Kind;
            public readonly int Occurrence;
            public readonly ISnapshotable Custom;
            public readonly bool Unserialized;

            public Entry(Component component, Type type, string typeName, SerializerKind kind, int occurrence, ISnapshotable custom, bool unserialized)
            {
                Component = component;
                Type = type;
                TypeName = typeName;
                Kind = kind;
                Occurrence = occurrence;
                Custom = custom;
                Unserialized = unserialized;
            }
        }
    }
}
