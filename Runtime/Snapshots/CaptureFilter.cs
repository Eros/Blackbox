using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Nerdova.Blackbox
{
    /// <summary>
    /// Decides what a capture records. Anything filtered out is left as it is on restore.
    /// Objects match by root name prefix, so a prefab name also matches its clones; fields are named Type.field.
    /// </summary>
    public sealed class CaptureFilter
    {
        public List<string> ExcludedScenes { get; } = new();

        public List<string> ExcludedObjects { get; } = new();

        public List<string> ExcludedComponentTypes { get; } = new();

        public List<string> ExcludedNamespaces { get; } = new();

        public List<string> ExcludedFields { get; } = new();

        internal bool Excludes(Scene scene) => ExcludedScenes.Contains(scene.name);

        internal bool Excludes(GameObject root) => ExcludedObjects.Count > 0 && ExcludedObjects.Exists(name => root.name.StartsWith(name, StringComparison.Ordinal));

        internal bool Excludes(Type componentType) =>
            ExcludedComponentTypes.Count > 0 && ExcludedComponentTypes.Contains(componentType.FullName)
            || ExcludedNamespaces.Count > 0 && componentType.Namespace != null && ExcludedNamespaces.Exists(name => componentType.Namespace.StartsWith(name, StringComparison.Ordinal));

        internal bool ExcludesField(string subject) => ExcludedFields.Contains(subject);
    }
}
