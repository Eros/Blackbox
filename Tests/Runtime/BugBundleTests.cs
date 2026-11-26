using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Replay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class BugBundleTests
    {
        private GameObject _walker;
        private string _folder;

        [SetUp]
        public void SetUp() => _folder = Path.Combine(Path.GetTempPath(), "BlackboxBundleTests");

        [TearDown]
        public void TearDown()
        {
            Recorder.Enabled = false;
            Recorder.Clear();
            Object.Destroy(_walker);
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        [UnityTest]
        public IEnumerator BundleHoldsRecordingStateLogsInfoAndNote()
        {
            _walker = new GameObject("Walker", typeof(SnapshotId), typeof(Walker));
            Recorder.Enabled = true;
            yield return null;
            Recorder.Clear();
            for (var i = 0; i < 12; i++)
                yield return null;
            Debug.Log("bundle test log line");

            var path = BugBundle.Write(Path.Combine(_folder, "test" + BugBundle.Extension), "it broke", null);
            var extracted = Path.Combine(_folder, "extracted");
            ZipFile.ExtractToDirectory(path, extracted);

            var entries = Directory.GetFiles(extracted).Select(Path.GetFileName).ToList();
            CollectionAssert.IsSubsetOf(new[] { BugBundle.RecordingEntry, BugBundle.StateEntry, BugBundle.LogEntry, BugBundle.InfoEntry, BugBundle.NoteEntry }, entries);
            Assert.GreaterOrEqual(Recording.Load(Path.Combine(extracted, BugBundle.RecordingEntry)).Frames.Count, 12);
            Assert.Greater(Snapshot.Load(Path.Combine(extracted, BugBundle.StateEntry)).SizeInBytes, 0);
            StringAssert.Contains("bundle test log line", File.ReadAllText(Path.Combine(extracted, BugBundle.LogEntry)));
            StringAssert.Contains($"\"product\": \"{Application.productName}\"", File.ReadAllText(Path.Combine(extracted, BugBundle.InfoEntry)));
            Assert.AreEqual("it broke", File.ReadAllText(Path.Combine(extracted, BugBundle.NoteEntry)));
        }

        [Test]
        public void RegistryMapsAssetsToIdsBothWays()
        {
            var registry = ScriptableObject.CreateInstance<AssetRegistry>();
            var asset = ScriptableObject.CreateInstance<AssetRegistry>();
            registry.Add("0123abcd", 11400000, asset);

            Assert.IsTrue(registry.TryFind(asset, out var guid, out var localId));
            Assert.AreEqual(("0123abcd", 11400000L), (guid, localId));
            Assert.AreSame(asset, registry.FindAsset("0123abcd", 11400000));
            Assert.AreSame(asset, registry.FindAsset("0123abcd", 0), "a reference by GUID alone means the main asset");
            Assert.IsFalse(registry.TryFind(registry, out _, out _));

            Object.Destroy(asset);
            Object.Destroy(registry);
        }
    }
}
