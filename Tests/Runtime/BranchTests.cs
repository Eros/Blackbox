using System.Collections;
using System.Linq;
using System.Threading;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class BranchTests
    {
        private GameObject _mover;

        [SetUp]
        public void SetUp()
        {
            Recorder.Clear();
            Recorder.Enabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            Branches.StopClock();
            Recorder.Enabled = false;
            Recorder.Clear();
            Object.Destroy(_mover);
        }

        [UnityTest]
        public IEnumerator EachRestoreOfAStateStartsABranch()
        {
            _mover = new GameObject("Mover", typeof(SnapshotId), typeof(Walker));
            _mover.GetComponent<Walker>().velocity = Vector3.right;
            yield return null;
            var state = Blackbox.Capture("branch-test");

            yield return Blackbox.Restore(state);
            for (var i = 0; i < 10; i++)
            {
                if (i == 5)
                    Thread.Sleep((int)(Time.maximumDeltaTime * 1000f) + 150);
                yield return null;
            }

            var first = Branches.All.Last();
            var firstFrames = first.Recording.Frames.Count;
            var longFrame = first.Recording.Frames.First(frame => frame.DeltaTime >= Time.maximumDeltaTime * 0.99f).Number;

            yield return Blackbox.Restore(state);
            _mover.GetComponent<Walker>().velocity = Vector3.up;
            for (var i = 0; i < 10; i++)
                yield return null;

            var (previous, latest) = Branches.LastTwo().Value;
            Assert.AreSame(first, previous, "the earlier run from the same state is kept");
            Assert.AreEqual("branch-test", latest.Parent);
            Assert.AreEqual(previous.Number + 1, latest.Number);
            Assert.AreSame(Recorder.Current, latest.Recording, "the live buffer is the latest branch");
            Assert.AreEqual(firstFrames, previous.Recording.Frames.Count, "a finished branch stops growing");
            Assert.Greater(latest.Recording.Frames.Count, longFrame);
            Assert.Greater(latest.Recording.Frame(longFrame).DeltaTime, Time.maximumDeltaTime * 0.5f, "the second run replays the first run's frame times, including its long frame");
            for (var frame = 1; frame < firstFrames && latest.Recording.Contains(frame); frame++)
                Assert.AreEqual(previous.Recording.Frame(frame).DeltaTime, latest.Recording.Frame(frame).DeltaTime, 1e-5f, $"frame {frame} steps as in the first run");

            var overlap = Mathf.Min(previous.Recording.LastFrame, latest.Recording.LastFrame);
            CollectionAssert.AreEqual(previous.Recording.Keyframes.Where(keyframe => keyframe.Frame <= overlap).Select(keyframe => keyframe.Frame),
                latest.Recording.Keyframes.Where(keyframe => keyframe.Frame <= overlap).Select(keyframe => keyframe.Frame), "keyframes land on the same frames, so states compare one to one");

            var report = RecordingComparer.Compare(previous.Recording, previous.Name, latest.Recording, latest.Name, new ComparisonOptions { OnGameTime = true });
            Assert.IsTrue(report.Issues.Any(issue => issue.Title.Contains("take different paths")), "comparing the branches shows where the edited run went its own way");

            yield return Blackbox.Restore(state);
            for (var i = 0; i < 10; i++)
                yield return null;
            var unedited = Branches.All.Last();
            var same = RecordingComparer.Compare(first.Recording, first.Name, unedited.Recording, unedited.Name, new ComparisonOptions { OnGameTime = true });
            Assert.IsFalse(same.Issues.Any(issue => issue.Title.Contains("take different paths")), "a run without edits follows the first run exactly");

            for (var i = 0; i < Branches.MaxKept; i++)
            {
                yield return Blackbox.Restore(state);
                yield return null;
            }

            Assert.AreEqual(Branches.MaxKept, Branches.All.Count);
            CollectionAssert.DoesNotContain(Branches.All, previous, "the oldest branches are dropped");
        }
    }
}
