using System.Collections.Generic;
using System.IO;
using Nerdova.Blackbox.Core;
using UnityEngine;

namespace Nerdova.Blackbox
{
    /// <summary>
    /// Saves the recorder's buffer when an exception or error is logged, so the frames leading up to it can be replayed.
    /// Each distinct stack trace saves once per play session, so an error logged every frame produces one file.
    /// </summary>
    public static class ErrorCapture
    {
        public static bool Enabled
        {
            get => Features.IsSet(BlackboxFeature.ErrorCapture);
            set => Features.Set(BlackboxFeature.ErrorCapture, value);
        }

        /// <summary>Also saves on warnings. Off by default, since many projects log warnings routinely.</summary>
        public static bool IncludeWarnings { get; set; }

        /// <summary>The recording saved most recently in this session, or null.</summary>
        public static string LastPath => State.LastPath;

        private static SessionState State => BlackboxSession.Current.ErrorCaptureState;

        internal static void Install()
        {
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
        }

        internal static void Uninstall() => Application.logMessageReceived -= OnLog;

        // Runs after the recorder's frame, so the frame with the error is in the saved buffer.
        internal static void AfterFrame()
        {
            var state = State;
            if (state.Pending == null)
                return;
            var message = state.Pending;
            state.Pending = null;
            var name = FileNames.Unique(Blackbox.CaptureDirectory, FileNames.Expand(Blackbox.FileNamePattern) + "-error", ".bbrec");
            state.LastPath = Blackbox.SaveRecording(name);
            Debug.Log($"Blackbox saved the {Recorder.Current.Frames.Count} frames before \"{FirstLine(message)}\" to {Path.GetFileName(state.LastPath)}");
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (!Features.IsEnabled(BlackboxFeature.ErrorCapture) || !Recorder.Enabled || Recorder.Suspended || type == LogType.Log || type == LogType.Warning && !IncludeWarnings)
                return;
            var state = State;
            if (state.Seen.Add(string.IsNullOrEmpty(stackTrace) ? message : stackTrace))
                state.Pending ??= message;
        }

        private static string FirstLine(string text)
        {
            var line = (text ?? string.Empty).Split('\n')[0].Trim();
            return line.Length > 80 ? line.Substring(0, 77) + "..." : line;
        }

        internal sealed class SessionState
        {
            public readonly HashSet<string> Seen = new();
            public string Pending;
            public string LastPath;
        }
    }
}
