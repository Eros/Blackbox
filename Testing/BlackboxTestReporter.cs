using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Nerdova.Blackbox.Analysis;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.TestRunner;

[assembly: TestRunCallback(typeof(Nerdova.Blackbox.BlackboxTestReporter))]

namespace Nerdova.Blackbox
{
    // Collects failed tests that loaded a Blackbox fixture and writes Blackbox-test-report.md when the run ends: to
    // BLACKBOX_REPORT_DIR when it is set, which CI can point at its artifacts folder, otherwise to Captures/TestReports.
    // With BLACKBOX_REPORT_BUNDLES=1 each failure also writes a bug bundle of the state it failed in.
    internal sealed class BlackboxTestReporter : ITestRunCallback
    {
        public const string ReportFileName = "Blackbox-test-report.md";

        private static readonly List<Failure> Failures = new();

        public void RunStarted(ITest testsToRun) => Failures.Clear();

        public void TestStarted(ITest test)
        {
            if (test.IsSuite)
                return;
            Blackbox.ForgetFixture();
            BlackboxAssert.LastDifferences = null;
        }

        public void TestFinished(ITestResult result)
        {
            if (result.Test.IsSuite || result.ResultState.Status != TestStatus.Failed || Blackbox.LoadedFixture == null)
                return;
            var message = result.Message?.Trim() ?? string.Empty;
            Failures.Add(new Failure(result.Test.FullName, Blackbox.LoadedFixture, Time.frameCount - Blackbox.LoadedOnFrame,
                message, BlackboxAssert.LastDifferences ?? new List<ValueDifference>()));
            if (Environment.GetEnvironmentVariable("BLACKBOX_REPORT_BUNDLES") == "1")
                WriteBundle(result.Test.FullName, message);
        }

        private static void WriteBundle(string test, string message)
        {
            var name = new string(test.Select(character => char.IsLetterOrDigit(character) || character == '.' ? character : '_').ToArray());
            try
            {
                var path = BugBundle.Write(Path.Combine(ReportDirectory(), name + BugBundle.Extension), $"{test} failed:\n{message}", null);
                Debug.Log($"Blackbox wrote a bug bundle for {test} to {path}");
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Blackbox could not write a bug bundle for {test}: {exception.Message}");
            }
        }

        private static string ReportDirectory()
        {
            var directory = Environment.GetEnvironmentVariable("BLACKBOX_REPORT_DIR");
            return string.IsNullOrEmpty(directory) ? Path.Combine(Blackbox.CaptureDirectory, "TestReports") : directory;
        }

        public void RunFinished(ITestResult testResults)
        {
            if (Failures.Count == 0)
                return;

            var directory = ReportDirectory();
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, ReportFileName);
            File.WriteAllText(path, ToMarkdown(Failures, DateTime.Now));
            Debug.Log($"Blackbox wrote the test report for {Failures.Count} failing test{(Failures.Count == 1 ? string.Empty : "s")} to {path}");
        }

        internal static string ToMarkdown(IReadOnlyList<Failure> failures, DateTime finished)
        {
            var text = new StringBuilder();
            text.AppendLine("# Blackbox test report");
            text.AppendLine();
            text.AppendLine($"> **{failures.Count} failing test{(failures.Count == 1 ? string.Empty : "s")} with Blackbox fixtures** · run finished {finished.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
            text.AppendLine();
            text.AppendLine("| Test | Fixture | Failed after |");
            text.AppendLine("|---|---|--:|");
            foreach (var failure in failures)
                text.AppendLine($"| `{Code(failure.Test)}` | `{Code(failure.Fixture)}` | {Frames(failure.Frames)} |");
            text.AppendLine();

            foreach (var failure in failures)
            {
                text.AppendLine($"## {Code(failure.Test)}");
                text.AppendLine();
                text.AppendLine($"- **Fixture:** `{Code(failure.Fixture)}`");
                text.AppendLine($"- **Failed after:** {Frames(failure.Frames)} since the fixture loaded");
                text.AppendLine();
                text.AppendLine("```text");
                text.AppendLine(failure.Message.Replace("```", "'''"));
                text.AppendLine("```");
                text.AppendLine();
                if (failure.Differences.Count == 0)
                    continue;

                text.AppendLine("| Object | Field | Expected | Actual |");
                text.AppendLine("|---|---|---|---|");
                foreach (var difference in failure.Differences.Take(50))
                    text.AppendLine($"| {Cell(difference.ObjectName)} | `{Code(difference.Field)}` | `{Code(difference.Expected)}` | `{Code(difference.Actual)}` |");
                if (failure.Differences.Count > 50)
                    text.AppendLine($"\n_…and {failure.Differences.Count - 50} more differing values._");
                text.AppendLine();
            }

            return text.ToString();
        }

        private static string Frames(int frames) => frames == 1 ? "1 frame" : $"{frames} frames";

        private static string Code(string text) => (text ?? string.Empty).Replace("`", "'").Replace("|", "/").Replace("\n", " ");

        private static string Cell(string text) => (text ?? string.Empty).Replace("|", "\\|").Replace("\n", " ");

        internal sealed class Failure
        {
            public Failure(string test, string fixture, int frames, string message, List<ValueDifference> differences)
            {
                Test = test;
                Fixture = fixture;
                Frames = frames;
                Message = message;
                Differences = differences;
            }

            public string Test { get; }

            public string Fixture { get; }

            public int Frames { get; }

            public string Message { get; }

            public List<ValueDifference> Differences { get; }
        }
    }
}
