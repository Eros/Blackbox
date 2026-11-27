using System.Collections.Generic;
using Nerdova.Blackbox.Replay;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // Draws recorded poses of the selected objects in the Scene view: a faded box at the shown frame, the path around it,
    // and a dotted line to the live object when the two differ.
    internal static class GhostOverlay
    {
        private static readonly Color GhostColor = new(0.4f, 0.8f, 1f, 0.55f);
        private static readonly Color PastColor = new(0.4f, 0.8f, 1f, 0.7f);
        private static readonly Color FutureColor = new(0.4f, 0.8f, 1f, 0.25f);
        private static readonly Color DriftColor = new(1f, 0.45f, 0.3f, 0.9f);

        private static readonly Dictionary<int, (List<Vector3> Past, List<Vector3> Future, PoseRecord? Shown)> Paths = new();

        public static void Draw(Recording recording, int shownFrame, int trailFrames, IReadOnlyList<SnapshotId> selected)
        {
            if (selected.Count == 0 || recording.Frames.Count == 0)
                return;

            var liveByTrack = new Dictionary<int, SnapshotId>();
            for (var i = 0; i < recording.Tracks.Count; i++)
                foreach (var id in selected)
                    if (id.Key == recording.Tracks[i].Key)
                        liveByTrack[i] = id;
            if (liveByTrack.Count == 0)
                return;

            Paths.Clear();
            foreach (var track in liveByTrack.Keys)
                Paths[track] = (new List<Vector3>(), new List<Vector3>(), null);

            var from = Mathf.Max(recording.FirstFrame, shownFrame - trailFrames);
            var to = Mathf.Min(recording.LastFrame, shownFrame + trailFrames);
            for (var frame = from; frame <= to; frame++)
            {
                var record = recording.Frame(frame);
                for (var i = record.PoseStart; i < record.PoseStart + record.PoseCount; i++)
                {
                    var pose = recording.Poses[i];
                    if (!Paths.TryGetValue(pose.Track, out var path))
                        continue;
                    if (frame <= shownFrame)
                        path.Past.Add(pose.Position);
                    if (frame >= shownFrame)
                        path.Future.Add(pose.Position);
                    if (frame == shownFrame)
                        Paths[pose.Track] = (path.Past, path.Future, pose);
                }
            }

            foreach (var (track, path) in Paths)
            {
                Handles.color = PastColor;
                if (path.Past.Count > 1)
                    Handles.DrawAAPolyLine(2f, path.Past.ToArray());
                Handles.color = FutureColor;
                if (path.Future.Count > 1)
                    Handles.DrawAAPolyLine(2f, path.Future.ToArray());
                if (path.Shown is { } pose)
                    DrawGhost(pose, liveByTrack[track].transform);
            }
        }

        private static void DrawGhost(PoseRecord pose, Transform live)
        {
            var (center, size) = LocalBounds(live);
            using (new Handles.DrawingScope(GhostColor, Matrix4x4.TRS(pose.Position, pose.Rotation, Vector3.one)))
                Handles.DrawWireCube(center, size);

            if (Vector3.Distance(live.position, pose.Position) < Timeline.Tolerance)
                return;
            Handles.color = DriftColor;
            Handles.DrawDottedLine(live.position, pose.Position, 4f);
        }

        // The renderers' bounds in the object's rotation frame at world scale, so the box drawn at the recorded pose fits.
        private static (Vector3 Center, Vector3 Size) LocalBounds(Transform live)
        {
            var inverse = Quaternion.Inverse(live.rotation);
            Bounds? box = null;
            foreach (var renderer in live.GetComponentsInChildren<Renderer>())
            {
                var local = renderer.localBounds;
                var toWorld = renderer.localToWorldMatrix;
                for (var corner = 0; corner < 8; corner++)
                {
                    var sign = new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                    var point = inverse * (toWorld.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, sign)) - live.position);
                    if (box is { } grown)
                    {
                        grown.Encapsulate(point);
                        box = grown;
                    }
                    else
                    {
                        box = new Bounds(point, Vector3.zero);
                    }
                }
            }

            return box is { } found ? (found.center, found.size) : (Vector3.zero, Vector3.one * 0.5f);
        }
    }
}
