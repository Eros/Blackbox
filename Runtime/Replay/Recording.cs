using System.Collections.Generic;
using System.IO;

namespace Nerdova.Blackbox.Replay
{
    // A rolling window of play: a keyframe (full capture) every few frames, plus per frame the time trace, the pose of
    // every active SnapshotId and the markers logged in it. Frame numbers count recorded frames and stay contiguous.
    internal sealed class Recording
    {
        private const int Magic = 0x43524242;
        // Version 3 adds fixed-step counts, fixed-step phases and module traces after the coverage report. Version 2 writes
        // track keys as 16 raw bytes; version 1 wrote them as hex text.
        private const int Version = 3;

        public List<FrameRecord> Frames { get; } = new();

        public List<PoseRecord> Poses { get; } = new();

        public List<KeyframeRecord> Keyframes { get; } = new();

        public List<Track> Tracks { get; } = new();

        public List<Marker> Markers { get; } = new();

        public CoverageReport Coverage { get; set; } = new();

        // Module traces loaded with a recording file. The recorder's own buffer keeps its traces in Recorder.Traces.
        public List<IFrameTrace> Traces { get; } = new();

        public int FirstFrame => Frames.Count > 0 ? Frames[0].Number : 0;

        public int LastFrame => Frames.Count > 0 ? Frames[^1].Number : -1;

        public long MemoryBytes
        {
            get
            {
                long bytes = Frames.Count * 40L + Poses.Count * 32L;
                foreach (var keyframe in Keyframes)
                    bytes += keyframe.Snapshot.SizeInBytes;
                return bytes;
            }
        }

        public bool Contains(int frame) => Frames.Count > 0 && frame >= FirstFrame && frame <= LastFrame;

        // The same recording with each frame's time replaced by game time, the sum of its game steps, for comparing runs
        // that took the same steps in different real time (branches). Shares poses, keyframes, tracks and markers. Steps
        // replayed through captureDeltaTime can differ in the last bit, which adds up over a run, so frames that
        // `timesFrom` also has take its time: branches start together, so the same frame number is the same moment.
        public Recording OnGameTime(Recording timesFrom = null)
        {
            var copy = new Recording { Coverage = Coverage };
            var time = 0.0;
            foreach (var frame in Frames)
            {
                time = timesFrom != null && timesFrom.Contains(frame.Number) ? timesFrom.Frame(frame.Number).Time : time + frame.DeltaTime;
                copy.Frames.Add(new FrameRecord(frame.Number, frame.UnscaledDeltaTime, frame.DeltaTime, frame.TimeScale, time, frame.PoseStart, frame.PoseCount, frame.FixedSteps));
            }

            copy.Poses.AddRange(Poses);
            copy.Keyframes.AddRange(Keyframes);
            copy.Tracks.AddRange(Tracks);
            copy.Markers.AddRange(Markers);
            copy.Traces.AddRange(Traces);
            return copy;
        }

        public FrameRecord Frame(int frame) => Frames[frame - FirstFrame];

        public KeyframeRecord KeyframeAtOrBefore(int frame)
        {
            KeyframeRecord found = null;
            foreach (var keyframe in Keyframes)
                if (keyframe.Frame <= frame)
                    found = keyframe;
            return found;
        }

        // Drops whole keyframe intervals older than the window, so the buffer always starts on a keyframe.
        public void Trim(int oldestFrameToKeep)
        {
            var cut = 0;
            for (var i = 1; i < Keyframes.Count && Keyframes[i].Frame <= oldestFrameToKeep; i++)
                cut = i;
            if (cut == 0)
                return;

            var firstKept = Keyframes[cut].Frame;
            Keyframes.RemoveRange(0, cut);
            var droppedFrames = firstKept - FirstFrame;
            var droppedPoses = Frames[droppedFrames].PoseStart;
            Frames.RemoveRange(0, droppedFrames);
            Poses.RemoveRange(0, droppedPoses);
            for (var i = 0; i < Frames.Count; i++)
                Frames[i] = Frames[i].WithPoseStart(Frames[i].PoseStart - droppedPoses);
            Markers.RemoveAll(marker => marker.Frame < firstKept);
        }

        // Drops everything after a frame, used when play resumes from a re-simulated frame and that future is gone.
        public void TruncateAfter(int frame)
        {
            if (!Contains(frame) || frame == LastFrame)
                return;
            var keep = frame - FirstFrame + 1;
            var poseEnd = Frames[keep - 1].PoseStart + Frames[keep - 1].PoseCount;
            Frames.RemoveRange(keep, Frames.Count - keep);
            Poses.RemoveRange(poseEnd, Poses.Count - poseEnd);
            Keyframes.RemoveAll(keyframe => keyframe.Frame > frame);
            Markers.RemoveAll(marker => marker.Frame > frame);
        }

        public void Save(string path, IReadOnlyList<IFrameTrace> traces)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            using var stream = File.Create(path);
            using var writer = new SnapshotWriter(stream);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(Keyframes.Count);
            foreach (var keyframe in Keyframes)
            {
                writer.Write(keyframe.Frame);
                writer.Write(keyframe.Snapshot.Name);
                writer.Write(keyframe.Snapshot.Data.Length);
                writer.Write(keyframe.Snapshot.Data);
                writer.Write(keyframe.FixedPhase);
            }

            writer.Write(Frames.Count);
            foreach (var frame in Frames)
            {
                writer.Write(frame.Number);
                writer.Write(frame.UnscaledDeltaTime);
                writer.Write(frame.DeltaTime);
                writer.Write(frame.TimeScale);
                writer.Write(frame.Time);
                writer.Write(frame.PoseStart);
                writer.Write(frame.PoseCount);
                writer.Write((short)frame.FixedSteps);
            }

            writer.Write(Poses.Count);
            foreach (var pose in Poses)
            {
                writer.Write(pose.Track);
                writer.Write(pose.Position);
                writer.Write(pose.Rotation);
            }

            writer.Write(Tracks.Count);
            foreach (var track in Tracks)
            {
                writer.Write(track.Key);
                writer.Write(track.Name);
                writer.Write(track.Scene);
                writer.Write(track.FirstFrame);
                writer.Write(track.LastFrame);
            }

            writer.Write(Markers.Count);
            foreach (var marker in Markers)
            {
                writer.Write(marker.Frame);
                writer.Write((byte)marker.Kind);
                writer.Write(marker.Text ?? string.Empty);
            }

            Coverage.Write(writer);

            writer.Write(traces.Count);
            foreach (var trace in traces)
            {
                writer.Write(trace.Key);
                var start = writer.BeginBlock();
                trace.Write(writer);
                writer.EndBlock(start);
            }
        }

        public static Recording Load(string path)
        {
            using var stream = File.OpenRead(path);
            using var reader = new SnapshotReader(stream);
            if (reader.ReadInt32() != Magic)
                throw new InvalidDataException("Not a Blackbox recording.");
            var version = reader.ReadInt32();
            if (version > Version)
                throw new InvalidDataException($"This recording uses format {version}; this version of Blackbox reads up to {Version}.");
            reader.BinaryHashes = version >= 2;

            var recording = new Recording();
            var keyframeCount = reader.ReadInt32();
            for (var i = 0; i < keyframeCount; i++)
            {
                var frame = reader.ReadInt32();
                var name = reader.ReadString();
                var data = reader.ReadBytes(reader.ReadInt32());
                var phase = version >= 3 ? reader.ReadDouble() : double.NaN;
                recording.Keyframes.Add(new KeyframeRecord(frame, new Snapshot(name, data, new CoverageReport()), phase));
            }

            var frameCount = reader.ReadInt32();
            for (var i = 0; i < frameCount; i++)
                recording.Frames.Add(new FrameRecord(reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadDouble(),
                    reader.ReadInt32(), reader.ReadInt32(), version >= 3 ? reader.ReadInt16() : -1));

            var poseCount = reader.ReadInt32();
            for (var i = 0; i < poseCount; i++)
                recording.Poses.Add(new PoseRecord(reader.ReadInt32(), reader.ReadVector3(), reader.ReadQuaternion()));

            var trackCount = reader.ReadInt32();
            for (var i = 0; i < trackCount; i++)
                recording.Tracks.Add(new Track(reader.ReadHash128(), reader.ReadString(), reader.ReadString(), reader.ReadInt32()) { LastFrame = reader.ReadInt32() });

            var markerCount = reader.ReadInt32();
            for (var i = 0; i < markerCount; i++)
                recording.Markers.Add(new Marker(reader.ReadInt32(), (MarkerKind)reader.ReadByte(), reader.ReadString()));

            recording.Coverage = CoverageReport.Read(reader);
            if (version < 3)
                return recording;

            var traceCount = reader.ReadInt32();
            for (var i = 0; i < traceCount; i++)
            {
                var key = reader.ReadString();
                var length = reader.ReadInt32();
                var end = reader.Position + length;
                var module = Recorder.Traces.Find(trace => trace.Key == key);
                if (module != null)
                    recording.Traces.Add(module.Read(reader));
                else
                    recording.Coverage.Add(key, "trace recorded, but its module is not installed; replays without it");
                reader.Position = end;
            }

            return recording;
        }
    }
}
