using System.Linq;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    public class RecordingReportTests
    {
        private GameObject _walker;
        private GameObject _target;

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(_walker);
            Object.Destroy(_target);
        }

        [Test]
        public void ReportFlagsNewErrorsMissingObjectsAndSlowerFrames()
        {
            var a = Synthetic(0.016f, withCrate: true);
            var b = Synthetic(0.032f, withCrate: false);
            b.Markers.Add(new Marker(40, MarkerKind.Mark, "wave 2"));
            b.Markers.Add(new Marker(50, MarkerKind.Error, "NullReferenceException in Spawner"));

            var report = RecordingComparer.Compare(a, "A", b, "B");

            var error = report.Issues.Single(issue => issue.Title.StartsWith("New error"));
            Assert.AreEqual(IssueSeverity.High, error.Severity);
            Assert.AreEqual(report.Issues[0], error, "high-priority issues come first");
            StringAssert.Contains("wave 2", error.Source, "the likely source names the Blackbox.Mark section the error happened in");
            Assert.IsTrue(report.Issues.Any(issue => issue.Title == "Crate never appears in B"));
            Assert.IsTrue(report.Metrics.Single(row => row.Name == "Average frame time").Flagged);

            var markdown = report.ToMarkdown();
            StringAssert.Contains("## Possible issues", markdown);
            StringAssert.Contains("| Average frame time |", markdown);
            StringAssert.Contains("**Likely source:**", markdown);

            var csv = report.ToCsv();
            StringAssert.StartsWith("kind,name,unit,recording,seconds,value", csv);
            StringAssert.Contains("metric,Average frame time,ms,B,,32", csv);
            StringAssert.Contains("series,Frame time,ms,A,", csv);
            StringAssert.Contains("\"series\": [", report.ToJson());
            Assert.AreEqual(100, report.FrameTimeHistogram.A.Sum(), "every frame lands in a bin");
        }

        [Test]
        public void ReportDiffsCapturedStateAndFlagsNaNAndNulls()
        {
            _target = new GameObject("Target", typeof(SnapshotId));
            _walker = new GameObject("Walker", typeof(SnapshotId), typeof(Walker));
            var walker = _walker.GetComponent<Walker>();
            walker.target = _target.AddComponent<Walker>();
            var before = Blackbox.Capture("report-a");

            walker.hits = 5;
            walker.velocity = new Vector3(float.NaN, 0f, 0f);
            walker.target = null;
            var after = Blackbox.Capture("report-b");

            var key = _walker.GetComponent<SnapshotId>().Key;
            var report = RecordingComparer.Compare(WithKeyframe(before, key, Vector3.zero), "A", WithKeyframe(after, key, Vector3.one), "B");

            var hits = report.Changes.Single(change => change.ObjectName == "Walker" && change.Field == "hits");
            Assert.AreEqual(("0", "5"), (hits.A, hits.B));
            Assert.AreEqual(IssueSeverity.High, report.Issues.Single(issue => issue.Title.StartsWith("Walker.velocity is NaN")).Severity);
            Assert.IsTrue(report.Issues.Any(issue => issue.Title == "Walker.target becomes null in B"));
            Assert.IsTrue(report.Issues.Any(issue => issue.Title.EndsWith("take different paths")));
        }

        private static Recording Synthetic(float frameTime, bool withCrate)
        {
            var recording = new Recording();
            recording.Tracks.Add(new Track(new Hash128(1, 0, 0, 0), "Player", "Level", 0));
            if (withCrate)
                recording.Tracks.Add(new Track(new Hash128(2, 0, 0, 0), "Crate (Clone)", "Level", 10));
            for (var frame = 0; frame < 100; frame++)
            {
                var poseStart = recording.Poses.Count;
                recording.Poses.Add(new PoseRecord(0, new Vector3(frame * 0.1f, 0f, 0f), Quaternion.identity));
                recording.Frames.Add(new FrameRecord(frame, frameTime, frameTime, 1f, frame * frameTime, poseStart, 1));
            }

            return recording;
        }

        private static Recording WithKeyframe(Snapshot snapshot, Hash128 key, Vector3 position)
        {
            var recording = new Recording();
            recording.Tracks.Add(new Track(key, "Walker", "Test", 0));
            recording.Poses.Add(new PoseRecord(0, position, Quaternion.identity));
            recording.Frames.Add(new FrameRecord(0, 0.016f, 0.016f, 1f, 0.0, 0, 1));
            recording.Keyframes.Add(new KeyframeRecord(0, snapshot));
            return recording;
        }
    }
}
