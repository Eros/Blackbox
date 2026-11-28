using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Replay;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // Compares two recordings and shows what changed, what may be wrong and where it probably came from.
    internal sealed class BlackboxReportWindow : EditorWindow
    {
        private const string LiveBuffer = "Live buffer";
        private const string BranchPrefix = "Branch ";

        private static readonly Color HighColor = new(1f, 0.35f, 0.3f);
        private static readonly Color MediumColor = new(1f, 0.75f, 0.25f);
        private static readonly Color LowColor = new(0.6f, 0.75f, 0.9f);
        private static readonly Color ColorA = new(0.35f, 0.62f, 1f);
        private static readonly Color ColorB = new(1f, 0.6f, 0.25f);
        private static readonly Color GraphBackground = new(0f, 0f, 0f, 0.18f);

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

        internal static void OpenWith(string pathA)
        {
            var window = GetWindow<BlackboxReportWindow>("Blackbox Report");
            window._pathA = pathA;
            window._report = null;
        }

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
            _pathA = DrawSource("Recording A", _pathA, chosen => _pathA = chosen);
            _pathB = DrawSource("Recording B", _pathB, chosen => _pathB = chosen);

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
                        Export("md", report => report.ToMarkdown());
                    if (GUILayout.Button("CSV...", GUILayout.Height(24f), GUILayout.Width(60f)))
                        Export("csv", report => report.ToCsv());
                    if (GUILayout.Button("JSON...", GUILayout.Height(24f), GUILayout.Width(60f)))
                        Export("json", report => report.ToJson());
                }
            }

            EditorGUILayout.Space();
        }

        private static string DrawSource(string label, string path, Action<string> choose)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                GUILayout.Label(string.IsNullOrEmpty(path) ? "(none)" : path == LiveBuffer ? LiveBuffer : NameOf(path), EditorStyles.textField);
                using (new EditorGUI.DisabledScope(!Application.isPlaying))
                {
                    if (GUILayout.Button(new GUIContent("Live", "The recorder's buffer from this Play Mode session"), GUILayout.Width(40f)))
                        path = LiveBuffer;
                }

                using (new EditorGUI.DisabledScope(!Application.isPlaying || Branches.All.Count == 0))
                {
                    var tooltip = "A run from a restored save state. Each restore starts a branch; the last few are kept in memory.";
                    if (GUILayout.Button(new GUIContent("Branch", tooltip), GUILayout.Width(60f)))
                    {
                        var menu = new GenericMenu();
                        foreach (var branch in Branches.All)
                            menu.AddItem(new GUIContent(branch.Name), path == BranchPrefix + branch.Name, () => choose(BranchPrefix + branch.Name));
                        menu.ShowAsContext();
                    }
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
                var options = new ComparisonOptions
                {
                    AlignMarker = _alignAtMarker && !string.IsNullOrEmpty(_marker) ? _marker : null,
                    OnGameTime = _pathA.StartsWith(BranchPrefix, StringComparison.Ordinal) && _pathB.StartsWith(BranchPrefix, StringComparison.Ordinal),
                };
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
            if (path.StartsWith(BranchPrefix, StringComparison.Ordinal))
            {
                var name = path.Substring(BranchPrefix.Length);
                return Branches.All.FirstOrDefault(branch => branch.Name == name)?.Recording
                    ?? throw new InvalidOperationException($"branch {name} is no longer kept; branches last one Play Mode session and only the last {Branches.MaxKept} are kept.");
            }

            if (path != LiveBuffer)
                return Recording.Load(path);
            if (!Application.isPlaying)
                throw new InvalidOperationException("the live buffer only exists in Play Mode.");
            return Recorder.Current;
        }

        private static string NameOf(string path) =>
            path == LiveBuffer ? $"Live buffer ({DateTime.Now:HH:mm:ss})" : path.StartsWith(BranchPrefix, StringComparison.Ordinal) ? path : Path.GetFileName(path);

        // Compares the latest branch with the one before it from the same save state.
        internal static void CompareLastTwoBranches()
        {
            if (Branches.LastTwo() is not { } pair)
                return;
            var window = GetWindow<BlackboxReportWindow>("Blackbox Report");
            window._pathA = BranchPrefix + pair.Previous.Name;
            window._pathB = BranchPrefix + pair.Latest.Name;
            window._alignAtMarker = false;
            window.Compare();
        }

        private void Export(string extension, Func<RecordingReport, string> write)
        {
            var name = $"report-{Path.GetFileNameWithoutExtension(_report.NameA)}-vs-{Path.GetFileNameWithoutExtension(_report.NameB)}";
            var path = EditorUtility.SaveFilePanel("Export report", Blackbox.CaptureDirectory, FileNames.Expand(name), extension);
            if (string.IsNullOrEmpty(path))
                return;
            File.WriteAllText(path, write(_report));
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

            Header("Graphs");
            DrawGraphs(report);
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

        private static void DrawGraphs(RecordingReport report)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                Swatch(ColorA, "A");
                Swatch(ColorB, "B");
                GUILayout.FlexibleSpace();
            }

            foreach (var series in report.Series)
                DrawLineGraph(series);
            DrawHistogram(report.FrameTimeHistogram);
        }

        private static void Swatch(Color color, string label)
        {
            var rect = GUILayoutUtility.GetRect(12f, 12f, GUILayout.Width(12f));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y + 2f, 10f, 10f), color);
            GUILayout.Label(label, GUILayout.Width(20f));
        }

        private static void DrawLineGraph(MetricSeries series)
        {
            var points = series.A.Concat(series.B).ToList();
            if (points.Count < 2)
                return;

            EditorGUILayout.LabelField(series.Unit.Length > 0 ? $"{series.Name} ({series.Unit})" : series.Name, EditorStyles.miniBoldLabel);
            var rect = GUILayoutUtility.GetRect(0f, 110f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(rect, GraphBackground);
            var minX = points.Min(point => point.x);
            var maxX = Mathf.Max(minX + 0.001f, points.Max(point => point.x));
            // A few hitches (scene loads, the first frames) would flatten everything else, so the scale stops near the 99th percentile.
            var ys = points.Select(point => point.y).OrderBy(y => y).ToList();
            var peak = ys[ys.Count - 1];
            var maxY = Mathf.Max(0.001f, Mathf.Min(peak, ys[(int)((ys.Count - 1) * 0.99f)] * 1.25f));
            var scaleLabel = peak > maxY ? $"{maxY:0.##} (clipped; peak {peak:0.##})" : maxY.ToString("0.##");
            GUI.Label(new Rect(rect.x + 4f, rect.y + 2f, 300f, 16f), scaleLabel, EditorStyles.miniLabel);
            GUI.Label(new Rect(rect.x + 4f, rect.yMax - 16f, 120f, 16f), $"{minX:0.0} s", EditorStyles.miniLabel);
            GUI.Label(new Rect(rect.xMax - 64f, rect.yMax - 16f, 60f, 16f), $"{maxX:0.0} s", EditorStyles.miniLabel);
            if (Event.current.type != EventType.Repaint)
                return;

            Vector3 ToScreen(Vector2 point) => new(rect.x + (point.x - minX) / (maxX - minX) * rect.width, rect.yMax - Mathf.Min(point.y, maxY) / maxY * (rect.height - 18f) - 2f);
            Handles.color = ColorA;
            Handles.DrawAAPolyLine(2f, series.A.Select(ToScreen).ToArray());
            Handles.color = ColorB;
            Handles.DrawAAPolyLine(2f, series.B.Select(ToScreen).ToArray());
        }

        private static void DrawHistogram((float BinWidth, int[] A, int[] B) histogram)
        {
            if (histogram.A == null)
                return;

            EditorGUILayout.LabelField("Frame time distribution (share of frames per bin)", EditorStyles.miniBoldLabel);
            var rect = GUILayoutUtility.GetRect(0f, 90f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(rect, GraphBackground);
            var totalA = Mathf.Max(1, histogram.A.Sum());
            var totalB = Mathf.Max(1, histogram.B.Sum());
            var bins = histogram.A.Length;
            var tallest = Enumerable.Range(0, bins).Max(i => Mathf.Max((float)histogram.A[i] / totalA, (float)histogram.B[i] / totalB));
            var binWidth = rect.width / bins;
            for (var i = 0; i < bins; i++)
            {
                var heightA = (float)histogram.A[i] / totalA / tallest * (rect.height - 16f);
                var heightB = (float)histogram.B[i] / totalB / tallest * (rect.height - 16f);
                EditorGUI.DrawRect(new Rect(rect.x + i * binWidth + 1f, rect.yMax - 14f - heightA, binWidth / 2f - 1f, heightA), ColorA);
                EditorGUI.DrawRect(new Rect(rect.x + i * binWidth + binWidth / 2f, rect.yMax - 14f - heightB, binWidth / 2f - 1f, heightB), ColorB);
            }

            GUI.Label(new Rect(rect.x + 2f, rect.yMax - 14f, 60f, 14f), "0 ms", EditorStyles.miniLabel);
            GUI.Label(new Rect(rect.xMax - 90f, rect.yMax - 14f, 88f, 14f), $"{histogram.BinWidth * bins:0.#}+ ms", EditorStyles.miniLabel);
        }

        private bool IsExpanded(string key, bool fallback) => _expanded.TryGetValue(key, out var expanded) ? expanded : fallback;

        private static void Header(string text) => EditorGUILayout.LabelField(text, EditorStyles.boldLabel);
    }
}
