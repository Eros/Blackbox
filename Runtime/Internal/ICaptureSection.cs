namespace Nerdova.Blackbox
{
    // A part of the capture owned by an optional module, such as Entities. Sections are written before scene objects and
    // restored after objects are re-created but before their fields, so field values can refer to section state.
    internal interface ICaptureSection
    {
        void Capture(SnapshotWriter writer, FieldWriter fields, CaptureFilter filter, CoverageReport report);

        void Restore(SnapshotReader reader, FieldReader fields, bool sameSession, CoverageReport report);
    }
}
