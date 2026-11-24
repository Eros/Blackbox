using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Nerdova.Blackbox
{
    public sealed class SnapshotReader : BinaryReader
    {
        private string[] _names;

        internal SnapshotReader(Stream input) : base(input, Encoding.UTF8, true)
        {
        }

        // Older files wrote keys as hex text.
        internal bool BinaryHashes { get; set; } = true;

        internal long Position
        {
            get => BaseStream.Position;
            set => BaseStream.Position = value;
        }

        public Vector2 ReadVector2() => new(ReadSingle(), ReadSingle());

        public Vector3 ReadVector3() => new(ReadSingle(), ReadSingle(), ReadSingle());

        public Vector4 ReadVector4() => new(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());

        public Quaternion ReadQuaternion() => new(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());

        public Color ReadColor() => new(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());

        public Hash128 ReadHash128()
        {
            if (!BinaryHashes)
                return Hash128.Parse(ReadString());
            Span<byte> bytes = stackalloc byte[16];
            if (BaseStream.Read(bytes) != bytes.Length)
                throw new EndOfStreamException();
            return MemoryMarshal.Read<Hash128>(bytes);
        }

        // Files without a name table wrote identifiers inline.
        internal string ReadName() => _names == null ? ReadString() : _names[Read7BitEncodedInt()];

        internal void ReadNameTable()
        {
            _names = new string[Read7BitEncodedInt()];
            for (var i = 0; i < _names.Length; i++)
                _names[i] = ReadString();
        }

        internal long SkipBlock()
        {
            var length = ReadInt32();
            var start = Position;
            Position = start + length;
            return start;
        }
    }
}
