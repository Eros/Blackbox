using System.Linq;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;

namespace Nerdova.Blackbox.Tests
{
    // With domain reload off, a new play session starts only through BlackboxSession.Start; nothing else clears state.
    public class SessionResetTests
    {
        [Test]
        public void StartingASessionClearsEverySessionField()
        {
            var timeline = BlackboxSession.Current.TimelineState;
            timeline.Active = true;
            timeline.Arming = true;
            timeline.Target = 50;
            timeline.ReachedOnFrame = 7;
            timeline.FirstDriftFrame = 12;
            timeline.FirstStateDifferenceFrame = 12;
            timeline.LastDrift = timeline.MaxDrift = 3f;
            timeline.DriftedObjects.Add((default, "stale", 3f));
            timeline.StateDifferences.Add(default);
            var recorder = BlackboxSession.Current.RecorderState;
            recorder.NextFrame = 99;
            recorder.KeyframeDue = true;
            recorder.LastCostMs = recorder.MaxCostMs = recorder.LastKeyframeMs = 4;
            Blackbox.Register("stale", null);
            Blackbox.ReplayingFrame = 5;
            var sessionId = Blackbox.SessionId;

            StartSession();

            Assert.IsFalse(Timeline.Active);
            Assert.IsFalse(Timeline.Resimulating);
            Assert.IsFalse(Timeline.Diverged);
            Assert.AreEqual(-1, Timeline.FirstDriftFrame);
            Assert.AreEqual(-1, Timeline.FirstStateDifferenceFrame);
            Assert.AreEqual(0f, Timeline.MaxDrift);
            Assert.IsEmpty(Timeline.DriftedObjects);
            Assert.IsEmpty(Timeline.StateDifferences);
            Assert.IsFalse(BlackboxSession.Current.TimelineState.Arming);
            Assert.AreEqual(0, Recorder.NextFrame);
            Assert.AreEqual(0, Recorder.LastCostMs);
            Assert.AreEqual(0, Recorder.MaxCostMs);
            Assert.AreEqual(0, Recorder.LastKeyframeMs);
            Assert.IsFalse(Recorder.Enabled);
            Assert.IsEmpty(Blackbox.Systems);
            Assert.AreEqual(-1, Blackbox.ReplayingFrame);
            Assert.AreNotEqual(sessionId, Blackbox.SessionId);
        }

        [Test]
        public void SettingsOutliveTheSession()
        {
            var previous = Recorder.BufferSeconds;
            Recorder.BufferSeconds = 60f;
            try
            {
                StartSession();
                Assert.AreEqual(60f, Recorder.BufferSeconds);
            }
            finally
            {
                Recorder.BufferSeconds = previous;
            }
        }

        // Objects already in the scene stay enabled through a session started mid-run, so they are put back for later tests.
        private static void StartSession()
        {
            var active = SnapshotId.Active.ToList();
            var spawnSequence = SnapshotId.SpawnSequence;
            BlackboxSession.Start();
            SnapshotId.Active.AddRange(active);
            SnapshotId.SpawnSequence = spawnSequence;
        }
    }
}
