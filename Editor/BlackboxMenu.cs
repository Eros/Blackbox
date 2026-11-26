using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor
{
    // Hotkeys are rebindable in Edit > Shortcuts under Main Menu/Tools/Blackbox.
    internal static class BlackboxMenu
    {
        const string Root = "Tools/Blackbox/";
        const string SaveStateItem = Root + "Save State _F5";
        const string LoadStateItem = Root + "Load Latest State _F9";
        const string PlayFromStateItem = Root + "Play From Latest State";
        const string PlayFromStateKey = "Nerdova.Blackbox.PlayFromState";

        [MenuItem(SaveStateItem, false, 0)]
        internal static void SaveState() => Blackbox.SaveState();

        [MenuItem(SaveStateItem, true)]
        static bool CanSaveState() => EditorApplication.isPlaying;

        [MenuItem(LoadStateItem, false, 1)]
        internal static void LoadLatestState() => Blackbox.LoadState(LatestStateName(), EditorApplication.isPaused);

        [MenuItem(LoadStateItem, true)]
        static bool CanLoadLatestState() => EditorApplication.isPlaying && LatestStateName() != null;

        [MenuItem(PlayFromStateItem, false, 2)]
        internal static void PlayFromLatestState() => PlayFromState(LatestStateName());

        // Loads a save state from Captures, entering Play Mode first when needed.
        internal static void PlayFromState(string name)
        {
            if (EditorApplication.isPlaying)
            {
                Blackbox.LoadState(name);
                return;
            }

            SessionState.SetString(PlayFromStateKey, name);
            EditorApplication.EnterPlaymode();
        }

        [MenuItem(PlayFromStateItem, true)]
        static bool CanPlayFromLatestState() => !EditorApplication.isPlaying && LatestStateName() != null;

        [InitializeOnLoadMethod]
        static void LoadStateOnEnteringPlayMode() => EditorApplication.playModeStateChanged += change =>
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

        internal static void SaveRecording() =>
            Debug.Log($"Blackbox saved the recording to {Blackbox.SaveRecording()}");

        [MenuItem(Root + "Add SnapshotId to All Prefabs", false, 40)]
        static void AddSnapshotIdToAllPrefabs() => SnapshotIdAssigner.AssignAllPrefabs();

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
