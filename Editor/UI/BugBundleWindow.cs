using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.Callbacks;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // Shows a bug bundle and opens what it holds: the recording in the Timeline, the state as a save state, or a comparison.
    internal sealed class BugBundleWindow : EditorWindow
    {
        private const string PendingRecordingKey = "Nerdova.Blackbox.PendingRecording";
        private static readonly Regex InfoField = new("\"(?<key>[^\"]+)\":\\s*\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"");

        [SerializeField] private string _bundlePath;
        [SerializeField] private string _folder;

        private readonly List<(string Key, string Value)> _info = new();
        private string _note;
        private string _log;
        private Texture2D _screenshot;
        private Vector2 _scroll;

        private string RecordingPath => Path.Combine(_folder, BugBundle.RecordingEntry);

        private string StatePath => Path.Combine(_folder, BugBundle.StateEntry);

        [MenuItem("Tools/Blackbox/Open Bug Bundle...", false, 30)]
        private static void OpenChosen()
        {
            var path = EditorUtility.OpenFilePanel("Open bug bundle", Blackbox.CaptureDirectory, BugBundle.Extension.TrimStart('.'));
            if (!string.IsNullOrEmpty(path))
                Open(path);
        }

        [MenuItem("Tools/Blackbox/Save Bug Bundle _F8", false, 31)]
        internal static void SaveFromEditor() => BugBundle.Save();

        [MenuItem("Tools/Blackbox/Save Bug Bundle _F8", true)]
        private static bool CanSaveFromEditor() => EditorApplication.isPlaying;

        [OnOpenAsset]
        private static bool OpenAsset(EntityId entityId, int line)
        {
            var path = AssetDatabase.GetAssetPath(entityId);
            if (!path.EndsWith(BugBundle.Extension, System.StringComparison.OrdinalIgnoreCase))
                return false;
            Open(Path.GetFullPath(path));
            return true;
        }

        internal static void Open(string bundlePath)
        {
            var window = GetWindow<BugBundleWindow>("Bug Bundle");
            window.Load(bundlePath);
        }

        [InitializeOnLoadMethod]
        private static void OpenPendingRecording() => EditorApplication.playModeStateChanged += change =>
        {
            var path = SessionState.GetString(PendingRecordingKey, string.Empty);
            if (change != PlayModeStateChange.EnteredPlayMode || path.Length == 0)
                return;
            SessionState.EraseString(PendingRecordingKey);
            EditorApplication.delayCall += () => BlackboxTimelineWindow.OpenRecording(path);
        };

        private void OnEnable()
        {
            if (!string.IsNullOrEmpty(_folder) && Directory.Exists(_folder))
                ReadContents();
        }

        private void OnDisable()
        {
            if (_screenshot != null)
                DestroyImmediate(_screenshot);
        }

        private void Load(string bundlePath)
        {
            _bundlePath = bundlePath;
            _folder = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? string.Empty, "Library", "Blackbox", "Bundles", Path.GetFileNameWithoutExtension(bundlePath));
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
            ZipFile.ExtractToDirectory(bundlePath, _folder);
            ReadContents();
        }

        private void ReadContents()
        {
            _info.Clear();
            var info = Path.Combine(_folder, BugBundle.InfoEntry);
            if (File.Exists(info))
                foreach (Match match in InfoField.Matches(File.ReadAllText(info)))
                    _info.Add((match.Groups["key"].Value, Regex.Unescape(match.Groups["value"].Value)));

            var note = Path.Combine(_folder, BugBundle.NoteEntry);
            _note = File.Exists(note) ? File.ReadAllText(note) : null;
            var log = Path.Combine(_folder, BugBundle.LogEntry);
            _log = File.Exists(log) ? File.ReadAllText(log) : string.Empty;

            if (_screenshot != null)
                DestroyImmediate(_screenshot);
            var screenshot = Path.Combine(_folder, BugBundle.ScreenshotEntry);
            _screenshot = null;
            if (File.Exists(screenshot))
            {
                _screenshot = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                _screenshot.LoadImage(File.ReadAllBytes(screenshot));
            }
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(_folder) || !Directory.Exists(_folder))
            {
                EditorGUILayout.HelpBox("Open a bug bundle from Tools > Blackbox > Open Bug Bundle, or double-click one in the Project window.", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.LabelField(Path.GetFileName(_bundlePath), EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(_note))
                EditorGUILayout.HelpBox(_note, MessageType.None);

            DrawActions();
            EditorGUILayout.Space();
            foreach (var (key, value) in _info)
                EditorGUILayout.LabelField(ObjectNames.NicifyVariableName(key), value);

            if (_screenshot != null)
            {
                EditorGUILayout.Space();
                var width = Mathf.Min(position.width - 24f, _screenshot.width);
                var rect = GUILayoutUtility.GetRect(width, width * _screenshot.height / _screenshot.width, GUILayout.ExpandWidth(false));
                GUI.DrawTexture(rect, _screenshot, ScaleMode.ScaleToFit);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Log", EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(_log, EditorStyles.wordWrappedMiniLabel, GUILayout.MinHeight(EditorStyles.wordWrappedMiniLabel.CalcHeight(new GUIContent(_log), position.width - 24f)));
            EditorGUILayout.EndScrollView();
        }

        private void DrawActions()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!File.Exists(RecordingPath)))
                {
                    if (GUILayout.Button(new GUIContent("Open in Timeline", "Enters Play Mode if needed, then loads the recording into the Timeline window.")))
                        OpenInTimeline();
                    if (GUILayout.Button("Compare With..."))
                        BlackboxReportWindow.OpenWith(RecordingPath);
                }

                using (new EditorGUI.DisabledScope(!File.Exists(StatePath)))
                {
                    if (GUILayout.Button(new GUIContent("Play From State", "Copies the bundle's state into Captures and loads it, entering Play Mode if needed.")))
                        PlayFromState();
                }

                if (GUILayout.Button("Show Files"))
                    EditorUtility.RevealInFinder(Directory.GetFiles(_folder).FirstOrDefault() ?? _folder);
            }
        }

        private void OpenInTimeline()
        {
            if (EditorApplication.isPlaying)
            {
                BlackboxTimelineWindow.OpenRecording(RecordingPath);
                return;
            }

            SessionState.SetString(PendingRecordingKey, RecordingPath);
            EditorApplication.EnterPlaymode();
        }

        private void PlayFromState()
        {
            var name = Path.GetFileNameWithoutExtension(_bundlePath) + "-state";
            Directory.CreateDirectory(Blackbox.CaptureDirectory);
            File.Copy(StatePath, Path.Combine(Blackbox.CaptureDirectory, name + ".snap"), true);
            BlackboxMenu.PlayFromState(name);
        }
    }

    // Lets bug bundles live in the project, so double-clicking one opens it.
    [ScriptedImporter(1, "bbbundle")]
    internal sealed class BugBundleImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext context)
        {
            var asset = new TextAsset($"Blackbox bug bundle, {new FileInfo(context.assetPath).Length / 1024} KB. Double-click to open.");
            context.AddObjectToAsset("bundle", asset);
            context.SetMainObject(asset);
        }
    }
}
