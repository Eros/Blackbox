using System.Collections.Generic;
using Nerdova.Blackbox.Core;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.Settings
{
    // Project-wide settings, saved in ProjectSettings so the whole team shares them.
    // shortcut: builds keep the runtime defaults (file name pattern, error capture, no field watches) unless game code
    // sets them; bake these settings into development builds if testers need them.
    [FilePath("ProjectSettings/BlackboxSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class BlackboxSettings : ScriptableSingleton<BlackboxSettings>
    {
        [SerializeField] private string _fileNamePattern = FileNames.DefaultPattern;
        [SerializeField] private bool _errorCapture = true;
        [SerializeField] private bool _errorCaptureWarnings;
        [SerializeField] private List<WatchDefinition> _watches = new();

        public string FileNamePattern
        {
            get => _fileNamePattern;
            set
            {
                _fileNamePattern = value;
                SaveAndApply();
            }
        }

        public bool ErrorCapture
        {
            get => _errorCapture;
            set
            {
                _errorCapture = value;
                SaveAndApply();
            }
        }

        public bool ErrorCaptureWarnings
        {
            get => _errorCaptureWarnings;
            set
            {
                _errorCaptureWarnings = value;
                SaveAndApply();
            }
        }

        // Edited in place by the Watches window, which calls SaveAndApply after each change.
        public List<WatchDefinition> WatchDefinitions => _watches;

        public void SaveAndApply()
        {
            Save(true);
            Apply();
        }

        [InitializeOnLoadMethod]
        private static void Apply()
        {
            var settings = instance;
            Blackbox.FileNamePattern = settings._fileNamePattern;
            Nerdova.Blackbox.ErrorCapture.Enabled = settings._errorCapture;
            Nerdova.Blackbox.ErrorCapture.IncludeWarnings = settings._errorCaptureWarnings;
            Watches.SetDefinitions(settings._watches);
        }
    }
}
