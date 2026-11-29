using System.Collections;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.InputSystem.Tests
{
    public class InputRecordingTests
    {
        private Keyboard _keyboard;
        private GameObject _mover;
        private InputSettings.BackgroundBehavior _backgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode _editorBehavior;
        private int _keyframeInterval;
        private float _keyframeSeconds;

        [SetUp]
        public void SetUp()
        {
            // Batch mode and an unfocused editor never have focus, which by default disables keyboards.
            var settings = UnityEngine.InputSystem.InputSystem.settings;
            _backgroundBehavior = settings.backgroundBehavior;
            _editorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<Keyboard>("Blackbox Test Keyboard");
            KeyMover.Keyboard = _keyboard;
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
            yield return Timeline.Exit();
            Recorder.Enabled = false;
            Recorder.KeyframeInterval = _keyframeInterval;
            Recorder.KeyframeSeconds = _keyframeSeconds;
            Recorder.Clear();
            Object.Destroy(_mover);
            UnityEngine.InputSystem.InputSystem.RemoveDevice(_keyboard);
            UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = _backgroundBehavior;
            UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = _editorBehavior;
        }

        [UnityTest]
        public IEnumerator ResimulationReplaysRecordedInput()
        {
            _mover = new GameObject("Mover", typeof(SnapshotId), typeof(KeyMover));
            var mover = _mover.GetComponent<KeyMover>();
            for (var frame = 0; frame < 45; frame++)
            {
                // Two presses, the first held across keyframe boundaries so the replay needs the keyframe's device state.
                if (frame is 5 or 33)
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Space));
                if (frame is 27 or 38)
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                yield return null;
            }

            var target = Recorder.Current.LastFrame;
            var keyframe = Recorder.Current.KeyframeAtOrBefore(Recorder.Current.FirstFrame + 15).Frame;
            Assert.AreEqual(2, mover.presses);

            // Re-simulating one frame past the keyframe restores it and replays that frame; continuing forward replays the rest.
            Timeline.Enter();
            yield return Timeline.Resimulate(keyframe + 1, false);
            Assert.IsTrue(_keyboard.spaceKey.isPressed, "the keyframe's device state puts the held key back");
            yield return Timeline.Resimulate(target, false);

            Assert.AreEqual(-1, Timeline.FirstDriftFrame, $"the mover follows the recorded input (max drift {Timeline.MaxDrift})");
            Assert.AreEqual(2, mover.presses, "presses after the keyframe are replayed, earlier ones come from the keyframe");
        }

        [UnityTest]
        public IEnumerator SavedRecordingReplaysItsInput()
        {
            _mover = new GameObject("Mover", typeof(SnapshotId), typeof(KeyMover));
            var mover = _mover.GetComponent<KeyMover>();
            yield return null;
            Recorder.Clear();
            for (var frame = 0; frame < 45; frame++)
            {
                if (frame is 5 or 33)
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Space));
                if (frame is 27 or 38)
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                yield return null;
            }

            var file = Blackbox.SaveRecording("test-input-replay");
            var position = mover.transform.position;
            Recorder.Enabled = false;
            mover.presses = 0;
            mover.transform.position = Vector3.zero;
            try
            {
                yield return Blackbox.Replay(file);
                Assert.AreEqual(2, mover.presses, "both presses come back from the input saved in the file");
                Assert.That(Vector3.Distance(position, mover.transform.position), Is.LessThan(0.0001f), "the held key moves the mover as far as it moved live");
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }
    }
}
