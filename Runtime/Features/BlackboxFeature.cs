namespace Nerdova.Blackbox
{
    /// <summary>A part of Blackbox that can be switched on or off with <see cref="Blackbox.SetEnabled"/>.</summary>
    public enum BlackboxFeature
    {
        /// <summary>The rolling buffer: every frame's time and the pose of each tracked object.</summary>
        Recorder,

        /// <summary>Full captures in the buffer, needed for re-simulation and the timeline's field values.</summary>
        Keyframes,

        /// <summary>Input System events in the buffer, so re-simulation replays the player's input.</summary>
        InputRecording,

        /// <summary>Logs, warnings, errors, scene loads and <see cref="Blackbox.Mark"/> labels on the timeline.</summary>
        Markers,

        /// <summary>Saving the buffer when an exception or error is logged.</summary>
        ErrorCapture,

        /// <summary>Checking watches at the end of every recorded frame.</summary>
        Watches,

        /// <summary>Per-frame metrics such as frame time and values reported with <see cref="Blackbox.Metric"/>.</summary>
        Metrics,

        /// <summary>Entities in captures, when the Entities package is installed.</summary>
        EntitiesCapture,

        /// <summary>The network role and peer stored with each capture.</summary>
        NetworkCapture,
    }
}
