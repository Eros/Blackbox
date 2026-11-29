using System.Collections.Generic;

namespace Nerdova.Blackbox
{
    /// <summary>State a capture or restore could not handle, one line per type and member, so gaps are visible instead of silent.</summary>
    public sealed class CoverageReport
    {
        private readonly HashSet<string> _lines = new();
        private readonly List<string> _entries = new();

        public IReadOnlyList<string> Entries => _entries;

        public override string ToString() => string.Join("\n", _entries);

        internal void Add(string subject, string reason)
        {
            var line = $"{subject}: {reason}";
            if (_lines.Add(line))
                _entries.Add(line);
        }

        internal void Write(SnapshotWriter writer)
        {
            writer.Write(_entries.Count);
            foreach (var entry in _entries)
                writer.Write(entry);
        }

        internal static CoverageReport Read(SnapshotReader reader)
        {
            var report = new CoverageReport();
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var entry = reader.ReadString();
                if (report._lines.Add(entry))
                    report._entries.Add(entry);
            }

            return report;
        }
    }
}
