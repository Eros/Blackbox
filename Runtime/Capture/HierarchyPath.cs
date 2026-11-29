using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    // Children are addressed as name#occurrence among same-named siblings, so destroying one child does not shift the others.
    // shortcut: names containing '/' break the path; switch to an escaped encoding if that turns up in real projects.
    internal static class HierarchyPath
    {
        public static void Collect(Transform root, List<Transform> nodes, List<string> paths)
        {
            nodes.Add(root);
            paths.Add(string.Empty);
            CollectChildren(root, string.Empty, nodes, paths);
        }

        public static string From(Transform ancestor, Transform target)
        {
            var path = string.Empty;
            for (var current = target; current != ancestor; current = current.parent)
            {
                var segment = Segment(current.parent, current.GetSiblingIndex());
                path = path.Length == 0 ? segment : $"{segment}/{path}";
            }

            return path;
        }

        public static Transform Find(Transform root, string path)
        {
            if (path.Length == 0)
                return root;

            var current = root;
            foreach (var segment in path.Split('/'))
            {
                current = FindChild(current, segment);
                if (current == null)
                    return null;
            }

            return current;
        }

        private static void CollectChildren(Transform parent, string prefix, List<Transform> nodes, List<string> paths)
        {
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child.TryGetComponent<SnapshotId>(out _))
                    continue;

                var path = prefix + Segment(parent, i);
                nodes.Add(child);
                paths.Add(path);
                CollectChildren(child, path + "/", nodes, paths);
            }
        }

        private static string Segment(Transform parent, int index)
        {
            var name = parent.GetChild(index).name;
            var occurrence = 0;
            for (var i = 0; i < index; i++)
                if (parent.GetChild(i).name == name)
                    occurrence++;
            return $"{name}#{occurrence}";
        }

        private static Transform FindChild(Transform parent, string segment)
        {
            var separator = segment.LastIndexOf('#');
            var name = segment.Substring(0, separator);
            var occurrence = int.Parse(segment.Substring(separator + 1));
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child.name == name && occurrence-- == 0)
                    return child;
            }

            return null;
        }
    }
}
