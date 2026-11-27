using System;
using System.Collections.Generic;
using System.Linq;
using Nerdova.Blackbox.Analysis;
using Nerdova.Blackbox.Replay;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // Captured fields pinned from the timeline's tracks, drawn as lanes under it. Fields are only in keyframes, so each
    // lane has one sample per keyframe.
    [Serializable]
    internal sealed class ValueGraphLanes
    {
        private const float RowHeight = 16f;
        private const float MinLaneHeight = 56f;

        private static readonly string[] Axes = { "x", "y", "z", "w" };
        private static readonly Color[] PinColors =
        {
            new(0.35f, 0.75f, 1f),
            new(1f, 0.6f, 0.25f),
            new(0.5f, 0.9f, 0.4f),
            new(0.95f, 0.45f, 0.8f),
            new(1f, 0.9f, 0.35f),
        };

        private static readonly Color ThresholdColor = new(1f, 0.3f, 0.3f, 0.9f);
        private static readonly Color LaneBackground = new(0f, 0f, 0f, 0.18f);

        [SerializeField] private List<Lane> _lanes = new();

        private readonly Dictionary<KeyframeRecord, Dictionary<string, FlatValue>> _samples = new();
        private Recording _sampled;

        public float Height => _lanes.Sum(LaneHeight);

        public void AddPinMenu(GenericMenu menu, Recording recording, Hash128 objectKey, int frame)
        {
            var keyframe = recording.KeyframeAtOrBefore(frame);
            var values = keyframe == null
                ? new List<KeyValuePair<string, FlatValue>>()
                : SnapshotFlattener.Flatten(keyframe.Snapshot).Where(pair => pair.Value.ObjectKey == objectKey).OrderBy(pair => pair.Value.Component).ThenBy(pair => pair.Value.Field).ToList();

            var added = false;
            foreach (var (valueKey, value) in values)
            {
                var components = value.Numbers?.Length ?? (ValueSeries.TryNumber(value, 0, out _) ? 1 : 0);
                for (var component = 0; component < components; component++)
                {
                    var label = components > 1 ? $"{value.Field}.{Axes[Math.Min(component, Axes.Length - 1)]}" : value.Field;
                    var pin = new Pin { objectKey = objectKey, valueKey = valueKey, component = component, label = $"{value.ObjectName} {label}" };
                    var path = $"{value.Component}/{label}";
                    menu.AddItem(new GUIContent($"Graph in a new lane/{path}"), false, () => AddPin(pin, -1));
                    for (var i = 0; i < _lanes.Count; i++)
                    {
                        var lane = i;
                        menu.AddItem(new GUIContent($"Graph in lane {i + 1}/{path}"), false, () => AddPin(pin, lane));
                    }

                    added = true;
                }
            }

            if (!added)
                menu.AddDisabledItem(new GUIContent("No numeric fields captured at the shown frame"));
        }

        public void Draw(Recording recording, Rect area, float labelWidth, Rect graphLane, int shownFrame, Func<int, float> frameToX)
        {
            Refresh(recording);
            var y = area.y;
            Pin removed = null;
            Lane removedFrom = null;
            foreach (var lane in _lanes)
            {
                var height = LaneHeight(lane);
                var graph = new Rect(graphLane.x, y, graphLane.width, height - 2f);
                EditorGUI.DrawRect(graph, LaneBackground);

                var series = lane.pins.Select(pin => Series(recording, pin)).ToList();
                for (var i = 0; i < lane.pins.Count; i++)
                {
                    var pin = lane.pins[i];
                    var row = new Rect(area.x + 4f, y + i * RowHeight, labelWidth - 8f, RowHeight);
                    EditorGUI.DrawRect(new Rect(row.x, row.y + 5f, 6f, 6f), PinColors[i % PinColors.Length]);
                    var (min, max, sharp) = ValueSeries.Summarize(series[i]);
                    var shown = series[i].FindLastIndex(sample => sample.Frame <= shownFrame);
                    var current = shown >= 0 ? series[i][shown].Value.ToString("G4") : "-";
                    var tooltip = series[i].Count == 0
                        ? "Not in any keyframe of this recording."
                        : $"min {min:G4}, max {max:G4}, " + (sharp >= 0 ? $"first sharp change at frame {sharp}" : "no sharp change") + ". Sampled at keyframes.";
                    GUI.Label(new Rect(row.x + 10f, row.y, row.width - 28f, row.height), new GUIContent($"{pin.label}  {current}", tooltip), EditorStyles.miniLabel);
                    if (GUI.Button(new Rect(row.xMax - 16f, row.y, 16f, row.height), new GUIContent("x", "Remove from the graph"), EditorStyles.miniLabel))
                    {
                        removed = pin;
                        removedFrom = lane;
                    }
                }

                var thresholdRow = new Rect(area.x + 4f, y + lane.pins.Count * RowHeight, labelWidth - 8f, RowHeight);
                lane.useThreshold = EditorGUI.ToggleLeft(new Rect(thresholdRow.x, thresholdRow.y, 80f, thresholdRow.height), "Threshold", lane.useThreshold, EditorStyles.miniLabel);
                if (lane.useThreshold)
                    lane.threshold = EditorGUI.FloatField(new Rect(thresholdRow.x + 80f, thresholdRow.y + 1f, thresholdRow.width - 80f, thresholdRow.height - 2f), lane.threshold, EditorStyles.miniTextField);

                if (Event.current.type == EventType.Repaint)
                    DrawSeries(lane, series, graph, frameToX);
                y += height;
            }

            if (removed == null)
                return;
            removedFrom.pins.Remove(removed);
            if (removedFrom.pins.Count == 0)
                _lanes.Remove(removedFrom);
        }

        private void DrawSeries(Lane lane, List<List<(int Frame, float Value)>> series, Rect graph, Func<int, float> frameToX)
        {
            var values = series.SelectMany(samples => samples.Select(sample => sample.Value)).Where(value => !float.IsNaN(value) && !float.IsInfinity(value)).ToList();
            if (lane.useThreshold)
                values.Add(lane.threshold);
            if (values.Count == 0)
                return;

            var min = values.Min();
            var max = values.Max();
            if (max - min < 1e-6f)
            {
                min -= 1f;
                max += 1f;
            }

            float ToY(float value) => graph.yMax - 3f - Mathf.InverseLerp(min, max, value) * (graph.height - 6f);
            GUI.Label(new Rect(graph.x + 2f, graph.y, 100f, RowHeight), max.ToString("G4"), EditorStyles.miniLabel);
            GUI.Label(new Rect(graph.x + 2f, graph.yMax - RowHeight, 100f, RowHeight), min.ToString("G4"), EditorStyles.miniLabel);

            if (lane.useThreshold)
                EditorGUI.DrawRect(new Rect(graph.x, ToY(lane.threshold), graph.width, 1f), ThresholdColor);

            for (var i = 0; i < series.Count; i++)
            {
                var points = series[i].Where(sample => !float.IsNaN(sample.Value) && !float.IsInfinity(sample.Value))
                    .Select(sample => new Vector3(frameToX(sample.Frame), ToY(sample.Value))).ToArray();
                Handles.color = PinColors[i % PinColors.Length];
                if (points.Length > 1)
                    Handles.DrawAAPolyLine(2f, points);
                foreach (var point in points)
                    EditorGUI.DrawRect(new Rect(point.x - 1.5f, point.y - 1.5f, 3f, 3f), Handles.color);
            }
        }

        private List<(int Frame, float Value)> Series(Recording recording, Pin pin)
        {
            var samples = new List<(int Frame, float Value)>();
            foreach (var keyframe in recording.Keyframes)
                if (_samples.TryGetValue(keyframe, out var values) && values.TryGetValue(pin.valueKey, out var value) && ValueSeries.TryNumber(value, pin.component, out var number))
                    samples.Add((keyframe.Frame, number));
            return samples;
        }

        // Flattens each keyframe once and keeps only the pinned values; keyframes trimmed from the buffer are dropped.
        private void Refresh(Recording recording)
        {
            if (recording != _sampled)
            {
                _samples.Clear();
                _sampled = recording;
            }

            if (_samples.Count > recording.Keyframes.Count)
            {
                var kept = new HashSet<KeyframeRecord>(recording.Keyframes);
                foreach (var stale in _samples.Keys.Where(keyframe => !kept.Contains(keyframe)).ToList())
                    _samples.Remove(stale);
            }

            HashSet<string> pinned = null;
            foreach (var keyframe in recording.Keyframes)
            {
                if (_samples.ContainsKey(keyframe))
                    continue;
                pinned ??= new HashSet<string>(_lanes.SelectMany(lane => lane.pins).Select(pin => pin.valueKey));
                _samples[keyframe] = SnapshotFlattener.Flatten(keyframe.Snapshot).Where(pair => pinned.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
            }
        }

        private void AddPin(Pin pin, int lane)
        {
            if (lane < 0 || lane >= _lanes.Count)
            {
                _lanes.Add(new Lane());
                lane = _lanes.Count - 1;
            }

            _lanes[lane].pins.Add(pin);
            _samples.Clear();
        }

        private static float LaneHeight(Lane lane) => Mathf.Max(MinLaneHeight, (lane.pins.Count + 1) * RowHeight + 4f);

        [Serializable]
        private sealed class Lane
        {
            public List<Pin> pins = new();
            public bool useThreshold;
            public float threshold;
        }

        [Serializable]
        private sealed class Pin
        {
            public Hash128 objectKey;
            public string valueKey;
            public int component;
            public string label;
        }
    }
}
