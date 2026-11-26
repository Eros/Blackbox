using System;
using System.Collections.Generic;

namespace Nerdova.Blackbox.Capture
{
    // Lets a module own how one field type is written, such as Entity, which is only meaningful through a stable ID.
    // Handlers must be registered before the first capture classifies the type.
    internal sealed class ValueHandler
    {
        private static readonly Dictionary<Type, ValueHandler> Handlers = new();

        public ValueHandler(Action<SnapshotWriter, object> write, Func<SnapshotReader, object> read)
        {
            Write = write;
            Read = read;
        }

        public Action<SnapshotWriter, object> Write { get; }

        // Returns FieldReader.KeepCurrent when the value cannot be resolved.
        public Func<SnapshotReader, object> Read { get; }

        public static void Register(Type type, ValueHandler handler) => Handlers[type] = handler;

        public static bool TryGet(Type type, out ValueHandler handler) => Handlers.TryGetValue(type, out handler);
    }
}
