using System;
using System.Collections.Generic;

namespace Nerdova.Blackbox.Capture
{
    internal static class TypeNames
    {
        private static readonly Dictionary<Type, string> Names = new();
        private static readonly Dictionary<string, Type> Types = new();

        public static string Of(Type type)
        {
            if (!Names.TryGetValue(type, out var name))
                Names[type] = name = type.AssemblyQualifiedName;
            return name;
        }

        public static Type Resolve(string name)
        {
            if (!Types.TryGetValue(name, out var type))
                Types[name] = type = Type.GetType(name);
            return type;
        }

        public static string ShortName(string assemblyQualifiedName)
        {
            var end = assemblyQualifiedName.IndexOf(',');
            var fullName = end < 0 ? assemblyQualifiedName : assemblyQualifiedName.Substring(0, end);
            return fullName.Substring(fullName.LastIndexOf('.') + 1);
        }
    }
}
