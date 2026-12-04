using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using UnityEngine;
using Hash128 = UnityEngine.Hash128;

namespace Nerdova.Blackbox.Entities
{
    // Entity fields are stored as stable keys and remapped on restore, since entity index and version change across sessions.
    internal sealed unsafe class EntitiesSection : ICaptureSection, IBlackboxModule
    {
        private readonly Dictionary<string, WorldIds> _worlds = new();

        // Shared component values are kept as boxed objects for this session only: they often hold engine references
        // (meshes, materials) that cannot be written to a file safely.
        // shortcut: the list grows by one entry per distinct shared value per capture; dedupe if long sessions show it.
        private readonly List<object> _sharedValues = new();

        private static readonly MethodInfo SetSharedMethod = typeof(EntityManager).GetMethods()
            .First(method => method.Name == nameof(EntityManager.SetSharedComponentManaged) && method.IsGenericMethodDefinition
                             && method.GetParameters().Length == 2 && method.GetParameters()[0].ParameterType == typeof(Entity));

        // Internal in Entities; needed only to attach a managed component object to a re-created entity.
        private static readonly MethodInfo SetComponentObjectMethod = typeof(EntityManager).GetMethod("SetComponentObject",
            BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Entity), typeof(ComponentType), typeof(object) }, null);

        // Called by reflection: Entities 6.6+ marks managed-component access obsolete as an error, but it still works at runtime.
        private static readonly MethodInfo GetComponentObjectMethod = typeof(EntityManager).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(method => method.Name == "GetComponentObject" && method.IsGenericMethodDefinition
                                      && method.GetParameters().Length == 2 && method.GetParameters()[1].ParameterType == typeof(ComponentType))
            ?.MakeGenericMethod(typeof(object));

        private static readonly Dictionary<Type, MethodInfo> SetSharedByType = new();

        private IReadOnlyDictionary<Entity, Hash128> _captureKeys;
        private Dictionary<Hash128, Entity> _restoreEntities;

        private enum Kind : byte
        {
            Membership,
            Data,
            Buffer,
            Shared,
            Managed,
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        private static void Register()
        {
            var section = Modules.Register(new EntitiesSection());
            ValueHandler.Register(typeof(Entity), new ValueHandler(section.WriteEntityField, section.ReadEntityField));
        }

        public string Key => "Entities";

        public void ResetSession()
        {
            _worlds.Clear();
            _sharedValues.Clear();
            _captureKeys = null;
            _restoreEntities = null;
        }

        public void Capture(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, CoverageReport report)
        {
            // Each world resolves its own managed components' Entity fields while it is written. Afterwards the default
            // world's keys stay for MonoBehaviour fields, or none, so a capture without that world resolves nothing stale.
            _captureKeys = null;
            IReadOnlyDictionary<Entity, Hash128> defaultKeys = null;
            var worlds = GameWorlds();
            writer.Write(worlds.Count);
            foreach (var world in worlds)
            {
                CaptureWorld(world, writer, fields, filter, report);
                if (world == World.DefaultGameObjectInjectionWorld)
                    defaultKeys = _captureKeys;
            }

            _captureKeys = defaultKeys;
        }

        public void Restore(SnapshotReader reader, FieldReader fields, bool sameSession, CoverageReport report)
        {
            _restoreEntities = null;
            Dictionary<Hash128, Entity> defaultEntities = null;
            var worldCount = reader.ReadInt32();
            for (var i = 0; i < worldCount; i++)
            {
                var name = reader.ReadString();
                var sequence = reader.ReadUInt32();
                var records = ReadRecords(reader);
                var world = GameWorlds().FirstOrDefault(candidate => candidate.Name == name);
                if (world == null)
                {
                    report.Add($"World '{name}'", "does not exist; its entities were not restored");
                    continue;
                }

                RestoreWorld(world, records, sequence, reader, fields, sameSession, report);
                if (world == World.DefaultGameObjectInjectionWorld)
                    defaultEntities = _restoreEntities;
            }

            _restoreEntities = defaultEntities;
        }

        private static List<World> GameWorlds()
        {
            var worlds = new List<World>();
            foreach (var world in World.All)
                if (world.IsCreated && (world.Flags & WorldFlags.Game) == WorldFlags.Game)
                    worlds.Add(world);
            return worlds;
        }

        private WorldIds IdsFor(World world)
        {
            if (!_worlds.TryGetValue(world.Name, out var ids))
                _worlds[world.Name] = ids = new WorldIds();
            return ids;
        }

        private void CaptureWorld(World world, SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, CoverageReport report)
        {
            var entityManager = world.EntityManager;
            entityManager.CompleteAllTrackedJobs();
            var ids = IdsFor(world);
            using (var entities = entityManager.UniversalQuery.ToEntityArray(Allocator.Temp))
                ids.Resolve(entityManager, entities);
            _captureKeys = ids.Keys;

            writer.Write(world.Name);
            writer.Write(ids.Sequence);
            writer.Write(ids.Keys.Count);

            var handles = new Dictionary<TypeIndex, DynamicComponentTypeHandle>();
            var sharedHandles = new Dictionary<TypeIndex, DynamicSharedComponentTypeHandle>();
            var entityHandle = entityManager.GetEntityTypeHandle();
            using var chunks = entityManager.UniversalQuery.ToArchetypeChunkArray(Allocator.Temp);
            foreach (var chunk in chunks)
            {
                var chunkEntities = chunk.GetNativeArray(entityHandle);
                using var types = chunk.Archetype.GetComponentTypes(Allocator.Temp);
                var captured = types.Where(type => !type.IsChunkComponent).ToArray();
                foreach (var type in types)
                    if (type.IsChunkComponent)
                        report.Add(TypeManager.GetType(type.TypeIndex)?.Name ?? "Chunk component", "chunk components are not captured; left as they are on restore");
                for (var index = 0; index < chunk.Count; index++)
                {
                    writer.Write(ids.Keys[chunkEntities[index]]);
                    writer.Write(captured.Length);
                    foreach (var type in captured)
                    {
                        var context = new ComponentContext(entityManager, chunk, index, chunkEntities[index], type, ids, report);
                        WriteComponent(context, Handle(entityManager, handles, type, true), sharedHandles, writer, fields, filter);
                    }
                }
            }
        }

        private void WriteComponent(in ComponentContext context, DynamicComponentTypeHandle handle,
            Dictionary<TypeIndex, DynamicSharedComponentTypeHandle> sharedHandles, SnapshotWriter writer, FieldWriter fields, CaptureFilter filter)
        {
            var typeIndex = context.Type.TypeIndex;
            ref readonly var info = ref TypeManager.GetTypeInfo(typeIndex);
            var type = TypeManager.GetType(typeIndex);
            var kind = KindOf(typeIndex, info, type, filter);
            var enabled = typeIndex.IsEnableable ? context.Chunk.IsComponentEnabled(ref handle, context.Index) ? (byte)2 : (byte)1 : (byte)0;
            var sessionOnly = kind == Kind.Shared || kind is Kind.Data or Kind.Buffer && (info.HasBlobAssetRefs || ManagedTypes.KindOf(type) == ValueKind.Unsupported);

            writer.Write(info.StableTypeHash);
            writer.Write(enabled);
            writer.Write((byte)kind);
            writer.Write(sessionOnly);
            var start = writer.BeginBlock();
            switch (kind)
            {
                case Kind.Data:
                {
                    var size = info.TypeSize;
                    var data = (byte*)context.Chunk.GetDynamicComponentDataArrayReinterpret<byte>(ref handle, size).GetUnsafeReadOnlyPtr() + context.Index * size;
                    writer.Write(size);
                    writer.Write(new ReadOnlySpan<byte>(data, size));
                    WriteEntityReferences(context, data, writer);
                    break;
                }
                case Kind.Buffer:
                {
                    var accessor = context.Chunk.GetUntypedBufferAccessor(ref handle);
                    var data = (byte*)accessor.GetUnsafeReadOnlyPtrAndLength(context.Index, out var length);
                    var elementSize = info.ElementSize;
                    writer.Write(length);
                    writer.Write(elementSize);
                    writer.Write(new ReadOnlySpan<byte>(data, length * elementSize));
                    for (var element = 0; element < length; element++)
                        WriteEntityReferences(context, data + element * elementSize, writer);
                    break;
                }
                case Kind.Shared:
                {
                    if (!sharedHandles.TryGetValue(typeIndex, out var sharedHandle))
                        sharedHandles[typeIndex] = sharedHandle = context.EntityManager.GetDynamicSharedComponentTypeHandle(context.Type);
                    var sharedIndex = context.Chunk.GetSharedComponentIndex(ref sharedHandle);
                    writer.Write(_sharedValues.Count);
                    _sharedValues.Add(context.EntityManager.GetSharedComponentDataBoxed(sharedIndex, typeIndex));
                    break;
                }
                case Kind.Managed:
                {
                    var component = GetComponentObject(context);
                    writer.Write(component != null);
                    if (component != null)
                        fields.WriteMembers(component, type);
                    break;
                }
            }

            writer.EndBlock(start);
        }

        private static void WriteEntityReferences(in ComponentContext context, byte* data, SnapshotWriter writer)
        {
            var offsets = TypeManager.GetEntityOffsets(context.Type.TypeIndex, out var count);
            writer.Write(count);
            for (var i = 0; i < count; i++)
            {
                var target = *(Entity*)(data + offsets[i].Offset);
                var found = context.Ids.Keys.TryGetValue(target, out var key);
                if (!found && target != Entity.Null)
                    context.Report.Add(TypeManager.GetType(context.Type.TypeIndex).Name, "refers to an entity outside its world; restored as Entity.Null");
                writer.Write(found);
                if (found)
                    writer.Write(key);
            }
        }

        private static object GetComponentObject(in ComponentContext context) =>
            GetComponentObjectMethod?.Invoke(context.EntityManager, new object[] { context.Entity, context.Type });

        private static Kind KindOf(TypeIndex typeIndex, in TypeManager.TypeInfo info, Type type, CaptureFilter filter)
        {
            if (type == null || filter.Excludes(type) || type.IsDefined(typeof(NoSnapshotAttribute), false) || info.Category == TypeManager.TypeCategory.UnityEngineObject)
                return Kind.Membership;
            if (typeIndex.IsSharedComponentType)
                return Kind.Shared;
#pragma warning disable CS0618 // managed components are deprecated in Entities 6.6+ but still exist
            if (typeIndex.IsManagedComponent)
                return Kind.Managed;
#pragma warning restore CS0618
            if (typeIndex.IsBuffer)
                return Kind.Buffer;
            return info.IsZeroSized ? Kind.Membership : Kind.Data;
        }

        private static List<EntityRecord> ReadRecords(SnapshotReader reader)
        {
            var count = reader.ReadInt32();
            var records = new List<EntityRecord>(count);
            for (var i = 0; i < count; i++)
            {
                var record = new EntityRecord(reader.ReadHash128());
                var componentCount = reader.ReadInt32();
                var stableHashes = new ulong[componentCount];
                for (var c = 0; c < componentCount; c++)
                {
                    stableHashes[c] = reader.ReadUInt64();
                    record.Components.Add(new ComponentRecord(TypeManager.GetTypeIndexFromStableTypeHash(stableHashes[c]), reader.ReadByte(),
                        (Kind)reader.ReadByte(), reader.ReadBoolean(), reader.SkipBlock()));
                }

                record.Signature = Signature(stableHashes);
                records.Add(record);
            }

            return records;
        }

        private void RestoreWorld(World world, List<EntityRecord> records, uint sequence, SnapshotReader reader, FieldReader fields,
            bool sameSession, CoverageReport report)
        {
            var entityManager = world.EntityManager;
            entityManager.CompleteAllTrackedJobs();
            var ids = IdsFor(world);
            var unbound = new List<Entity>();
            Dictionary<Hash128, Entity> byKey;
            using (var entities = entityManager.UniversalQuery.ToEntityArray(Allocator.Temp))
                byKey = ids.Resolve(entityManager, entities, unbound);

            DestroyExtras(entityManager, records, byKey, ids);
            var created = PairOrCreate(entityManager, records, byKey, unbound, ids, sameSession);
            _restoreEntities = byKey;

            foreach (var record in records)
                MatchComponents(entityManager, byKey[record.Key], record, report);
            foreach (var record in records)
            {
                var entity = byKey[record.Key];
                if (!sameSession && created.TryGetValue(entity, out var template) && template != Entity.Null)
                    CopySharedValues(entityManager, template, entity);
                else
                    RestoreShared(entityManager, entity, record, reader, sameSession, created.ContainsKey(entity), report);
            }

            var handles = new Dictionary<TypeIndex, DynamicComponentTypeHandle>();
            foreach (var record in records)
            {
                var entity = byKey[record.Key];
                var storage = entityManager.GetStorageInfo(entity);
                foreach (var component in record.Components.Where(component => component.Type != TypeIndex.Null))
                {
                    var type = ComponentType.FromTypeIndex(component.Type);
                    var context = new ComponentContext(entityManager, storage.Chunk, storage.IndexInChunk, entity, type, ids, report);
                    RestoreComponent(context, component, Handle(entityManager, handles, type, false), byKey, reader, fields, sameSession);
                }
            }

            ids.Sequence = sequence;
        }

        private static void DestroyExtras(EntityManager entityManager, List<EntityRecord> records, Dictionary<Hash128, Entity> byKey, WorldIds ids)
        {
            var recorded = new HashSet<Hash128>(records.Select(record => record.Key));
            var extras = byKey.Where(pair => !recorded.Contains(pair.Key)).ToList();
            using var doomed = new NativeArray<Entity>(extras.Select(pair => pair.Value).ToArray(), Allocator.Temp);
            entityManager.DestroyEntity(doomed);
            foreach (var (key, entity) in extras)
            {
                byKey.Remove(key);
                ids.Remove(entity);
            }
        }

        // In another session, unmatched captured entities reuse an unkeyed live entity with the same component set before
        // any are created, so entities that systems hold handles to (scene entities, singletons) keep their identity.
        private static Dictionary<Entity, Entity> PairOrCreate(EntityManager entityManager, List<EntityRecord> records, Dictionary<Hash128, Entity> byKey,
            List<Entity> unbound, WorldIds ids, bool sameSession)
        {
            var candidates = new Dictionary<string, Queue<Entity>>();
            var templates = new Dictionary<string, Entity>();
            foreach (var entity in sameSession ? Enumerable.Empty<Entity>() : unbound)
            {
                var signature = Signature(entityManager, entity);
                if (!candidates.TryGetValue(signature, out var queue))
                    candidates[signature] = queue = new Queue<Entity>();
                queue.Enqueue(entity);
                templates.TryAdd(signature, entity);
            }

            var created = new Dictionary<Entity, Entity>();
            foreach (var record in records.Where(record => !byKey.ContainsKey(record.Key)))
            {
                if (!candidates.TryGetValue(record.Signature, out var queue) || !queue.TryDequeue(out var entity))
                {
                    entity = entityManager.CreateEntity();
                    created.Add(entity, templates.GetValueOrDefault(record.Signature, Entity.Null));
                }

                byKey[record.Key] = entity;
                ids.Set(entity, record.Key);
            }

            // A template is the first entity queued for its component set and is only needed once that queue is empty,
            // so templates are always paired entities and never among the leftovers destroyed here.
            var unpaired = sameSession ? unbound : candidates.Values.SelectMany(queue => queue);
            using var leftover = new NativeArray<Entity>(unpaired.ToArray(), Allocator.Temp);
            entityManager.DestroyEntity(leftover);
            return created;
        }

        private static string Signature(EntityManager entityManager, Entity entity)
        {
            using var types = entityManager.GetComponentTypes(entity);
            return Signature(types.Where(type => !type.IsChunkComponent).Select(type => TypeManager.GetTypeInfo(type.TypeIndex).StableTypeHash));
        }

        private static string Signature(IEnumerable<ulong> stableHashes) => string.Join(",", stableHashes.OrderBy(hash => hash));

        private static void MatchComponents(EntityManager entityManager, Entity entity, EntityRecord record, CoverageReport report)
        {
            var wanted = new HashSet<TypeIndex>();
            foreach (var component in record.Components)
            {
                if (component.Type == TypeIndex.Null)
                    report.Add("Entity component", "type in the capture no longer exists; dropped");
                else if (TypeManager.GetTypeInfo(component.Type).Category != TypeManager.TypeCategory.UnityEngineObject || entityManager.HasComponent(entity, ComponentType.FromTypeIndex(component.Type)))
                    wanted.Add(component.Type);
                else
                    report.Add(TypeManager.GetType(component.Type).Name, "companion object cannot be re-created on an entity; dropped");
            }

            using var current = entityManager.GetComponentTypes(entity);
            foreach (var type in current)
                if (!type.IsChunkComponent && !wanted.Contains(type.TypeIndex))
                    entityManager.RemoveComponent(entity, type);
            foreach (var typeIndex in wanted)
            {
                var type = ComponentType.FromTypeIndex(typeIndex);
                if (!entityManager.HasComponent(entity, type))
                    entityManager.AddComponent(entity, type);
            }
        }

        // In another session a matched entity already holds the shared values it was loaded with; only re-created
        // entities are left with defaults, so only those are reported.
        private void RestoreShared(EntityManager entityManager, Entity entity, EntityRecord record, SnapshotReader reader, bool sameSession, bool created, CoverageReport report)
        {
            foreach (var component in record.Components.Where(component => component.Kind == Kind.Shared && component.Type != TypeIndex.Null))
            {
                var type = TypeManager.GetType(component.Type);
                if (!sameSession)
                {
                    if (created)
                        report.Add(type.Name, "shared component values are restored in the session that captured them only; a re-created entity keeps the default");
                    continue;
                }

                reader.Position = component.Start;
                var index = reader.ReadInt32();
                if (index < 0 || index >= _sharedValues.Count)
                    continue;
                SetShared(entityManager, entity, type, _sharedValues[index]);
            }
        }

        // A re-created entity in another session takes its shared values (scene section, render data) from a live entity
        // with the same component set, which is the closest match to what the capture held.
        private static void CopySharedValues(EntityManager entityManager, Entity from, Entity to)
        {
            using var types = entityManager.GetComponentTypes(from);
            foreach (var type in types.Where(type => type.IsSharedComponent))
            {
                var handle = entityManager.GetDynamicSharedComponentTypeHandle(type);
                var index = entityManager.GetChunk(from).GetSharedComponentIndex(ref handle);
                SetShared(entityManager, to, TypeManager.GetType(type.TypeIndex), entityManager.GetSharedComponentDataBoxed(index, type.TypeIndex));
            }
        }

        private static void SetShared(EntityManager entityManager, Entity entity, Type type, object value)
        {
            if (!SetSharedByType.TryGetValue(type, out var method))
                SetSharedByType[type] = method = SetSharedMethod.MakeGenericMethod(type);
            method.Invoke(entityManager, new[] { entity, value });
        }

        private static void RestoreComponent(in ComponentContext context, ComponentRecord component, DynamicComponentTypeHandle handle,
            Dictionary<Hash128, Entity> byKey, SnapshotReader reader, FieldReader fields, bool sameSession)
        {
            var type = TypeManager.GetType(component.Type);
            if (component.Enabled != 0 && component.Type.IsEnableable)
                context.Chunk.SetComponentEnabled(ref handle, context.Index, component.Enabled == 2);

            if (component.SessionOnly && !sameSession)
            {
                if (component.Kind != Kind.Shared)
                    context.Report.Add(type.Name, "holds blob assets or native pointers, which are valid in the session that captured them only; left as it is");
                return;
            }

            reader.Position = component.Start;
            ref readonly var info = ref TypeManager.GetTypeInfo(component.Type);
            switch (component.Kind)
            {
                case Kind.Data:
                {
                    var size = reader.ReadInt32();
                    if (size != info.TypeSize)
                    {
                        context.Report.Add(type.Name, "layout changed since the capture; dropped");
                        return;
                    }

                    var data = (byte*)context.Chunk.GetDynamicComponentDataArrayReinterpret<byte>(ref handle, size).GetUnsafePtr() + context.Index * size;
                    CopyFrom(reader.ReadBytes(size), data);
                    ReadEntityReferences(context, data, byKey, reader);
                    break;
                }
                case Kind.Buffer:
                {
                    var length = reader.ReadInt32();
                    var elementSize = reader.ReadInt32();
                    if (elementSize != info.ElementSize)
                    {
                        context.Report.Add(type.Name, "element layout changed since the capture; dropped");
                        return;
                    }

                    var accessor = context.Chunk.GetUntypedBufferAccessor(ref handle);
                    accessor.ResizeUninitialized(context.Index, length);
                    var data = (byte*)accessor.GetUnsafePtrAndLength(context.Index, out _);
                    CopyFrom(reader.ReadBytes(length * elementSize), data);
                    for (var element = 0; element < length; element++)
                        ReadEntityReferences(context, data + element * elementSize, byKey, reader);
                    break;
                }
                case Kind.Managed:
                {
                    if (!reader.ReadBoolean())
                        return;
                    var target = GetComponentObject(context);
                    if (target == null && SetComponentObjectMethod == null)
                    {
                        context.Report.Add(type.Name, "this Entities version cannot attach a managed component from outside; left empty");
                        return;
                    }

                    if (target == null)
                    {
                        target = Activator.CreateInstance(type, true);
                        SetComponentObjectMethod.Invoke(context.EntityManager, new[] { context.Entity, context.Type, target });
                    }

                    fields.ReadMembers(target, type);
                    break;
                }
            }
        }

        private static void ReadEntityReferences(in ComponentContext context, byte* data, Dictionary<Hash128, Entity> byKey, SnapshotReader reader)
        {
            var offsets = TypeManager.GetEntityOffsets(context.Type.TypeIndex, out var currentCount);
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var target = Entity.Null;
                if (reader.ReadBoolean() && !byKey.TryGetValue(reader.ReadHash128(), out target))
                    context.Report.Add(TypeManager.GetType(context.Type.TypeIndex).Name, "refers to an entity that was not restored; set to Entity.Null");
                if (i < currentCount)
                    *(Entity*)(data + offsets[i].Offset) = target;
            }
        }

        private static void CopyFrom(byte[] source, byte* destination)
        {
            fixed (byte* pointer = source)
                UnsafeUtility.MemCpy(destination, pointer, source.Length);
        }

        // Shared components never use a component handle; the other kinds need one for data and enabled bits.
        private static DynamicComponentTypeHandle Handle(EntityManager entityManager, Dictionary<TypeIndex, DynamicComponentTypeHandle> handles, ComponentType type, bool readOnly)
        {
            if (type.IsSharedComponent)
                return default;
            if (handles.TryGetValue(type.TypeIndex, out var handle))
                return handle;
            type.AccessModeType = readOnly ? ComponentType.AccessMode.ReadOnly : ComponentType.AccessMode.ReadWrite;
            return handles[type.TypeIndex] = entityManager.GetDynamicComponentTypeHandle(type);
        }

        // Entity fields on MonoBehaviours refer to the default world, the one GameObjects talk to.
        // shortcut: entities in other worlds restore as Entity.Null; carry the world name if hybrid code spans worlds.
        private void WriteEntityField(SnapshotWriter writer, object value)
        {
            Hash128 key = default;
            var found = _captureKeys != null && _captureKeys.TryGetValue((Entity)value, out key);
            writer.Write(found);
            if (found)
                writer.Write(key);
        }

        private object ReadEntityField(SnapshotReader reader)
        {
            if (!reader.ReadBoolean())
                return Entity.Null;
            var key = reader.ReadHash128();
            return _restoreEntities != null && _restoreEntities.TryGetValue(key, out var entity) ? entity : Entity.Null;
        }

        private readonly struct ComponentContext
        {
            public ComponentContext(EntityManager entityManager, ArchetypeChunk chunk, int index, Entity entity, ComponentType type, WorldIds ids, CoverageReport report)
            {
                EntityManager = entityManager;
                Chunk = chunk;
                Index = index;
                Entity = entity;
                Type = type;
                Ids = ids;
                Report = report;
            }

            public EntityManager EntityManager { get; }

            public ArchetypeChunk Chunk { get; }

            public int Index { get; }

            public Entity Entity { get; }

            public ComponentType Type { get; }

            public WorldIds Ids { get; }

            public CoverageReport Report { get; }
        }

        private sealed class EntityRecord
        {
            public EntityRecord(Hash128 key) => Key = key;

            public Hash128 Key { get; }

            public string Signature { get; set; }

            public List<ComponentRecord> Components { get; } = new();
        }

        private readonly struct ComponentRecord
        {
            public ComponentRecord(TypeIndex type, byte enabled, Kind kind, bool sessionOnly, long start)
            {
                Type = type;
                Enabled = enabled;
                Kind = kind;
                SessionOnly = sessionOnly;
                Start = start;
            }

            public TypeIndex Type { get; }

            public byte Enabled { get; }

            public Kind Kind { get; }

            public bool SessionOnly { get; }

            public long Start { get; }
        }
    }
}
