using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Editor.Settings;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // Edits error capture and the field watches stored in project settings. Changes apply at once, also in Play Mode.
    internal sealed class BlackboxWatchesWindow : EditorWindow
    {
        private static readonly string[] OperatorLabels = { "<", "<=", ">", ">=", "==", "!=", "is NaN or infinite", "is null" };
        private static readonly Dictionary<Type, string[]> MembersByType = new();
        private static Type[] _componentTypes;
        private static string[] _componentLabels;

        private Vector2 _scroll;

        [MenuItem("Window/Blackbox/Watches")]
        [MenuItem("Tools/Blackbox/Watches", false, 14)]
        internal static void Open() => GetWindow<BlackboxWatchesWindow>("Blackbox Watches");

        private void OnGUI()
        {
            var settings = BlackboxSettings.instance;
            EditorGUILayout.LabelField("Error capture", EditorStyles.boldLabel);
            var capture = EditorGUILayout.Toggle(new GUIContent("Save on errors", "Saves the recorder's buffer when an exception or error is logged; once per distinct stack trace."), settings.ErrorCapture);
            if (capture != settings.ErrorCapture)
                settings.ErrorCapture = capture;
            using (new EditorGUI.DisabledScope(!settings.ErrorCapture))
            {
                var warnings = EditorGUILayout.Toggle("Also on warnings", settings.ErrorCaptureWarnings);
                if (warnings != settings.ErrorCaptureWarnings)
                    settings.ErrorCaptureWarnings = warnings;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Watches", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Checked at the end of every recorded frame on every live component of the type. Watches from code: Watches.Add.", EditorStyles.wordWrappedMiniLabel);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            var watches = settings.WatchDefinitions;
            for (var i = 0; i < watches.Count; i++)
            {
                EditorGUI.BeginChangeCheck();
                var remove = DrawWatch(watches[i]);
                if (remove)
                    watches.RemoveAt(i--);
                if (EditorGUI.EndChangeCheck() || remove)
                    settings.SaveAndApply();
            }

            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("Add Watch"))
            {
                watches.Add(new WatchDefinition());
                settings.SaveAndApply();
            }
        }

        private static bool DrawWatch(WatchDefinition watch)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    watch.enabled = EditorGUILayout.Toggle(watch.enabled, GUILayout.Width(16f));
                    watch.name = EditorGUILayout.TextField(watch.name);
                    if (GUILayout.Button("Remove", GUILayout.Width(64f)))
                        return true;
                }

                var types = ComponentTypes();
                var typeIndex = Array.FindIndex(types, type => TypeNames.Of(type) == watch.componentType);
                var newIndex = EditorGUILayout.Popup("Component", typeIndex, _componentLabels);
                if (newIndex != typeIndex && newIndex >= 0)
                {
                    watch.componentType = TypeNames.Of(types[newIndex]);
                    watch.field = null;
                }

                if (newIndex >= 0)
                {
                    var members = MembersOf(types[newIndex]);
                    var memberIndex = Array.IndexOf(members, watch.field);
                    var chosen = EditorGUILayout.Popup("Field", memberIndex, members);
                    if (chosen >= 0)
                        watch.field = members[chosen];
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    watch.comparison = (WatchOperator)EditorGUILayout.Popup("Condition", (int)watch.comparison, OperatorLabels);
                    if (watch.comparison is not (WatchOperator.NotFinite or WatchOperator.IsNull))
                        watch.value = EditorGUILayout.TextField(watch.value, GUILayout.Width(90f));
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    watch.save = GUILayout.Toggle(watch.save, "Save buffer", GUILayout.Width(90f));
                    watch.pause = GUILayout.Toggle(watch.pause, "Pause", GUILayout.Width(60f));
                    EditorGUIUtility.labelWidth = 70f;
                    watch.cooldownSeconds = Mathf.Max(0f, EditorGUILayout.FloatField("Cooldown s", watch.cooldownSeconds));
                    EditorGUIUtility.labelWidth = 0f;
                }
            }

            return false;
        }

        private static Type[] ComponentTypes()
        {
            if (_componentTypes != null)
                return _componentTypes;
            _componentTypes = TypeCache.GetTypesDerivedFrom<MonoBehaviour>()
                .Where(type => !type.IsAbstract && !type.IsGenericType && !ManagedTypes.IsEngineAssembly(type.Assembly))
                .OrderBy(type => type.Name)
                .ToArray();
            _componentLabels = _componentTypes.Select(type => string.IsNullOrEmpty(type.Namespace) ? type.Name : $"{type.Name}  ({type.Namespace})").ToArray();
            return _componentTypes;
        }

        private static string[] MembersOf(Type type)
        {
            if (MembersByType.TryGetValue(type, out var members))
                return members;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var names = new List<string>();
            for (var current = type; current != null && current != typeof(MonoBehaviour); current = current.BaseType)
            {
                names.AddRange(current.GetFields(flags).Where(field => !field.Name.Contains('<')).Select(field => field.Name));
                names.AddRange(current.GetProperties(flags).Where(property => property.CanRead && property.GetIndexParameters().Length == 0).Select(property => property.Name));
            }

            return MembersByType[type] = names.Distinct().OrderBy(name => name.TrimStart('_')).ToArray();
        }
    }
}
