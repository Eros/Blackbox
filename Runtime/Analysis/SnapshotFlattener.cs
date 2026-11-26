using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Nerdova.Blackbox
{
    // One captured value, addressed by object, node, component and field.
    internal readonly struct FlatValue
    {
        public FlatValue(Hash128 objectKey, string objectName, string component, string field, string text, float[] numbers, bool isNull)
        {
            ObjectKey = objectKey;
            ObjectName = objectName;
            Component = component;
            Field = field;
            Text = text;
            Numbers = numbers;
            IsNull = isNull;
        }

        public Hash128 ObjectKey { get; }

        public string ObjectName { get; }

        // Node path and component, such as "Arm#0/Walker".
        public string Component { get; }

        public string Field { get; }

        public string Text { get; }

        // Set for floating-point values, so they compare within a tolerance and NaN can be spotted.
        public float[] Numbers { get; }

        public bool IsNull { get; }

        public bool IsNotFinite => Numbers != null && Numbers.Any(number => float.IsNaN(number) || float.IsInfinity(number));
    }

    // Reads a snapshot into flat values without touching the scene, for diffs and reports. Entity sections are not read.
    internal sealed class SnapshotFlattener
    {
        private const int MaxItems = 16;

        private readonly SnapshotReader _reader;
        private readonly Dictionary<Hash128, string> _rootNames = new();
        private readonly List<(string TypeName, Type Type, long Start)> _pool = new();
        private readonly Dictionary<string, FlatValue> _values = new();
        private readonly HashSet<int> _visiting = new();
        private Hash128 _objectKey;
        private string _objectName;
        private string _component;

        private SnapshotFlattener(SnapshotReader reader) => _reader = reader;

        public static Dictionary<string, FlatValue> Flatten(Snapshot snapshot)
        {
            using var reader = snapshot.OpenReader();
            var flattener = new SnapshotFlattener(reader);
            flattener.Read();
            return flattener._values;
        }

        private void Read()
        {
            var (_, version) = SnapshotFormat.ReadHeader(_reader);
            var sceneCount = _reader.ReadInt32();
            for (var i = 0; i < sceneCount; i++)
            {
                _reader.ReadName();
                _reader.ReadName();
            }

            var filteredCount = _reader.ReadInt32();
            for (var i = 0; i < filteredCount; i++)
                _reader.ReadHash128();
            FlattenTime();
            _reader.ReadUInt32();

            var systems = ReadBlocks();
            if (version >= SnapshotFormat.FirstVersionWithSections)
                ReadBlocks();

            var roots = ReadRoots();
            var poolCount = _reader.ReadInt32();
            for (var i = 0; i < poolCount; i++)
            {
                var typeName = _reader.ReadName();
                _pool.Add((typeName, TypeNames.Resolve(typeName), _reader.SkipBlock()));
            }

            foreach (var (key, start, length) in systems)
            {
                _objectKey = default;
                _objectName = "Systems";
                _component = key;
                Add("data", BlockText(start, length), null, false);
            }

            // Spawned objects share names such as "Walker(Clone)", so those get a short ID derived from their stable key.
            var sharedNames = new HashSet<string>(roots.GroupBy(root => root.Name).Where(group => group.Count() > 1).Select(group => group.Key));
            foreach (var root in roots)
                FlattenRoot(root, sharedNames.Contains(root.Name));
        }

        private void FlattenTime()
        {
            _objectKey = default;
            _objectName = "Time";
            _component = "Time";
            _reader.ReadInt32();
            _reader.ReadDouble();
            AddNumber("timeScale", _reader.ReadSingle());
            AddNumber("fixedDeltaTime", _reader.ReadSingle());
            AddNumber("captureDeltaTime", _reader.ReadSingle());
            _component = "Random";
            FlattenMembers("state.", typeof(UnityEngine.Random.State));
        }

        private List<(string Key, long Start, int Length)> ReadBlocks()
        {
            var blocks = new List<(string, long, int)>();
            var count = _reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var key = _reader.ReadString();
                var length = _reader.ReadInt32();
                blocks.Add((key, _reader.Position, length));
                _reader.Position += length;
            }

            return blocks;
        }

        private List<RootRecord> ReadRoots()
        {
            var roots = new List<RootRecord>();
            var count = _reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var root = new RootRecord { Key = _reader.ReadHash128(), Name = _reader.ReadName(), Embedded = _reader.ReadBoolean() };
                SkipReference((RefKind)_reader.ReadByte());
                root.SceneName = _reader.ReadName();
                root.ScenePath = _reader.ReadName();
                if (_reader.ReadBoolean())
                {
                    _reader.ReadHash128();
                    _reader.ReadName();
                }

                var nodeCount = _reader.ReadInt32();
                for (var n = 0; n < nodeCount; n++)
                {
                    var node = new NodeRecord { Path = _reader.ReadName(), Active = _reader.ReadBoolean() };
                    var componentCount = _reader.ReadInt32();
                    for (var c = 0; c < componentCount; c++)
                    {
                        var component = new ComponentRecord
                        {
                            TypeName = _reader.ReadName(),
                            Occurrence = _reader.ReadInt32(),
                            Enabled = _reader.ReadByte(),
                            Kind = (SerializerKind)_reader.ReadByte(),
                            Version = _reader.ReadByte(),
                            Start = _reader.SkipBlock(),
                        };
                        component.CustomStart = _reader.ReadBoolean() ? _reader.SkipBlock() : -1;
                        node.Components.Add(component);
                    }

                    root.Nodes.Add(node);
                }

                roots.Add(root);
                _rootNames[root.Key] = root.Name;
            }

            return roots;
        }

        private void FlattenRoot(RootRecord root, bool sharedName)
        {
            _objectKey = root.Key;
            _objectName = sharedName ? $"{root.Name} #{(uint)root.Key.GetHashCode() % 0xFFFFFF:x6}" : root.Name;
            foreach (var node in root.Nodes)
            {
                _component = node.Path;
                Add("active", node.Active ? "true" : "false", null, false);
                foreach (var component in node.Components)
                {
                    var typeName = TypeNames.ShortName(component.TypeName);
                    _component = (node.Path.Length > 0 ? node.Path + "/" : string.Empty) + typeName + (component.Occurrence > 0 ? $"#{component.Occurrence}" : string.Empty);
                    if (component.Enabled != 0)
                        Add("enabled", component.Enabled == 2 ? "true" : "false", null, false);

                    _reader.Position = component.Start - sizeof(int);
                    var length = _reader.ReadInt32();
                    if (length > 0)
                    {
                        try
                        {
                            FlattenComponent(component);
                        }
                        catch (Exception)
                        {
                            Add("(data)", "(could not be read)", null, false);
                        }
                    }

                    if (component.CustomStart >= 0)
                    {
                        _reader.Position = component.CustomStart - sizeof(int);
                        Add("(custom data)", BlockText(component.CustomStart, _reader.ReadInt32()), null, false);
                    }
                }
            }
        }

        private void FlattenComponent(ComponentRecord component)
        {
            _reader.Position = component.Start;
            switch (component.Kind)
            {
                case SerializerKind.Transform:
                    AddVector("localPosition", _reader.ReadVector3());
                    AddRotation("localRotation", _reader.ReadQuaternion());
                    AddVector("localScale", _reader.ReadVector3());
                    if (!_reader.ReadBoolean())
                        return;
                    AddVector("anchorMin", _reader.ReadVector2());
                    AddVector("anchorMax", _reader.ReadVector2());
                    AddVector("pivot", _reader.ReadVector2());
                    AddVector("sizeDelta", _reader.ReadVector2());
                    AddVector("anchoredPosition", _reader.ReadVector2());
                    break;
                case SerializerKind.Rigidbody:
                    AddVector("position", _reader.ReadVector3());
                    AddRotation("rotation", _reader.ReadQuaternion());
                    AddVector("linearVelocity", _reader.ReadVector3());
                    AddVector("angularVelocity", _reader.ReadVector3());
                    Add("isKinematic", Bool(_reader.ReadBoolean()), null, false);
                    Add("sleeping", Bool(_reader.ReadBoolean()), null, false);
                    break;
                case SerializerKind.Rigidbody2D:
                    AddVector("position", _reader.ReadVector2());
                    AddNumber("rotation", _reader.ReadSingle());
                    AddVector("linearVelocity", _reader.ReadVector2());
                    AddNumber("angularVelocity", _reader.ReadSingle());
                    Add("bodyType", ((RigidbodyType2D)_reader.ReadInt32()).ToString(), null, false);
                    Add("sleeping", Bool(_reader.ReadBoolean()), null, false);
                    break;
                case SerializerKind.Animator:
                    FlattenAnimator();
                    break;
                case SerializerKind.Fields:
                {
                    var type = TypeNames.Resolve(component.TypeName);
                    if (type == null)
                        Add("(fields)", "(type no longer exists)", null, false);
                    else
                        FlattenMembers(string.Empty, type);
                    break;
                }
            }
        }

        private void FlattenAnimator()
        {
            var layers = _reader.ReadInt32();
            for (var i = 0; i < layers; i++)
            {
                Add($"layer{i}.state", _reader.ReadInt32().ToString(CultureInfo.InvariantCulture), null, false);
                AddNumber($"layer{i}.normalizedTime", _reader.ReadSingle());
                AddNumber($"layer{i}.weight", _reader.ReadSingle());
            }

            var parameters = _reader.ReadInt32();
            for (var i = 0; i < parameters; i++)
            {
                var name = $"parameter {_reader.ReadInt32()}";
                switch ((AnimatorControllerParameterType)_reader.ReadByte())
                {
                    case AnimatorControllerParameterType.Float:
                        AddNumber(name, _reader.ReadSingle());
                        break;
                    case AnimatorControllerParameterType.Int:
                        Add(name, _reader.ReadInt32().ToString(CultureInfo.InvariantCulture), null, false);
                        break;
                    default:
                        Add(name, Bool(_reader.ReadBoolean()), null, false);
                        break;
                }
            }
        }

        private void FlattenMembers(string prefix, Type type)
        {
            var layout = TypeLayout.Of(type);
            var count = _reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var name = _reader.ReadName();
                var typeHash = _reader.ReadInt32();
                var length = _reader.ReadInt32();
                var end = _reader.Position + length;
                var path = prefix + name;
                if (length > 0)
                {
                    if (layout.TryGetMember(name, out var member) && member.TypeHash == typeHash)
                        FlattenValue(path, member.Kind, member.Type);
                    else
                        Add(path, "(field changed since the capture)", null, false);
                }

                _reader.Position = end;
            }
        }

        private void FlattenValue(string path, ValueKind kind, Type type)
        {
            switch (kind)
            {
                case ValueKind.Boolean: Add(path, Bool(_reader.ReadBoolean()), null, false); break;
                case ValueKind.Byte: AddInteger(path, _reader.ReadByte()); break;
                case ValueKind.SByte: AddInteger(path, _reader.ReadSByte()); break;
                case ValueKind.Int16: AddInteger(path, _reader.ReadInt16()); break;
                case ValueKind.UInt16: AddInteger(path, _reader.ReadUInt16()); break;
                case ValueKind.Int32: AddInteger(path, _reader.ReadInt32()); break;
                case ValueKind.UInt32: AddInteger(path, _reader.ReadUInt32()); break;
                case ValueKind.Int64: AddInteger(path, _reader.ReadInt64()); break;
                case ValueKind.UInt64: Add(path, _reader.ReadUInt64().ToString(CultureInfo.InvariantCulture), null, false); break;
                case ValueKind.Single: AddNumber(path, _reader.ReadSingle()); break;
                case ValueKind.Double: AddNumber(path, (float)_reader.ReadDouble()); break;
                case ValueKind.Char: Add(path, _reader.ReadChar().ToString(), null, false); break;
                case ValueKind.Decimal: Add(path, _reader.ReadDecimal().ToString(CultureInfo.InvariantCulture), null, false); break;
                case ValueKind.Vector2: AddVector(path, _reader.ReadVector2()); break;
                case ValueKind.Vector3: AddVector(path, _reader.ReadVector3()); break;
                case ValueKind.Vector4: AddVector(path, _reader.ReadVector4()); break;
                case ValueKind.Quaternion: AddRotation(path, _reader.ReadQuaternion()); break;
                case ValueKind.Color: AddVector(path, (Vector4)_reader.ReadColor()); break;
                case ValueKind.String:
                {
                    var present = _reader.ReadBoolean();
                    Add(path, present ? $"\"{_reader.ReadString()}\"" : "null", null, !present);
                    break;
                }
                case ValueKind.Struct: FlattenMembers(path + ".", type); break;
                case ValueKind.UnityObject: FlattenReference(path); break;
                case ValueKind.Managed: FlattenManaged(path); break;
                case ValueKind.Custom:
                {
                    ValueHandler.TryGet(type, out var handler);
                    var value = handler.Read(_reader);
                    Add(path, ReferenceEquals(value, FieldReader.KeepCurrent) ? "(unresolved)" : value?.ToString() ?? "null", null, value == null);
                    break;
                }
                case ValueKind.Enum:
                {
                    var underlying = Enum.GetUnderlyingType(type);
                    var start = _reader.Position;
                    var raw = ReadInteger(ManagedTypes.KindOf(underlying));
                    Add(path, raw.HasValue ? Enum.ToObject(type, raw.Value).ToString() : "(unreadable)", null, false);
                    if (!raw.HasValue)
                        _reader.Position = start;
                    break;
                }
                case ValueKind.Nullable:
                    if (_reader.ReadBoolean())
                    {
                        var underlying = Nullable.GetUnderlyingType(type);
                        FlattenValue(path, ManagedTypes.KindOf(underlying), underlying);
                    }
                    else
                    {
                        Add(path, "null", null, true);
                    }

                    break;
            }
        }

        private long? ReadInteger(ValueKind kind) => kind switch
        {
            ValueKind.Byte => _reader.ReadByte(),
            ValueKind.SByte => _reader.ReadSByte(),
            ValueKind.Int16 => _reader.ReadInt16(),
            ValueKind.UInt16 => _reader.ReadUInt16(),
            ValueKind.Int32 => _reader.ReadInt32(),
            ValueKind.UInt32 => _reader.ReadUInt32(),
            ValueKind.Int64 => _reader.ReadInt64(),
            ValueKind.UInt64 => (long)_reader.ReadUInt64(),
            _ => null,
        };

        private void FlattenReference(string path)
        {
            var kind = (RefKind)_reader.ReadByte();
            switch (kind)
            {
                case RefKind.Null:
                    Add(path, "null", null, true);
                    break;
                case RefKind.Scene:
                {
                    var key = _reader.ReadHash128();
                    var nodePath = _reader.ReadName();
                    var typeName = _reader.ReadName();
                    if (typeName.Length > 0)
                        _reader.ReadInt32();
                    var owner = _rootNames.TryGetValue(key, out var name) ? name : "(object outside the capture)";
                    var target = owner + (nodePath.Length > 0 ? "/" + nodePath : string.Empty) + (typeName.Length > 0 ? $" ({TypeNames.ShortName(typeName)})" : string.Empty);
                    Add(path, target, null, false);
                    break;
                }
                case RefKind.Asset:
                {
                    var guid = _reader.ReadName();
                    var localId = _reader.ReadInt64();
                    Add(path, $"asset {guid}" + (localId != 0 ? $":{localId}" : string.Empty), null, false);
                    break;
                }
                case RefKind.Session:
                    Add(path, $"object #{_reader.ReadInt32()} from that session", null, false);
                    break;
                default:
                    Add(path, "(unresolved reference)", null, false);
                    break;
            }
        }

        private void SkipReference(RefKind kind)
        {
            switch (kind)
            {
                case RefKind.Scene:
                    _reader.ReadHash128();
                    _reader.ReadName();
                    if (_reader.ReadName().Length > 0)
                        _reader.ReadInt32();
                    break;
                case RefKind.Asset:
                    _reader.ReadName();
                    _reader.ReadInt64();
                    break;
                case RefKind.Session:
                    _reader.ReadInt32();
                    break;
            }
        }

        // Shared objects and cycles are written once into the pool; a reference already being expanded is shown, not followed.
        private void FlattenManaged(string path)
        {
            var id = _reader.ReadInt32();
            switch (id)
            {
                case FieldWriter.NullId:
                    Add(path, "null", null, true);
                    return;
                case FieldWriter.UnityObjectId:
                    FlattenReference(path);
                    return;
                case FieldWriter.UnsupportedId:
                    Add(path, "(not captured)", null, false);
                    return;
            }

            if (id < 0 || id >= _pool.Count)
            {
                Add(path, "(reference outside the capture)", null, false);
                return;
            }

            var (typeName, type, start) = _pool[id];
            if (type == null)
            {
                Add(path, $"({TypeNames.ShortName(typeName)} no longer exists)", null, false);
                return;
            }

            if (!_visiting.Add(id))
            {
                Add(path, $"(cycle back to a {type.Name})", null, false);
                return;
            }

            var saved = _reader.Position;
            _reader.Position = start;
            try
            {
                FlattenPoolEntry(path, type);
            }
            finally
            {
                _reader.Position = saved;
                _visiting.Remove(id);
            }
        }

        private void FlattenPoolEntry(string path, Type type)
        {
            switch (ManagedTypes.ManagedKindOf(type))
            {
                case ManagedKind.String:
                    Add(path, $"\"{_reader.ReadString()}\"", null, false);
                    break;
                case ManagedKind.Boxed:
                    FlattenValue(path, ManagedTypes.KindOf(type), type);
                    break;
                case ManagedKind.Class:
                    FlattenMembers(path + ".", type);
                    break;
                case ManagedKind.Array:
                    FlattenItems(path, type.GetElementType());
                    break;
                case ManagedKind.List:
                case ManagedKind.HashSet:
                    FlattenItems(path, type.GetGenericArguments()[0]);
                    break;
                case ManagedKind.Dictionary:
                {
                    var arguments = type.GetGenericArguments();
                    var keyKind = ManagedTypes.KindOf(arguments[0]);
                    var valueKind = ManagedTypes.KindOf(arguments[1]);
                    var count = _reader.ReadInt32();
                    AddInteger(path + ".Count", count);
                    for (var i = 0; i < Math.Min(count, MaxItems); i++)
                    {
                        var keyPath = $"{path}.key{i}";
                        FlattenValue(keyPath, keyKind, arguments[0]);
                        var keyText = _values.Remove(KeyOf(keyPath), out var key) ? key.Text : i.ToString(CultureInfo.InvariantCulture);
                        FlattenValue($"{path}[{keyText}]", valueKind, arguments[1]);
                    }

                    break;
                }
            }
        }

        private void FlattenItems(string path, Type itemType)
        {
            var kind = ManagedTypes.KindOf(itemType);
            var count = _reader.ReadInt32();
            AddInteger(path + ".Count", count);
            for (var i = 0; i < Math.Min(count, MaxItems); i++)
                FlattenValue($"{path}[{i}]", kind, itemType);
        }

        private string BlockText(long start, int length)
        {
            var saved = _reader.Position;
            _reader.Position = start;
            var bytes = _reader.ReadBytes(length);
            _reader.Position = saved;
            var hash = 17;
            foreach (var value in bytes)
                hash = unchecked(hash * 31 + value);
            return $"{length} bytes, checksum {hash:x8}";
        }

        private void AddNumber(string field, float value) => Add(field, value.ToString("G6", CultureInfo.InvariantCulture), new[] { value }, false);

        private void AddInteger(string field, long value) => Add(field, value.ToString(CultureInfo.InvariantCulture), null, false);

        private void AddVector(string field, Vector4 value) => AddVector(field, value, 4);

        private void AddVector(string field, Vector3 value) => AddVector(field, value, 3);

        private void AddVector(string field, Vector2 value) => AddVector(field, value, 2);

        // Shown as Euler angles but compared as a quaternion: near 90 degrees of pitch, Euler angles of one orientation can
        // differ by whole degrees. q and -q are the same rotation, so the sign is normalised.
        private void AddRotation(string field, Quaternion value)
        {
            var sign = value.w < 0f ? -1f : 1f;
            var euler = value.eulerAngles;
            var text = "(" + string.Join(", ", new[] { euler.x, euler.y, euler.z }.Select(number => number.ToString("G4", CultureInfo.InvariantCulture))) + ")";
            Add(field, text, new[] { value.x * sign, value.y * sign, value.z * sign, value.w * sign }, false);
        }

        private void AddVector(string field, Vector4 value, int size)
        {
            var numbers = new float[size];
            for (var i = 0; i < size; i++)
                numbers[i] = value[i];
            Add(field, "(" + string.Join(", ", numbers.Select(number => number.ToString("G4", CultureInfo.InvariantCulture))) + ")", numbers, false);
        }

        private void Add(string field, string text, float[] numbers, bool isNull) =>
            _values[KeyOf(field)] = new FlatValue(_objectKey, _objectName, _component, field, text, numbers, isNull);

        private string KeyOf(string field) => $"{_objectKey}|{_component}|{field}";

        private static string Bool(bool value) => value ? "true" : "false";
    }
}
