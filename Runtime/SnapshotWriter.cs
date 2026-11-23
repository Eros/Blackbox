using System.IO;
using System.Text;
using UnityEngine;

namespace Nerdova.Blackbox
{
    public sealed class SnapshotWriter : BinaryWriter
    {
        internal SnapshotWriter(Stream output) : base(output, Encoding.UTF8, true)
        {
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

        public void Write(Hash128 value) => Write(value.ToString());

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
