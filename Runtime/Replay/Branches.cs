using System;
using System.Collections.Generic;
using System.Linq;
using Nerdova.Blackbox.Core;
using UnityEngine;

namespace Nerdova.Blackbox.Replay
{
    // Every restore of a save state starts a new recording buffer. Keeping the previous buffers turns each run from the
    // same state into a branch, so the runs can be compared side by side.
    internal static class Branches
    {
        // shortcut: each kept branch holds up to a full buffer (Recorder.BufferSeconds) in memory; spill older ones to
        // disk if four is too few.
        internal const int MaxKept = 4;

        private const float NominalStep = 1f / 60f;

        public static IReadOnlyList<Branch> All => State.Branches;

        private static SessionState State => BlackboxSession.Current.BranchesState;

        internal static void Start(string parent, Recording recording)
        {
            StopClock();
            var branches = State.Branches;
            branches.RemoveAll(branch => branch.Recording.Frames.Count == 0);
            var number = 1;
            foreach (var branch in branches)
                if (branch.Parent == parent)
                    number = Math.Max(number, branch.Number + 1);
            State.Reference = branches.FirstOrDefault(branch => branch.Parent == parent && branch.Recording.Frames.Count > 1)?.Recording;
            branches.Add(new Branch(parent, number, recording));
            while (branches.Count > MaxKept)
                branches.RemoveAt(0);
            if (State.Reference != null)
                StepAs(0);
        }

        // Later runs from a state replay the first run's game steps, so the differences between branches come from edits
        // and input, not from how long each frame happened to take. Called after each recorded frame; past the end of the
        // first run, play continues on real time.
        internal static void OnEndOfFrame(int recordedFrame)
        {
            var state = State;
            if (state.HoldFrames > 0 && --state.HoldFrames == 0 && state.Reference == null)
                Time.captureDeltaTime = 0f;
            if (state.Reference != null)
                StepAs(recordedFrame + 1);
        }

        // While a branch replays the first run's steps it also takes keyframes on the same frames, so the two can be
        // compared state for state. Null when no branch is replaying.
        internal static bool? KeyframeDue(int frame)
        {
            var reference = State.Reference;
            if (reference == null)
                return null;
            foreach (var keyframe in reference.Keyframes)
                if (keyframe.Frame == frame)
                    return true;
            return false;
        }

        // The recorded step exactly. Unlike re-simulation there is no arming frame to align the physics phase first, so
        // nudging steps to match FixedUpdate counts would distort every step; physics may step at a slightly shifted phase.
        private static void StepAs(int frame)
        {
            var reference = State.Reference;
            if (!reference.Contains(frame))
            {
                StopClock();
                return;
            }

            var record = reference.Frame(frame);
            Time.captureDeltaTime = record.TimeScale > 0f ? record.DeltaTime / record.TimeScale : record.UnscaledDeltaTime;
        }

        // A restore puts back the captured captureDeltaTime over the step the clock set for the next frame.
        internal static void AfterRestore()
        {
            if (State.Reference != null)
                StepAs(Recorder.Current.LastFrame + 1);
        }

        // Without this, the first frame after a paused restore would step by the whole time spent paused. The time paused
        // (and the frame before it, which can include entering Play Mode) says nothing about the frame rate, so the frame
        // that ends the restore and the first frame after the pause step by a nominal 1/60 s.
        internal static void HoldStepOverPause()
        {
            var state = State;
            if (state.Reference != null)
                return;
            Time.captureDeltaTime = NominalStep;
            state.HoldFrames = 2;
        }

        internal static void StopClock()
        {
            var state = State;
            if (state.Reference == null && state.HoldFrames == 0)
                return;
            state.Reference = null;
            state.HoldFrames = 0;
            Time.captureDeltaTime = 0f;
        }

        // The latest branch and the one before it from the same state, or null when there are not two.
        public static (Branch Previous, Branch Latest)? LastTwo()
        {
            var branches = State.Branches;
            if (branches.Count == 0)
                return null;
            var latest = branches[branches.Count - 1];
            for (var i = branches.Count - 2; i >= 0; i--)
                if (branches[i].Parent == latest.Parent)
                    return (branches[i], latest);
            return null;
        }

        internal sealed class SessionState
        {
            public readonly List<Branch> Branches = new();
            public Recording Reference;
            public int HoldFrames;
        }
    }
}
