using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Capture
{
    internal sealed class FieldReader
    {
        // Returned when a value cannot be resolved, so the live value is left in place instead of being overwritten.
        public static readonly object KeepCurrent = new();

        private static readonly Dictionary<Type, (MethodInfo Clear, MethodInfo Add)> SetMethods = new();

        private readonly SnapshotReader _reader;
        private readonly CoverageReport _report;
        private readonly RestoreScope _scope;
        private readonly List<PoolEntry> _pool = new();
        private readonly HashSet<object> _claimed = new(ReferenceComparer.Instance);

        public FieldReader(SnapshotReader reader, CoverageReport report, RestoreScope scope)
        {
            _reader = reader;
            _report = report;
            _scope = scope;
        }

        public void ReadPoolIndex()
        {
            var count = _reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var typeName = _reader.ReadName();
                _pool.Add(new PoolEntry(typeName, TypeNames.Resolve(typeName), _reader.SkipBlock()));
            }
        }

        public void ReadMembers(object target, Type type)
        {
            var layout = TypeLayout.Of(type);
            var count = _reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var name = _reader.ReadName();
                var typeHash = _reader.ReadInt32();
                var length = _reader.ReadInt32();
                var end = _reader.Position + length;
                if (length > 0)
                    ReadMember(target, type, layout, name, typeHash);
                _reader.Position = end;
            }
        }

        public object ReadStruct(Type type, object current)
        {
            var boxed = current ?? Activator.CreateInstance(type);
            ReadMembers(boxed, type);
            return boxed;
        }

        public void FillPool()
        {
            for (var i = 0; i < _pool.Count; i++)
            {
                var entry = _pool[i];
                var instance = Instance(i, null);
                if (entry.Filled || ReferenceEquals(instance, KeepCurrent))
                    continue;

                entry.Filled = true;
                _reader.Position = entry.Start;
                try
                {
                    Fill(instance, entry.Type);
                }
                catch (Exception exception)
                {
                    _report.Add(entry.Type.Name, $"restore failed: {exception.Message}");
                }
            }
        }

        private void ReadMember(object target, Type type, TypeLayout layout, string name, int typeHash)
        {
            if (!layout.TryGetMember(name, out var member))
            {
                _report.Add($"{type.Name}.{name}", "field no longer exists; dropped");
                return;
            }

            if (member.TypeHash != typeHash)
            {
                _report.Add(member.Subject, "field type changed since the capture; dropped");
                return;
            }

            try
            {
                var value = ReadValue(member.Kind, member.Type, member.GetValue(target), member.Subject);
                if (!ReferenceEquals(value, KeepCurrent))
                    member.SetValue(target, value);
            }
            catch (Exception exception)
            {
                _report.Add(member.Subject, $"restore failed: {exception.Message}");
            }
        }

        private object ReadValue(ValueKind kind, Type type, object current, string subject)
        {
            switch (kind)
            {
                case ValueKind.Boolean: return _reader.ReadBoolean();
                case ValueKind.Byte: return _reader.ReadByte();
                case ValueKind.SByte: return _reader.ReadSByte();
                case ValueKind.Int16: return _reader.ReadInt16();
                case ValueKind.UInt16: return _reader.ReadUInt16();
                case ValueKind.Int32: return _reader.ReadInt32();
                case ValueKind.UInt32: return _reader.ReadUInt32();
                case ValueKind.Int64: return _reader.ReadInt64();
                case ValueKind.UInt64: return _reader.ReadUInt64();
                case ValueKind.Single: return _reader.ReadSingle();
                case ValueKind.Double: return _reader.ReadDouble();
                case ValueKind.Char: return _reader.ReadChar();
                case ValueKind.Decimal: return _reader.ReadDecimal();
                case ValueKind.Vector2: return _reader.ReadVector2();
                case ValueKind.Vector3: return _reader.ReadVector3();
                case ValueKind.Vector4: return _reader.ReadVector4();
                case ValueKind.Quaternion: return _reader.ReadQuaternion();
                case ValueKind.Color: return _reader.ReadColor();
                case ValueKind.String: return _reader.ReadBoolean() ? _reader.ReadString() : null;
                case ValueKind.Struct: return ReadStruct(type, current);
                case ValueKind.UnityObject: return ReadObject(type, subject);
                case ValueKind.Managed: return ReadManaged(current, subject);
                case ValueKind.Custom:
                {
                    ValueHandler.TryGet(type, out var handler);
                    return handler.Read(_reader);
                }
                case ValueKind.Enum:
                {
                    var underlying = Enum.GetUnderlyingType(type);
                    return Enum.ToObject(type, ReadValue(ManagedTypes.KindOf(underlying), underlying, null, subject));
                }
                case ValueKind.Nullable:
                {
                    if (!_reader.ReadBoolean())
                        return null;
                    var underlying = Nullable.GetUnderlyingType(type);
                    return ReadValue(ManagedTypes.KindOf(underlying), underlying, current, subject);
                }
                default:
                    return KeepCurrent;
            }
        }

        private object ReadObject(Type expected, string subject)
        {
            var kind = (RefKind)_reader.ReadByte();
            Object result;
            switch (kind)
            {
                case RefKind.Null:
                    return null;
                case RefKind.Scene:
                {
                    var key = _reader.ReadHash128();
                    var path = _reader.ReadName();
                    var typeName = _reader.ReadName();
                    var occurrence = typeName.Length > 0 ? _reader.ReadInt32() : 0;
                    result = _scope.Find(key, path, typeName, occurrence);
                    if (result == null)
                    {
                        _report.Add(subject, "referenced object is missing after the restore; set to null");
                        return null;
                    }

                    break;
                }
                case RefKind.Asset:
                case RefKind.Session:
                    if (!AssetRefs.TryRead(kind, _reader, _scope.SameSession, out result))
                    {
                        _report.Add(subject, "referenced asset could not be loaded; keeps its live value");
                        return KeepCurrent;
                    }

                    break;
                default:
                    return KeepCurrent;
            }

            if (expected.IsInstanceOfType(result))
                return result;

            _report.Add(subject, $"reference resolved to a {result.GetType().Name}, which no longer fits the field; keeps its live value");
            return KeepCurrent;
        }

        private object ReadManaged(object current, string subject)
        {
            var id = _reader.ReadInt32();
            switch (id)
            {
                case FieldWriter.NullId:
                    return null;
                case FieldWriter.UnityObjectId:
                    return ReadObject(typeof(Object), subject);
                case FieldWriter.UnsupportedId:
                    return KeepCurrent;
            }

            if (id >= 0 && id < _pool.Count)
                return Instance(id, current);

            _report.Add(subject, "reference points outside the capture; keeps its live value");
            return KeepCurrent;
        }

        // Reuses the live instance when it has the captured type, so references held outside the capture stay valid.
        private object Instance(int id, object current)
        {
            var entry = _pool[id];
            if (entry.Created)
                return entry.Instance;

            entry.Created = true;
            if (entry.Type == null)
            {
                _report.Add(TypeNames.ShortName(entry.TypeName), "type no longer exists; references to it keep their live value");
                return entry.Instance = KeepCurrent;
            }

            entry.Instance = CanReuse(entry, current) ? current : Create(entry);
            _claimed.Add(entry.Instance);
            return entry.Instance;
        }

        private bool CanReuse(PoolEntry entry, object current)
        {
            if (current == null || current.GetType() != entry.Type || _claimed.Contains(current))
                return false;

            switch (ManagedTypes.ManagedKindOf(entry.Type))
            {
                case ManagedKind.String:
                case ManagedKind.Boxed:
                case ManagedKind.Unsupported:
                    return false;
                case ManagedKind.Array:
                {
                    var saved = _reader.Position;
                    _reader.Position = entry.Start;
                    var length = _reader.ReadInt32();
                    _reader.Position = saved;
                    return ((Array)current).Length == length;
                }
                default:
                    return true;
            }
        }

        private object Create(PoolEntry entry)
        {
            var saved = _reader.Position;
            try
            {
                switch (ManagedTypes.ManagedKindOf(entry.Type))
                {
                    case ManagedKind.String:
                        _reader.Position = entry.Start;
                        entry.Filled = true;
                        return _reader.ReadString();
                    case ManagedKind.Boxed:
                        _reader.Position = entry.Start;
                        entry.Filled = true;
                        return ReadValue(ManagedTypes.KindOf(entry.Type), entry.Type, null, entry.Type.Name);
                    case ManagedKind.Array:
                        _reader.Position = entry.Start;
                        return Array.CreateInstance(entry.Type.GetElementType(), _reader.ReadInt32());
                    case ManagedKind.Unsupported:
                        _report.Add(entry.Type.Name, "type can no longer be captured; references to it keep their live value");
                        return KeepCurrent;
                    default:
                        return CreateObject(entry.Type);
                }
            }
            finally
            {
                _reader.Position = saved;
            }
        }

        private void Fill(object instance, Type type)
        {
            var subject = type.Name;
            switch (ManagedTypes.ManagedKindOf(type))
            {
                case ManagedKind.Class:
                    ReadMembers(instance, type);
                    break;
                case ManagedKind.Array:
                {
                    var array = (Array)instance;
                    var itemType = type.GetElementType();
                    var kind = ManagedTypes.KindOf(itemType);
                    var length = _reader.ReadInt32();
                    for (var i = 0; i < length; i++)
                    {
                        var value = ReadValue(kind, itemType, array.GetValue(i), subject);
                        if (!ReferenceEquals(value, KeepCurrent))
                            array.SetValue(value, i);
                    }

                    break;
                }
                case ManagedKind.List:
                {
                    var list = (IList)instance;
                    var itemType = type.GetGenericArguments()[0];
                    var kind = ManagedTypes.KindOf(itemType);
                    list.Clear();
                    var count = _reader.ReadInt32();
                    for (var i = 0; i < count; i++)
                    {
                        var value = ReadValue(kind, itemType, null, subject);
                        list.Add(ReferenceEquals(value, KeepCurrent) ? DefaultOf(itemType) : value);
                    }

                    break;
                }
                case ManagedKind.HashSet:
                {
                    var (clear, add) = SetMethodsOf(type);
                    var itemType = type.GetGenericArguments()[0];
                    var kind = ManagedTypes.KindOf(itemType);
                    clear.Invoke(instance, null);
                    var count = _reader.ReadInt32();
                    for (var i = 0; i < count; i++)
                    {
                        var value = ReadValue(kind, itemType, null, subject);
                        if (!ReferenceEquals(value, KeepCurrent))
                            add.Invoke(instance, new[] { value });
                    }

                    break;
                }
                case ManagedKind.Dictionary:
                {
                    var dictionary = (IDictionary)instance;
                    var arguments = type.GetGenericArguments();
                    var keyKind = ManagedTypes.KindOf(arguments[0]);
                    var valueKind = ManagedTypes.KindOf(arguments[1]);
                    dictionary.Clear();
                    var count = _reader.ReadInt32();
                    for (var i = 0; i < count; i++)
                    {
                        var key = ReadValue(keyKind, arguments[0], null, subject);
                        var value = ReadValue(valueKind, arguments[1], null, subject);
                        if (key != null && !ReferenceEquals(key, KeepCurrent) && !ReferenceEquals(value, KeepCurrent))
                            dictionary[key] = value;
                    }

                    break;
                }
            }
        }

        private static object CreateObject(Type type)
        {
            var constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            return constructor != null ? constructor.Invoke(null) : FormatterServices.GetUninitializedObject(type);
        }

        private static object DefaultOf(Type type) => type.IsValueType ? Activator.CreateInstance(type) : null;

        private static (MethodInfo Clear, MethodInfo Add) SetMethodsOf(Type type)
        {
            if (!SetMethods.TryGetValue(type, out var methods))
                SetMethods[type] = methods = (type.GetMethod("Clear"), type.GetMethod("Add"));
            return methods;
        }

        private sealed class PoolEntry
        {
            public PoolEntry(string typeName, Type type, long start)
            {
                TypeName = typeName;
                Type = type;
                Start = start;
            }

            public string TypeName { get; }

            public Type Type { get; }

            public long Start { get; }

            public bool Created { get; set; }

            public bool Filled { get; set; }

            public object Instance { get; set; }
        }
    }
}
