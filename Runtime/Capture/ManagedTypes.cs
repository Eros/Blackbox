using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Capture
{
    internal enum ValueKind : byte
    {
        Unsupported,
        Skip,
        Boolean,
        Byte,
        SByte,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Int64,
        UInt64,
        Single,
        Double,
        Char,
        Decimal,
        Enum,
        Nullable,
        String,
        Vector2,
        Vector3,
        Vector4,
        Quaternion,
        Color,
        Struct,
        UnityObject,
        Managed,
        Custom,
    }

    internal enum ManagedKind : byte
    {
        Unsupported,
        String,
        Array,
        List,
        Dictionary,
        HashSet,
        Boxed,
        Class,
    }

    internal static class ManagedTypes
    {
        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<Type, ValueKind> ValueKinds = new();
        private static readonly Dictionary<Type, ManagedKind> ManagedKinds = new();
        private static readonly Dictionary<Type, bool> NativeHandles = new();
        private static readonly Dictionary<Assembly, bool> EngineAssemblies = new();

        public static ValueKind KindOf(Type type)
        {
            if (!ValueKinds.TryGetValue(type, out var kind))
                ValueKinds[type] = kind = Classify(type);
            return kind;
        }

        public static ManagedKind ManagedKindOf(Type type)
        {
            if (!ManagedKinds.TryGetValue(type, out var kind))
                ManagedKinds[type] = kind = ClassifyManaged(type);
            return kind;
        }

        public static bool IsEngineAssembly(Assembly assembly)
        {
            if (EngineAssemblies.TryGetValue(assembly, out var engine))
                return engine;

            var name = assembly.GetName().Name;
            engine = name is "mscorlib" or "netstandard"
                     || name.StartsWith("System", StringComparison.Ordinal)
                     || name.StartsWith("UnityEngine", StringComparison.Ordinal)
                     || name.StartsWith("UnityEditor", StringComparison.Ordinal)
                     || name.StartsWith("Unity.", StringComparison.Ordinal);
            EngineAssemblies[assembly] = engine;
            return engine;
        }

        private static ValueKind Classify(Type type)
        {
            if (ValueHandler.TryGet(type, out _))
                return ValueKind.Custom;
            if (type.IsPointer || type == typeof(IntPtr) || type == typeof(UIntPtr)
                || typeof(Delegate).IsAssignableFrom(type) || typeof(UnityEventBase).IsAssignableFrom(type))
                return ValueKind.Skip;
            if (type.IsEnum)
                return ValueKind.Enum;
            if (Nullable.GetUnderlyingType(type) != null)
                return ValueKind.Nullable;

            switch (Type.GetTypeCode(type))
            {
                case TypeCode.Boolean: return ValueKind.Boolean;
                case TypeCode.Byte: return ValueKind.Byte;
                case TypeCode.SByte: return ValueKind.SByte;
                case TypeCode.Int16: return ValueKind.Int16;
                case TypeCode.UInt16: return ValueKind.UInt16;
                case TypeCode.Int32: return ValueKind.Int32;
                case TypeCode.UInt32: return ValueKind.UInt32;
                case TypeCode.Int64: return ValueKind.Int64;
                case TypeCode.UInt64: return ValueKind.UInt64;
                case TypeCode.Single: return ValueKind.Single;
                case TypeCode.Double: return ValueKind.Double;
                case TypeCode.Char: return ValueKind.Char;
                case TypeCode.Decimal: return ValueKind.Decimal;
                case TypeCode.String: return ValueKind.String;
            }

            if (type == typeof(Vector2))
                return ValueKind.Vector2;
            if (type == typeof(Vector3))
                return ValueKind.Vector3;
            if (type == typeof(Vector4))
                return ValueKind.Vector4;
            if (type == typeof(Quaternion))
                return ValueKind.Quaternion;
            if (type == typeof(Color))
                return ValueKind.Color;
            if (typeof(Object).IsAssignableFrom(type))
                return ValueKind.UnityObject;
            if (type.IsValueType)
                return HasNativeHandle(type) ? ValueKind.Unsupported : ValueKind.Struct;
            return ValueKind.Managed;
        }

        private static ManagedKind ClassifyManaged(Type type)
        {
            if (type == typeof(string))
                return ManagedKind.String;
            if (type.IsArray)
                return type.GetArrayRank() == 1 && IsSupported(type.GetElementType()) ? ManagedKind.Array : ManagedKind.Unsupported;
            if (type.IsValueType)
                return IsSupported(type) ? ManagedKind.Boxed : ManagedKind.Unsupported;

            if (type.IsGenericType)
            {
                var definition = type.GetGenericTypeDefinition();
                var arguments = type.GetGenericArguments();
                if (definition == typeof(List<>))
                    return IsSupported(arguments[0]) ? ManagedKind.List : ManagedKind.Unsupported;
                if (definition == typeof(HashSet<>))
                    return IsSupported(arguments[0]) ? ManagedKind.HashSet : ManagedKind.Unsupported;
                if (definition == typeof(Dictionary<,>))
                    return IsSupported(arguments[0]) && IsSupported(arguments[1]) ? ManagedKind.Dictionary : ManagedKind.Unsupported;
            }

            return KindOf(type) == ValueKind.Skip || IsEngineAssembly(type.Assembly) || HasNativeHandle(type)
                ? ManagedKind.Unsupported
                : ManagedKind.Class;
        }

        private static bool IsSupported(Type type) => KindOf(type) is not (ValueKind.Unsupported or ValueKind.Skip);

        private static bool HasNativeHandle(Type type)
        {
            if (NativeHandles.TryGetValue(type, out var result))
                return result;

            NativeHandles[type] = false;
            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                foreach (var field in current.GetFields(InstanceFields))
                {
                    var fieldType = field.FieldType;
                    var handle = fieldType.IsPointer || fieldType == typeof(IntPtr) || fieldType == typeof(UIntPtr)
                                 || fieldType.IsValueType && !fieldType.IsPrimitive && !fieldType.IsEnum && fieldType != type && HasNativeHandle(fieldType);
                    if (handle)
                        return NativeHandles[type] = true;
                }
            }

            return false;
        }
    }
}
