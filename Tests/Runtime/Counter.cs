using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    public class Counter : MonoBehaviour, ISnapshotable, ISnapshotRestoredListener
    {
        [NoSnapshot] public int custom;

        public bool Restored { get; private set; }

        public void Capture(SnapshotWriter writer) => writer.Write(custom);

        public void Restore(SnapshotReader reader) => custom = reader.ReadInt32();

        public void OnSnapshotRestored() => Restored = true;
    }

    public class CounterSystem : ISnapshotable
    {
        public int value;

        public void Capture(SnapshotWriter writer) => writer.Write(value);

        public void Restore(SnapshotReader reader) => value = reader.ReadInt32();
    }
}
