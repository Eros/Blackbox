using UnityEngine;

namespace Nerdova.Blackbox.Replay
{
    internal readonly struct FrameRecord
    {
        public FrameRecord(int number, float unscaledDeltaTime, float deltaTime, float timeScale, double time, int poseStart, int poseCount, int fixedSteps = -1)
        {
            Number = number;
            UnscaledDeltaTime = unscaledDeltaTime;
            DeltaTime = deltaTime;
            TimeScale = timeScale;
            Time = time;
            PoseStart = poseStart;
            PoseCount = poseCount;
            FixedSteps = fixedSteps;
        }

        public int Number { get; }

        public float UnscaledDeltaTime { get; }

        public float DeltaTime { get; }

        public float TimeScale { get; }

        public double Time { get; }

        public int PoseStart { get; }

        public int PoseCount { get; }

        // FixedUpdate steps the frame ran, or -1 when unknown, so re-simulation can run physics on the same frames.
        public int FixedSteps { get; }

        public FrameRecord WithPoseStart(int poseStart) => new(Number, UnscaledDeltaTime, DeltaTime, TimeScale, Time, poseStart, PoseCount, FixedSteps);
    }

    internal readonly struct MetricSample
    {
        public MetricSample(int frame, float value)
        {
            Frame = frame;
            Value = value;
        }

        public int Frame { get; }

        public float Value { get; }
    }

    internal readonly struct PoseRecord
    {
        public PoseRecord(int track, Vector3 position, Quaternion rotation)
        {
            Track = track;
            Position = position;
            Rotation = rotation;
        }

        public int Track { get; }

        public Vector3 Position { get; }

        public Quaternion Rotation { get; }
    }

    internal sealed class Track
    {
        public Track(Hash128 key, string name, string scene, int firstFrame)
        {
            Key = key;
            Name = name;
            Scene = scene;
            FirstFrame = firstFrame;
            LastFrame = firstFrame;
        }

        public Hash128 Key { get; }

        public string Name { get; }

        public string Scene { get; }

        public int FirstFrame { get; }

        public int LastFrame { get; set; }
    }

    internal sealed class KeyframeRecord
    {
        public KeyframeRecord(int frame, Snapshot snapshot, double fixedPhase = double.NaN)
        {
            Frame = frame;
            Snapshot = snapshot;
            FixedPhase = fixedPhase;
        }

        public int Frame { get; }

        public Snapshot Snapshot { get; }

        // Game time minus fixed time when the keyframe was captured, so re-simulation can run physics steps on the same
        // frames as live play. NaN for recordings made before it was stored.
        public double FixedPhase { get; }
    }
}
