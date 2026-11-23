using System.IO;
using System.Text;
using UnityEngine;

namespace Nerdova.Blackbox
{
    public sealed class SnapshotReader : BinaryReader
    {
        internal SnapshotReader(Stream input) : base(input, Encoding.UTF8, true)
        {
        }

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

        public Hash128 ReadHash128() => Hash128.Parse(ReadString());

        internal long SkipBlock()
        {
            var length = ReadInt32();
            var start = Position;
            Position = start + length;
            return start;
        }
    }
}
