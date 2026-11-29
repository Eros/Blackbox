using System;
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
        [SerializeField] private bool _errorCaptureWarnings;
        [SerializeField] private bool _compressFiles;
        [SerializeField] private NetworkCaptureMode _networkCaptureMode;
        [SerializeField] private List<WatchDefinition> _watches = new();
        [SerializeField] private List<string> _disabledFeatures = new();
        [SerializeField] private List<NamedPreset> _presets = new();

        // Project defaults: the features a developer gets until they change their own.
        public List<string> DisabledFeatures => _disabledFeatures;

        // Presets saved by the team, next to the built-in ones.
        public List<NamedPreset> Presets => _presets;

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
            get => BlackboxUserSettings.instance.IsOn(BlackboxFeature.ErrorCapture);
            set => BlackboxUserSettings.instance.Set(BlackboxFeature.ErrorCapture, value);
        }

        public NetworkCaptureMode NetworkCaptureMode
        {
            get => _networkCaptureMode;
            set
            {
                _networkCaptureMode = value;
                SaveAndApply();
            }
        }

        public bool CompressFiles
        {
            get => _compressFiles;
            set
            {
                _compressFiles = value;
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
        internal static void Apply()
        {
            var settings = instance;
            Blackbox.FileNamePattern = settings._fileNamePattern;
            Blackbox.CompressFiles = settings._compressFiles;
            Blackbox.NetworkCaptureMode = settings._networkCaptureMode;
            Nerdova.Blackbox.ErrorCapture.IncludeWarnings = settings._errorCaptureWarnings;
            Watches.SetDefinitions(settings._watches);

            var user = BlackboxUserSettings.instance;
            foreach (BlackboxFeature feature in Enum.GetValues(typeof(BlackboxFeature)))
                Blackbox.SetEnabled(feature, user.IsOn(feature));
            Blackbox.Active = user.Active;
        }
    }

    [Serializable]
    internal sealed class NamedPreset
    {
        public string name;
        public List<string> disabledFeatures = new();
    }
}
