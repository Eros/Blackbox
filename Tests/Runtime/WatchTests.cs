using System.Collections;
using System.IO;
using System.Linq;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class WatchTests
    {
        private GameObject _walker;
        private bool _flag;
        private bool _errorCapture;

        [SetUp]
        public void SetUp()
        {
            _errorCapture = ErrorCapture.Enabled;
            Recorder.Clear();
            Recorder.Enabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            ErrorCapture.Enabled = _errorCapture;
            Watches.Remove("flag");
            Watches.SetDefinitions(new WatchDefinition[0]);
            Recorder.Enabled = false;
            Recorder.Clear();
            Object.Destroy(_walker);
            foreach (var path in new[] { ErrorCapture.LastPath, Watches.LastPath }.Where(path => path != null && File.Exists(path)))
                File.Delete(path);
        }

        [UnityTest]
        public IEnumerator AnErrorSavesTheBufferOncePerStackTrace()
        {
            ErrorCapture.Enabled = true;
            Directory.CreateDirectory(Blackbox.CaptureDirectory);
            var before = Directory.GetFiles(Blackbox.CaptureDirectory, "*-error*.bbrec");
            yield return null;
            LogAssert.Expect(LogType.Error, "boom");
            LogAssert.Expect(LogType.Error, "boom");
            for (var i = 0; i < 2; i++)
            {
                LogBoom();
                yield return null;
            }

            var first = ErrorCapture.LastPath;
            Assert.IsNotNull(first, "the first error saves the buffer");
            StringAssert.EndsWith("-error.bbrec", first);
            Assert.IsTrue(File.Exists(first));
            var markers = Recorder.Current.Markers.Where(marker => marker.Kind == MarkerKind.Error).ToList();
            Assert.AreEqual(2, markers.Count);
            StringAssert.Contains("LogBoom", markers[0].Text, "error markers keep their stack trace");

            var added = Directory.GetFiles(Blackbox.CaptureDirectory, "*-error*.bbrec").Except(before).ToList();
            Assert.AreEqual(1, added.Count, "the same stack trace saves once");
        }

        [UnityTest]
        public IEnumerator ACodeWatchMarksSavesAndCoolsDown()
        {
            Watches.Add("flag", () => _flag, WatchAction.Save, 60f);
            yield return null;
            _flag = true;
            for (var i = 0; i < 4; i++)
                yield return null;

            Assert.AreEqual(1, Recorder.Current.Markers.Count(marker => marker.Text.StartsWith("Watch 'flag'")), "the cooldown holds it to one firing");
            Assert.IsNotNull(Watches.LastPath);
            StringAssert.Contains("-watch-flag", Watches.LastPath);
            Assert.IsTrue(File.Exists(Watches.LastPath));
        }

        [UnityTest]
        public IEnumerator AFieldWatchFindsTheMatchingComponent()
        {
            _walker = new GameObject("Walker", typeof(SnapshotId), typeof(Walker));
            Watches.SetDefinitions(new[]
            {
                new WatchDefinition
                {
                    name = "many hits", componentType = TypeNames.Of(typeof(Walker)), field = "hits",
                    comparison = WatchOperator.GreaterOrEqual, value = "3", save = false,
                },
            });
            yield return null;
            _walker.GetComponent<Walker>().hits = 3;
            yield return null;
            yield return null;

            var marker = Recorder.Current.Markers.Single(candidate => candidate.Text.StartsWith("Watch 'many hits'"));
            StringAssert.Contains("Walker.hits is 3 on Walker", marker.Text);
        }

        [Test]
        public void ConditionsCoverNaNNullAndText()
        {
            Assert.IsTrue(Watches.Matches(new Vector3(0f, float.NaN, 0f), WatchOperator.NotFinite, double.NaN, null));
            Assert.IsFalse(Watches.Matches(Vector3.one, WatchOperator.NotFinite, double.NaN, null));
            var destroyed = new GameObject("Destroyed");
            Object.DestroyImmediate(destroyed);
            Assert.IsTrue(Watches.Matches(destroyed, WatchOperator.IsNull, double.NaN, null), "a destroyed Unity object counts as null");
            Assert.IsTrue(Watches.Matches(KeyCode.Space, WatchOperator.Equal, double.NaN, "space"));
            Assert.IsTrue(Watches.Matches(true, WatchOperator.Equal, 1.0, "1"));
            Assert.IsTrue(Watches.Matches(-0.5f, WatchOperator.Less, 0.0, "0"));
        }

        private static void LogBoom() => Debug.LogError("boom");
    }
}
