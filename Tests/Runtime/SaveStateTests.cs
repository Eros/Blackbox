using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Nerdova.Blackbox.Core;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Tests
{
    public class SaveStateTests
    {
        private readonly List<string> _files = new();
        private GameObject _walkerPrefab;
        private GameObject _cratePrefab;

        [SetUp]
        public void SetUp()
        {
            _walkerPrefab = Template("Walker", typeof(Walker));
            _cratePrefab = Template("Crate", typeof(Rigidbody));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var id in SceneObjects.FindAll<SnapshotId>(FindObjectsInactive.Include))
                Object.Destroy(id.gameObject);
            Object.Destroy(_walkerPrefab);
            Object.Destroy(_cratePrefab);
            foreach (var file in _files)
                File.Delete(file);
            _files.Clear();
        }

        [UnityTest]
        public IEnumerator SpawnedObjectsRestoreAndResume()
        {
            var first = SpawnWalker(Vector3.zero, Vector3.right);
            var second = SpawnWalker(Vector3.forward, Vector3.left);
            var third = SpawnWalker(Vector3.back, Vector3.up);
            var crate = Blackbox.Spawn(_cratePrefab, new Vector3(0f, 50f, 0f), Quaternion.identity);
            crate.SetActive(true);

            var shared = new Inventory();
            shared.items.Add("key");
            shared.self = shared;
            first.target = second;
            first.inventory = shared;
            second.inventory = shared;
            first.hits = 5;
            first.history.Add(1);
            first.tally["coins"] = 3;

            for (var i = 0; i < 20; i++)
                yield return null;

            var keys = new[] { first, second, third }.Select(KeyOf).ToArray();
            var capturedX = first.transform.position.x;
            var capturedTicks = second.Ticks;
            var capturedHeight = crate.transform.position.y;
            Blackbox.SaveState("test-gate");
            var path = Path.Combine(Blackbox.CaptureDirectory, "test-gate.snap");
            _files.Add(path);

            Object.Destroy(second.gameObject);
            var extra = SpawnWalker(Vector3.zero, Vector3.zero);
            var extraKey = KeyOf(extra);
            first.hits = 99;
            first.history.Add(2);
            shared.items.Add("junk");
            first.transform.position = new Vector3(100f, 0f, 0f);
            crate.transform.position = Vector3.zero;
            for (var i = 0; i < 3; i++)
                yield return null;

            yield return Blackbox.Restore(Snapshot.Load(path));

            var walkers = SceneObjects.FindAll<Walker>(FindObjectsInactive.Exclude);
            CollectionAssert.AreEquivalent(keys, walkers.Select(KeyOf));
            Assert.IsTrue(extra == null, "the object spawned after the capture is destroyed");

            var restoredSecond = walkers.Single(walker => KeyOf(walker) == keys[1]);
            Assert.AreNotSame(second, restoredSecond);
            Assert.AreSame(restoredSecond, first.target, "references to a destroyed object point at its re-created instance");
            Assert.AreEqual(5, first.hits);
            CollectionAssert.AreEqual(new[] { 1 }, first.history);
            Assert.AreEqual(3, first.tally["coins"]);
            Assert.AreSame(first.inventory, restoredSecond.inventory, "shared references stay shared");
            Assert.AreSame(first.inventory, first.inventory.self, "cycles survive");
            CollectionAssert.AreEqual(new[] { "key" }, first.inventory.items);
            Assert.That(first.transform.position.x, Is.InRange(capturedX, capturedX + 0.5f));
            Assert.That(restoredSecond.Ticks, Is.InRange(capturedTicks, capturedTicks + 3), "state reset in Start is restored again after Start");
            Assert.That(crate.transform.position.y, Is.InRange(capturedHeight - 2f, capturedHeight));

            var restoredX = first.transform.position.x;
            var restoredTicks = first.Ticks;
            var restoredHeight = crate.transform.position.y;
            // Batch mode runs frames far shorter than a physics step, so wait for physics steps rather than frames.
            for (var i = 0; i < 10; i++)
                yield return new WaitForFixedUpdate();
            yield return null;

            Assert.Greater(first.transform.position.x, restoredX, "play resumes");
            Assert.Greater(first.Ticks, restoredTicks);
            Assert.Less(crate.transform.position.y, restoredHeight, "physics resumes");
            Assert.AreEqual(extraKey, KeyOf(SpawnWalker(Vector3.zero, Vector3.zero)), "spawn keys continue from the captured sequence");
        }

        [UnityTest]
        public IEnumerator CustomStateAndListenersRestore()
        {
            var counter = new GameObject("Counter", typeof(SnapshotId), typeof(Counter)).GetComponent<Counter>();
            counter.custom = 7;
            var system = new CounterSystem { value = 3 };
            Blackbox.Register("test-counter", system);

            var snapshot = Blackbox.Capture("test-custom");
            counter.custom = 1;
            system.value = 0;
            yield return Blackbox.Restore(snapshot);
            Blackbox.Unregister("test-counter");

            Assert.AreEqual(7, counter.custom);
            Assert.AreEqual(3, system.value);
            Assert.IsTrue(counter.Restored);
        }

        [Test]
        public void CoverageReportListsUnsupportedState()
        {
            var gadget = new GameObject("Gadget", typeof(SnapshotId), typeof(Gadget)).GetComponent<Gadget>();
            gadget.payload = new Task(() => { });
            gadget.onFired = () => { };

            var coverage = Blackbox.Capture("test-coverage").Coverage.ToString();

            StringAssert.Contains("Gadget.payload", coverage);
            StringAssert.Contains("Gadget.curve", coverage);
            StringAssert.DoesNotContain("Gadget.onFired", coverage, "delegates are skipped without a report line");
            StringAssert.DoesNotContain("Gadget.cache", coverage, "[NoSnapshot] fields are skipped without a report line");
        }

        [UnityTest]
        public IEnumerator CapturePicksUpHierarchyChangesBetweenCaptures()
        {
            var walker = SpawnWalker(Vector3.zero, Vector3.zero);
            yield return null;
            Blackbox.Capture("test-before-changes");

            var arm = new GameObject("Arm");
            arm.transform.SetParent(walker.transform, false);
            var armWalker = arm.AddComponent<Walker>();
            var counter = walker.gameObject.AddComponent<Counter>();
            yield return null;
            Blackbox.Capture("test-new-child");

            arm.name = "Hand";
            armWalker.hits = 8;
            counter.custom = 3;
            var snapshot = Blackbox.Capture("test-renamed-child");

            armWalker.hits = 0;
            counter.custom = 0;
            Blackbox.Restore(snapshot);

            Assert.AreEqual(8, armWalker.hits, "a child added and then renamed after earlier captures is captured under its new path");
            Assert.AreEqual(3, counter.custom, "a component added after an earlier capture is captured");
        }

        [UnityTest]
        public IEnumerator MeasureBudgets()
        {
            for (var i = 0; i < 1000; i++)
                SpawnWalker(new Vector3(i, 0f, 0f), Vector3.right).history.Add(i);
            yield return null;

            Blackbox.Capture("test-warmup");
            var stopwatch = Stopwatch.StartNew();
            var snapshot = Blackbox.Capture("test-budget");
            var captureMs = stopwatch.Elapsed.TotalMilliseconds;

            stopwatch.Restart();
            Blackbox.Restore(snapshot);
            var restoreMs = stopwatch.Elapsed.TotalMilliseconds;

            Debug.Log($"Blackbox budgets for 1,000 objects: capture {captureMs:0.00} ms, restore {restoreMs:0.00} ms, {snapshot.SizeInBytes / 1024f:0.0} KB");
            Assert.Less(restoreMs, 100.0, "save-state restore budget from the design document");
        }

        private static Hash128 KeyOf(Component component) => component.GetComponent<SnapshotId>().Key;

        private static GameObject Template(string name, params System.Type[] components)
        {
            var template = new GameObject(name);
            template.SetActive(false);
            foreach (var component in components)
                template.AddComponent(component);
            return template;
        }

        private Walker SpawnWalker(Vector3 position, Vector3 velocity)
        {
            var walker = Blackbox.Spawn(_walkerPrefab, position, Quaternion.identity).GetComponent<Walker>();
            walker.velocity = velocity;
            walker.gameObject.SetActive(true);
            return walker;
        }
    }
}
