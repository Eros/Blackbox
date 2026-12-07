using System.IO;
using System.Linq;
using Nerdova.Blackbox.Editor.SnapshotIds;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // Hotkeys are rebindable in Edit > Shortcuts under Main Menu/Tools/Blackbox.
    internal static class BlackboxMenu
    {
        private const string Root = "Tools/Blackbox/";
        private const string SaveStateItem = Root + "Save State _F5";
        private const string LoadStateItem = Root + "Load Latest State _F9";
        private const string PlayFromStateItem = Root + "Play From Latest State";
        private const string PlayFromStateKey = "Nerdova.Blackbox.PlayFromState";

        [MenuItem(SaveStateItem, false, 0)]
        internal static void SaveState() => Blackbox.SaveState();

        [MenuItem(SaveStateItem, true)]
        private static bool CanSaveState() => EditorApplication.isPlaying;

        [MenuItem(LoadStateItem, false, 1)]
        internal static void LoadLatestState() => Blackbox.LoadState(LatestStateName(), true);

        [MenuItem(LoadStateItem, true)]
        private static bool CanLoadLatestState() => EditorApplication.isPlaying && LatestStateName() != null;

        [MenuItem(PlayFromStateItem, false, 2)]
        internal static void PlayFromLatestState() => PlayFromState(LatestStateName());

        internal static void PlayFromState(string name)
        {
            if (EditorApplication.isPlaying)
            {
                Blackbox.LoadState(name);
                return;
            }

            QueueStateForPlayMode(name);
            EditorApplication.EnterPlaymode();
        }

        // Split out of PlayFromState for testing: MenuCommandTests queues a state, then enters play mode itself.
        internal static void QueueStateForPlayMode(string name) => SessionState.SetString(PlayFromStateKey, name);

        [MenuItem(PlayFromStateItem, true)]
        private static bool CanPlayFromLatestState() => !EditorApplication.isPlaying && LatestStateName() != null;

        [InitializeOnLoadMethod]
        private static void LoadStateOnEnteringPlayMode() => EditorApplication.playModeStateChanged += change =>
        {
            var name = SessionState.GetString(PlayFromStateKey, string.Empty);
            if (change != PlayModeStateChange.EnteredPlayMode || name.Length == 0)
                return;
            SessionState.EraseString(PlayFromStateKey);
            Blackbox.LoadStateAfterFirstFrame(name);
        };

        [MenuItem(Root + "Open Captures Folder", false, 20)]
        internal static void OpenCapturesFolder()
        {
            Directory.CreateDirectory(Blackbox.CaptureDirectory);
            EditorUtility.RevealInFinder(Blackbox.CaptureDirectory);
        }

        [MenuItem(Root + "Export Save State As JSON...", false, 21)]
        private static void ExportStateAsJson()
        {
            var path = EditorUtility.OpenFilePanel("Export save state as JSON", Blackbox.CaptureDirectory, "snap");
            if (!string.IsNullOrEmpty(path))
                WriteJson(Snapshot.Load(path), Path.ChangeExtension(path, ".json"));
        }

        // reveal exists for testing: MenuCommandTests passes false so a test run does not open Explorer.
        internal static void WriteJson(Snapshot snapshot, string path, bool reveal = true)
        {
            File.WriteAllText(path, snapshot.ToJson());
            Debug.Log($"Blackbox wrote {path}");
            if (reveal)
                EditorUtility.RevealInFinder(path);
        }

        internal static void SaveRecording()
        {
            if (Blackbox.SaveRecording() is { } path)
                Debug.Log($"Blackbox saved the recording to {path}");
        }

        [MenuItem(Root + "Add SnapshotId to All Prefabs", false, 40)]
        private static void AddSnapshotIdToAllPrefabs() => SnapshotIdAssigner.AssignAllPrefabs();

        internal static string LatestStateName()
        {
            if (Blackbox.LastStateName != null)
                return Blackbox.LastStateName;

            var directory = new DirectoryInfo(Blackbox.CaptureDirectory);
            return directory.Exists
                ? directory.GetFiles("*.snap").OrderByDescending(file => file.LastWriteTimeUtc).Select(file => Path.GetFileNameWithoutExtension(file.Name)).FirstOrDefault()
                : null;
        }
    }
}
