using System;
using System.IO;
using UnityEngine;

namespace Nerdova.Blackbox
{
    // Layout: header, scenes, filtered-out keys, time, spawn sequence, registered systems, module sections (version 2+),
    // roots, object pool, coverage report, then the coverage report's offset as the last eight bytes.
    // Every component payload and field value is length-prefixed, so readers skip what they no longer understand.
    internal static class SnapshotFormat
    {
        public const int Version = 2;
        public const int FirstVersionWithSections = 2;
        public const string DontDestroyOnLoadScene = "DontDestroyOnLoad";

        const int Magic = 0x584F4242;

        public static void WriteHeader(SnapshotWriter writer, string name)
        {
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(Application.unityVersion);
            writer.Write(Application.productName);
            writer.Write(Blackbox.SessionId);
            writer.Write(name);
            writer.Write(DateTime.UtcNow.ToBinary());
        }

        // Returns the play session the capture was taken in and its format version, which later reads branch on.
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
            return (session, version);
        }

        public static void WriteFooter(SnapshotWriter writer, CoverageReport report)
        {
            var position = writer.BaseStream.Position;
            report.Write(writer);
            writer.Write(position);
        }

        public static CoverageReport ReadFooter(SnapshotReader reader)
        {
            reader.Position = reader.BaseStream.Length - sizeof(long);
            reader.Position = reader.ReadInt64();
            return CoverageReport.Read(reader);
        }
    }
}
