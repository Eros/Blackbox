using System;
using System.Collections.Generic;
using System.Linq;
using Nerdova.Blackbox.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Capture
{
    internal static class SnapshotRestore
    {
        private static readonly SerializerKind[] Phases =
        {
            SerializerKind.Transform,
            SerializerKind.Rigidbody,
            SerializerKind.Rigidbody2D,
            SerializerKind.Animator,
            SerializerKind.Fields,
        };

        public static List<string> MissingScenePaths(Snapshot snapshot)
        {
            using var reader = snapshot.OpenReader();
            SnapshotFormat.ReadHeader(reader);
            var missing = new List<string>();
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                reader.ReadName();
                var path = reader.ReadName();
                if (path.Length > 0 && !SceneManager.GetSceneByPath(path).isLoaded)
                    missing.Add(path);
            }

            return missing;
        }

        // Returns true when this pass created or woke objects whose Start has yet to run. Start often resets state, so
        // the caller applies the snapshot again once Start has run, and time, randomness and listeners wait for that pass.
        public static bool Apply(Snapshot snapshot, CoverageReport report, bool allowDeferredFinish)
        {
            using var reader = snapshot.OpenReader();
            var (session, version) = SnapshotFormat.ReadHeader(reader);
            var scope = new RestoreScope(session == Blackbox.SessionId);
            var fields = new FieldReader(reader, report, scope);
            var scenes = ReadScenes(reader);
            var filteredKeys = ReadKeys(reader);
            var time = TimeState.Read(reader, fields);
            var spawnSequence = reader.ReadUInt32();
            var systems = ReadSystems(reader);
            var sections = version >= SnapshotFormat.FirstVersionWithSections ? ReadSystems(reader) : new List<(string Key, long Start)>();
            var roots = ReadRoots(reader, scope);
            fields.ReadPoolIndex();

            scope.Refresh();
            var woke = Respawn(roots, scope, report);
            Reparent(roots, scope, report);
            DestroyExtras(roots, filteredKeys, scenes, scope);
            woke |= ApplyActiveState(roots, scope, report);
            RestoreSections(sections, reader, fields, scope.SameSession, report);

            var components = roots.SelectMany(root => root.Nodes).SelectMany(node => node.Components).Where(component => component.Target != null).ToList();
            ApplyComponents(components, reader, fields, report);
            ApplyCustom(components, systems, reader, report);
            if (woke && allowDeferredFinish)
                return true;

            time.Apply();
            SnapshotId.SpawnSequence = spawnSequence;
            Notify(components);
            return false;
        }

        private static HashSet<string> ReadScenes(SnapshotReader reader)
        {
            var scenes = new HashSet<string> { SnapshotFormat.DontDestroyOnLoadScene };
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                scenes.Add(reader.ReadName());
                reader.ReadName();
            }

            return scenes;
        }

        private static HashSet<Hash128> ReadKeys(SnapshotReader reader)
        {
            var keys = new HashSet<Hash128>();
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
                keys.Add(reader.ReadHash128());
            return keys;
        }

        private static List<(string Key, long Start)> ReadSystems(SnapshotReader reader)
        {
            var systems = new List<(string Key, long Start)>();
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
                systems.Add((reader.ReadString(), reader.SkipBlock()));
            return systems;
        }

        private static List<RootRecord> ReadRoots(SnapshotReader reader, RestoreScope scope)
        {
            var roots = new List<RootRecord>();
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var root = new RootRecord
                {
                    Key = reader.ReadHash128(),
                    Name = reader.ReadName(),
                    Embedded = reader.ReadBoolean(),
                };

                var prefabKind = (RefKind)reader.ReadByte();
                if (AssetRefs.TryRead(prefabKind, reader, scope.SameSession, out var prefab))
                    root.Prefab = prefab;

                root.SceneName = reader.ReadName();
                root.ScenePath = reader.ReadName();
                if (reader.ReadBoolean())
                {
                    root.HasParent = true;
                    root.ParentKey = reader.ReadHash128();
                    root.ParentPath = reader.ReadName();
                }

                var nodeCount = reader.ReadInt32();
                for (var n = 0; n < nodeCount; n++)
                    root.Nodes.Add(ReadNode(reader));
                roots.Add(root);
            }

            return roots;
        }

        private static NodeRecord ReadNode(SnapshotReader reader)
        {
            var node = new NodeRecord { Path = reader.ReadName(), Active = reader.ReadBoolean() };
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var component = new ComponentRecord
                {
                    TypeName = reader.ReadName(),
                    Occurrence = reader.ReadInt32(),
                    Enabled = reader.ReadByte(),
                    Kind = (SerializerKind)reader.ReadByte(),
                    Version = reader.ReadByte(),
                    Start = reader.SkipBlock(),
                };
                component.CustomStart = reader.ReadBoolean() ? reader.SkipBlock() : -1;
                node.Components.Add(component);
            }

            return node;
        }

        private static bool Respawn(List<RootRecord> roots, RestoreScope scope, CoverageReport report)
        {
            var respawned = false;
            foreach (var root in roots.Where(root => !root.Embedded && !scope.Ids.ContainsKey(root.Key)))
            {
                if (root.Prefab is not GameObject prefab)
                {
                    report.Add(root.Name, "was destroyed and has no prefab to re-create it from; dropped");
                    continue;
                }

                var instance = Object.Instantiate(prefab);
                instance.name = root.Name;
                if (!instance.TryGetComponent<SnapshotId>(out var id))
                    id = instance.AddComponent<SnapshotId>();
                id.SourcePrefab = prefab;
                id.AssignKey(root.Key);
                scope.Add(instance);
                respawned = true;
            }

            foreach (var root in roots.Where(root => root.Embedded && !scope.Ids.ContainsKey(root.Key)))
                report.Add(root.Name, "is missing from the object that owns it; dropped");
            return respawned;
        }

        private static void Reparent(List<RootRecord> roots, RestoreScope scope, CoverageReport report)
        {
            foreach (var root in roots.Where(root => !root.Embedded))
            {
                if (!scope.Ids.TryGetValue(root.Key, out var id) || id == null)
                    continue;

                Transform parent = null;
                if (root.HasParent)
                {
                    parent = scope.Ids.TryGetValue(root.ParentKey, out var owner) && owner != null
                        ? HierarchyPath.Find(owner.transform, root.ParentPath)
                        : null;
                    if (parent == null)
                    {
                        report.Add(root.Name, "its parent no longer exists; left where it is");
                        continue;
                    }
                }

                if (id.transform.parent != parent)
                    id.transform.SetParent(parent, false);
                if (parent == null)
                    MoveToScene(id.gameObject, root);
            }
        }

        private static void MoveToScene(GameObject gameObject, RootRecord root)
        {
            if (gameObject.scene.name == root.SceneName)
                return;

            if (root.SceneName == SnapshotFormat.DontDestroyOnLoadScene)
            {
                Object.DontDestroyOnLoad(gameObject);
                return;
            }

            var scene = root.ScenePath.Length > 0 ? SceneManager.GetSceneByPath(root.ScenePath) : SceneManager.GetSceneByName(root.SceneName);
            if (scene.isLoaded)
                SceneManager.MoveGameObjectToScene(gameObject, scene);
        }

        private static void DestroyExtras(List<RootRecord> roots, HashSet<Hash128> filteredKeys, HashSet<string> scenes, RestoreScope scope)
        {
            var recorded = new HashSet<Hash128>(roots.Select(root => root.Key));
            foreach (var (key, id) in scope.Ids)
            {
                if (id == null || recorded.Contains(key) || filteredKeys.Contains(key) || !scenes.Contains(id.gameObject.scene.name))
                    continue;
                id.gameObject.SetActive(false);
                Object.Destroy(id.gameObject);
            }
        }

        private static bool ApplyActiveState(List<RootRecord> roots, RestoreScope scope, CoverageReport report)
        {
            var woke = false;
            foreach (var root in roots)
            {
                if (!scope.Ids.TryGetValue(root.Key, out var id) || id == null)
                    continue;

                foreach (var node in root.Nodes)
                {
                    var target = HierarchyPath.Find(id.transform, node.Path);
                    if (target == null)
                    {
                        report.Add($"{root.Name}/{node.Path}", "child no longer exists; dropped");
                        continue;
                    }

                    var gameObject = target.gameObject;
                    if (gameObject.activeSelf != node.Active)
                    {
                        woke |= node.Active;
                        gameObject.SetActive(node.Active);
                    }

                    foreach (var component in node.Components)
                        woke |= Resolve(component, gameObject, report);
                }
            }

            return woke;
        }

        private static bool Resolve(ComponentRecord record, GameObject gameObject, CoverageReport report)
        {
            var type = TypeNames.Resolve(record.TypeName);
            record.Target = type != null ? ComponentLookup.Find(gameObject, type, record.Occurrence) : null;
            if (record.Target != null)
                return Serializers.ApplyEnabledState(record.Target, record.Enabled);

            report.Add($"{gameObject.name}.{TypeNames.ShortName(record.TypeName)}", "component no longer exists; dropped");
            return false;
        }

        private static void ApplyComponents(List<ComponentRecord> components, SnapshotReader reader, FieldReader fields, CoverageReport report)
        {
            foreach (var phase in Phases)
            {
                if (phase == SerializerKind.Rigidbody)
                {
                    Physics.SyncTransforms();
                    Physics2D.SyncTransforms();
                }

                foreach (var component in components.Where(component => component.Kind == phase))
                {
                    var subject = component.Target.GetType().Name;
                    if (component.Version > Serializers.VersionOf(component.Kind))
                    {
                        report.Add(subject, "captured by a newer version of Blackbox; skipped");
                        continue;
                    }

                    reader.Position = component.Start;
                    try
                    {
                        Serializers.Read(phase, component.Target, reader, fields, report);
                    }
                    catch (Exception exception)
                    {
                        report.Add(subject, $"restore failed: {exception.Message}");
                    }
                }
            }

            fields.FillPool();
        }

        private static void ApplyCustom(List<ComponentRecord> components, List<(string Key, long Start)> systems, SnapshotReader reader, CoverageReport report)
        {
            foreach (var component in components)
                if (component.CustomStart >= 0 && component.Target is ISnapshotable custom)
                    RestoreCustom(custom, component.CustomStart, reader, component.Target.GetType().Name, report);

            foreach (var (key, start) in systems)
            {
                if (Blackbox.Systems.TryGetValue(key, out var system))
                    RestoreCustom(system, start, reader, key, report);
                else
                    report.Add(key, "system is not registered with Blackbox.Register; skipped");
            }
        }

        private static void RestoreSections(List<(string Key, long Start)> sections, SnapshotReader reader, FieldReader fields, bool sameSession, CoverageReport report)
        {
            foreach (var (key, start) in sections)
            {
                if (!Modules.Sections.TryGetValue(key, out var section))
                {
                    report.Add(key, "captured by a Blackbox module that is not installed; skipped");
                    continue;
                }

                reader.Position = start;
                try
                {
                    section.Restore(reader, fields, sameSession, report);
                }
                catch (Exception exception)
                {
                    report.Add(key, $"restore failed: {exception.Message}");
                }
            }
        }

        private static void RestoreCustom(ISnapshotable custom, long start, SnapshotReader reader, string subject, CoverageReport report)
        {
            reader.Position = start;
            try
            {
                custom.Restore(reader);
            }
            catch (Exception exception)
            {
                report.Add(subject, $"ISnapshotable.Restore threw: {exception.Message}");
            }
        }

        private static void Notify(List<ComponentRecord> components)
        {
            var listeners = components.Select(component => component.Target).OfType<ISnapshotRestoredListener>()
                .Concat(Blackbox.Systems.Values.OfType<ISnapshotRestoredListener>());
            foreach (var listener in listeners)
            {
                try
                {
                    listener.OnSnapshotRestored();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }
    }
}
