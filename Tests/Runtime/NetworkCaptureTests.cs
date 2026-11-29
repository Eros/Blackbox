using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Tests
{
    public class NetworkCaptureTests
    {
        private GameObject _mover;
        private NetworkCaptureMode _mode;

        [SetUp]
        public void SetUp()
        {
            _mode = Blackbox.NetworkCaptureMode;
            Blackbox.NetworkCaptureMode = NetworkCaptureMode.HostOrServerOnly;
            Recorder.Clear();
            Recorder.Enabled = true;
            _mover = new GameObject("Mover", typeof(SnapshotId), typeof(Walker));
        }

        [TearDown]
        public void TearDown()
        {
            Blackbox.SetNetworkSession(NetworkRole.None);
            Blackbox.NetworkCaptureMode = _mode;
            Recorder.Enabled = false;
            Recorder.Clear();
            Object.Destroy(_mover);
        }

        [UnityTest]
        public IEnumerator OnlyPeersTheModeNamesCapture()
        {
            Blackbox.SetNetworkSession(NetworkRole.Client, "client-2");
            Recorder.Clear();
            LogAssert.Expect(LogType.Warning, "Blackbox did not save a state: this peer (Client) does not capture under NetworkCaptureMode.HostOrServerOnly.");
            Assert.IsNull(Blackbox.SaveState("network-client"), "a client saves nothing in host-or-server mode");
            for (var i = 0; i < 5; i++)
                yield return null;
            Assert.AreEqual(0, Recorder.Current.Frames.Count, "nor does it record");

            Blackbox.SetNetworkSession(NetworkRole.Host, "host-1");
            for (var i = 0; i < 5; i++)
                yield return null;
            Assert.Greater(Recorder.Current.Frames.Count, 0, "the host records");
            Assert.AreEqual((NetworkCaptureMode.HostOrServerOnly, NetworkRole.Host, "host-1"), Blackbox.Capture("network-host").Network, "captures say where they came from");
        }

        [Test]
        public void NothingIsRestoredIntoALiveSession()
        {
            var state = Blackbox.Capture("network-restore");
            Blackbox.SetNetworkSession(NetworkRole.Host, "host-1");
            Assert.Throws<InvalidOperationException>(() => Blackbox.Restore(state));
            Blackbox.SetNetworkSession(NetworkRole.None);
            Assert.DoesNotThrow(() => Blackbox.Restore(state));
        }
    }
}
