using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    internal sealed class MemberLayout
    {
        private readonly FieldInfo _field;
        private readonly PropertyInfo _property;

        public MemberLayout(string name, Type type, Type declaringType, FieldInfo field, PropertyInfo property)
        {
            Name = name;
            Type = type;
            Kind = ManagedTypes.KindOf(type);
            TypeHash = StableHash(type.FullName ?? type.Name);
            Subject = $"{declaringType.Name}.{name}";
            _field = field;
            _property = property;
        }

        public string Name { get; }

        public Type Type { get; }

        public ValueKind Kind { get; }

        public int TypeHash { get; }

        public string Subject { get; }

        public object GetValue(object target) => _field != null ? _field.GetValue(target) : _property.GetValue(target);

        public void SetValue(object target, object value)
        {
            if (_field != null)
                _field.SetValue(target, value);
            else
                _property.SetValue(target, value);
        }

        private static int StableHash(string text)
        {
            unchecked
            {
                var hash = (int)2166136261;
                foreach (var character in text)
                    hash = (hash ^ character) * 16777619;
                return hash;
            }
        }
    }

    // Every instance field is captured unless it is [NoSnapshot], a delegate, event, pointer or native handle;
    // properties are captured only with [Snapshot]. Members the codec cannot handle are listed for the coverage report.
    internal sealed class TypeLayout
    {
        private const BindingFlags DeclaredMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<Type, TypeLayout> Cache = new();

        private readonly Dictionary<string, MemberLayout> _byName = new();

        private TypeLayout(Type type)
        {
            var members = new List<MemberLayout>();
            for (var current = type; IsCapturedLevel(current, type); current = current.BaseType)
            {
                foreach (var field in current.GetFields(DeclaredMembers))
                    Consider(members, current, field.Name, field.FieldType, field, null, field.IsDefined(typeof(NoSnapshotAttribute), false));

                foreach (var property in current.GetProperties(DeclaredMembers))
                {
                    var captured = property.IsDefined(typeof(SnapshotAttribute), false) && property.CanRead && property.CanWrite
                                   && property.GetIndexParameters().Length == 0;
                    if (captured)
                        Consider(members, current, property.Name, property.PropertyType, null, property, property.IsDefined(typeof(NoSnapshotAttribute), false));
                }
            }

            Members = members.ToArray();
        }

        public MemberLayout[] Members { get; }

        public List<(string Subject, string Reason)> Skipped { get; } = new();

        public static TypeLayout Of(Type type)
        {
            if (!Cache.TryGetValue(type, out var layout))
                Cache[type] = layout = new TypeLayout(type);
            return layout;
        }

        public bool TryGetMember(string name, out MemberLayout member) => _byName.TryGetValue(name, out member);

        private void Consider(List<MemberLayout> members, Type declaringType, string name, Type memberType, FieldInfo field, PropertyInfo property, bool excluded)
        {
            if (excluded || memberType.IsDefined(typeof(NoSnapshotAttribute), false))
                return;

            switch (ManagedTypes.KindOf(memberType))
            {
                case ValueKind.Skip:
                    return;
                case ValueKind.Unsupported:
                    Skipped.Add(($"{declaringType.Name}.{name}", $"{memberType.Name} holds a native handle and cannot be captured"));
                    return;
            }

            var uniqueName = _byName.ContainsKey(name) ? $"{declaringType.Name}.{name}" : name;
            var member = new MemberLayout(uniqueName, memberType, declaringType, field, property);
            members.Add(member);
            _byName.Add(uniqueName, member);
        }

        private static bool IsCapturedLevel(Type level, Type root) =>
            level != null && level != typeof(object) && level != typeof(ValueType) && level != typeof(MonoBehaviour)
            && level != typeof(ScriptableObject) && (level == root || !ManagedTypes.IsEngineAssembly(level.Assembly));
    }
}
