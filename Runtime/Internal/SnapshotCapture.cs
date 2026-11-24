using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox
{
    internal static class SnapshotCapture
    {
        static readonly List<Component> Components = new();
        static readonly List<Transform> Nodes = new();
        static readonly List<string> Paths = new();
        private static readonly Dictionary<Type, bool> NoSnapshotTypes = new();
        private static readonly Dictionary<Scene, (string Name, string Path)> SceneNames = new();

        public static Snapshot Capture(string name, CaptureFilter filter, out int objectCount)
        {
            var report = new CoverageReport();
            SceneNames.Clear();
            var (roots, filteredKeys) = CollectRoots(filter, report);
            var scenes = CollectScenes(filter, report);

            using var stream = new MemoryStream();
            using (var writer = new SnapshotWriter(stream))
            {
                var fields = new FieldWriter(writer, report, filter);
                SnapshotFormat.WriteHeader(writer, name);

                writer.Write(scenes.Count);
                foreach (var scene in scenes)
                {
                    writer.WriteName(scene.name);
                    writer.WriteName(scene.path);
                }

                writer.Write(filteredKeys.Count);
                foreach (var key in filteredKeys)
                    writer.Write(key);

                TimeState.Write(writer, fields);
                writer.Write(SnapshotId.SpawnSequence);
                WriteSystems(writer, report);
                WriteSections(writer, fields, filter, report);

                writer.Write(roots.Count);
                foreach (var root in roots)
                    WriteRoot(writer, fields, filter, root, report);

                fields.WritePool();
                SnapshotFormat.WriteFooter(writer, report);
            }

            objectCount = roots.Count;
            return new Snapshot(name, stream.ToArray(), report);
        }

        static (List<SnapshotId> Roots, List<Hash128> FilteredKeys) CollectRoots(CaptureFilter filter, CoverageReport report)
        {
            var roots = new List<SnapshotId>();
            var filteredKeys = new List<Hash128>();
            var keys = new HashSet<Hash128>();
            foreach (var id in Object.FindObjectsByType<SnapshotId>(FindObjectsInactive.Include))
            {
                var scene = id.gameObject.scene;
                if (!scene.isLoaded)
                    continue;

                if (filter.Excludes(scene) || filter.Excludes(id.transform.root.gameObject))
                    filteredKeys.Add(id.Key);
                else if (keys.Add(id.Key))
                    roots.Add(id);
                else
                    report.Add(id.name, "shares its SnapshotId key with another object; skipped");
            }

            return (roots, filteredKeys);
        }

        static List<Scene> CollectScenes(CaptureFilter filter, CoverageReport report)
        {
            var scenes = new List<Scene>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || filter.Excludes(scene))
                    continue;

                scenes.Add(scene);
                foreach (var root in scene.GetRootGameObjects())
                    if (!root.TryGetComponent<SnapshotId>(out _) && !filter.Excludes(root))
                        report.Add($"{scene.name}/{root.name}", "scene root has no SnapshotId; not captured");
            }

            return scenes;
        }

        static void WriteSystems(SnapshotWriter writer, CoverageReport report)
        {
            writer.Write(Blackbox.Systems.Count);
            foreach (var (key, system) in Blackbox.Systems)
            {
                writer.Write(key);
                WriteCustom(writer, system, key, report);
            }
        }

        static void WriteSections(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, CoverageReport report)
        {
            writer.Write(Blackbox.Sections.Count);
            foreach (var (key, section) in Blackbox.Sections)
            {
                writer.Write(key);
                var start = writer.BeginBlock();
                try
                {
                    section.Capture(writer, fields, filter, report);
                }
                catch (Exception exception)
                {
                    writer.Rewind(start);
                    report.Add(key, $"capture failed: {exception.Message}");
                }

                writer.EndBlock(start);
            }
        }

        static void WriteRoot(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, SnapshotId id, CoverageReport report)
        {
            var gameObject = id.gameObject;
            writer.Write(id.Key);
            writer.WriteName(gameObject.name);
            writer.Write(id.IsEmbedded);
            WritePrefab(writer, id);
            var scene = NamesOf(gameObject.scene);
            writer.WriteName(scene.Name);
            writer.WriteName(scene.Path);
            WriteParent(writer, id, report);

            Nodes.Clear();
            Paths.Clear();
            HierarchyPath.Collect(id.transform, Nodes, Paths);
            writer.Write(Nodes.Count);
            for (var i = 0; i < Nodes.Count; i++)
            {
                writer.WriteName(Paths[i]);
                writer.Write(Nodes[i].gameObject.activeSelf);
                WriteComponents(writer, fields, filter, Nodes[i].gameObject, report);
            }
        }

        static void WritePrefab(SnapshotWriter writer, SnapshotId id)
        {
            if (id.SourcePrefab != null)
                AssetRefs.Write(writer, id.SourcePrefab);
            else if (!string.IsNullOrEmpty(id.PrefabGuid))
                AssetRefs.WriteGuid(writer, id.PrefabGuid);
            else
                writer.Write((byte)RefKind.Null);
        }

        static void WriteParent(SnapshotWriter writer, SnapshotId id, CoverageReport report)
        {
            var parent = id.transform.parent;
            var owner = parent != null ? parent.GetComponentInParent<SnapshotId>(true) : null;
            if (parent != null && owner == null)
                report.Add(id.name, "parent has no SnapshotId; restored at the scene root");

            writer.Write(owner != null);
            if (owner == null)
                return;
            writer.Write(owner.Key);
            writer.WriteName(HierarchyPath.From(owner.transform, parent));
        }

        static void WriteComponents(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, GameObject gameObject, CoverageReport report)
        {
            gameObject.GetComponents(Components);
            Components.RemoveAll(component => component == null || component is SnapshotId || IsExcluded(component.GetType(), filter));
            writer.Write(Components.Count);
            for (var i = 0; i < Components.Count; i++)
            {
                var component = Components[i];
                var type = component.GetType();
                var kind = Serializers.KindOf(component);
                writer.WriteName(TypeNames.Of(type));
                writer.Write(Occurrence(i, type));
                writer.Write(Serializers.EnabledState(component));
                writer.Write((byte)kind);
                writer.Write(Serializers.Version);

                var start = writer.BeginBlock();
                try
                {
                    Serializers.Write(kind, component, writer, fields);
                }
                catch (Exception exception)
                {
                    writer.Rewind(start);
                    report.Add(type.Name, $"capture failed: {exception.Message}");
                }

                writer.EndBlock(start);

                var custom = component as ISnapshotable;
                writer.Write(custom != null);
                if (custom != null)
                    WriteCustom(writer, custom, type.Name, report);

                if (kind == SerializerKind.None && custom == null && !Serializers.IsStateless(component))
                    report.Add(type.Name, "no serializer; only its enabled state is captured");
            }
        }

        static void WriteCustom(SnapshotWriter writer, ISnapshotable custom, string subject, CoverageReport report)
        {
            var start = writer.BeginBlock();
            try
            {
                custom.Capture(writer);
            }
            catch (Exception exception)
            {
                writer.Rewind(start);
                report.Add(subject, $"ISnapshotable.Capture threw: {exception.Message}");
            }

            writer.EndBlock(start);
        }

        private static (string Name, string Path) NamesOf(Scene scene)
        {
            if (!SceneNames.TryGetValue(scene, out var names))
                SceneNames[scene] = names = (scene.name, scene.path);
            return names;
        }

        // Matches ComponentLookup.Occurrence: everything filtered out of Components is a different type, so earlier
        // components of the same type are all still in the list.
        private static int Occurrence(int index, Type type)
        {
            var occurrence = 0;
            for (var i = 0; i < index; i++)
                if (Components[i].GetType() == type)
                    occurrence++;
            return occurrence;
        }

        static bool IsExcluded(Type type, CaptureFilter filter)
        {
            if (!NoSnapshotTypes.TryGetValue(type, out var excluded))
                NoSnapshotTypes[type] = excluded = type.IsDefined(typeof(NoSnapshotAttribute), true);
            return excluded || filter.Excludes(type);
        }
    }
}
