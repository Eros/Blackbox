using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Nerdova.Blackbox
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

    // Drives a recording back into the scene. Playback shows a frame from its keyframe and recorded poses without running
    // game code; re-simulation restores the keyframe and runs real frames with the recorded deltas, so breakpoints hit.
    // Entering captures the live state, and leaving restores it unless play resumes from a re-simulated frame.
    internal static class Timeline
    {
        public const float DefaultTolerance = 0.001f;

        private static readonly Dictionary<Hash128, SnapshotId> LiveByKey = new();

        private static Snapshot _live;
        private static Recording _recording;
        private static KeyframeRecord _shownKeyframe;
        private static Coroutine _resimulation;
        private static int _resimulatedFrame = -1;
        private static int _restoredKeyframe = -1;
        private static KeyframeRecord _pendingKeyframe;
        private static bool _arming;
        private static int _target;
        private static int _startedOnFrame;
        private static int _reachedOnFrame = -1;
        private static ResimulationOptions _options;

        public static bool Active { get; private set; }

        // How far a path or a captured value may stray before it counts as divergence. PhysX contact state cannot be
        // restored, so physics bodies can differ slightly from the first collision after a restore.
        internal static float Tolerance { get; set; } = DefaultTolerance;

        public static bool Resimulating { get; private set; }

        // The last frame shown or completed.
        public static int Frame { get; private set; }

        public static Recording Recording => _recording ?? Recorder.Current;

        public static float LastDrift { get; private set; }

        public static float MaxDrift { get; private set; }

        // The first re-simulated frame whose poses differed from the recording, or -1.
        public static int FirstDriftFrame { get; private set; } = -1;

        // The objects off their recorded path on FirstDriftFrame, furthest first.
        public static List<(Hash128 Key, string Name, float Distance)> DriftedObjects { get; } = new();

        // The first recorded keyframe whose captured fields differed from the re-simulated state, or -1.
        public static int FirstStateDifferenceFrame { get; private set; } = -1;

        public static List<ValueDifference> StateDifferences { get; } = new();

        public static bool Diverged => FirstDriftFrame >= 0 || FirstStateDifferenceFrame >= 0;

        // True when the shown state came from a keyframe restore or re-simulated frames and no live frame has run since,
        // so play may resume from it.
        public static bool CanResume => Active && !Resimulating && _resimulatedFrame == Frame && IsStateCurrent;

        // Re-simulations that do not pause at their end let live frames run on from the state they reached.
        private static bool IsStateCurrent => Time.frameCount == _reachedOnFrame;

        // A loaded recording replays the traces saved with it; the recorder's buffer replays the recorder's own.
        private static IReadOnlyList<IFrameTrace> Traces => _recording != null ? _recording.Traces : Recorder.Traces;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Active = false;
            Resimulating = false;
            _live = null;
            _recording = null;
            _shownKeyframe = null;
            _resimulation = null;
            _resimulatedFrame = -1;
        }

        public static void Enter(Recording recording = null)
        {
            if (Active)
                return;
            _recording = recording;
            Recorder.Suspended = true;
            _live = SnapshotCapture.Capture("live", Blackbox.Filter, out _);
            _shownKeyframe = null;
            _resimulatedFrame = -1;
            Frame = Recording.LastFrame;
            Active = true;
        }

        public static void Show(int frame)
        {
            StopResimulation();
            EndTraces();
            frame = Mathf.Clamp(frame, Recording.FirstFrame, Recording.LastFrame);
            var keyframe = Recording.KeyframeAtOrBefore(frame);
            if (keyframe == null)
                return;
            if (keyframe != _shownKeyframe || _resimulatedFrame >= 0)
                SnapshotRestore.Apply(keyframe.Snapshot, new CoverageReport(), false);
            _shownKeyframe = keyframe;
            _resimulatedFrame = -1;
            ApplyPoses(frame);
            Frame = frame;
        }

        // Continues forward from the last re-simulated frame when it can; otherwise starts again from the keyframe.
        public static Coroutine Resimulate(int frame, bool pauseAtEnd) =>
            Resimulate(frame, frame, pauseAtEnd ? ResimulationOptions.PauseAtEnd : ResimulationOptions.None);

        // Restores the keyframe at or before `from` and runs to `to`; with from == to it continues when it can, as above.
        internal static Coroutine Resimulate(int from, int to, ResimulationOptions options)
        {
            StopResimulation();
            from = Mathf.Clamp(from, Recording.FirstFrame, Recording.LastFrame);
            to = Mathf.Clamp(to, from, Recording.LastFrame);
            return _resimulation = BlackboxRunner.Instance.StartCoroutine(ResimulateRoutine(from, to, options));
        }

        public static void Exit()
        {
            if (!Active)
                return;
            StopResimulation();
            Time.captureDeltaTime = 0f;
            EndTraces();
            var live = _live;
            Reset();
            Blackbox.StartRestore(live, false, true);
            Recorder.Suspended = false;
        }

        public static void ResumeHere()
        {
            if (!CanResume)
                return;
            var fromBuffer = _recording == null;
            var frame = Frame;
            Time.captureDeltaTime = 0f;
            EndTraces();
            Reset();
            if (fromBuffer)
                Recorder.ResumeFrom(frame);
            else
                Recorder.Clear();
            Recorder.Suspended = false;
        }

        // Frames advance in OnEndOfFrame; this only waits, so callers can yield until the target frame has run.
        // Starting from a keyframe takes one arming frame, advanced just far enough that game time minus fixed time matches
        // the recording, so physics steps on the same frames as it did live. The restore then happens at the end of that
        // frame, where the keyframe was captured, rather than partway through one.
        private static IEnumerator ResimulateRoutine(int from, int to, ResimulationOptions options)
        {
            var recording = Recording;
            _options = options;
            _target = to;
            _startedOnFrame = Time.frameCount;
            var continues = from == to && _resimulatedFrame >= 0 && _resimulatedFrame < to && IsStateCurrent;
            if (continues)
            {
                PrepareFrame(recording, _resimulatedFrame + 1);
            }
            else
            {
                _pendingKeyframe = recording.KeyframeAtOrBefore(from);
                if (_pendingKeyframe == null)
                {
                    _resimulation = null;
                    yield break;
                }

                _arming = true;
                Time.captureDeltaTime = AligningDelta(_pendingKeyframe.FixedPhase);
            }

            Resimulating = true;
            while (Resimulating)
                yield return null;
            _resimulation = null;
        }

        // Runs from the recorder's PostLateUpdate system every frame, which happens with or without rendering, unlike
        // WaitForEndOfFrame (never reached in batch mode). The frame that started the re-simulation is skipped.
        internal static void OnEndOfFrame()
        {
            if (!Resimulating || Time.frameCount <= _startedOnFrame)
                return;

            if (_arming)
            {
                Arm();
                return;
            }

            var frame = Blackbox.ReplayingFrame;
            Frame = _resimulatedFrame = frame;
            MeasureDrift(Recording, frame);
            if ((_options & ResimulationOptions.CompareKeyframes) != 0)
                CompareKeyframe(Recording, frame);

            var stop = (_options & ResimulationOptions.StopAtDivergence) != 0 && Diverged;
            if (frame < _target && !stop)
            {
                PrepareFrame(Recording, frame + 1);
                return;
            }

            Blackbox.ReplayingFrame = -1;
            Resimulating = false;
            Finish();
        }

        private static void Arm()
        {
            _arming = false;
            var recording = Recording;
            var current = RestoreKeyframe(recording, _pendingKeyframe);
            _startedOnFrame = Time.frameCount;
            if (current < _target)
            {
                PrepareFrame(recording, current + 1);
                return;
            }

            Resimulating = false;
            Finish();
        }

        // The unscaled step that brings game time minus fixed time to the recorded phase; never zero, which would switch
        // captureDeltaTime off.
        private static float AligningDelta(double recordedPhase)
        {
            var step = (double)Time.fixedDeltaTime;
            if (double.IsNaN(recordedPhase) || Time.timeScale <= 0f)
                return (float)step;
            var phase = Time.timeAsDouble - Time.fixedTimeAsDouble;
            var delta = ((recordedPhase - phase) % step + step) % step;
            if (delta < 1e-5)
                delta += step;
            return (float)(delta / Time.timeScale);
        }

        // A re-simulation that pauses keeps feeding recorded frame times, so continuing from the pause does not first
        // advance by however long the editor sat paused.
        private static void Finish()
        {
            var next = Frame + 1;
            if ((_options & ResimulationOptions.PauseAtEnd) != 0 && Recording.Contains(next))
                SetFrameTime(Recording, next);
            else
                Time.captureDeltaTime = 0f;

            _reachedOnFrame = Time.frameCount;
            if ((_options & ResimulationOptions.ResumeAtEnd) != 0)
                ResumeHere();
            else if ((_options & ResimulationOptions.PauseAtEnd) != 0)
                Debug.Break();
        }

        private static void PrepareFrame(Recording recording, int frame)
        {
            SetFrameTime(recording, frame);
            Blackbox.ReplayingFrame = frame;
            PlayTraces(frame, _target);
        }

        // Live frames longer than maximumDeltaTime had their deltaTime capped, but captureDeltaTime is not capped, so a long
        // frame is replayed from the capped delta. Paused frames keep the real one, since deltaTime is zero anyway.
        // Recorded deltas alone cannot keep game time and fixed time in exactly the same relation over thousands of frames,
        // and a step that lands one frame later moves every physics body at once. So when the frame's FixedUpdate count was
        // recorded, its delta is nudged by the least needed for Unity to run exactly that many steps.
        private static void SetFrameTime(Recording recording, int frame)
        {
            var record = recording.Frame(frame);
            if (record.TimeScale <= 0f)
            {
                Time.captureDeltaTime = record.UnscaledDeltaTime;
                return;
            }

            double advance = record.DeltaTime;
            if (record.FixedSteps >= 0)
            {
                const double margin = 1e-6;
                var step = (double)Time.fixedDeltaTime;
                var phase = Time.timeAsDouble - Time.fixedTimeAsDouble;
                advance = Math.Max(advance, record.FixedSteps * step - phase + margin);
                advance = Math.Min(advance, (record.FixedSteps + 1) * step - phase - margin);
            }

            Time.captureDeltaTime = (float)(advance / record.TimeScale);
        }

        private static int RestoreKeyframe(Recording recording, KeyframeRecord keyframe)
        {
            var report = new CoverageReport();
            if (SnapshotRestore.Apply(keyframe.Snapshot, report, true))
                BlackboxReapply.Schedule(keyframe.Snapshot, report);
            _shownKeyframe = null;
            _resimulatedFrame = _restoredKeyframe = keyframe.Frame;
            _reachedOnFrame = Time.frameCount;
            EndTraces();
            foreach (var trace in Traces)
                trace.BeginResimulation(keyframe.Frame);
            LastDrift = MaxDrift = 0f;
            FirstDriftFrame = FirstStateDifferenceFrame = -1;
            DriftedObjects.Clear();
            StateDifferences.Clear();
            Frame = keyframe.Frame;
            return keyframe.Frame;
        }

        private static void StopResimulation()
        {
            if (_resimulation != null)
                BlackboxRunner.Instance.StopCoroutine(_resimulation);
            _resimulation = null;
            _arming = false;
            if (!Resimulating)
                return;
            Resimulating = false;
            Time.captureDeltaTime = 0f;
            Blackbox.ReplayingFrame = -1;
        }

        // Traces stay in replay mode from a keyframe restore until the timeline shows, restores, resumes or exits, so a
        // re-simulation that continues forward keeps feeding them.
        private static void PlayTraces(int frame, int target)
        {
            if (frame > target)
                return;
            foreach (var trace in Traces)
                trace.PlayFrame(frame);
        }

        private static void EndTraces()
        {
            foreach (var trace in Traces)
                trace.EndResimulation();
        }

        private static void ApplyPoses(int frame)
        {
            RefreshLiveObjects();
            var record = Recording.Frame(frame);
            for (var i = record.PoseStart; i < record.PoseStart + record.PoseCount; i++)
            {
                var pose = Recording.Poses[i];
                if (LiveByKey.TryGetValue(Recording.Tracks[pose.Track].Key, out var id))
                    id.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
            }
        }

        private static void MeasureDrift(Recording recording, int frame)
        {
            RefreshLiveObjects();
            var record = recording.Frame(frame);
            var drift = 0f;
            var first = FirstDriftFrame < 0;
            for (var i = record.PoseStart; i < record.PoseStart + record.PoseCount; i++)
            {
                var pose = recording.Poses[i];
                var track = recording.Tracks[pose.Track];
                var distance = LiveByKey.TryGetValue(track.Key, out var id) ? Vector3.Distance(id.transform.position, pose.Position) : float.PositiveInfinity;
                drift = Mathf.Max(drift, distance);
                if (first && distance > Tolerance)
                    DriftedObjects.Add((track.Key, track.Name, distance));
            }

            LastDrift = drift;
            MaxDrift = Mathf.Max(MaxDrift, drift);
            if (first && drift > Tolerance)
            {
                FirstDriftFrame = frame;
                DriftedObjects.Sort((a, b) => b.Distance.CompareTo(a.Distance));
            }
        }

        // The keyframe was captured at this same point of the frame live, so every field should match. captureDeltaTime is
        // set by the re-simulation itself and is not compared.
        private static void CompareKeyframe(Recording recording, int frame)
        {
            if (FirstStateDifferenceFrame >= 0 || frame == _restoredKeyframe)
                return;
            var keyframe = recording.Keyframes.Find(candidate => candidate.Frame == frame);
            if (keyframe == null)
                return;

            var live = SnapshotCapture.Capture("re-simulated", Blackbox.Filter, out _);
            var differences = SnapshotDiff.Differences(keyframe.Snapshot, live, Tolerance)
                .Where(difference => difference.Field != "Time.captureDeltaTime").ToList();
            if (differences.Count == 0)
                return;
            FirstStateDifferenceFrame = frame;
            StateDifferences.AddRange(differences);
        }

        private static void RefreshLiveObjects()
        {
            LiveByKey.Clear();
            foreach (var id in SnapshotId.Active)
                LiveByKey[id.Key] = id;
        }
    }
}
