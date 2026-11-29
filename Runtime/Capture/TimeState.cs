using Nerdova.Blackbox.Core;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    // Time.time and Time.frameCount cannot be set, so they are recorded for reference only.
    internal sealed class TimeState
    {
        private float _timeScale;
        private float _fixedDeltaTime;
        private float _captureDeltaTime;
        private Random.State _random;

        public static void Write(SnapshotWriter writer, FieldWriter fields)
        {
            writer.Write(Time.frameCount);
            writer.Write(Time.timeAsDouble);
            writer.Write(Time.timeScale);
            writer.Write(Time.fixedDeltaTime);
            writer.Write(Time.captureDeltaTime);
            fields.WriteMembers(Random.state, typeof(Random.State));
        }

        public static TimeState Read(SnapshotReader reader, FieldReader fields)
        {
            reader.ReadInt32();
            reader.ReadDouble();
            return new TimeState
            {
                _timeScale = reader.ReadSingle(),
                _fixedDeltaTime = reader.ReadSingle(),
                _captureDeltaTime = reader.ReadSingle(),
                _random = (Random.State)fields.ReadStruct(typeof(Random.State), Random.state),
            };
        }

        public void Apply()
        {
            Time.timeScale = _timeScale;
            Time.fixedDeltaTime = _fixedDeltaTime;
            Time.captureDeltaTime = _captureDeltaTime;
            Random.state = _random;
            RandomGuard.Set(_random);
        }
    }
}
