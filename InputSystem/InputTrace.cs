using System;
using System.Collections.Generic;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Replay;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Nerdova.Blackbox.InputSystem
{
    // Re-simulation queues each frame's recorded events just before that frame's input update, so game code reads the
    // same input it read live.
    internal sealed unsafe class InputTrace : IFrameTrace, IBlackboxModule
    {
        private static readonly InputTrace Instance = new();

        private readonly List<FrameSpan> _frames = new();
        private readonly List<(int Frame, byte[] States)> _keyframeStates = new();
        private byte[] _events = new byte[64 * 1024];
        private byte[] _deviceStates = new byte[4 * 1024];
        private int _length;
        private int _frameStart;
        private bool _replaying;
#if UNITY_EDITOR
        private InputSettings.EditorInputBehaviorInPlayMode _editorBehaviour;
#endif

        public string Key => "InputSystem";

        public long MemoryBytes
        {
            get
            {
                var bytes = _events.Length + _frames.Count * 12L;
                foreach (var (_, states) in _keyframeStates)
                    bytes += states.Length;
                return bytes;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            Modules.Register(Instance);
            UnityEngine.InputSystem.InputSystem.onEvent -= Instance.OnEvent;
            UnityEngine.InputSystem.InputSystem.onEvent += Instance.OnEvent;
        }

        public void ResetSession() => Clear();

        public void Clear()
        {
            _frames.Clear();
            _keyframeStates.Clear();
            _length = 0;
            _frameStart = 0;
        }

        public void RecordFrame(int frame)
        {
            _frames.Add(new FrameSpan(frame, _frameStart, _length - _frameStart));
            _frameStart = _length;
        }

        public void RecordKeyframe(int frame)
        {
            var length = 0;
            foreach (var device in UnityEngine.InputSystem.InputSystem.devices)
            {
                using var buffer = StateEvent.From(device, out var eventPtr);
                var size = (int)eventPtr.sizeInBytes;
                if (length + size > _deviceStates.Length)
                    Array.Resize(ref _deviceStates, Math.Max(_deviceStates.Length * 2, length + size));
                fixed (byte* destination = &_deviceStates[length])
                    UnsafeUtility.MemCpy(destination, eventPtr.data, size);
                length += size;
            }

            var states = new byte[length];
            Buffer.BlockCopy(_deviceStates, 0, states, 0, length);
            _keyframeStates.Add((frame, states));
        }

        public void Trim(int firstFrame)
        {
            var drop = 0;
            while (drop < _frames.Count && _frames[drop].Frame < firstFrame)
                drop++;
            if (drop == 0)
                return;

            var droppedBytes = drop < _frames.Count ? _frames[drop].Start : _frameStart;
            Buffer.BlockCopy(_events, droppedBytes, _events, 0, _length - droppedBytes);
            _length -= droppedBytes;
            _frameStart -= droppedBytes;
            _frames.RemoveRange(0, drop);
            for (var i = 0; i < _frames.Count; i++)
                _frames[i] = new FrameSpan(_frames[i].Frame, _frames[i].Start - droppedBytes, _frames[i].Length);
            _keyframeStates.RemoveAll(entry => entry.Frame < firstFrame);
        }

        public void TruncateAfter(int frame)
        {
            var keep = _frames.FindIndex(span => span.Frame > frame);
            if (keep >= 0)
            {
                _length = _frames[keep].Start;
                _frames.RemoveRange(keep, _frames.Count - keep);
            }

            _frameStart = _length;
            _keyframeStates.RemoveAll(entry => entry.Frame > frame);
        }

        public void BeginResimulation(int keyframe)
        {
            _replaying = true;
#if UNITY_EDITOR
            // Queued events would otherwise be routed to the editor while the Timeline window has focus.
            _editorBehaviour = UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode;
            UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            // Applied in an input update of their own, so a key held at the keyframe reads as held in the first
            // re-simulated frame rather than as a fresh press.
            var entry = _keyframeStates.Find(candidate => candidate.Frame == keyframe);
            if (entry.States == null)
                return;
            QueueEvents(entry.States, 0, entry.States.Length);
            UnityEngine.InputSystem.InputSystem.Update();
        }

        public void PlayFrame(int frame)
        {
            var index = _frames.FindIndex(span => span.Frame == frame);
            if (index >= 0)
                QueueEvents(_events, _frames[index].Start, _frames[index].Length);
        }

        public void EndResimulation()
        {
            if (!_replaying)
                return;
            _replaying = false;
#if UNITY_EDITOR
            UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = _editorBehaviour;
#endif
        }

        public void Write(SnapshotWriter writer)
        {
            writer.Write(_frames.Count);
            foreach (var span in _frames)
            {
                writer.Write(span.Frame);
                writer.Write(span.Start);
                writer.Write(span.Length);
            }

            writer.Write(_length);
            writer.Write(_events, 0, _length);
            writer.Write(_keyframeStates.Count);
            foreach (var (frame, states) in _keyframeStates)
            {
                writer.Write(frame);
                writer.Write(states.Length);
                writer.Write(states);
            }
        }

        // Device ids in the events are the recording session's; replaying in another session needs the same devices.
        public IFrameTrace Read(SnapshotReader reader)
        {
            var trace = new InputTrace();
            var frameCount = reader.ReadInt32();
            for (var i = 0; i < frameCount; i++)
                trace._frames.Add(new FrameSpan(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
            trace._length = reader.ReadInt32();
            trace._events = reader.ReadBytes(trace._length);
            trace._frameStart = trace._length;
            var keyframeCount = reader.ReadInt32();
            for (var i = 0; i < keyframeCount; i++)
                trace._keyframeStates.Add((reader.ReadInt32(), reader.ReadBytes(reader.ReadInt32())));
            return trace;
        }

        private void OnEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (!Recorder.Enabled || Recorder.Suspended || _replaying || !Blackbox.IsEnabled(BlackboxFeature.InputRecording))
                return;
            var type = (int)eventPtr.type;
            if (type != StateEvent.Type && type != DeltaStateEvent.Type && type != TextEvent.Type)
                return;

            var size = (int)eventPtr.sizeInBytes;
            if (_length + size > _events.Length)
                Array.Resize(ref _events, Math.Max(_events.Length * 2, _length + size));
            fixed (byte* destination = &_events[_length])
                UnsafeUtility.MemCpy(destination, eventPtr.data, size);
            _length += size;
        }

        // Timestamps are moved to now: the Input System drops state events older than the device's last update.
        private static void QueueEvents(byte[] events, int start, int length)
        {
            var now = InputState.currentTime;
            fixed (byte* bytes = events)
            {
                var offset = start;
                while (offset < start + length)
                {
                    var eventPtr = new InputEventPtr((InputEvent*)(bytes + offset));
                    eventPtr.time = now;
                    UnityEngine.InputSystem.InputSystem.QueueEvent(eventPtr);
                    offset += (int)eventPtr.sizeInBytes;
                }
            }
        }

        private readonly struct FrameSpan
        {
            public FrameSpan(int frame, int start, int length)
            {
                Frame = frame;
                Start = start;
                Length = length;
            }

            public int Frame { get; }

            public int Start { get; }

            public int Length { get; }
        }
    }
}
