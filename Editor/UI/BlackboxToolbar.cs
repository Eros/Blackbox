using System;
using System.Linq;
using System.Reflection;
using Nerdova.Blackbox.Editor.Settings;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;

namespace Nerdova.Blackbox.Editor.UI
{
    internal static class BlackboxToolbar
    {
        private const string SaveStatePath = "Blackbox/Save State";
        private const string SwitchPath = "Blackbox/On or Off";
        // Bumped when a button is added, so the new one is shown once too.
        private const string ShownOncePreference = "Nerdova.Blackbox.ToolbarShownOnce.2";

        private static double _nextRefresh;

        [MainToolbarElement(SaveStatePath, defaultDockPosition = MainToolbarDockPosition.Middle)]
        private static MainToolbarElement SaveStateButton() =>
            new MainToolbarButton(new MainToolbarContent("Save State", "Capture a Blackbox save state (Play Mode only)"), () =>
            {
                if (EditorApplication.isPlaying)
                    BlackboxMenu.SaveState();
            });

        [MainToolbarElement(SwitchPath, defaultDockPosition = MainToolbarDockPosition.Middle)]
        private static MainToolbarElement Switch() =>
            new MainToolbarButton(new MainToolbarContent(Blackbox.Active ? "Blackbox On" : "Blackbox Off", Summary()), Toggle);

        [MenuItem("Tools/Blackbox/Turn Blackbox On or Off %&b", false, 40)]
        private static void Toggle()
        {
            BlackboxUserSettings.instance.Active = !Blackbox.Active;
            MainToolbar.Refresh(SwitchPath);
        }

        private static string Summary()
        {
            if (!Blackbox.Active)
                return "Blackbox is off and costs nothing. Click to turn it on (Ctrl+Alt+B).";
            var on = ((BlackboxFeature[])Enum.GetValues(typeof(BlackboxFeature))).Where(Blackbox.IsEnabled).Select(feature => ObjectNames.NicifyVariableName(feature.ToString()));
            var cost = EditorApplication.isPlaying ? $"\nRecorder: {Recorder.AverageCostMs:0.00} ms per frame, keyframe {Recorder.LastKeyframeMs:0.0} ms" : string.Empty;
            return $"On: {string.Join(", ", on)}{cost}\nClick to turn Blackbox off (Ctrl+Alt+B).";
        }

        // Keeps the tooltip's cost current while playing, without rebuilding the toolbar every frame.
        [InitializeOnLoadMethod]
        private static void RefreshWhilePlaying() => EditorApplication.update += () =>
        {
            if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < _nextRefresh)
                return;
            _nextRefresh = EditorApplication.timeSinceStartup + 1.0;
            MainToolbar.Refresh(SwitchPath);
        };

        // Unity 6.3+ hides custom toolbar elements until the user turns them on, and has no public way to change that.
        // Blackbox's buttons are shown once per user; after that, hiding them from the toolbar menu sticks.
        // shortcut: MainToolbar.TryGetOverlay is internal; if a Unity version renames it the buttons just stay hidden.
        [InitializeOnLoadMethod]
        private static void ShowOnce()
        {
            if (EditorPrefs.GetBool(ShownOncePreference))
                return;
            EditorApplication.delayCall += () =>
            {
                var tryGetOverlay = typeof(MainToolbarElement).Assembly.GetType("UnityEditor.Toolbars.MainToolbar")
                    ?.GetMethod("TryGetOverlay", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (tryGetOverlay == null)
                    return;
                foreach (var path in new[] { SaveStatePath, SwitchPath })
                {
                    var arguments = new object[] { path, null };
                    if (tryGetOverlay.Invoke(null, arguments) is true && arguments[1] is Overlay overlay)
                        overlay.displayed = true;
                }

                EditorPrefs.SetBool(ShownOncePreference, true);
            };
        }
    }
}
