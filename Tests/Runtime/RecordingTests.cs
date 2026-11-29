using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class RecordingTests
    {
        private GameObject _bug;
        private string _file;
        private bool _errorCapture;
        private int _keyframeInterval;
        private float _keyframeSeconds;

        [SetUp]
        public void SetUp()
        {
            _errorCapture = ErrorCapture.Enabled;
            ErrorCapture.Enabled = false;
            Countdown.FiredOnFrames.Clear();
            Recorder.Clear();
            _keyframeInterval = Recorder.KeyframeInterval;
            _keyframeSeconds = Recorder.KeyframeSeconds;
            Recorder.KeyframeInterval = 10;
            Recorder.KeyframeSeconds = float.MaxValue;
            Recorder.Enabled = true;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            ErrorCapture.Enabled = _errorCapture;
            yield return Timeline.Exit();
            Recorder.Enabled = false;
            Recorder.KeyframeInterval = _keyframeInterval;
            Recorder.KeyframeSeconds = _keyframeSeconds;
            Recorder.Clear();
            Drifter.Speed = 1f;
            Drifter.TickStep = 1;
            Object.Destroy(_bug);
            if (_file != null)
                File.Delete(_file);
        }

        [UnityTest]
        public IEnumerator RecordedBugCanBeResimulatedToItsFrame()
        {
            LogAssert.Expect(LogType.Error, "Countdown reached zero");
            LogAssert.Expect(LogType.Error, "Countdown reached zero");
            _bug = new GameObject("Bug", typeof(SnapshotId), typeof(Countdown));
            yield return null;
            // Keyframes further apart than the countdown, so the bug can't fire on a keyframe frame.
            Recorder.KeyframeInterval = 50;
            Recorder.Clear();
            for (var i = 0; i < 60 && Countdown.FiredOnFrames.Count == 0; i++)
                yield return null;
            for (var i = 0; i < 5; i++)
                yield return null;

            var recording = Recorder.Current;
            var marker = recording.Markers.Single(candidate => candidate.Kind == MarkerKind.Error && candidate.Text.StartsWith("Countdown reached zero"));
            Assert.AreEqual(-1, Countdown.FiredOnFrames.Single(), "live play is not a replay");
            Assert.Greater(marker.Frame, recording.KeyframeAtOrBefore(marker.Frame).Frame, "the bug happens between keyframes, so reaching it needs real frames");

            Timeline.Enter();
            yield return Timeline.Resimulate(marker.Frame, false);

            CollectionAssert.AreEqual(new[] { -1, marker.Frame }, Countdown.FiredOnFrames,
                "the bug's line runs again while ReplayingFrame equals the marked frame, so a conditional breakpoint stops there");
            Assert.AreEqual(-1, Timeline.FirstDriftFrame, $"re-simulation matches the recording (max drift {Timeline.MaxDrift})");
            Assert.IsFalse(Timeline.CanResume, "live frames ran after the re-simulation ended, so its state has moved on");

            var shown = marker.Frame - 3;
            Timeline.Show(shown);
            var record = recording.Frame(shown);
            var pose = recording.Poses.Skip(record.PoseStart).Take(record.PoseCount).Single(candidate => recording.Tracks[candidate.Track].Name == "Bug");
            Assert.AreEqual(pose.Position, _bug.transform.position, "playback shows the recorded pose");

            // The shown state is at least three frames before the countdown fires, so the two arming frames cannot fire it,
            // and the restored first keyframe is long before it.
            var first = recording.Keyframes[0].Frame;
            yield return Timeline.Resimulate(first, first, ResimulationOptions.ResumeAtEnd);
            Assert.IsFalse(Timeline.Active, "a restored keyframe is resumed from in the frame it lands on");
        }

        [UnityTest]
        public IEnumerator ResimulationMatchesAcrossALongFrame()
        {
            _bug = new GameObject("Mover", typeof(SnapshotId), typeof(Walker));
            _bug.GetComponent<Walker>().velocity = Vector3.right;
            yield return null;
            Recorder.Clear();
            for (var i = 0; i < 3; i++)
                yield return null;
            Thread.Sleep((int)(Time.maximumDeltaTime * 1000f) + 150);
            for (var i = 0; i < 3; i++)
                yield return null;

            var recording = Recorder.Current;
            Assert.IsTrue(recording.Frames.Any(frame => frame.UnscaledDeltaTime > Time.maximumDeltaTime), "the recording holds a frame longer than maximumDeltaTime");
            Assert.AreEqual(recording.FirstFrame, recording.KeyframeAtOrBefore(recording.LastFrame).Frame, "the long frame is re-simulated, not restored from a keyframe");

            Timeline.Enter();
            yield return Timeline.Resimulate(recording.LastFrame, false);

            Assert.AreEqual(-1, Timeline.FirstDriftFrame, $"a frame Unity capped at maximumDeltaTime replays capped too (max drift {Timeline.MaxDrift})");
        }

        [UnityTest]
        public IEnumerator AnEditedStateResumesWithTheEdit()
        {
            _bug = new GameObject("Mover", typeof(SnapshotId), typeof(Walker));
            _bug.GetComponent<Walker>().velocity = Vector3.right;
            yield return null;
            Recorder.Clear();
            for (var i = 0; i < 25; i++)
                yield return null;

            var target = Recorder.Current.LastFrame - 3;
            var resumed = false;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var postLateUpdate = System.Array.FindIndex(loop.subSystemList, system => system.type == typeof(PostLateUpdate));
            var original = loop.subSystemList[postLateUpdate];
            var hooked = original;
            // Runs after the recorder's end-of-frame step, where the editor would pause and the user would edit.
            hooked.subSystemList = original.subSystemList.Append(new PlayerLoopSystem
            {
                type = typeof(RecordingTests),
                updateDelegate = () =>
                {
                    if (resumed || !Timeline.CanResume)
                        return;
                    _bug.GetComponent<Walker>().velocity = Vector3.up;
                    Timeline.ResumeHere();
                    resumed = true;
                },
            }).ToArray();
            loop.subSystemList[postLateUpdate] = hooked;
            PlayerLoop.SetPlayerLoop(loop);
            try
            {
                Timeline.Enter();
                Timeline.Resimulate(target, false);
                for (var i = 0; i < 60 && !resumed; i++)
                    yield return null;
            }
            finally
            {
                loop.subSystemList[postLateUpdate] = original;
                PlayerLoop.SetPlayerLoop(loop);
            }

            Assert.IsTrue(resumed, "the re-simulation reached a state that can be resumed from");
            var height = _bug.transform.position.y;
            for (var i = 0; i < 5; i++)
                yield return null;
            Assert.Greater(_bug.transform.position.y, height, "play continues from the edited velocity");

            var recording = Recorder.Current;
            Assert.IsTrue(recording.Markers.Any(marker => marker.Kind == MarkerKind.Mark && marker.Text == $"Resumed from frame {target}"), "the timeline marks where the edited run starts");
            var keyframe = recording.Keyframes.Last();
            Assert.Greater(keyframe.Frame, target, "a keyframe is captured after resuming");
            Assert.AreEqual("(0, 1, 0)", SnapshotFlattener.Flatten(keyframe.Snapshot).Values.Single(value => value.Field == "velocity").Text, "the keyframe holds the edit");
        }

        [UnityTest]
        public IEnumerator DivergenceIsFoundInPathsAndInCapturedFields()
        {
            Drifter.Speed = 1f;
            Drifter.TickStep = 1;
            _bug = new GameObject("Drifter", typeof(SnapshotId), typeof(Drifter));
            yield return null;
            Recorder.Clear();
            for (var i = 0; i < 25; i++)
                yield return null;
            _file = Blackbox.SaveRecording("test-divergence");
            Recorder.Enabled = false;

            var failure = "not run";
            yield return BlackboxAssert.Divergence(_file, -1, message => failure = message);
            Assert.IsNull(failure, "unchanged code re-simulates the recording exactly");

            Drifter.TickStep = 2;
            yield return BlackboxAssert.Divergence(_file, -1, message => failure = message);
            StringAssert.Contains("Drifter Drifter.ticks: expected", failure, "a field that changes without moving anything is found at the next keyframe");

            Drifter.TickStep = 1;
            Drifter.Speed = 2f;
            yield return BlackboxAssert.Divergence(_file, -1, message => failure = message);
            StringAssert.Contains("Drifter is", failure);
            StringAssert.Contains("off its recorded path", failure);
        }

        [UnityTest]
        public IEnumerator RecordingSavesAndLoads()
        {
            _bug = new GameObject("Mover", typeof(SnapshotId), typeof(Walker));
            _bug.GetComponent<Walker>().velocity = Vector3.right;
            Blackbox.Mark("checkpoint");
            for (var i = 0; i < 25; i++)
                yield return null;

            _file = Blackbox.SaveRecording("test-recording");
            var saved = Recorder.Current;
            var loaded = Recording.Load(_file);

            Assert.AreEqual(saved.Frames.Count, loaded.Frames.Count);
            Assert.AreEqual(saved.Keyframes.Select(keyframe => keyframe.Frame), loaded.Keyframes.Select(keyframe => keyframe.Frame));
            Assert.AreEqual(saved.Poses.Count, loaded.Poses.Count);
            Assert.IsTrue(loaded.Markers.Any(marker => marker.Kind == MarkerKind.Mark && marker.Text == "checkpoint"));

            Timeline.Enter(loaded);
            Timeline.Show(loaded.LastFrame - 2);
            Assert.AreEqual(loaded.LastFrame - 2, Timeline.Frame);
        }
    }
}
