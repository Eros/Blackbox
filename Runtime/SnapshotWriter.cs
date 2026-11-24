using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Nerdova.Blackbox
{
    public sealed class SnapshotWriter : BinaryWriter
    {
        private readonly Dictionary<string, int> _nameIndices = new();
        private readonly List<string> _names = new();

        internal SnapshotWriter(Stream output) : base(output, Encoding.UTF8, true)
        {
        }

        // Identifiers (type names, field names, paths) repeat on every object, so each is written once into a table
        // at the end of the capture and referenced by index.
        internal void WriteName(string name)
        {
            if (!_nameIndices.TryGetValue(name, out var index))
            {
                index = _names.Count;
                _names.Add(name);
                _nameIndices.Add(name, index);
            }

            Write7BitEncodedInt(index);
        }

        internal void WriteNameTable()
        {
            Write7BitEncodedInt(_names.Count);
            foreach (var name in _names)
                Write(name);
        }

        public void Write(Vector2 value)
        {
            Write(value.x);
            Write(value.y);
        }

        public void Write(Vector3 value)
        {
            Write(value.x);
            Write(value.y);
            Write(value.z);
        }

        public void Write(Vector4 value)
        {
            Write(value.x);
            Write(value.y);
            Write(value.z);
            Write(value.w);
        }

        public void Write(Quaternion value)
        {
            Write(value.x);
            Write(value.y);
            Write(value.z);
            Write(value.w);
        }

        public void Write(Color value)
        {
            Write(value.r);
            Write(value.g);
            Write(value.b);
            Write(value.a);
        }

        public void Write(Hash128 value)
        {
            Span<byte> bytes = stackalloc byte[16];
            MemoryMarshal.Write(bytes, ref value);
            Write(bytes);
        }

        internal long BeginBlock()
        {
            Write(0);
            return BaseStream.Position;
        }

        internal void EndBlock(long start)
        {
            var end = BaseStream.Position;
            BaseStream.Position = start - sizeof(int);
            Write((int)(end - start));
            BaseStream.Position = end;
        }

        internal void Rewind(long position)
        {
            BaseStream.Position = position;
            BaseStream.SetLength(position);
        }
    }
}
