using System.IO;
using Nerdova.Blackbox.Capture;

namespace Nerdova.Blackbox
{
    /// <summary>One captured frame of game state, in memory or loaded from a .snap file.</summary>
    public sealed class Snapshot
    {
        internal Snapshot(string name, byte[] data, CoverageReport coverage)
        {
            Name = name;
            Data = data;
            Coverage = coverage;
        }

        public string Name { get; }

        /// <summary>What the capture could not record.</summary>
        public CoverageReport Coverage { get; }

        public int SizeInBytes => Data.Length;

        internal byte[] Data { get; }

        public static Snapshot Load(string path)
        {
            var data = File.ReadAllBytes(path);
            using var reader = new SnapshotReader(new MemoryStream(data, false));
            return new Snapshot(Path.GetFileNameWithoutExtension(path), data, SnapshotFormat.Prepare(reader));
        }

        public void Save(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllBytes(path, Data);
        }

        internal SnapshotReader OpenReader()
        {
            var reader = new SnapshotReader(new MemoryStream(Data, false));
            SnapshotFormat.Prepare(reader);
            return reader;
        }
    }
}
