using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nerdova.Blackbox.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Capture
{
    internal static class SnapshotCapture
    {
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

        private static (List<SnapshotId> Roots, List<Hash128> FilteredKeys) CollectRoots(CaptureFilter filter, CoverageReport report)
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

        private static List<Scene> CollectScenes(CaptureFilter filter, CoverageReport report)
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

        private static void WriteSystems(SnapshotWriter writer, CoverageReport report)
        {
            writer.Write(Blackbox.Systems.Count);
            foreach (var (key, system) in Blackbox.Systems)
            {
                writer.Write(key);
                WriteCustom(writer, system, key, report);
            }
        }

        private static void WriteSections(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, CoverageReport report)
        {
            // Entities is the one section with a feature switch. A missing section leaves live data alone on restore.
            var sections = Modules.Sections.Where(pair => pair.Key != "Entities" || Features.IsSet(BlackboxFeature.EntitiesCapture)).ToList();
            writer.Write(sections.Count);
            foreach (var (key, section) in sections)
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

        private static void WriteRoot(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, SnapshotId id, CoverageReport report)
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

            var plan = CapturePlan.For(id);
            writer.Write(plan.Nodes.Count);
            for (var i = 0; i < plan.Nodes.Count; i++)
            {
                writer.WriteName(plan.Paths[i]);
                writer.Write(plan.Nodes[i].activeSelf);
                WriteComponents(writer, fields, filter, plan.Components[i], report);
            }
        }

        private static void WritePrefab(SnapshotWriter writer, SnapshotId id)
        {
            if (id.SourcePrefab != null)
                AssetRefs.Write(writer, id.SourcePrefab);
            else if (!string.IsNullOrEmpty(id.PrefabGuid))
                AssetRefs.WriteGuid(writer, id.PrefabGuid);
            else
                writer.Write((byte)RefKind.Null);
        }

        private static void WriteParent(SnapshotWriter writer, SnapshotId id, CoverageReport report)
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

        private static void WriteComponents(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, CapturePlan.Entry[] entries, CoverageReport report)
        {
            var count = 0;
            foreach (var entry in entries)
                if (!filter.Excludes(entry.Type))
                    count++;

            writer.Write(count);
            foreach (var entry in entries)
            {
                if (filter.Excludes(entry.Type))
                    continue;

                var component = entry.Component;
                writer.WriteName(entry.TypeName);
                writer.Write(entry.Occurrence);
                writer.Write(Serializers.EnabledState(component));
                writer.Write((byte)entry.Kind);
                writer.Write(Serializers.VersionOf(entry.Kind));

                var start = writer.BeginBlock();
                try
                {
                    Serializers.Write(entry.Kind, component, writer, fields, report);
                }
                catch (Exception exception)
                {
                    writer.Rewind(start);
                    report.Add(entry.Type.Name, $"capture failed: {exception.Message}");
                }

                writer.EndBlock(start);

                writer.Write(entry.Custom != null);
                if (entry.Custom != null)
                    WriteCustom(writer, entry.Custom, entry.Type.Name, report);

                if (entry.Unserialized)
                    report.Add(entry.Type.Name, "no serializer; only its enabled state is captured");
            }
        }

        private static void WriteCustom(SnapshotWriter writer, ISnapshotable custom, string subject, CoverageReport report)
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
    }
}
