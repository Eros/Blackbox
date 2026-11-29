using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;

namespace Nerdova.Blackbox
{
    /// <summary>Assertions over captured game state, for tests that load Blackbox captures as fixtures.</summary>
    public static class BlackboxAssert
    {
        private const int ListedDifferences = 20;

        // The values the last failed Matches found, for the test report.
        internal static List<ValueDifference> LastDifferences { get; set; }

        /// <summary>
        /// Fails unless every value in the capture matches the live scene. Floating-point values match within
        /// <paramref name="tolerance"/>, relative to their size. Objects that are live but not in the capture are ignored.
        /// </summary>
        public static void Matches(Snapshot expected, float tolerance = 0.001f)
        {
            var failure = MatchFailure(expected, tolerance);
            if (failure != null)
                Assert.Fail(failure);
        }

        /// <inheritdoc cref="Matches(Snapshot, float)"/>
        public static void Matches(string path, float tolerance = 0.001f) => Matches(Snapshot.Load(Blackbox.ResolvePath(path)), tolerance);

        /// <summary>
        /// Re-simulates a .bbrec recording from the keyframe at or before <paramref name="fromFrame"/> (default: its first)
        /// and fails at the first frame where an object's path or a captured field differs from the recording by more than
        /// <paramref name="tolerance"/>. Use it as a regression test: record a run once, then check that later code still
        /// plays it the same way. Yield on it. Scenes with physics collisions may need a larger tolerance, such as 0.01,
        /// because PhysX contact state is not restored; enabling Enhanced Determinism in the Physics settings also helps.
        /// </summary>
        public static IEnumerator NoDivergence(string recordingPath, int fromFrame = -1, float tolerance = Timeline.DefaultTolerance)
        {
            string failure = null;
            yield return Divergence(recordingPath, fromFrame, message => failure = message, tolerance);
            if (failure != null)
                Assert.Fail(failure);
        }

        internal static IEnumerator Divergence(string recordingPath, int fromFrame, Action<string> done, float tolerance = Timeline.DefaultTolerance)
        {
            var recording = Recording.Load(Blackbox.ResolvePath(recordingPath));
            if (recording.Keyframes.Count == 0)
            {
                done($"{recordingPath} has no keyframes to re-simulate from.");
                yield break;
            }

            yield return Blackbox.LoadScenesFor(recording.Keyframes[0].Snapshot);
            yield return Timeline.Exit();
            Timeline.Enter(recording);
            Blackbox.NoteFixture(recordingPath);
            var options = ResimulationOptions.StopAtDivergence | ResimulationOptions.CompareKeyframes;
            var previousTolerance = Timeline.Tolerance;
            Timeline.Tolerance = tolerance;
            try
            {
                yield return Timeline.Resimulate(fromFrame < 0 ? recording.FirstFrame : fromFrame, recording.LastFrame, options);
            }
            finally
            {
                Timeline.Tolerance = previousTolerance;
            }

            var failure = Timeline.Diverged ? DescribeDivergence(recording, recordingPath) : null;
            if (failure != null)
                LastDifferences = Timeline.StateDifferences.ToList();
            yield return Timeline.Exit();
            done(failure);
        }

        private static string DescribeDivergence(Recording recording, string path)
        {
            var frame = Timeline.FirstDriftFrame >= 0 && (Timeline.FirstStateDifferenceFrame < 0 || Timeline.FirstDriftFrame <= Timeline.FirstStateDifferenceFrame)
                ? Timeline.FirstDriftFrame
                : Timeline.FirstStateDifferenceFrame;
            var seconds = recording.Frame(frame).Time - recording.Frames[0].Time;
            var lines = new List<string> { $"Re-simulating {path} diverged at frame {frame} ({seconds:0.00} s into the recording)." };
            if (Timeline.FirstDriftFrame >= 0)
            {
                var objects = Timeline.DriftedObjects.Take(5)
                    .Select(drift => float.IsInfinity(drift.Distance) ? $"{drift.Name} is missing" : $"{drift.Name} is {drift.Distance:0.000} off its recorded path");
                lines.Add($"  From frame {Timeline.FirstDriftFrame}: {string.Join("; ", objects)}{(Timeline.DriftedObjects.Count > 5 ? $"; and {Timeline.DriftedObjects.Count - 5} more" : string.Empty)}.");
            }

            if (Timeline.FirstStateDifferenceFrame >= 0)
            {
                lines.Add($"  Captured fields that differ at the keyframe on frame {Timeline.FirstStateDifferenceFrame}:");
                lines.AddRange(Timeline.StateDifferences.Take(ListedDifferences).Select(difference => "    " + difference));
                if (Timeline.StateDifferences.Count > ListedDifferences)
                    lines.Add($"    ...and {Timeline.StateDifferences.Count - ListedDifferences} more");
            }

            return string.Join("\n", lines);
        }

        internal static string MatchFailure(Snapshot expected, float tolerance)
        {
            var differences = SnapshotDiff.Differences(expected, SnapshotCapture.Capture("live", Blackbox.Filter, out _), tolerance);
            if (differences.Count == 0)
                return null;

            LastDifferences = differences;

            var listed = string.Join("\n", differences.Take(ListedDifferences).Select(difference => "  " + difference));
            var more = differences.Count > ListedDifferences ? $"\n  ...and {differences.Count - ListedDifferences} more" : string.Empty;
            return $"Live state differs from '{expected.Name}' in {differences.Count} value{(differences.Count == 1 ? string.Empty : "s")}:\n{listed}{more}";
        }
    }
}
