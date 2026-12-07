using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.Testing
{
    // Writes a PlayMode test that loads a save state as its fixture. The test fails until its assertion is written, so a
    // generated test can never pass by accident.
    internal static class TestGenerator
    {
        private const string AssemblyName = "Blackbox.GeneratedTests";
        private static readonly string[] RequiredReferences = { "Nerdova.Blackbox", "Nerdova.Blackbox.Testing" };

        [MenuItem("Tools/Blackbox/Generate Test From Save State...", false, 13)]
        internal static void GenerateFromChosenState()
        {
            var capture = EditorUtility.OpenFilePanel("Save state to test", Blackbox.CaptureDirectory, "snap");
            if (string.IsNullOrEmpty(capture))
                return;

            var name = Path.GetFileNameWithoutExtension(capture);
            var file = EditorUtility.SaveFilePanelInProject("Generate test", ClassName(name), "cs",
                "Choose where the test goes. Folders without a test assembly get one.", "Assets");
            if (string.IsNullOrEmpty(file))
                return;
            Generate(capture, file);
            AssetDatabase.OpenAsset(AssetDatabase.LoadAssetAtPath<MonoScript>(file));
        }

        // Opening the script is left to the menu command for testing: MenuCommandTests calls this without launching the code editor.
        internal static void Generate(string capturePath, string scriptPath)
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            var fullCapture = Path.GetFullPath(capturePath);
            var relative = fullCapture.StartsWith(Path.GetFullPath(projectRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? fullCapture.Substring(Path.GetFullPath(projectRoot).Length + 1).Replace('\\', '/')
                : null;
            if (relative == null)
                Debug.LogWarning($"Blackbox: {fullCapture} is outside the project, so the test uses its absolute path and will not run on other machines. Move it into Captures and regenerate.");

            var className = Path.GetFileNameWithoutExtension(scriptPath);
            File.WriteAllText(scriptPath, Stub(className, TestName(Path.GetFileNameWithoutExtension(capturePath)), relative ?? fullCapture.Replace('\\', '/')));
            EnsureTestAssembly(Path.GetDirectoryName(scriptPath));
            AssetDatabase.Refresh();
            Debug.Log($"Blackbox generated {scriptPath}. It fails until you replace Assert.Fail with the expected outcome.");
        }

        internal static string Stub(string className, string testName, string capturePath)
        {
            var text = new StringBuilder();
            text.AppendLine("using System.Collections;");
            text.AppendLine("using Nerdova.Blackbox;");
            text.AppendLine("using NUnit.Framework;");
            text.AppendLine("using UnityEngine.TestTools;");
            text.AppendLine();
            text.AppendLine($"public class {className}");
            text.AppendLine("{");
            text.AppendLine("    [UnityTest]");
            text.AppendLine($"    public IEnumerator {testName}()");
            text.AppendLine("    {");
            text.AppendLine($"        yield return Blackbox.Load(\"{capturePath}\");");
            text.AppendLine("        yield return Blackbox.RunFrames(120);");
            text.AppendLine();
            text.AppendLine("        // TODO: assert the expected outcome, for example BlackboxAssert.Matches(\"Captures/expected.snap\");");
            text.AppendLine("        Assert.Fail(\"Assertion not written yet\");");
            text.AppendLine("    }");
            text.AppendLine("}");
            return text.ToString();
        }

        internal static string ClassName(string captureName) => Identifier(captureName) + "Tests";

        internal static string TestName(string captureName) => Identifier(captureName) + "_Reproduces";

        // "enemy-negative-health" becomes EnemyNegativeHealth; names starting with a digit, such as dates, get a prefix.
        internal static string Identifier(string name)
        {
            var words = new string(name.Select(character => char.IsLetterOrDigit(character) ? character : ' ').ToArray())
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(word => char.ToUpperInvariant(word[0]) + word.Substring(1));
            var identifier = string.Concat(words);
            return identifier.Length == 0 || char.IsDigit(identifier[0]) ? "Capture" + identifier : identifier;
        }

        private static void EnsureTestAssembly(string folder)
        {
            var existing = FindAssemblyDefinition(folder);
            if (existing == null)
            {
                File.WriteAllText(Path.Combine(folder, AssemblyName + ".asmdef"), NewAssemblyDefinition());
                return;
            }

            var json = File.ReadAllText(existing);
            var definition = JsonUtility.FromJson<AssemblyDefinition>(json);
            if (!json.Contains("nunit.framework.dll") && !json.Contains("UNITY_INCLUDE_TESTS"))
                Debug.LogWarning($"Blackbox: {existing} does not look like a test assembly; the generated test may not compile. Generate into a folder with a test assembly, or one without any assembly definition.");

            var missing = RequiredReferences.Where(reference => !definition.references.Contains(reference)
                                                                && !definition.references.Any(entry => entry.StartsWith("GUID:", StringComparison.Ordinal) && AssemblyNameOfGuid(entry) == reference)).ToList();
            if (missing.Count == 0)
                return;

            // Edits only the references array, so the rest of the file keeps its formatting.
            var start = json.IndexOf("\"references\"", StringComparison.Ordinal);
            var open = start >= 0 ? json.IndexOf('[', start) : -1;
            if (open < 0)
            {
                Debug.LogWarning($"Blackbox: add {string.Join(" and ", missing)} to the references of {existing} so the generated test compiles.");
                return;
            }

            var close = json.IndexOf(']', open);
            var hasEntries = json.Substring(open + 1, close - open - 1).Trim().Length > 0;
            var insert = string.Join(",", missing.Select(reference => $"\n        \"{reference}\"")) + (hasEntries ? "," : "\n    ");
            File.WriteAllText(existing, json.Insert(open + 1, insert));
            Debug.Log($"Blackbox added {string.Join(" and ", missing)} to {existing}.");
        }

        private static string FindAssemblyDefinition(string folder)
        {
            for (var current = folder; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            {
                var found = Directory.GetFiles(current, "*.asmdef").FirstOrDefault();
                if (found != null)
                    return found;
                if (Path.GetFileName(current) == "Assets")
                    break;
            }

            return null;
        }

        private static string AssemblyNameOfGuid(string reference) =>
            CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyReference(reference) is { Length: > 0 } path
                ? Path.GetFileNameWithoutExtension(path)
                : null;

        private static string NewAssemblyDefinition() =>
            "{\n"
            + $"    \"name\": \"{AssemblyName}\",\n"
            + "    \"references\": [\n"
            + "        \"Nerdova.Blackbox\",\n"
            + "        \"Nerdova.Blackbox.Testing\",\n"
            + "        \"UnityEngine.TestRunner\",\n"
            + "        \"UnityEditor.TestRunner\"\n"
            + "    ],\n"
            + "    \"overrideReferences\": true,\n"
            + "    \"precompiledReferences\": [\n"
            + "        \"nunit.framework.dll\"\n"
            + "    ],\n"
            + "    \"autoReferenced\": false,\n"
            + "    \"defineConstraints\": [\n"
            + "        \"UNITY_INCLUDE_TESTS\"\n"
            + "    ]\n"
            + "}\n";

        [Serializable]
        private sealed class AssemblyDefinition
        {
            public List<string> references = new();
        }
    }
}
