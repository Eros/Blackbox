using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.Settings
{
    // Each developer's own switches, saved in UserSettings so one person turning things off does not change it for the
    // team. Until someone changes a feature, they follow the project defaults in BlackboxSettings.
    [FilePath("UserSettings/BlackboxUserSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class BlackboxUserSettings : ScriptableSingleton<BlackboxUserSettings>
    {
        [SerializeField] private bool _active = true;
        [SerializeField] private bool _useOwn;
        [SerializeField] private List<string> _disabledFeatures = new();

        public bool Active
        {
            get => _active;
            set
            {
                _active = value;
                SaveAndApply();
            }
        }

        public bool UsesOwn => _useOwn;

        public bool IsOn(BlackboxFeature feature) =>
            !(_useOwn ? _disabledFeatures : BlackboxSettings.instance.DisabledFeatures).Contains(feature.ToString());

        public void Set(BlackboxFeature feature, bool enabled)
        {
            Own();
            _disabledFeatures.Remove(feature.ToString());
            if (!enabled)
                _disabledFeatures.Add(feature.ToString());
            SaveAndApply();
        }

        public void SetAll(IEnumerable<string> disabledFeatures)
        {
            Own();
            _disabledFeatures = new List<string>(disabledFeatures);
            SaveAndApply();
        }

        public void FollowProjectDefaults()
        {
            _useOwn = false;
            SaveAndApply();
        }

        private void Own()
        {
            if (_useOwn)
                return;
            _disabledFeatures = new List<string>(BlackboxSettings.instance.DisabledFeatures);
            _useOwn = true;
        }

        private void SaveAndApply()
        {
            Save(true);
            BlackboxSettings.Apply();
        }

        // The names of every feature a preset switches off.
        public static IEnumerable<string> DisabledIn(BlackboxPreset preset)
        {
            var flags = Core.Features.Preset(preset);
            foreach (BlackboxFeature feature in Enum.GetValues(typeof(BlackboxFeature)))
                if (!flags[(int)feature])
                    yield return feature.ToString();
        }
    }
}
