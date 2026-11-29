using System.IO;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;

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
            var data = CaptureFiles.Read(path);
            using var reader = new SnapshotReader(new MemoryStream(data, false));
            return new Snapshot(Path.GetFileNameWithoutExtension(path), data, SnapshotFormat.Prepare(reader));
        }

        public void Save(string path) => CaptureFiles.Write(path, Data);

        /// <summary>
        /// Where the capture came from in a network session: the capture mode, the role and the peer id. Mode Off and role
        /// None outside a session, with network capture off, or in files from before network capture existed.
        /// </summary>
        public (NetworkCaptureMode Mode, NetworkRole Role, string Peer) Network
        {
            get
            {
                using var reader = OpenReader();
                return SnapshotFormat.ReadNetwork(reader);
            }
        }

        /// <summary>The capture as JSON: every object with each captured value as text, for reading, diffing or scripts.</summary>
        public string ToJson() => SnapshotJson.Write(this);

        internal SnapshotReader OpenReader()
        {
            var reader = new SnapshotReader(new MemoryStream(Data, false));
            SnapshotFormat.Prepare(reader);
            return reader;
        }
    }
}
