using UnityEditor;
using UnityEditor.Toolbars;

namespace Nerdova.Blackbox.Editor.UI
{
    internal static class BlackboxToolbar
    {
        [MainToolbarElement("Blackbox/Save State", defaultDockPosition = MainToolbarDockPosition.Middle)]
        private static MainToolbarElement SaveStateButton() =>
            new MainToolbarButton(new MainToolbarContent("Save State", "Capture a Blackbox save state (Play Mode only)"), () =>
            {
                if (EditorApplication.isPlaying)
                    BlackboxMenu.SaveState();
            });
    }
}
