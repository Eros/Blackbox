using System;
using System.Linq;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Editor.Settings;
using Nerdova.Blackbox.Editor.Testing;
using Nerdova.Blackbox.Replay;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    internal sealed class BlackboxPanel : EditorWindow
    {
        private Vector2 _scroll;
        private string _latestStateOnDisk;

        private string LatestState => Blackbox.LastStateName ?? _latestStateOnDisk;

        [MenuItem("Window/Blackbox/Quick Actions")]
        [MenuItem("Tools/Blackbox/Quick Actions", false, 11)]
        private static void Open()
        {
            var inspector = typeof(EditorWindow).Assembly.GetType("UnityEditor.InspectorWindow");
            GetWindow<BlackboxPanel>("Blackbox", true, inspector != null ? new[] { inspector } : Type.EmptyTypes);
        }

        // The latest save state on disk needs a directory scan, so it is refreshed on focus rather than every repaint.
        private void OnEnable() => _latestStateOnDisk = BlackboxMenu.LatestStateName();

        private void OnFocus() => _latestStateOnDisk = BlackboxMenu.LatestStateName();

        // Also outside Play Mode, so the file name preview keeps up with {time}.
        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawStatus();
            EditorGUILayout.Space();
            DrawActions();
            EditorGUILayout.Space();
            DrawFileNames();
            EditorGUILayout.EndScrollView();
        }

        private void DrawStatus()
        {
            EditorGUILayout.LabelField("Status", EditorStyles.boldLabel);
            Row("State", StateText());

            if (Application.isPlaying)
            {
                var recording = Recorder.Current;
                var seconds = recording.Frames.Count > 1 ? recording.Frames[^1].Time - recording.Frames[0].Time : 0.0;
                Row("Buffer", recording.Frames.Count == 0
                    ? "empty"
                    : $"{seconds:0.0} of {Recorder.BufferSeconds:0} s, {recording.Frames.Count} frames, {recording.Keyframes.Count} keyframes");
                Row("Memory", $"{Recorder.MemoryBytes / (1024f * 1024f):0.0} MB");
                Row("Recorder cost", $"{Recorder.AverageCostMs:0.00} ms/frame (max {Recorder.MaxCostMs:0.00})");
                Row("Last keyframe", $"{Recorder.LastKeyframeMs:0.0} ms, every {Recorder.KeyframeSeconds:0.##} s");
                Row("Tracked objects", Recorder.TrackedObjects.ToString());
                if (recording.Coverage.Entries.Count > 0)
                    Row("Coverage gaps", $"{recording.Coverage.Entries.Count} (listed in the Console after a capture)");
            }

            Row("Latest save state", LatestState ?? "none");
        }

        private void DrawActions()
        {
            EditorGUILayout.LabelField("Actions", EditorStyles.boldLabel);

            var record = EditorGUILayout.Toggle("Record in Play Mode", BlackboxTimelineWindow.RecordSetting);
            if (record != BlackboxTimelineWindow.RecordSetting)
                BlackboxTimelineWindow.RecordSetting = record;

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                if (GUILayout.Button("Save State"))
                {
                    BlackboxMenu.SaveState();
                    _latestStateOnDisk = BlackboxMenu.LatestStateName();
                }

                using (new EditorGUI.DisabledScope(LatestState == null))
                {
                    if (GUILayout.Button("Load Latest State"))
                        BlackboxMenu.LoadLatestState();
                }

                using (new EditorGUI.DisabledScope(Recorder.Current.Frames.Count == 0))
                {
                    if (GUILayout.Button($"Save Last {Recorder.BufferSeconds:0} s"))
                        BlackboxMenu.SaveRecording();
                }

                if (GUILayout.Button(new GUIContent("Save Bug Bundle", "Recording, current state, logs, build details and a screenshot in one file (F8)")))
                    BugBundleWindow.SaveFromEditor();
            }

            using (new EditorGUI.DisabledScope(Application.isPlaying || LatestState == null))
            {
                if (GUILayout.Button("Play From Latest State"))
                    BlackboxMenu.PlayFromLatestState();
            }

            if (GUILayout.Button("Open Timeline"))
                BlackboxTimelineWindow.Open();
            if (GUILayout.Button("Compare Recordings"))
                BlackboxReportWindow.Open();
            using (new EditorGUI.DisabledScope(!Application.isPlaying || Branches.LastTwo() == null))
            {
                var tooltip = "Each load of a save state starts a branch. Compares the latest run with the one before it from the same state.";
                if (GUILayout.Button(new GUIContent("Compare Last Two Branches", tooltip)))
                    BlackboxReportWindow.CompareLastTwoBranches();
            }
            if (GUILayout.Button("Watches and Error Capture"))
                BlackboxWatchesWindow.Open();
            if (GUILayout.Button("Generate Test From Save State..."))
                TestGenerator.GenerateFromChosenState();
            if (GUILayout.Button("Open Captures Folder"))
                BlackboxMenu.OpenCapturesFolder();
        }

        private static void DrawFileNames()
        {
            EditorGUILayout.LabelField("File names", EditorStyles.boldLabel);
            var settings = BlackboxSettings.instance;
            var pattern = EditorGUILayout.TextField("Pattern", settings.FileNamePattern);
            if (pattern != settings.FileNamePattern)
                settings.FileNamePattern = pattern;

            var name = FileNames.Expand(pattern);
            Row("Next save state", FileNames.Unique(Blackbox.CaptureDirectory, name, ".snap") + ".snap");
            Row("Next recording", FileNames.Unique(Blackbox.CaptureDirectory, name, ".bbrec") + ".bbrec");
            EditorGUILayout.LabelField($"Tokens: {string.Join(" ", FileNames.TokenNames.Select(token => $"{{{token}}}"))}. Add your own with Blackbox.SetFileNameToken.",
                EditorStyles.wordWrappedMiniLabel);
        }

        private static string StateText()
        {
            if (!Application.isPlaying)
                return "Not in Play Mode";

            var state = Timeline.Active
                ? Timeline.Resimulating ? "Timeline: re-simulating" : $"Timeline: frame {Timeline.Frame}"
                : Recorder.Enabled ? "Recording" : "Playing, not recording";
            return EditorApplication.isPaused ? $"{state} (paused)" : state;
        }

        private static void Row(string label, string value) => EditorGUILayout.LabelField(label, value, EditorStyles.wordWrappedLabel);
    }
}
