using System;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Nerdova.Blackbox.Editor
{
    // Hotkeys are rebindable in Edit > Shortcuts under Main Menu/Tools/Blackbox.
    internal static class BlackboxMenu
    {
        const string Root = "Tools/Blackbox/";
        const string SaveStateItem = Root + "Save State _F5";
        const string LoadStateItem = Root + "Load Latest State _F9";

        [MenuItem(SaveStateItem, false, 0)]
        static void SaveState() => Blackbox.SaveState(DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));

        [MenuItem(SaveStateItem, true)]
        static bool CanSaveState() => EditorApplication.isPlaying;

        [MenuItem(LoadStateItem, false, 1)]
        static void LoadLatestState() => Blackbox.LoadState(LatestStateName(), EditorApplication.isPaused);

        [MenuItem(LoadStateItem, true)]
        static bool CanLoadLatestState() => EditorApplication.isPlaying && LatestStateName() != null;

        [MenuItem(Root + "Open Captures Folder", false, 20)]
        static void OpenCapturesFolder()
        {
            Directory.CreateDirectory(Blackbox.CaptureDirectory);
            EditorUtility.RevealInFinder(Blackbox.CaptureDirectory);
        }

        [MenuItem(Root + "Add SnapshotId to All Prefabs", false, 40)]
        static void AddSnapshotIdToAllPrefabs() => SnapshotIdAssigner.AssignAllPrefabs();

        static string LatestStateName()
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
