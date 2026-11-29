using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;
using UnityEngine;

namespace Nerdova.Blackbox.Replay
{
    // Playback shows a frame from its keyframe and recorded poses without running game code; re-simulation restores the
    // keyframe and runs real frames with the recorded deltas, so breakpoints hit.
    internal static class Timeline
    {
        public const float DefaultTolerance = 0.001f;

        public static bool Active
        {
            get => State.Active;
            private set => State.Active = value;
        }

        // PhysX contact state cannot be restored, so physics bodies can drift slightly from the first collision after a
        // restore. A setting: it lasts as long as the domain, not the play session.
        internal static float Tolerance { get; set; } = DefaultTolerance;

        public static bool Resimulating
        {
            get => State.Resimulating;
            private set => State.Resimulating = value;
        }

        public static int Frame
        {
            get => State.Frame;
            private set => State.Frame = value;
        }

        public static Recording Recording => State.Recording ?? Recorder.Current;

        public static float LastDrift => State.LastDrift;

        public static float MaxDrift => State.MaxDrift;

        public static int FirstDriftFrame => State.FirstDriftFrame;

        public static List<(Hash128 Key, string Name, float Distance)> DriftedObjects => State.DriftedObjects;

        public static int FirstStateDifferenceFrame => State.FirstStateDifferenceFrame;

        public static List<ValueDifference> StateDifferences => State.StateDifferences;

        public static bool Diverged => FirstDriftFrame >= 0 || FirstStateDifferenceFrame >= 0;

        // True when the shown state came from a keyframe restore or re-simulated frames and no live frame has run since,
        // so play may resume from it.
        public static bool CanResume => Active && !Resimulating && State.ResimulatedFrame == Frame && IsStateCurrent;

        // Re-simulations that do not pause at their end let live frames run on from the state they reached.
        private static bool IsStateCurrent => Time.frameCount == State.ReachedOnFrame;

        private static IReadOnlyList<IFrameTrace> Traces => State.Recording != null ? State.Recording.Traces : Recorder.Traces;

        private static SessionState State => BlackboxSession.Current.TimelineState;

        // Leaving the timeline keeps the drift results, so callers can read them after Exit or ResumeHere.
        private static void Leave()
        {
            Active = false;
            Resimulating = false;
            State.Live = null;
            State.Recording = null;
            State.ShownKeyframe = null;
            State.Resimulation = null;
            State.ResimulatedFrame = -1;
        }

        public static void Enter(Recording recording = null)
        {
            if (Active)
                return;
            Blackbox.ThrowIfNetworkSessionLive();
            Branches.StopClock();
            State.Recording = recording;
            Recorder.Suspended = true;
            State.Live = SnapshotCapture.Capture("live", Blackbox.Filter, out _);
            State.ShownKeyframe = null;
            State.ResimulatedFrame = -1;
            Frame = Recording.LastFrame;
            Active = true;
        }

        public static void Show(int frame)
        {
            StopResimulation();
            EndTraces();
            frame = Mathf.Clamp(frame, Recording.FirstFrame, Recording.LastFrame);
            // A buffer recorded without keyframes (the Lightweight preset) still shows poses.
            var keyframe = Recording.KeyframeAtOrBefore(frame);
            if (keyframe != null && (keyframe != State.ShownKeyframe || State.ResimulatedFrame >= 0))
                SnapshotRestore.Apply(keyframe.Snapshot, new CoverageReport(), false);
            State.ShownKeyframe = keyframe;
            State.ResimulatedFrame = -1;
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
            return State.Resimulation = BlackboxRunner.Instance.StartCoroutine(ResimulateRoutine(from, to, options));
        }

        // Puts back the live state from before entering. The restore can finish a frame later, after Start on objects it
        // re-created, so yield on the result before relying on the scene, as tests do between steps.
        public static Coroutine Exit()
        {
            if (!Active)
                return null;
            StopResimulation();
            Time.captureDeltaTime = 0f;
            EndTraces();
            var live = State.Live;
            Leave();
            Recorder.Suspended = false;
            return Blackbox.StartRestore(live, false, true);
        }

        public static void ResumeHere()
        {
            if (!CanResume)
                return;
            var fromBuffer = State.Recording == null;
            var frame = Frame;
            Time.captureDeltaTime = 0f;
            EndTraces();
            Leave();
            if (fromBuffer)
                Recorder.ResumeFrom(frame);
            else
                Recorder.Clear();
            Recorder.Suspended = false;
            Recorder.AddMarker(MarkerKind.Mark, fromBuffer ? $"Resumed from frame {frame}" : $"Resumed from frame {frame} of a loaded recording");
        }

        // Frames advance in OnEndOfFrame; this only waits. A keyframe start first runs one arming frame sized so physics
        // steps on the same frames as live, then restores at the end of it, where the keyframe was captured.
        private static IEnumerator ResimulateRoutine(int from, int to, ResimulationOptions options)
        {
            var recording = Recording;
            State.Options = options;
            State.Target = to;
            State.StartedOnFrame = Time.frameCount;
            var continues = from == to && State.ResimulatedFrame >= 0 && State.ResimulatedFrame < to && IsStateCurrent;
            if (continues)
            {
                PrepareFrame(recording, State.ResimulatedFrame + 1);
            }
            else
            {
                State.PendingKeyframe = recording.KeyframeAtOrBefore(from);
                if (State.PendingKeyframe == null)
                {
                    State.Resimulation = null;
                    yield break;
                }

                State.Arming = true;
                Time.captureDeltaTime = AligningDelta(State.PendingKeyframe.FixedPhase);
            }

            Resimulating = true;
            while (Resimulating)
                yield return null;
            State.Resimulation = null;
        }

        // Runs from the recorder's PostLateUpdate system every frame, which happens with or without rendering, unlike
        // WaitForEndOfFrame (never reached in batch mode). The frame that started the re-simulation is skipped.
        internal static void OnEndOfFrame()
        {
            if (!Resimulating || Time.frameCount <= State.StartedOnFrame)
                return;

            if (State.Arming)
            {
                Arm();
                return;
            }

            var frame = Blackbox.ReplayingFrame;
            Frame = State.ResimulatedFrame = frame;
            MeasureDrift(Recording, frame);
            if ((State.Options & ResimulationOptions.CompareKeyframes) != 0)
                CompareKeyframe(Recording, frame);

            var stop = (State.Options & ResimulationOptions.StopAtDivergence) != 0 && Diverged;
            if (frame < State.Target && !stop)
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
            State.Arming = false;
            var recording = Recording;
            var current = RestoreKeyframe(recording, State.PendingKeyframe);
            State.StartedOnFrame = Time.frameCount;
            if (current < State.Target)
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
            if ((State.Options & ResimulationOptions.PauseAtEnd) != 0 && Recording.Contains(next))
                SetFrameTime(Recording, next);
            else
                Time.captureDeltaTime = 0f;

            State.ReachedOnFrame = Time.frameCount;
            if ((State.Options & ResimulationOptions.ResumeAtEnd) != 0)
                ResumeHere();
            else if ((State.Options & ResimulationOptions.PauseAtEnd) != 0)
                Debug.Break();
        }

        private static void PrepareFrame(Recording recording, int frame)
        {
            SetFrameTime(recording, frame);
            Blackbox.ReplayingFrame = frame;
            PlayTraces(frame, State.Target);
        }

        // captureDeltaTime ignores maximumDeltaTime, so long frames replay from the capped delta. Recorded deltas alone drift
        // from fixed time, and one late physics step moves every body, so the delta is nudged to run the recorded steps.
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
            State.ShownKeyframe = null;
            State.ResimulatedFrame = State.RestoredKeyframe = keyframe.Frame;
            State.ReachedOnFrame = Time.frameCount;
            EndTraces();
            foreach (var trace in Traces)
                trace.BeginResimulation(keyframe.Frame);
            State.LastDrift = State.MaxDrift = 0f;
            State.FirstDriftFrame = State.FirstStateDifferenceFrame = -1;
            DriftedObjects.Clear();
            StateDifferences.Clear();
            Frame = keyframe.Frame;
            return keyframe.Frame;
        }

        private static void StopResimulation()
        {
            if (State.Resimulation != null)
                BlackboxRunner.Instance.StopCoroutine(State.Resimulation);
            State.Resimulation = null;
            State.Arming = false;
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
            var liveByKey = RefreshLiveObjects();
            var record = Recording.Frame(frame);
            for (var i = record.PoseStart; i < record.PoseStart + record.PoseCount; i++)
            {
                var pose = Recording.Poses[i];
                if (liveByKey.TryGetValue(Recording.Tracks[pose.Track].Key, out var id))
                    id.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
            }
        }

        private static void MeasureDrift(Recording recording, int frame)
        {
            var liveByKey = RefreshLiveObjects();
            var record = recording.Frame(frame);
            var drift = 0f;
            var first = FirstDriftFrame < 0;
            for (var i = record.PoseStart; i < record.PoseStart + record.PoseCount; i++)
            {
                var pose = recording.Poses[i];
                var track = recording.Tracks[pose.Track];
                var distance = liveByKey.TryGetValue(track.Key, out var id) ? Vector3.Distance(id.transform.position, pose.Position) : float.PositiveInfinity;
                drift = Mathf.Max(drift, distance);
                if (first && distance > Tolerance)
                    DriftedObjects.Add((track.Key, track.Name, distance));
            }

            State.LastDrift = drift;
            State.MaxDrift = Mathf.Max(MaxDrift, drift);
            if (first && drift > Tolerance)
            {
                State.FirstDriftFrame = frame;
                DriftedObjects.Sort((a, b) => b.Distance.CompareTo(a.Distance));
            }
        }

        // The keyframe was captured at this same point of the frame live, so every field should match. captureDeltaTime is
        // set by the re-simulation itself and is not compared.
        private static void CompareKeyframe(Recording recording, int frame)
        {
            if (FirstStateDifferenceFrame >= 0 || frame == State.RestoredKeyframe)
                return;
            var keyframe = recording.Keyframes.Find(candidate => candidate.Frame == frame);
            if (keyframe == null)
                return;

            var live = SnapshotCapture.Capture("re-simulated", Blackbox.Filter, out _);
            var differences = SnapshotDiff.Differences(keyframe.Snapshot, live, Tolerance)
                .Where(difference => difference.Field != "Time.captureDeltaTime").ToList();
            if (differences.Count == 0)
                return;
            State.FirstStateDifferenceFrame = frame;
            StateDifferences.AddRange(differences);
        }

        private static Dictionary<Hash128, SnapshotId> RefreshLiveObjects()
        {
            var liveByKey = State.LiveByKey;
            liveByKey.Clear();
            foreach (var id in SnapshotId.Active)
                liveByKey[id.Key] = id;
            return liveByKey;
        }

        internal sealed class SessionState
        {
            public readonly Dictionary<Hash128, SnapshotId> LiveByKey = new();
            public readonly List<(Hash128 Key, string Name, float Distance)> DriftedObjects = new();
            public readonly List<ValueDifference> StateDifferences = new();
            public Snapshot Live;
            public Recording Recording;
            public KeyframeRecord ShownKeyframe;
            public Coroutine Resimulation;
            public int ResimulatedFrame = -1;
            public int RestoredKeyframe = -1;
            public KeyframeRecord PendingKeyframe;
            public bool Arming;
            public int Target;
            public int StartedOnFrame;
            public int ReachedOnFrame = -1;
            public ResimulationOptions Options;
            public bool Active;
            public bool Resimulating;
            public int Frame;
            public float LastDrift;
            public float MaxDrift;
            public int FirstDriftFrame = -1;
            public int FirstStateDifferenceFrame = -1;
        }
    }
}
