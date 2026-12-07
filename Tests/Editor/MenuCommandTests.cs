using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nerdova.Blackbox.Editor.SnapshotIds;
using Nerdova.Blackbox.Editor.Testing;
using Nerdova.Blackbox.Editor.UI;
using Nerdova.Blackbox.Tests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Editor.Tests
{
    // Covers what the Tools > Blackbox commands do behind their file dialogs, which tests cannot click through.
    public class MenuCommandTests
    {
        private const string AssetFolder = "Assets/_BlackboxEditorTests";
        private const string PlayFromStateName = "BlackboxEditorTests-PlayFrom";
        private static readonly string ProjectRoot = Path.GetDirectoryName(Application.dataPath);
        private static readonly string Fixtures = Path.GetFullPath("Packages/dev.nerdova.blackbox/Tests/Runtime/Fixtures");
        private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "BlackboxEditorTests");
        private static readonly string ExtractedBundle = Path.Combine(ProjectRoot, "Library", "Blackbox", "Bundles", "drone");
        private string _tempFolder;

        [SetUp]
        public void SetUp()
        {
            _tempFolder = Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempFolder);
            if (!AssetDatabase.IsValidFolder(AssetFolder))
                AssetDatabase.CreateFolder("Assets", "_BlackboxEditorTests");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<BugBundleWindow>())
                window.Close();
            // Fixed paths: a domain reload on entering play mode clears _tempFolder.
            foreach (var folder in new[] { TempRoot, ExtractedBundle })
                if (Directory.Exists(folder))
                    Directory.Delete(folder, true);
            AssetDatabase.DeleteAsset(AssetFolder);
            var state = Path.Combine(Blackbox.CaptureDirectory, PlayFromStateName + ".snap");
            if (File.Exists(state)) // the Captures folder does not exist yet in a fresh project
                File.Delete(state);
        }

        [Test]
        public void ExportWritesTheSaveStateAsJson()
        {
            var path = Path.Combine(_tempFolder, "state.json");

            BlackboxMenu.WriteJson(Snapshot.Load(Path.Combine(Fixtures, "format-v4.snap")), path, false);

            var json = File.ReadAllText(path).Trim();
            StringAssert.StartsWith("{", json);
            StringAssert.EndsWith("}", json);
            StringAssert.Contains("Fixture", json, "the captured object is in the export");
        }

        [Test]
        public void GenerateWritesAFailingStubAndATestAssembly()
        {
            var script = Path.Combine(_tempFolder, "EnemyBugTests.cs");

            TestGenerator.Generate(Path.Combine(ProjectRoot, "Captures", "enemy-bug.snap"), script);

            var code = File.ReadAllText(script);
            StringAssert.Contains("public class EnemyBugTests", code);
            StringAssert.Contains("public IEnumerator EnemyBug_Reproduces()", code);
            StringAssert.Contains("Blackbox.Load(\"Captures/enemy-bug.snap\")", code, "a capture inside the project is referenced by a relative path");
            StringAssert.Contains("Assert.Fail", code, "a generated test fails until its assertion is written");
            var references = ReferencesOf(Path.Combine(_tempFolder, "Blackbox.GeneratedTests.asmdef"));
            CollectionAssert.IsSupersetOf(references, new[] { "Nerdova.Blackbox", "Nerdova.Blackbox.Testing", "UnityEngine.TestRunner", "UnityEditor.TestRunner" });
        }

        [Test]
        public void GenerateAddsMissingReferencesToAnExistingTestAssembly()
        {
            var asmdef = Path.Combine(_tempFolder, "My.Tests.asmdef");
            File.WriteAllText(asmdef, "{\n    \"name\": \"My.Tests\",\n    \"references\": [\n        \"UnityEngine.TestRunner\"\n    ],\n    \"precompiledReferences\": [\n        \"nunit.framework.dll\"\n    ]\n}\n");

            TestGenerator.Generate(Path.Combine(ProjectRoot, "Captures", "enemy-bug.snap"), Path.Combine(_tempFolder, "EnemyBugTests.cs"));

            CollectionAssert.AreEquivalent(new[] { "Nerdova.Blackbox", "Nerdova.Blackbox.Testing", "UnityEngine.TestRunner" }, ReferencesOf(asmdef));
            Assert.IsFalse(File.Exists(Path.Combine(_tempFolder, "Blackbox.GeneratedTests.asmdef")), "no second assembly is created");
        }

        [Test]
        public void OpenBugBundleShowsItsInfoAndNote()
        {
            var path = Path.Combine(_tempFolder, "drone" + BugBundle.Extension);
            BugBundle.Write(path, "drone stuck by the gate", null);

            BugBundleWindow.Open(path);

            AssertWindowShows("drone stuck by the gate");
        }

        [Test]
        public void DoubleClickingABugBundleOpensIt()
        {
            var path = AssetFolder + "/drone" + BugBundle.Extension;
            BugBundle.Write(Path.Combine(ProjectRoot, path), "opened from the Project window", null);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            Assert.IsTrue(AssetDatabase.OpenAsset(AssetDatabase.LoadMainAssetAtPath(path)), "the bundle's open handler claims it");

            AssertWindowShows("opened from the Project window");
        }

        [Test]
        public void AddSnapshotIdMarksThePrefabRootAndEmbedsItsChildren()
        {
            var path = AssetFolder + "/Thing.prefab";
            var root = new GameObject("Thing");
            new GameObject("Part", typeof(SnapshotId)).transform.SetParent(root.transform);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            Assert.IsFalse(AssetDatabase.LoadAssetAtPath<GameObject>(path).TryGetComponent<SnapshotId>(out _));

            SnapshotIdAssigner.AssignPrefab(path);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var rootId = new SerializedObject(prefab.GetComponent<SnapshotId>());
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(path), rootId.FindProperty(SnapshotId.PrefabGuidField).stringValue);
            Assert.IsFalse(rootId.FindProperty(SnapshotId.EmbeddedField).boolValue);
            var partId = new SerializedObject(prefab.transform.GetChild(0).GetComponent<SnapshotId>());
            Assert.IsTrue(partId.FindProperty(SnapshotId.EmbeddedField).boolValue, "a SnapshotId below the root is embedded");
        }

        [UnityTest]
        public IEnumerator PlayFromStateRestoresItOnEnteringPlayMode()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Counter", typeof(Counter));
            EditorSceneManager.SaveScene(scene, AssetFolder + "/PlayFrom.unity");

            yield return new EnterPlayMode();
            GameObject.Find("Counter").GetComponent<Counter>().custom = 42;
            Assert.IsNotNull(Blackbox.SaveState(PlayFromStateName));
            yield return new ExitPlayMode();

            BlackboxMenu.QueueStateForPlayMode(PlayFromStateName);
            yield return new EnterPlayMode();
            var counter = GameObject.Find("Counter").GetComponent<Counter>();
            for (var frame = 0; frame < 120 && !counter.Restored; frame++)
                yield return null;

            Assert.IsTrue(counter.Restored, "the queued state loads once play mode starts");
            Assert.AreEqual(42, counter.custom);
            yield return new ExitPlayMode();
        }

        private static void AssertWindowShows(string note)
        {
            var window = Resources.FindObjectsOfTypeAll<BugBundleWindow>().Single();
            Assert.AreEqual(note, Field<string>(window, "_note"));
            var info = Field<List<(string Key, string Value)>>(window, "_info");
            Assert.IsTrue(info.Any(entry => entry.Key == "unityVersion" && entry.Value == Application.unityVersion), "the bundle's info is listed");
        }

        private static T Field<T>(object target, string name) =>
            (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);

        private static List<string> ReferencesOf(string asmdef) => JsonUtility.FromJson<AssemblyDefinition>(File.ReadAllText(asmdef)).references;

        [Serializable]
        private sealed class AssemblyDefinition
        {
            public List<string> references = new();
        }
    }
}
