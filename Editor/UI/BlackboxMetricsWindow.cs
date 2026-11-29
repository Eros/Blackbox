using System.Collections.Generic;
using System.Linq;
using Nerdova.Blackbox.Replay;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // Metrics while recording, live, with a sparkline each; with the timeline open, the values at the shown frame. A budget
    // turns a metric red while its value is above it.
    internal sealed class BlackboxMetricsWindow : EditorWindow
    {
        private const float RowHeight = 38f;
        private const float NameWidth = 170f;
        private const float BudgetWidth = 56f;
        private const int SparkSamples = 300;

        private static readonly Color LineColor = new(0.35f, 0.75f, 1f);
        private static readonly Color OverColor = new(1f, 0.35f, 0.3f);
        private static readonly Color SparkBackground = new(0f, 0f, 0f, 0.18f);

        [SerializeField] private List<string> _budgetNames = new() { Recorder.RecorderCostMetric };
        [SerializeField] private List<float> _budgetValues = new() { 0.5f };

        private Vector2 _scroll;

        [MenuItem("Window/Blackbox/Metrics")]
        [MenuItem("Tools/Blackbox/Metrics", false, 13)]
        internal static void Open() => GetWindow<BlackboxMetricsWindow>("Blackbox Metrics", true, typeof(BlackboxTimelineWindow));

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to see metrics. Report your own with Blackbox.Metric(name, value).", MessageType.Info);
                return;
            }

            if (!Blackbox.IsEnabled(BlackboxFeature.Metrics))
            {
                EditorGUILayout.HelpBox("The Metrics feature is off. Turn it on under Features in the Blackbox panel.", MessageType.Info);
                return;
            }

            var recording = Timeline.Active ? Timeline.Recording : Recorder.Current;
            var frame = Timeline.Active ? Timeline.Frame : recording.LastFrame;
            EditorGUILayout.LabelField(Timeline.Active ? $"Values at frame {frame}" : "Live", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(NameWidth + 4f);
                GUILayout.Label("Budget", EditorStyles.miniLabel, GUILayout.Width(BudgetWidth));
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var (name, samples) in recording.Metrics.OrderBy(pair => pair.Key))
                DrawMetric(name, samples, frame);
            EditorGUILayout.EndScrollView();
        }

        private void DrawMetric(string name, List<MetricSample> samples, int frame)
        {
            var row = GUILayoutUtility.GetRect(0f, RowHeight, GUILayout.ExpandWidth(true));
            var end = samples.FindLastIndex(sample => sample.Frame <= frame);
            var current = end >= 0 ? samples[end].Value : float.NaN;
            var budget = Budget(name);
            var over = budget > 0f && current > budget;

            var style = new GUIStyle(EditorStyles.label) { normal = { textColor = over ? OverColor : EditorStyles.label.normal.textColor } };
            GUI.Label(new Rect(row.x + 4f, row.y + 2f, NameWidth, 16f), name, EditorStyles.miniLabel);
            GUI.Label(new Rect(row.x + 4f, row.y + 16f, NameWidth, 18f), float.IsNaN(current) ? "-" : current.ToString("0.##"), style);

            var newBudget = EditorGUI.FloatField(new Rect(row.x + NameWidth + 4f, row.y + 10f, BudgetWidth, 16f), budget);
            if (!Mathf.Approximately(newBudget, budget))
                SetBudget(name, Mathf.Max(0f, newBudget));

            var spark = new Rect(row.x + NameWidth + BudgetWidth + 12f, row.y + 3f, row.width - NameWidth - BudgetWidth - 16f, RowHeight - 6f);
            EditorGUI.DrawRect(spark, SparkBackground);
            if (end < 1 || Event.current.type != EventType.Repaint)
                return;

            var start = Mathf.Max(0, end - SparkSamples + 1);
            var window = samples.GetRange(start, end - start + 1);
            var min = Mathf.Min(window.Min(sample => sample.Value), budget > 0f ? budget : float.MaxValue);
            var max = Mathf.Max(window.Max(sample => sample.Value), budget);
            if (max - min < 1e-6f)
                max = min + 1f;
            float ToY(float value) => spark.yMax - 2f - Mathf.InverseLerp(min, max, value) * (spark.height - 4f);

            var points = window.Select((sample, i) => new Vector3(spark.x + spark.width * i / Mathf.Max(1, window.Count - 1), ToY(sample.Value))).ToArray();
            Handles.color = over ? OverColor : LineColor;
            Handles.DrawAAPolyLine(1.5f, points);
            if (budget > 0f)
                EditorGUI.DrawRect(new Rect(spark.x, ToY(budget), spark.width, 1f), OverColor * new Color(1f, 1f, 1f, 0.6f));

            var overCount = budget > 0f ? window.Count(sample => sample.Value > budget) : 0;
            var range = $"{window.Min(sample => sample.Value):0.##} to {window.Max(sample => sample.Value):0.##}" + (overCount > 0 ? $", over budget on {overCount} frames" : string.Empty);
            GUI.Label(new Rect(spark.x + 2f, spark.y, spark.width, 14f), range, EditorStyles.miniLabel);
        }

        private float Budget(string name)
        {
            var index = _budgetNames.IndexOf(name);
            return index >= 0 ? _budgetValues[index] : 0f;
        }

        private void SetBudget(string name, float value)
        {
            var index = _budgetNames.IndexOf(name);
            if (index < 0)
            {
                _budgetNames.Add(name);
                _budgetValues.Add(value);
            }
            else
            {
                _budgetValues[index] = value;
            }
        }
    }
}
