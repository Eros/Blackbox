using System.Collections;
using System.Linq;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class FeatureTests
    {
        private static readonly BlackboxFeature[] AllFeatures = (BlackboxFeature[])System.Enum.GetValues(typeof(BlackboxFeature));

        private GameObject _mover;
        private bool _active;
        private bool[] _features;

        [SetUp]
        public void SetUp()
        {
            _active = Blackbox.Active;
            _features = AllFeatures.Select(Features.IsSet).ToArray();
            Recorder.Clear();
            Recorder.Enabled = true;
            Blackbox.Active = true;
            Blackbox.ApplyPreset(BlackboxPreset.Full);
            _mover = new GameObject("Mover", typeof(SnapshotId), typeof(Walker));
            _mover.GetComponent<Walker>().velocity = Vector3.right;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Blackbox.Active = _active;
            for (var i = 0; i < AllFeatures.Length; i++)
                Blackbox.SetEnabled(AllFeatures[i], _features[i]);
            yield return Timeline.Exit();
            Recorder.Enabled = false;
            Recorder.Clear();
            Object.Destroy(_mover);
        }

        [UnityTest]
        public IEnumerator LightweightRecordsPosesAndMarkersWithoutKeyframes()
        {
            Blackbox.ApplyPreset(BlackboxPreset.Lightweight);
            Assert.IsTrue(Recorder.Enabled, "the preset's recorder switch applies during play");
            Recorder.Clear();
            Blackbox.Mark("lightweight");
            for (var i = 0; i < 10; i++)
                yield return null;

            var recording = Recorder.Current;
            Assert.Greater(recording.Frames.Count, 5);
            Assert.AreEqual(0, recording.Keyframes.Count, "no full captures");
            Assert.IsTrue(recording.Markers.Any(marker => marker.Text == "lightweight"));

            Timeline.Enter();
            Timeline.Show(recording.LastFrame - 3);
            Assert.AreEqual(recording.LastFrame - 3, Timeline.Frame, "playback still shows poses without keyframes");
        }

        [UnityTest]
        public IEnumerator SwitchedOffBlackboxRemovesItsHooks()
        {
            yield return null;
            Blackbox.Active = false;
            Assert.IsFalse(HasRecorderSystem(), "switched off, the recorder is out of the player loop");
            var frames = Recorder.Current.Frames.Count;
            for (var i = 0; i < 5; i++)
                yield return null;
            Assert.AreEqual(frames, Recorder.Current.Frames.Count, "nothing is recorded");

            Blackbox.Active = true;
            Assert.IsTrue(HasRecorderSystem());
            for (var i = 0; i < 5; i++)
                yield return null;
            Assert.Greater(Recorder.Current.Frames.Count, frames, "recording resumes");
        }

        private static bool HasRecorderSystem() =>
            PlayerLoop.GetCurrentPlayerLoop().subSystemList.SelectMany(phase => phase.subSystemList ?? new PlayerLoopSystem[0]).Any(system => system.type == typeof(Recorder));
    }
}
