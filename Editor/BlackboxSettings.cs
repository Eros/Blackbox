using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor
{
    // Project-wide settings, saved in ProjectSettings so the whole team shares them.
    // shortcut: builds keep Blackbox.FileNamePattern's default unless game code sets it; bake these settings into builds
    // with build capture (milestone 4).
    [FilePath("ProjectSettings/BlackboxSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class BlackboxSettings : ScriptableSingleton<BlackboxSettings>
    {
        [SerializeField] private string _fileNamePattern = FileNames.DefaultPattern;

        public string FileNamePattern
        {
            get => _fileNamePattern;
            set
            {
                _fileNamePattern = value;
                Save(true);
                Apply();
            }
        }

        [InitializeOnLoadMethod]
        private static void Apply() => Blackbox.FileNamePattern = instance._fileNamePattern;
    }
}
