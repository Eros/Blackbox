namespace Nerdova.Blackbox
{
    /// <summary>A set of <see cref="BlackboxFeature"/> switches, applied with <see cref="Blackbox.ApplyPreset"/>.</summary>
    public enum BlackboxPreset
    {
        /// <summary>Every feature off.</summary>
        Off,

        /// <summary>No buffer: Blackbox only captures when you save a state.</summary>
        SaveStatesOnly,

        /// <summary>A buffer of poses and markers without keyframes, input or metrics.</summary>
        Lightweight,

        /// <summary>Everything on.</summary>
        Full,
    }
}
