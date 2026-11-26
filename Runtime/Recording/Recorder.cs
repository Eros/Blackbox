using System.Collections.Generic;
using System.Diagnostics;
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
        private static readonly Dictionary<SnapshotId, int> TrackIndices = new();
        private static int _framesSinceKeyframe;
        private static int _fixedSteps;
        private static double _lastKeyframeTime;
        private static bool _keyframeDue;
        private static double _averageTicks;

        /// <summary>Records while true. The editor turns it on when entering Play Mode, unless switched off in the Timeline window.</summary>
        public static bool Enabled { get; set; }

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
        public static double LastCostMs { get; private set; }

        public static double AverageCostMs => _averageTicks * 1000.0 / Stopwatch.Frequency;

        public static double MaxCostMs { get; private set; }

        /// <summary>Time the most recent keyframe took to capture, in milliseconds.</summary>
        public static double LastKeyframeMs { get; private set; }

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

        internal static Recording Current { get; private set; } = new();

        // Set while the timeline replays the past, so those frames are not recorded over the buffer.
        internal static bool Suspended { get; set; }

        internal static int NextFrame { get; private set; }

        // Module traces recorded alongside the buffer; registered once per domain.
        internal static List<IFrameTrace> Traces { get; } = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            Enabled = false;
            Suspended = false;
            Clear();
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

        /// <summary>Starts a new buffer, for example after state jumps somewhere the recording cannot follow.</summary>
        public static void Clear()
        {
            Current = new Recording();
            TrackIndices.Clear();
            NextFrame = 0;
            _framesSinceKeyframe = 0;
            _averageTicks = 0;
            MaxCostMs = 0;
            foreach (var trace in Traces)
                trace.Clear();
        }

        internal static void AddMarker(MarkerKind kind, string text)
        {
            if (Enabled && !Suspended)
                Current.Markers.Add(new Marker(NextFrame, kind, text));
        }

        // Resumes recording from a frame of the current buffer, dropping the future that was replaced.
        internal static void ResumeFrom(int frame)
        {
            Current.TruncateAfter(frame);
            foreach (var trace in Traces)
                trace.TruncateAfter(frame);
            TrackIndices.Clear();
            NextFrame = frame + 1;
            _keyframeDue = true;
            Suspended = false;
        }

        private static void CountFixedStep() => _fixedSteps++;

        private static void RecordFrame()
        {
            var fixedSteps = _fixedSteps;
            _fixedSteps = 0;
            Timeline.OnEndOfFrame();
            if (!Enabled || Suspended || !Application.isPlaying)
                return;

            var start = Stopwatch.GetTimestamp();
            var recording = Current;
            var frame = NextFrame++;
            var poseStart = recording.Poses.Count;
            foreach (var id in SnapshotId.Active)
            {
                var track = TrackOf(id, frame);
                recording.Tracks[track].LastFrame = frame;
                id.transform.GetPositionAndRotation(out var position, out var rotation);
                recording.Poses.Add(new PoseRecord(track, position, rotation));
            }

            recording.Frames.Add(new FrameRecord(frame, Time.unscaledDeltaTime, Time.deltaTime, Time.timeScale, Time.unscaledTimeAsDouble, poseStart, recording.Poses.Count - poseStart, fixedSteps));
            foreach (var trace in Traces)
                trace.RecordFrame(frame);

            _framesSinceKeyframe++;
            if (IsKeyframeDue(recording))
                CaptureKeyframe(recording, frame);

            var ticks = Stopwatch.GetTimestamp() - start;
            LastCostMs = ticks * 1000.0 / Stopwatch.Frequency;
            MaxCostMs = System.Math.Max(MaxCostMs, LastCostMs);
            _averageTicks = _averageTicks == 0 ? ticks : _averageTicks * 0.95 + ticks * 0.05;
        }

        private static void CaptureKeyframe(Recording recording, int frame)
        {
            var start = Stopwatch.GetTimestamp();
            var snapshot = SnapshotCapture.Capture($"frame {frame}", Blackbox.Filter, out _);
            LastKeyframeMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            if (recording.Keyframes.Count == 0)
                recording.Coverage = snapshot.Coverage;
            recording.Keyframes.Add(new KeyframeRecord(frame, snapshot, Time.timeAsDouble - Time.fixedTimeAsDouble));
            foreach (var trace in Traces)
                trace.RecordKeyframe(frame);
            _framesSinceKeyframe = 0;
            _lastKeyframeTime = Time.unscaledTimeAsDouble;
            _keyframeDue = false;

            var cutoff = Time.unscaledTimeAsDouble - BufferSeconds;
            var oldest = recording.FirstFrame;
            for (var i = 0; i < recording.Frames.Count && recording.Frames[i].Time < cutoff; i++)
                oldest = recording.Frames[i].Number;
            recording.Trim(oldest);
            foreach (var trace in Traces)
                trace.Trim(recording.FirstFrame);
            ForgetDestroyedTracks();
        }

        private static bool IsKeyframeDue(Recording recording) =>
            _keyframeDue || recording.Keyframes.Count == 0
            || Time.unscaledTimeAsDouble - _lastKeyframeTime >= KeyframeSeconds
            || KeyframeInterval > 0 && _framesSinceKeyframe >= KeyframeInterval;

        // shortcut: Tracks keeps one entry per object seen since the buffer was cleared; trim it with the frames if
        // games that spawn thousands of short-lived objects show the growth.
        private static void ForgetDestroyedTracks()
        {
            List<SnapshotId> destroyed = null;
            foreach (var id in TrackIndices.Keys)
                if (id == null)
                    (destroyed ??= new List<SnapshotId>()).Add(id);
            if (destroyed != null)
                foreach (var id in destroyed)
                    TrackIndices.Remove(id);
        }

        private static int TrackOf(SnapshotId id, int frame)
        {
            if (TrackIndices.TryGetValue(id, out var track))
                return track;

            track = Current.Tracks.Count;
            Current.Tracks.Add(new Track(id.Key, id.name, id.gameObject.scene.name, frame));
            TrackIndices.Add(id, track);
            return track;
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            var kind = type switch
            {
                LogType.Log => MarkerKind.Log,
                LogType.Warning => MarkerKind.Warning,
                _ => MarkerKind.Error,
            };
            AddMarker(kind, message);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AddMarker(MarkerKind.SceneLoad, scene.name);
    }
}
