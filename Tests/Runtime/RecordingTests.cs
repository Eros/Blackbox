using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class RecordingTests
    {
        private GameObject _bug;
        private string _file;

        [SetUp]
        public void SetUp()
        {
            Countdown.FiredOnFrames.Clear();
            Recorder.Clear();
            Recorder.KeyframeInterval = 10;
            Recorder.KeyframeSeconds = float.MaxValue;
            Recorder.Enabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            Timeline.Exit();
            Recorder.Enabled = false;
            Recorder.KeyframeInterval = 0;
            Recorder.KeyframeSeconds = 0.5f;
            Recorder.Clear();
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
            for (var i = 0; i < 60 && Countdown.FiredOnFrames.Count == 0; i++)
                yield return null;
            for (var i = 0; i < 5; i++)
                yield return null;

            var recording = Recorder.Current;
            var marker = recording.Markers.Single(candidate => candidate.Kind == MarkerKind.Error && candidate.Text == "Countdown reached zero");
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

            Timeline.Resimulate(recording.KeyframeAtOrBefore(marker.Frame).Frame, false);
            Assert.IsTrue(Timeline.CanResume, "a keyframe restored this frame can be resumed from");
            yield return null;
            Assert.IsFalse(Timeline.CanResume, "after a live frame it can no longer be resumed from");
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
        public IEnumerator RecordingSavesAndLoads()
        {
            LogAssert.ignoreFailingMessages = true;
            _bug = new GameObject("Bug", typeof(SnapshotId), typeof(Countdown));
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
