namespace Nerdova.Blackbox.Capture
{
    // Sections are written before scene objects and restored after objects are re-created but before their fields,
    // so field values can refer to section state.
    internal interface ICaptureSection
    {
        string Key { get; }

        void Capture(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, CoverageReport report);

        void Restore(SnapshotReader reader, FieldReader fields, bool sameSession, CoverageReport report);
    }
}
