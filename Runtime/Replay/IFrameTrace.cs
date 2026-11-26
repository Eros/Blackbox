namespace Nerdova.Blackbox.Replay
{
    // Extra per-frame data a module records alongside the recorder's buffer, such as input events, and feeds back in
    // during re-simulation. Frame numbers are the recorder's; traces follow its trims and truncations.
    internal interface IFrameTrace
    {
        // Names the trace in recording files, so a file only replays traces whose module is installed.
        string Key { get; }

        long MemoryBytes { get; }

        void Clear();

        // End of a recorded frame: everything since the previous call belongs to this frame.
        void RecordFrame(int frame);

        void RecordKeyframe(int frame);

        void Trim(int firstFrame);

        void TruncateAfter(int frame);

        // Called after a keyframe is restored, before the first re-simulated frame.
        void BeginResimulation(int keyframe);

        // Called before a re-simulated frame runs.
        void PlayFrame(int frame);

        void EndResimulation();

        void Write(SnapshotWriter writer);

        // Returns a new trace holding the saved data, which a loaded recording replays without touching the live one.
        IFrameTrace Read(SnapshotReader reader);
    }
}
