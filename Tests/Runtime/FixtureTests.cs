using System.Collections;
using System.Collections.Generic;
using System.IO;
using Nerdova.Blackbox.Analysis;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class FixtureTests
    {
        private GameObject _walker;
        private string _file;

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(_walker);
            if (_file != null)
                File.Delete(_file);
        }

        [UnityTest]
        public IEnumerator LoadRestoresAFixtureAndRunFramesStepsFixedTime()
        {
            var walker = Spawn();
            walker.hits = 3;
            yield return null;
            Blackbox.SaveState("test-fixture");
            _file = Path.Combine(Blackbox.CaptureDirectory, "test-fixture.snap");

            walker.hits = 99;
            walker.transform.position = new Vector3(50f, 0f, 0f);
            yield return Blackbox.Load("Captures/test-fixture.snap");
            Assert.AreEqual(3, walker.hits, "the relative path is resolved from the project folder");

            var start = walker.transform.position.x;
            yield return Blackbox.RunFrames(30);
            Assert.AreEqual(start + 0.5f, walker.transform.position.x, 0.0001f, "30 frames of 1/60 s at 1 unit per second");
        }

        [Test]
        public void MatchesReportsEachDifferentValue()
        {
            var walker = Spawn();
            var snapshot = Blackbox.Capture("test-matches");
            Assert.IsNull(BlackboxAssert.MatchFailure(snapshot, 0.001f), "the state it was captured from matches");

            walker.hits = 7;
            walker.velocity = new Vector3(1.0005f, 0f, 0f);
            var failure = BlackboxAssert.MatchFailure(snapshot, 0.001f);

            StringAssert.Contains("in 1 value", failure, "a change inside the tolerance is not a difference");
            StringAssert.Contains("Walker.hits: expected 0, was 7", failure);
        }

        [Test]
        public void TestReportListsEachFailureWithItsFixtureAndValues()
        {
            var failure = new BlackboxTestReporter.Failure("Game.EnemyTests.Dies", "Captures/enemy.snap", 120, "Expected null",
                new List<ValueDifference> { new("Enemy", "Enemy.health", "0", "-1.7") });

            var markdown = BlackboxTestReporter.ToMarkdown(new[] { failure }, new System.DateTime(2026, 11, 26, 19, 0, 0));

            StringAssert.Contains("| `Game.EnemyTests.Dies` | `Captures/enemy.snap` | 120 frames |", markdown);
            StringAssert.Contains("| Enemy | `Enemy.health` | `0` | `-1.7` |", markdown);
        }

        private Walker Spawn()
        {
            _walker = new GameObject("Walker", typeof(SnapshotId), typeof(Walker));
            var walker = _walker.GetComponent<Walker>();
            walker.velocity = Vector3.right;
            return walker;
        }
    }
}
