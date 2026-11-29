using System.Collections;
using System.IO;
using System.Linq;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    // Captures are committed to repositories as test fixtures, so files written by earlier versions must keep loading.
    // The fixtures are kept, never rewritten: when the format changes, add files for the new version next to them.
    public class FormatFixtureTests
    {
        private static readonly string Fixtures = Path.GetFullPath("Packages/com.nerdova.blackbox/Tests/Runtime/Fixtures");

        [TestCase("format-v3.snap")]
        [TestCase("format-v4.snap")]
        public void SavedStatesFromEarlierVersionsLoad(string file)
        {
            var values = SnapshotFlattener.Flatten(Snapshot.Load(Path.Combine(Fixtures, file))).Values.Where(value => value.ObjectName == "Fixture").ToList();
            Assert.AreEqual("(1, 2, 3)", values.Single(value => value.Field == "velocity").Text);
            Assert.AreEqual("7", values.Single(value => value.Field == "hits").Text);
        }

        [TestCase("format-v3.bbrec")]
        [TestCase("format-v4.bbrec")]
        public void RecordingsFromEarlierVersionsLoad(string file)
        {
            var recording = Recording.Load(Path.Combine(Fixtures, file));
            Assert.Greater(recording.Frames.Count, 5);
            Assert.Greater(recording.Keyframes.Count, 0);
            Assert.IsTrue(recording.Markers.Any(marker => marker.Text == "fixture"));
            Assert.IsTrue(recording.Tracks.Any(track => track.Name == "Fixture"));
            Assert.IsTrue(SnapshotFlattener.Flatten(recording.Keyframes[0].Snapshot).Values.Any(value => value.ObjectName == "Fixture" && value.Field == "velocity"));
            if (file != "format-v3.bbrec")
                Assert.IsTrue(recording.Metrics["fixture metric"].All(sample => Mathf.Approximately(sample.Value, 42f)), "metrics arrived in version 4");
        }

        [Test]
        public void CompressedFilesLoadLikePlainOnes()
        {
            var path = Path.Combine(Path.GetTempPath(), "blackbox-compressed", "format-v3.snap");
            var original = Snapshot.Load(Path.Combine(Fixtures, "format-v3.snap"));
            var compress = Blackbox.CompressFiles;
            Blackbox.CompressFiles = true;
            try
            {
                original.Save(path);
            }
            finally
            {
                Blackbox.CompressFiles = compress;
            }

            var bytes = File.ReadAllBytes(path);
            Assert.AreEqual(0x1F, bytes[0], "written as gzip");
            Assert.AreEqual(original.ToJson(), Snapshot.Load(path).ToJson());
            File.Delete(path);
        }

        [UnityTest]
        [Explicit("Writes new fixture files; run by name when the capture format version changes, then keep the old files.")]
        public IEnumerator WriteFixtures()
        {
            var fixture = new GameObject("Fixture", typeof(SnapshotId), typeof(Walker));
            var walker = fixture.GetComponent<Walker>();
            walker.velocity = new Vector3(1f, 2f, 3f);
            walker.hits = 7;
            Recorder.Clear();
            Recorder.Enabled = true;
            Blackbox.Mark("fixture");
            for (var i = 0; i < 10; i++)
            {
                Blackbox.Metric("fixture metric", 42f);
                yield return null;
            }

            Directory.CreateDirectory(Fixtures);
            var state = Path.Combine(Fixtures, $"format-v{SnapshotFormat.Version}.snap");
            var recording = Path.Combine(Fixtures, $"format-v{Recording.Version}.bbrec");
            if (!File.Exists(state))
                Blackbox.Capture("format").Save(state);
            if (!File.Exists(recording))
                Recorder.Current.Save(recording, Recorder.Traces);
            Recorder.Enabled = false;
            Object.Destroy(fixture);
        }
    }
}
