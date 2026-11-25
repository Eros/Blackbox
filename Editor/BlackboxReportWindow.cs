using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor
{
    // Compares two recordings and shows what changed, what may be wrong and where it probably came from.
    internal sealed class BlackboxReportWindow : EditorWindow
    {
        private const string LiveBuffer = "Live buffer";

        private static readonly Color HighColor = new(1f, 0.35f, 0.3f);
        private static readonly Color MediumColor = new(1f, 0.75f, 0.25f);
        private static readonly Color LowColor = new(0.6f, 0.75f, 0.9f);

        [SerializeField] private string _pathA;
        [SerializeField] private string _pathB;
        [SerializeField] private bool _alignAtMarker;
        [SerializeField] private string _marker;

        private readonly Dictionary<string, bool> _expanded = new();
        private RecordingReport _report;
        private string _error;
        private Vector2 _scroll;

        [MenuItem("Window/Blackbox/Compare Recordings")]
        [MenuItem("Tools/Blackbox/Compare Recordings", false, 12)]
        internal static void Open() => GetWindow<BlackboxReportWindow>("Blackbox Report");

        private void OnGUI()
        {
            DrawSources();
            if (_error != null)
                EditorGUILayout.HelpBox(_error, MessageType.Error);
            if (_report == null)
                return;

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawReport(_report);
            EditorGUILayout.EndScrollView();
        }

        private void DrawSources()
        {
            EditorGUILayout.Space();
            _pathA = DrawSource("Recording A", _pathA);
            _pathB = DrawSource("Recording B", _pathB);

            _alignAtMarker = EditorGUILayout.Popup("Align", _alignAtMarker ? 1 : 0, new[] { "From the first frame", "At a marker" }) == 1;
            if (_alignAtMarker)
                _marker = EditorGUILayout.TextField(new GUIContent("Marker", "Text of a log or Blackbox.Mark in both recordings; each is aligned at its first occurrence."), _marker);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_pathA) || string.IsNullOrEmpty(_pathB)))
                {
                    if (GUILayout.Button("Compare", GUILayout.Height(24f)))
                        Compare();
                }

                using (new EditorGUI.DisabledScope(_report == null))
                {
                    if (GUILayout.Button("Export Markdown...", GUILayout.Height(24f)))
                        Export();
                }
            }

            EditorGUILayout.Space();
        }

        private static string DrawSource(string label, string path)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                GUILayout.Label(string.IsNullOrEmpty(path) ? "(none)" : path == LiveBuffer ? LiveBuffer : Path.GetFileName(path), EditorStyles.textField);
                using (new EditorGUI.DisabledScope(!Application.isPlaying))
                {
                    if (GUILayout.Button(new GUIContent("Live", "The recorder's buffer from this Play Mode session"), GUILayout.Width(40f)))
                        path = LiveBuffer;
                }

                if (GUILayout.Button("File...", GUILayout.Width(52f)))
                {
                    var chosen = EditorUtility.OpenFilePanel(label, Blackbox.CaptureDirectory, "bbrec");
                    if (!string.IsNullOrEmpty(chosen))
                        path = chosen;
                }
            }

            return path;
        }

        private void Compare()
        {
            _error = null;
            _report = null;
            try
            {
                var options = new ComparisonOptions { AlignMarker = _alignAtMarker && !string.IsNullOrEmpty(_marker) ? _marker : null };
                _report = RecordingComparer.Compare(Load(_pathA), NameOf(_pathA), Load(_pathB), NameOf(_pathB), options);
                _expanded.Clear();
            }
            catch (Exception exception)
            {
                _error = $"Could not compare the recordings: {exception.Message}";
            }
        }

        private static Recording Load(string path)
        {
            if (path != LiveBuffer)
                return Recording.Load(path);
            if (!Application.isPlaying)
                throw new InvalidOperationException("the live buffer only exists in Play Mode.");
            return Recorder.Current;
        }

        private static string NameOf(string path) => path == LiveBuffer ? $"Live buffer ({DateTime.Now:HH:mm:ss})" : Path.GetFileName(path);

        private void Export()
        {
            var name = $"report-{Path.GetFileNameWithoutExtension(_report.NameA)}-vs-{Path.GetFileNameWithoutExtension(_report.NameB)}";
            var path = EditorUtility.SaveFilePanel("Export report", Blackbox.CaptureDirectory, FileNames.Expand(name), "md");
            if (string.IsNullOrEmpty(path))
                return;
            File.WriteAllText(path, _report.ToMarkdown());
            Debug.Log($"Blackbox wrote the report to {path}");
            EditorUtility.RevealInFinder(path);
        }

        private void DrawReport(RecordingReport report)
        {
            EditorGUILayout.LabelField($"{report.NameA}  vs  {report.NameB}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"Aligned {report.Alignment}", EditorStyles.miniLabel);
            EditorGUILayout.LabelField(report.IssueCounts, EditorStyles.boldLabel);
            EditorGUILayout.Space();

            Header("Summary");
            foreach (var note in report.Notes)
                EditorGUILayout.LabelField("•  " + note, EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space();

            Header($"Possible issues ({report.Issues.Count})");
            if (report.Issues.Count == 0)
                EditorGUILayout.LabelField("No issues found.");
            for (var i = 0; i < report.Issues.Count; i++)
                DrawIssue(report.Issues[i], i);
            EditorGUILayout.Space();

            Header("Metrics");
            DrawMetrics(report.Metrics);
            EditorGUILayout.Space();

            Header($"State changes ({report.Changes.Count + report.MoreChanges})");
            DrawChanges(report);
        }

        private void DrawIssue(ReportIssue issue, int index)
        {
            var key = $"issue{index}";
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var previous = GUI.color;
                    GUI.color = issue.Severity switch
                    {
                        IssueSeverity.High => HighColor,
                        IssueSeverity.Medium => MediumColor,
                        _ => LowColor,
                    };
                    GUILayout.Label(RecordingReport.SeverityLabel(issue.Severity), EditorStyles.miniButton, GUILayout.Width(60f));
                    GUI.color = previous;
                    _expanded[key] = EditorGUILayout.Foldout(IsExpanded(key, issue.Severity == IssueSeverity.High), issue.Title, true);
                }

                if (!_expanded[key])
                    return;
                EditorGUILayout.LabelField(issue.Detail, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(issue.Source))
                    EditorGUILayout.LabelField("Likely source: " + issue.Source, EditorStyles.wordWrappedMiniLabel);
            }
        }

        private static void DrawMetrics(List<MetricRow> metrics)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Metric", EditorStyles.miniBoldLabel, GUILayout.Width(180f));
                GUILayout.Label("A", EditorStyles.miniBoldLabel, GUILayout.Width(90f));
                GUILayout.Label("B", EditorStyles.miniBoldLabel, GUILayout.Width(90f));
                GUILayout.Label("Change", EditorStyles.miniBoldLabel);
            }

            foreach (var row in metrics)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(row.Name, GUILayout.Width(180f));
                    GUILayout.Label(row.A, GUILayout.Width(90f));
                    GUILayout.Label(row.B, GUILayout.Width(90f));
                    var previous = GUI.color;
                    if (row.Flagged)
                        GUI.color = MediumColor;
                    GUILayout.Label(row.Change, row.Flagged ? EditorStyles.boldLabel : EditorStyles.label);
                    GUI.color = previous;
                }
            }
        }

        private void DrawChanges(RecordingReport report)
        {
            if (report.Changes.Count == 0)
            {
                EditorGUILayout.LabelField("No captured field differs between matching keyframes.");
                return;
            }

            foreach (var group in report.Changes.GroupBy(change => change.ObjectName))
            {
                var key = "object:" + group.Key;
                _expanded[key] = EditorGUILayout.Foldout(IsExpanded(key, false), $"{group.Key} ({group.Count()})", true);
                if (!_expanded[key])
                    continue;

                using (new EditorGUI.IndentLevelScope())
                {
                    foreach (var change in group)
                        EditorGUILayout.LabelField($"{change.Component}.{change.Field}", $"{change.A}  →  {change.B}   ({change.Time:0.00} s)", EditorStyles.wordWrappedLabel);
                }
            }

            if (report.MoreChanges > 0)
                EditorGUILayout.LabelField($"...and {report.MoreChanges} more changed fields.", EditorStyles.miniLabel);
        }

        private bool IsExpanded(string key, bool fallback) => _expanded.TryGetValue(key, out var expanded) ? expanded : fallback;

        private static void Header(string text) => EditorGUILayout.LabelField(text, EditorStyles.boldLabel);
    }
}
