using System.Collections.Generic;
using System.Diagnostics;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Replay;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.SceneManagement;

namespace Nerdova.Blackbox
{
    /// <summary>
    /// Keeps a rolling buffer of recent play: a keyframe every <see cref="KeyframeSeconds"/> of unscaled time, and every frame the
    /// time trace, the pose of each active SnapshotId and the logs and marks raised in it.
    /// </summary>
    public static class Recorder
    {
        /// <summary>Records while true. The editor turns it on when entering Play Mode, unless switched off in the Timeline window.</summary>
        public static bool Enabled
        {
            get => State.Enabled;
            set => State.Enabled = value;
        }

        // These settings outlive the play session; they last as long as the domain.

        /// <summary>How much play the buffer keeps, in seconds.</summary>
        public static float BufferSeconds { get; set; } = 30f;

        /// <summary>
        /// Unscaled seconds between keyframes, so the keyframe rate does not grow with the frame rate. Shorter intervals make
        /// seeking and re-simulation faster and use more memory.
        /// </summary>
        public static float KeyframeSeconds { get; set; } = 0.5f;

        /// <summary>When above zero, also takes a keyframe after this many frames, whichever comes first.</summary>
        public static int KeyframeInterval { get; set; }

        /// <summary>Time the recorder took on the last frame, in milliseconds.</summary>
        public static double LastCostMs => State.LastCostMs;

        public static double AverageCostMs => State.AverageTicks * 1000.0 / Stopwatch.Frequency;

        public static double MaxCostMs => State.MaxCostMs;

        /// <summary>Time the most recent keyframe took to capture, in milliseconds.</summary>
        public static double LastKeyframeMs => State.LastKeyframeMs;

        public static long MemoryBytes
        {
            get
            {
                var bytes = Current.MemoryBytes;
                foreach (var trace in Traces)
                    bytes += trace.MemoryBytes;
                return bytes;
            }
        }

        public static int TrackedObjects => SnapshotId.Active.Count;

        internal static Recording Current => State.Current;

        // Set while the timeline replays the past, so those frames are not recorded over the buffer.
        internal static bool Suspended
        {
            get => State.Suspended;
            set => State.Suspended = value;
        }

        internal static int NextFrame => State.NextFrame;

        internal static List<IFrameTrace> Traces => Modules.Traces;

        internal const string FrameTimeMetric = "Frame time (ms)";
        internal const string RecorderCostMetric = "Recorder (ms)";
        internal const string TrackedObjectsMetric = "Tracked objects";
        internal const string GcAllocationMetric = "GC alloc (KB)";

        private static SessionState State => BlackboxSession.Current.RecorderState;

        // Started with the recorder's hooks and stopped with them; it reads the bytes the previous frame allocated.
        private static ProfilerRecorder _gcAllocations;

        // Runs at the start of every play session, so each hookup removes itself first.
        internal static void Install()
        {
            _gcAllocations.Dispose();
            _gcAllocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;

            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (var i = 0; i < loop.subSystemList.Length; i++)
            {
                var phase = loop.subSystemList[i].type;
                if (phase != typeof(PostLateUpdate) && phase != typeof(FixedUpdate))
                    continue;
                var systems = new List<PlayerLoopSystem>(loop.subSystemList[i].subSystemList);
                systems.RemoveAll(system => system.type == typeof(Recorder));
                var system = new PlayerLoopSystem { type = typeof(Recorder), updateDelegate = phase == typeof(FixedUpdate) ? CountFixedStep : RecordFrame };
                if (phase == typeof(FixedUpdate))
                    systems.Insert(0, system);
                else
                    systems.Add(system);
                loop.subSystemList[i].subSystemList = systems.ToArray();
            }

            PlayerLoop.SetPlayerLoop(loop);
        }

        internal static void Uninstall()
        {
            _gcAllocations.Dispose();
            Application.logMessageReceived -= OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Features.RemoveSystems(typeof(Recorder));
        }

        /// <summary>Starts a new buffer, for example after state jumps somewhere the recording cannot follow.</summary>
        public static void Clear()
        {
            var state = State;
            state.Current = new Recording();
            state.TrackIndices.Clear();
            state.NextFrame = 0;
            state.FramesSinceKeyframe = 0;
            state.AverageTicks = 0;
            state.MaxCostMs = 0;
            foreach (var trace in Traces)
                trace.Clear();
        }

        // Values reported during a frame are stored with it at the end of the frame; the last report of a name wins.
        internal static void ReportMetric(string name, float value)
        {
            var state = State;
            if (state.Enabled && !state.Suspended && Features.IsEnabled(BlackboxFeature.Metrics))
                state.PendingMetrics[name] = value;
        }

        internal static void AddMarker(MarkerKind kind, string text)
        {
            var state = State;
            if (state.Enabled && !state.Suspended && Features.IsEnabled(BlackboxFeature.Markers))
                state.Current.Markers.Add(new Marker(state.NextFrame, kind, text));
        }

        // Resumes recording from a frame of the current buffer, dropping the future that was replaced.
        internal static void ResumeFrom(int frame)
        {
            var state = State;
            state.Current.TruncateAfter(frame);
            foreach (var trace in Traces)
                trace.TruncateAfter(frame);
            state.TrackIndices.Clear();
            state.NextFrame = frame + 1;
            state.KeyframeDue = true;
            state.Suspended = false;
        }

        private static void CountFixedStep() => State.FixedSteps++;

        private static void RecordFrame()
        {
            var state = State;
            var fixedSteps = state.FixedSteps;
            state.FixedSteps = 0;
            Timeline.OnEndOfFrame();
            if (!state.Enabled || state.Suspended || !Application.isPlaying || !Blackbox.CapturesHere)
            {
                Branches.StopClock();
                return;
            }

            var start = Stopwatch.GetTimestamp();
            var recording = state.Current;
            var frame = state.NextFrame++;
            var poseStart = recording.Poses.Count;
            foreach (var id in SnapshotId.Active)
            {
                var track = TrackOf(state, id, frame);
                recording.Tracks[track].LastFrame = frame;
                id.transform.GetPositionAndRotation(out var position, out var rotation);
                recording.Poses.Add(new PoseRecord(track, position, rotation));
            }

            recording.Frames.Add(new FrameRecord(frame, Time.unscaledDeltaTime, Time.deltaTime, Time.timeScale, Time.unscaledTimeAsDouble, poseStart, recording.Poses.Count - poseStart, fixedSteps));
            foreach (var trace in Traces)
                trace.RecordFrame(frame);

            state.FramesSinceKeyframe++;
            if (!Features.IsEnabled(BlackboxFeature.Keyframes))
            {
                if (Time.unscaledTimeAsDouble - state.LastKeyframeTime >= KeyframeSeconds)
                {
                    state.LastKeyframeTime = Time.unscaledTimeAsDouble;
                    TrimBuffer(state, recording);
                }
            }
            else if (Branches.KeyframeDue(frame) ?? IsKeyframeDue(state, recording))
            {
                CaptureKeyframe(state, recording, frame);
            }
            Branches.OnEndOfFrame(frame);

            var ticks = Stopwatch.GetTimestamp() - start;
            state.LastCostMs = ticks * 1000.0 / Stopwatch.Frequency;
            state.MaxCostMs = System.Math.Max(state.MaxCostMs, state.LastCostMs);
            state.AverageTicks = state.AverageTicks == 0 ? ticks : state.AverageTicks * 0.95 + ticks * 0.05;
            if (Features.IsEnabled(BlackboxFeature.Metrics))
                RecordMetrics(state, recording, frame);

            ErrorCapture.AfterFrame();
            Watches.AfterFrame();
        }

        private static void RecordMetrics(SessionState state, Recording recording, int frame)
        {
            recording.AddMetric(FrameTimeMetric, frame, Time.unscaledDeltaTime * 1000f);
            recording.AddMetric(RecorderCostMetric, frame, (float)state.LastCostMs);
            recording.AddMetric(TrackedObjectsMetric, frame, SnapshotId.Active.Count);
            if (_gcAllocations.Valid)
                recording.AddMetric(GcAllocationMetric, frame, _gcAllocations.LastValue / 1024f);
            foreach (var (name, value) in state.PendingMetrics)
                recording.AddMetric(name, frame, value);
            state.PendingMetrics.Clear();
        }

        private static void CaptureKeyframe(SessionState state, Recording recording, int frame)
        {
            var start = Stopwatch.GetTimestamp();
            var snapshot = SnapshotCapture.Capture($"frame {frame}", Blackbox.Filter, out _);
            state.LastKeyframeMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            if (recording.Keyframes.Count == 0)
                recording.Coverage = snapshot.Coverage;
            recording.Keyframes.Add(new KeyframeRecord(frame, snapshot, Time.timeAsDouble - Time.fixedTimeAsDouble));
            foreach (var trace in Traces)
                trace.RecordKeyframe(frame);
            state.FramesSinceKeyframe = 0;
            state.LastKeyframeTime = Time.unscaledTimeAsDouble;
            state.KeyframeDue = false;
            TrimBuffer(state, recording);
        }

        private static void TrimBuffer(SessionState state, Recording recording)
        {
            var cutoff = Time.unscaledTimeAsDouble - BufferSeconds;
            var oldest = recording.FirstFrame;
            for (var i = 0; i < recording.Frames.Count && recording.Frames[i].Time < cutoff; i++)
                oldest = recording.Frames[i].Number;
            recording.Trim(oldest, Features.IsEnabled(BlackboxFeature.Keyframes));
            foreach (var trace in Traces)
                trace.Trim(recording.FirstFrame);
            ForgetDestroyedTracks(state.TrackIndices);
        }

        private static bool IsKeyframeDue(SessionState state, Recording recording) =>
            state.KeyframeDue || recording.Keyframes.Count == 0
            || Time.unscaledTimeAsDouble - state.LastKeyframeTime >= KeyframeSeconds
            || KeyframeInterval > 0 && state.FramesSinceKeyframe >= KeyframeInterval;

        // shortcut: Tracks keeps one entry per object seen since the buffer was cleared; trim it with the frames if
        // games that spawn thousands of short-lived objects show the growth.
        private static void ForgetDestroyedTracks(Dictionary<SnapshotId, int> trackIndices)
        {
            List<SnapshotId> destroyed = null;
            foreach (var id in trackIndices.Keys)
                if (id == null)
                    (destroyed ??= new()).Add(id);
            if (destroyed != null)
                foreach (var id in destroyed)
                    trackIndices.Remove(id);
        }

        private static int TrackOf(SessionState state, SnapshotId id, int frame)
        {
            if (state.TrackIndices.TryGetValue(id, out var track))
                return track;

            track = state.Current.Tracks.Count;
            state.Current.Tracks.Add(new Track(id.Key, id.name, id.gameObject.scene.name, frame));
            state.TrackIndices.Add(id, track);
            return track;
        }

        // Errors keep their stack trace on later lines; the timeline and reports show the first line.
        private static void OnLog(string message, string stackTrace, LogType type)
        {
            var kind = type switch
            {
                LogType.Log => MarkerKind.Log,
                LogType.Warning => MarkerKind.Warning,
                _ => MarkerKind.Error,
            };
            AddMarker(kind, kind == MarkerKind.Error && !string.IsNullOrEmpty(stackTrace) ? $"{message}\n{stackTrace.TrimEnd()}" : message);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AddMarker(MarkerKind.SceneLoad, scene.name);

        internal sealed class SessionState
        {
            public readonly Dictionary<SnapshotId, int> TrackIndices = new();
            public readonly Dictionary<string, float> PendingMetrics = new();
            public Recording Current = new();
            public bool Enabled;
            public bool Suspended;
            public int NextFrame;
            public int FramesSinceKeyframe;
            public int FixedSteps;
            public double LastKeyframeTime;
            public bool KeyframeDue;
            public double AverageTicks;
            public double LastCostMs;
            public double MaxCostMs;
            public double LastKeyframeMs;
        }
    }
}
