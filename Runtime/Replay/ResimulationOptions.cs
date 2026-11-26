using System;

namespace Nerdova.Blackbox.Replay
{
    [Flags]
    internal enum ResimulationOptions
    {
        None = 0,
        PauseAtEnd = 1,

        // Hands control back to normal play on the last frame, in the same frame, so nothing runs in between.
        ResumeAtEnd = 2,

        // Stops at the first frame where a path or a captured field differs from the recording.
        StopAtDivergence = 4,

        // Captures the live state at every recorded keyframe after the first and compares it field by field.
        CompareKeyframes = 8,
    }
}
