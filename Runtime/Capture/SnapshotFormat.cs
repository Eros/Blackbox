using System;
using System.IO;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    // Order: header, scenes, filtered keys, time, spawn sequence, systems, sections (v2+), roots, pool, name table (v3+), coverage.
    // Every component payload and field value is length-prefixed, so readers skip what they no longer understand.
    internal static class SnapshotFormat
    {
        // Version 4 adds the network capture mode, role and peer to the header.
        public const int Version = 4;
        public const int FirstVersionWithSections = 2;
        private const int FirstVersionWithNameTable = 3;
        private const int FirstVersionWithNetwork = 4;
        public const string DontDestroyOnLoadScene = "DontDestroyOnLoad";

        private const int Magic = 0x584F4242;

        public static void WriteHeader(SnapshotWriter writer, string name)
        {
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(Application.unityVersion);
            writer.Write(Application.productName);
            writer.Write(Blackbox.SessionId);
            writer.Write(name);
            writer.Write(DateTime.UtcNow.ToBinary());
            var recordsNetwork = Blackbox.NetworkCaptureMode != NetworkCaptureMode.Off && Blackbox.IsEnabled(BlackboxFeature.NetworkCapture);
            writer.Write((byte)(recordsNetwork ? Blackbox.NetworkCaptureMode : NetworkCaptureMode.Off));
            writer.Write((byte)(recordsNetwork ? Blackbox.NetworkRole : NetworkRole.None));
            writer.Write(recordsNetwork ? Blackbox.NetworkPeer : string.Empty);
        }

        // Where a capture came from in a network session; files from before version 4, and captures taken with network
        // capture off, report Off, None and no peer.
        public static (NetworkCaptureMode Mode, NetworkRole Role, string Peer) ReadNetwork(SnapshotReader reader)
        {
            reader.Position = 0;
            reader.ReadInt32();
            var version = reader.ReadInt32();
            reader.ReadString();
            reader.ReadString();
            reader.ReadString();
            reader.ReadString();
            reader.ReadInt64();
            return version < FirstVersionWithNetwork ? (NetworkCaptureMode.Off, NetworkRole.None, string.Empty) : ((NetworkCaptureMode)reader.ReadByte(), (NetworkRole)reader.ReadByte(), reader.ReadString());
        }

        public static (string Session, int Version) ReadHeader(SnapshotReader reader)
        {
            if (reader.ReadInt32() != Magic)
                throw new InvalidDataException("Not a Blackbox capture.");

            var version = reader.ReadInt32();
            if (version > Version)
                throw new InvalidDataException($"This capture uses format {version}; this version of Blackbox reads up to {Version}.");

            reader.ReadString();
            reader.ReadString();
            var session = reader.ReadString();
            reader.ReadString();
            reader.ReadInt64();
            if (version >= FirstVersionWithNetwork)
            {
                reader.ReadByte();
                reader.ReadByte();
                reader.ReadString();
            }

            return (session, version);
        }

        public static void WriteFooter(SnapshotWriter writer, CoverageReport report)
        {
            var names = writer.BaseStream.Position;
            writer.WriteNameTable();
            var coverage = writer.BaseStream.Position;
            report.Write(writer);
            writer.Write(names);
            writer.Write(coverage);
        }

        // Reads what the rest of the file depends on (key encoding, name table) and the coverage report, then rewinds.
        public static CoverageReport Prepare(SnapshotReader reader)
        {
            reader.Position = 0;
            var (_, version) = ReadHeader(reader);
            reader.BinaryHashes = version >= FirstVersionWithNameTable;
            CoverageReport coverage;
            if (version >= FirstVersionWithNameTable)
            {
                reader.Position = reader.BaseStream.Length - 2 * sizeof(long);
                var names = reader.ReadInt64();
                var coverageStart = reader.ReadInt64();
                reader.Position = names;
                reader.ReadNameTable();
                reader.Position = coverageStart;
                coverage = CoverageReport.Read(reader);
            }
            else
            {
                reader.Position = reader.BaseStream.Length - sizeof(long);
                reader.Position = reader.ReadInt64();
                coverage = CoverageReport.Read(reader);
            }

            reader.Position = 0;
            return coverage;
        }
    }
}
