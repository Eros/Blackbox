using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox
{
    // Drives a recording back into the scene. Playback shows a frame from its keyframe and recorded poses without running
    // game code; re-simulation restores the keyframe and runs real frames with the recorded deltas, so breakpoints hit.
    // Entering captures the live state, and leaving restores it unless play resumes from a re-simulated frame.
    internal static class Timeline
    {
        private const float DriftTolerance = 0.001f;

        private static readonly Dictionary<Hash128, SnapshotId> LiveByKey = new();

        private static Snapshot _live;
        private static Recording _recording;
        private static KeyframeRecord _shownKeyframe;
        private static Coroutine _resimulation;
        private static int _resimulatedFrame = -1;
        private static int _target;
        private static int _startedOnFrame;
        private static int _reachedOnFrame = -1;
        private static bool _pauseAtEnd;

        public static bool Active { get; private set; }

        public static bool Resimulating { get; private set; }

        // The last frame shown or completed.
        public static int Frame { get; private set; }

        public static Recording Recording => _recording ?? Recorder.Current;

        public static float LastDrift { get; private set; }

        public static float MaxDrift { get; private set; }

        // The first re-simulated frame that differed from the recording, or -1.
        public static int FirstDriftFrame { get; private set; } = -1;

        // True when the shown state came from a keyframe restore or re-simulated frames and no live frame has run since,
        // so play may resume from it.
        public static bool CanResume => Active && !Resimulating && _resimulatedFrame == Frame && IsStateCurrent;

        // Re-simulations that do not pause at their end let live frames run on from the state they reached.
        private static bool IsStateCurrent => Time.frameCount == _reachedOnFrame;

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
        public static Coroutine Resimulate(int frame, bool pauseAtEnd)
        {
            StopResimulation();
            frame = Mathf.Clamp(frame, Recording.FirstFrame, Recording.LastFrame);
            return _resimulation = BlackboxRunner.Instance.StartCoroutine(ResimulateRoutine(frame, pauseAtEnd));
        }

        public static void Exit()
        {
            if (!Active)
                return;
            StopResimulation();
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
            EndTraces();
            Reset();
            if (fromBuffer)
                Recorder.ResumeFrom(frame);
            else
                Recorder.Clear();
            Recorder.Suspended = false;
        }

        // Frames advance in OnEndOfFrame; this only waits, so callers can yield until the target frame has run.
        private static IEnumerator ResimulateRoutine(int target, bool pauseAtEnd)
        {
            var recording = Recording;
            var continues = _resimulatedFrame >= 0 && _resimulatedFrame < target && IsStateCurrent;
            var current = continues ? _resimulatedFrame : RestoreKeyframe(recording, target);
            if (current < 0 || current >= target)
            {
                _resimulation = null;
                yield break;
            }

            _target = target;
            _pauseAtEnd = pauseAtEnd;
            _startedOnFrame = Time.frameCount;
            Resimulating = true;
            PrepareFrame(recording, current + 1);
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

            var frame = Blackbox.ReplayingFrame;
            Frame = _resimulatedFrame = frame;
            MeasureDrift(Recording, frame);
            if (frame < _target)
            {
                PrepareFrame(Recording, frame + 1);
                return;
            }

            Time.captureDeltaTime = 0f;
            Blackbox.ReplayingFrame = -1;
            Resimulating = false;
            _reachedOnFrame = Time.frameCount;
            if (_pauseAtEnd)
                Debug.Break();
        }

        private static void PrepareFrame(Recording recording, int frame)
        {
            // Live frames longer than maximumDeltaTime had their deltaTime capped, but captureDeltaTime is not capped, so a
            // long frame is replayed from the capped delta. Paused frames keep the real one, since deltaTime is zero anyway.
            var record = recording.Frame(frame);
            Time.captureDeltaTime = record.TimeScale > 0f ? record.DeltaTime / record.TimeScale : record.UnscaledDeltaTime;
            Blackbox.ReplayingFrame = frame;
            PlayTraces(frame, _target);
        }

        private static int RestoreKeyframe(Recording recording, int target)
        {
            var keyframe = recording.KeyframeAtOrBefore(target);
            if (keyframe == null)
                return -1;

            var report = new CoverageReport();
            if (SnapshotRestore.Apply(keyframe.Snapshot, report, true))
                BlackboxReapply.Schedule(keyframe.Snapshot, report);
            _shownKeyframe = null;
            _resimulatedFrame = keyframe.Frame;
            _reachedOnFrame = Time.frameCount;
            EndTraces();
            if (_recording == null)
                foreach (var trace in Recorder.Traces)
                    trace.BeginResimulation(keyframe.Frame);
            LastDrift = MaxDrift = 0f;
            FirstDriftFrame = -1;
            Frame = keyframe.Frame;
            return keyframe.Frame;
        }

        private static void StopResimulation()
        {
            if (_resimulation != null)
                BlackboxRunner.Instance.StopCoroutine(_resimulation);
            _resimulation = null;
            if (!Resimulating)
                return;
            Resimulating = false;
            Time.captureDeltaTime = 0f;
            Blackbox.ReplayingFrame = -1;
        }

        // Traces such as input belong to the recorder's own buffer; a loaded recording replays without them. Traces stay
        // in replay mode from a keyframe restore until the timeline shows, restores, resumes or exits, so a re-simulation
        // that continues forward keeps feeding them.
        private static void PlayTraces(int frame, int target)
        {
            if (_recording != null || frame > target)
                return;
            foreach (var trace in Recorder.Traces)
                trace.PlayFrame(frame);
        }

        private static void EndTraces()
        {
            if (_recording != null)
                return;
            foreach (var trace in Recorder.Traces)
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
            for (var i = record.PoseStart; i < record.PoseStart + record.PoseCount; i++)
            {
                var pose = recording.Poses[i];
                drift = LiveByKey.TryGetValue(recording.Tracks[pose.Track].Key, out var id)
                    ? Mathf.Max(drift, Vector3.Distance(id.transform.position, pose.Position))
                    : float.PositiveInfinity;
            }

            LastDrift = drift;
            MaxDrift = Mathf.Max(MaxDrift, drift);
            if (FirstDriftFrame < 0 && drift > DriftTolerance)
                FirstDriftFrame = frame;
        }

        private static void RefreshLiveObjects()
        {
            LiveByKey.Clear();
            foreach (var id in SnapshotId.Active)
                LiveByKey[id.Key] = id;
        }
    }
}
