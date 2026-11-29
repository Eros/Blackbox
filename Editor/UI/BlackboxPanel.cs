using System;
using System.Collections.Generic;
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
        private static readonly BlackboxPreset[] BuiltInPresets = { BlackboxPreset.Off, BlackboxPreset.SaveStatesOnly, BlackboxPreset.Lightweight, BlackboxPreset.Full };
        private static readonly BlackboxFeature[] AllFeatures = (BlackboxFeature[])Enum.GetValues(typeof(BlackboxFeature));

        private Vector2 _scroll;
        private string _latestStateOnDisk;
        private bool _showProjectDefaults;
        private string _newPresetName = string.Empty;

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
            DrawFeatures();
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

        private void DrawFeatures()
        {
            var user = BlackboxUserSettings.instance;
            var project = BlackboxSettings.instance;
            EditorGUILayout.LabelField("Features", EditorStyles.boldLabel);
            var active = EditorGUILayout.Toggle(new GUIContent("Blackbox on", "Off removes Blackbox's per-frame hooks, so it costs nothing (Ctrl+Alt+B)."), user.Active);
            if (active != user.Active)
                user.Active = active;

            using (new EditorGUI.DisabledScope(!user.Active))
            {
                var disabled = AllFeatures.Where(feature => !user.IsOn(feature)).Select(feature => feature.ToString()).ToList();
                var names = BuiltInPresets.Select(preset => ObjectNames.NicifyVariableName(preset.ToString()))
                    .Concat(project.Presets.Select(preset => preset.name)).Append("Custom").ToArray();
                var current = Array.FindIndex(BuiltInPresets, preset => SameSet(BlackboxUserSettings.DisabledIn(preset), disabled));
                if (current < 0)
                {
                    var custom = project.Presets.FindIndex(preset => SameSet(preset.disabledFeatures, disabled));
                    current = custom < 0 ? names.Length - 1 : BuiltInPresets.Length + custom;
                }

                var chosen = EditorGUILayout.Popup("Preset", current, names);
                if (chosen != current && chosen < BuiltInPresets.Length)
                    user.SetAll(BlackboxUserSettings.DisabledIn(BuiltInPresets[chosen]));
                else if (chosen != current && chosen < names.Length - 1)
                    user.SetAll(project.Presets[chosen - BuiltInPresets.Length].disabledFeatures);

                foreach (var feature in AllFeatures)
                {
                    var on = EditorGUILayout.Toggle(ObjectNames.NicifyVariableName(feature.ToString()), user.IsOn(feature));
                    if (on != user.IsOn(feature))
                        user.Set(feature, on);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(user.UsesOwn ? "Your own settings" : "Following the project defaults", EditorStyles.miniLabel);
                    using (new EditorGUI.DisabledScope(!user.UsesOwn))
                    {
                        if (GUILayout.Button("Use Project Defaults", EditorStyles.miniButton))
                            user.FollowProjectDefaults();
                    }
                }
            }

            var networkTip = "Which peers of a networked game capture. The game reports its role with Blackbox.SetNetworkSession. Shared with the team.";
            var network = (NetworkCaptureMode)EditorGUILayout.EnumPopup(new GUIContent("Network capture", networkTip), project.NetworkCaptureMode);
            if (network != project.NetworkCaptureMode)
                project.NetworkCaptureMode = network;

            _showProjectDefaults = EditorGUILayout.Foldout(_showProjectDefaults, "Project defaults and presets", true);
            if (_showProjectDefaults)
                DrawProjectDefaults(project, user);
        }

        private void DrawProjectDefaults(BlackboxSettings project, BlackboxUserSettings user)
        {
            EditorGUILayout.LabelField("Shared with the team through ProjectSettings. Developers who change their own switches stop following these.", EditorStyles.wordWrappedMiniLabel);
            foreach (var feature in AllFeatures)
            {
                var on = !project.DisabledFeatures.Contains(feature.ToString());
                if (EditorGUILayout.Toggle(ObjectNames.NicifyVariableName(feature.ToString()), on) == on)
                    continue;
                project.DisabledFeatures.Remove(feature.ToString());
                if (on)
                    project.DisabledFeatures.Add(feature.ToString());
                project.SaveAndApply();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _newPresetName = EditorGUILayout.TextField("Save my switches as", _newPresetName);
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_newPresetName)))
                {
                    if (GUILayout.Button("Save", EditorStyles.miniButton, GUILayout.Width(44f)))
                    {
                        project.Presets.RemoveAll(preset => preset.name == _newPresetName.Trim());
                        project.Presets.Add(new NamedPreset { name = _newPresetName.Trim(), disabledFeatures = AllFeatures.Where(feature => !user.IsOn(feature)).Select(feature => feature.ToString()).ToList() });
                        project.SaveAndApply();
                        _newPresetName = string.Empty;
                    }
                }
            }

            for (var i = 0; i < project.Presets.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(project.Presets[i].name);
                    if (!GUILayout.Button("Delete", EditorStyles.miniButton, GUILayout.Width(52f)))
                        continue;
                    project.Presets.RemoveAt(i);
                    project.SaveAndApply();
                    break;
                }
            }
        }

        private static bool SameSet(IEnumerable<string> a, IEnumerable<string> b) => new HashSet<string>(a).SetEquals(b);

        private void DrawActions()
        {
            EditorGUILayout.LabelField("Actions", EditorStyles.boldLabel);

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
            if (GUILayout.Button("Open Metrics"))
                BlackboxMetricsWindow.Open();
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

            var compress = EditorGUILayout.Toggle(new GUIContent("Compress saved files", "Gzip save states and recordings on disk. Both kinds of file load either way."), settings.CompressFiles);
            if (compress != settings.CompressFiles)
                settings.CompressFiles = compress;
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
