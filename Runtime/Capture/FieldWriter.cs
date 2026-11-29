using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Capture
{
    // Field values are written inline. Managed objects (classes, collections, boxed values) are written once into a pool
    // at the end of the capture and referenced by id, so shared references and cycles survive a restore.
    internal sealed class FieldWriter
    {
        public const int NullId = -1;
        public const int UnityObjectId = -2;
        public const int UnsupportedId = -3;

        private readonly SnapshotWriter _writer;
        private readonly CoverageReport _report;
        private readonly CaptureFilter _filter;
        private readonly Dictionary<object, int> _ids = new(ReferenceComparer.Instance);
        private readonly List<object> _pool = new();

        public FieldWriter(SnapshotWriter writer, CoverageReport report, CaptureFilter filter)
        {
            _writer = writer;
            _report = report;
            _filter = filter;
        }

        public void WriteMembers(object target, Type type)
        {
            var layout = TypeLayout.Of(type);
            foreach (var (subject, reason) in layout.Skipped)
                _report.Add(subject, reason);

            var members = _filter.ExcludedFields.Count == 0
                ? layout.Members
                : layout.Members.Where(member => !_filter.ExcludesField(member.Subject)).ToArray();

            _writer.Write(members.Length);
            foreach (var member in members)
            {
                _writer.WriteName(member.Name);
                _writer.Write(member.TypeHash);
                var start = _writer.BeginBlock();
                try
                {
                    WriteValue(member.Kind, member.Type, member.GetValue(target), member.Subject);
                }
                catch (Exception exception)
                {
                    _writer.Rewind(start);
                    _report.Add(member.Subject, $"capture failed: {exception.Message}");
                }

                _writer.EndBlock(start);
            }
        }

        public void WritePool()
        {
            var countPosition = _writer.BaseStream.Position;
            _writer.Write(0);
            for (var i = 0; i < _pool.Count; i++)
            {
                var value = _pool[i];
                var type = value.GetType();
                _writer.WriteName(TypeNames.Of(type));
                var start = _writer.BeginBlock();
                try
                {
                    WriteBody(value, type);
                }
                catch (Exception exception)
                {
                    _writer.Rewind(start);
                    _report.Add(type.Name, $"capture failed: {exception.Message}");
                }

                _writer.EndBlock(start);
            }

            var end = _writer.BaseStream.Position;
            _writer.BaseStream.Position = countPosition;
            _writer.Write(_pool.Count);
            _writer.BaseStream.Position = end;
        }

        private void WriteValue(ValueKind kind, Type type, object value, string subject)
        {
            switch (kind)
            {
                case ValueKind.Boolean: _writer.Write((bool)value); break;
                case ValueKind.Byte: _writer.Write((byte)value); break;
                case ValueKind.SByte: _writer.Write((sbyte)value); break;
                case ValueKind.Int16: _writer.Write((short)value); break;
                case ValueKind.UInt16: _writer.Write((ushort)value); break;
                case ValueKind.Int32: _writer.Write((int)value); break;
                case ValueKind.UInt32: _writer.Write((uint)value); break;
                case ValueKind.Int64: _writer.Write((long)value); break;
                case ValueKind.UInt64: _writer.Write((ulong)value); break;
                case ValueKind.Single: _writer.Write((float)value); break;
                case ValueKind.Double: _writer.Write((double)value); break;
                case ValueKind.Char: _writer.Write((char)value); break;
                case ValueKind.Decimal: _writer.Write((decimal)value); break;
                case ValueKind.Vector2: _writer.Write((Vector2)value); break;
                case ValueKind.Vector3: _writer.Write((Vector3)value); break;
                case ValueKind.Vector4: _writer.Write((Vector4)value); break;
                case ValueKind.Quaternion: _writer.Write((Quaternion)value); break;
                case ValueKind.Color: _writer.Write((Color)value); break;
                case ValueKind.Struct: WriteMembers(value, type); break;
                case ValueKind.UnityObject: WriteObject(value as Object, subject); break;
                case ValueKind.Managed: WriteManaged(value, subject); break;
                case ValueKind.Custom:
                {
                    ValueHandler.TryGet(type, out var handler);
                    handler.Write(_writer, value);
                    break;
                }
                case ValueKind.String:
                {
                    _writer.Write(value != null);
                    if (value != null)
                        _writer.Write((string)value);
                    break;
                }
                case ValueKind.Enum:
                {
                    var underlying = Enum.GetUnderlyingType(type);
                    WriteValue(ManagedTypes.KindOf(underlying), underlying, Convert.ChangeType(value, underlying), subject);
                    break;
                }
                case ValueKind.Nullable:
                {
                    _writer.Write(value != null);
                    if (value == null)
                        break;
                    var underlying = Nullable.GetUnderlyingType(type);
                    WriteValue(ManagedTypes.KindOf(underlying), underlying, value, subject);
                    break;
                }
            }
        }

        private void WriteObject(Object obj, string subject)
        {
            if (obj == null)
            {
                _writer.Write((byte)RefKind.Null);
                return;
            }

            var gameObject = obj switch
            {
                GameObject go => go,
                Component component => component.gameObject,
                _ => null,
            };

            if (gameObject == null || !gameObject.scene.IsValid())
            {
                AssetRefs.Write(_writer, obj);
                return;
            }

            var owner = gameObject.GetComponentInParent<SnapshotId>(true);
            if (owner == null)
            {
                _report.Add(subject, $"refers to '{gameObject.name}', which has no SnapshotId above it; keeps its live value on restore");
                _writer.Write((byte)RefKind.Unresolved);
                return;
            }

            _writer.Write((byte)RefKind.Scene);
            _writer.Write(owner.Key);
            _writer.WriteName(HierarchyPath.From(owner.transform, gameObject.transform));
            if (obj is Component target)
            {
                _writer.WriteName(TypeNames.Of(target.GetType()));
                _writer.Write(ComponentLookup.Occurrence(target));
            }
            else
            {
                _writer.WriteName(string.Empty);
            }
        }

        private void WriteManaged(object value, string subject)
        {
            switch (value)
            {
                case null:
                    _writer.Write(NullId);
                    return;
                case Object unityObject:
                    _writer.Write(UnityObjectId);
                    WriteObject(unityObject, subject);
                    return;
            }

            if (!_ids.TryGetValue(value, out var id))
            {
                if (ManagedTypes.ManagedKindOf(value.GetType()) == ManagedKind.Unsupported)
                {
                    _report.Add(subject, $"{value.GetType().Name} cannot be captured; keeps its live value on restore");
                    _writer.Write(UnsupportedId);
                    return;
                }

                id = _pool.Count;
                _pool.Add(value);
                _ids.Add(value, id);
            }

            _writer.Write(id);
        }

        private void WriteBody(object value, Type type)
        {
            var subject = type.Name;
            switch (ManagedTypes.ManagedKindOf(type))
            {
                case ManagedKind.String:
                    _writer.Write((string)value);
                    break;
                case ManagedKind.Boxed:
                    WriteValue(ManagedTypes.KindOf(type), type, value, subject);
                    break;
                case ManagedKind.Class:
                    WriteMembers(value, type);
                    break;
                case ManagedKind.Array:
                    WriteItems((IEnumerable)value, ((Array)value).Length, type.GetElementType(), subject);
                    break;
                case ManagedKind.List:
                case ManagedKind.HashSet:
                    WriteItems((IEnumerable)value, ((IEnumerable)value).Cast<object>().Count(), type.GetGenericArguments()[0], subject);
                    break;
                case ManagedKind.Dictionary:
                {
                    var dictionary = (IDictionary)value;
                    var arguments = type.GetGenericArguments();
                    var keyKind = ManagedTypes.KindOf(arguments[0]);
                    var valueKind = ManagedTypes.KindOf(arguments[1]);
                    _writer.Write(dictionary.Count);
                    foreach (DictionaryEntry entry in dictionary)
                    {
                        WriteValue(keyKind, arguments[0], entry.Key, subject);
                        WriteValue(valueKind, arguments[1], entry.Value, subject);
                    }

                    break;
                }
            }
        }

        private void WriteItems(IEnumerable items, int count, Type itemType, string subject)
        {
            var kind = ManagedTypes.KindOf(itemType);
            _writer.Write(count);
            foreach (var item in items)
                WriteValue(kind, itemType, item, subject);
        }
    }
}
