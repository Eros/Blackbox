namespace Nerdova.Blackbox.Analysis
{
    internal sealed class ComparisonOptions
    {
        // Both recordings are aligned at the first marker with this text; null aligns them at their first frame.
        public string AlignMarker { get; set; }

        // Times are game time (summed frame steps) instead of real time. Branches replay the same steps, so on game time
        // their frames line up exactly. Frame-time metrics stay real.
        public bool OnGameTime { get; set; }

        public float PositionTolerance { get; set; } = 0.01f;

        public float ValueTolerance { get; set; } = 0.0001f;

        public int MaxChanges { get; set; } = 200;

        public int MaxKeyframePairs { get; set; } = 30;
    }
}
