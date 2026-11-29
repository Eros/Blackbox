using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Replay;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox
{
    /// <summary>
    /// Conditions checked at the end of every recorded frame. When one becomes true it marks the recording and, as asked,
    /// saves the buffer or pauses, then waits out its cooldown so a condition that stays true does not fill the disk.
    /// </summary>
    public static class Watches
    {
        private const float InstanceRefreshSeconds = 0.5f;

        private static readonly List<ActiveWatch> FieldWatches = new();

        /// <summary>The recording saved most recently by a watch in this session, or null.</summary>
        public static string LastPath => State.LastPath;

        private static SessionState State => BlackboxSession.Current.WatchesState;

        /// <summary>Adds or replaces a watch from code. The condition is ordinary compiled code and runs every recorded frame.</summary>
        public static void Add(string name, Func<bool> condition, WatchAction action = WatchAction.Save, float cooldownSeconds = 5f)
        {
            Remove(name);
            State.CodeWatches.Add(new ActiveWatch(name, action, cooldownSeconds, () => condition() ? name : null));
        }

        public static void Remove(string name) => State.CodeWatches.RemoveAll(watch => watch.Name == name);

        // Field watches come from project settings and outlive play sessions; code watches register again each session.
        internal static void SetDefinitions(IEnumerable<WatchDefinition> definitions)
        {
            FieldWatches.Clear();
            foreach (var definition in definitions.Where(definition => definition.enabled))
            {
                var check = Compile(definition, out var problem);
                if (check == null)
                {
                    Debug.LogWarning($"Blackbox watch '{definition.name}' is off: {problem}");
                    continue;
                }

                var action = (definition.save ? WatchAction.Save : 0) | (definition.pause ? WatchAction.Pause : 0);
                FieldWatches.Add(new ActiveWatch(definition.name, action, definition.cooldownSeconds, check));
            }
        }

        internal static void AfterFrame()
        {
            if (!Features.IsEnabled(BlackboxFeature.Watches))
                return;
            var state = State;
            Check(state, state.CodeWatches);
            Check(state, FieldWatches);
        }

        private static void Check(SessionState state, List<ActiveWatch> watches)
        {
            var now = Time.unscaledTimeAsDouble;
            foreach (var watch in watches)
            {
                if (state.LastFired.TryGetValue(watch, out var lastFired) && now - lastFired < watch.Cooldown)
                    continue;

                string detail;
                try
                {
                    detail = watch.Check();
                }
                catch (Exception exception)
                {
                    detail = null;
                    Debug.LogWarning($"Blackbox watch '{watch.Name}' threw: {exception.Message}");
                    state.LastFired[watch] = now;
                }

                if (detail != null)
                    Fire(state, watch, detail, now);
            }
        }

        private static void Fire(SessionState state, ActiveWatch watch, string detail, double now)
        {
            state.LastFired[watch] = now;
            Recorder.AddMarker(MarkerKind.Mark, $"Watch '{watch.Name}': {detail}");
            if ((watch.Action & WatchAction.Save) != 0)
            {
                var label = new string(watch.Name.Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());
                var name = FileNames.Unique(Blackbox.CaptureDirectory, $"{FileNames.Expand(Blackbox.FileNamePattern)}-watch-{label}", ".bbrec");
                state.LastPath = Blackbox.SaveRecording(name);
            }

            Debug.Log($"Blackbox watch '{watch.Name}' fired: {detail}");
            if ((watch.Action & WatchAction.Pause) != 0)
                Debug.Break();
        }

        // The field is read through an accessor compiled once, not looked up by reflection every frame. Live instances are
        // found again every half second rather than every frame.
        private static Func<string> Compile(WatchDefinition definition, out string problem)
        {
            var type = string.IsNullOrEmpty(definition.componentType) ? null : TypeNames.Resolve(definition.componentType);
            if (type == null || !typeof(Component).IsAssignableFrom(type))
            {
                problem = $"component type '{definition.componentType}' was not found";
                return null;
            }

            var getter = CompileGetter(type, definition.field);
            if (getter == null)
            {
                problem = $"{type.Name} has no field or property '{definition.field}'";
                return null;
            }

            problem = null;
            var number = double.TryParse(definition.value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
            Object[] instances = Array.Empty<Object>();
            var refreshed = double.NegativeInfinity;
            return () =>
            {
                if (Time.unscaledTimeAsDouble - refreshed > InstanceRefreshSeconds)
                {
                    instances = Object.FindObjectsByType(type, FindObjectsSortMode.None);
                    refreshed = Time.unscaledTimeAsDouble;
                }

                foreach (var instance in instances)
                {
                    if (instance == null)
                        continue;
                    var current = getter(instance);
                    if (Matches(current, definition.comparison, number, definition.value))
                        return $"{type.Name}.{definition.field} is {Describe(current)} on {((Component)instance).gameObject.name}";
                }

                return null;
            };
        }

        internal static bool Matches(object value, WatchOperator comparison, double number, string text)
        {
            switch (comparison)
            {
                case WatchOperator.IsNull:
                    return value == null || value is Object unityObject && unityObject == null;
                case WatchOperator.NotFinite:
                    return Numbers(value).Any(component => double.IsNaN(component) || double.IsInfinity(component));
            }

            if (value is bool flag)
                value = flag ? 1.0 : 0.0;
            if (value is IConvertible && value is not string && value is not Enum && !double.IsNaN(number))
            {
                var current = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return comparison switch
                {
                    WatchOperator.Less => current < number,
                    WatchOperator.LessOrEqual => current <= number,
                    WatchOperator.Greater => current > number,
                    WatchOperator.GreaterOrEqual => current >= number,
                    WatchOperator.Equal => current == number,
                    WatchOperator.NotEqual => current != number,
                    _ => false,
                };
            }

            var equal = string.Equals(value?.ToString(), text, StringComparison.OrdinalIgnoreCase);
            return comparison == WatchOperator.Equal ? equal : comparison == WatchOperator.NotEqual && !equal;
        }

        private static IEnumerable<double> Numbers(object value) => value switch
        {
            float single => new double[] { single },
            double precise => new[] { precise },
            Vector2 vector => new double[] { vector.x, vector.y },
            Vector3 vector => new double[] { vector.x, vector.y, vector.z },
            Vector4 vector => new double[] { vector.x, vector.y, vector.z, vector.w },
            Quaternion rotation => new double[] { rotation.x, rotation.y, rotation.z, rotation.w },
            _ => Array.Empty<double>(),
        };

        private static string Describe(object value) => value switch
        {
            null => "null",
            float single => single.ToString("G6", CultureInfo.InvariantCulture),
            double precise => precise.ToString("G6", CultureInfo.InvariantCulture),
            Object unityObject when unityObject == null => "null",
            _ => value.ToString(),
        };

        internal static Func<object, object> CompileGetter(Type type, string memberName)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MemberInfo member = null;
            for (var current = type; current != null && member == null; current = current.BaseType)
                member = (MemberInfo)current.GetField(memberName, flags | BindingFlags.DeclaredOnly)
                         ?? current.GetProperty(memberName, flags | BindingFlags.DeclaredOnly);
            switch (member)
            {
                case null:
                    return null;
                case PropertyInfo { CanRead: false }:
                    return null;
            }

#if ENABLE_IL2CPP
            return member is FieldInfo field ? field.GetValue : ((PropertyInfo)member).GetValue;
#else
            var target = Expression.Parameter(typeof(object));
            var access = Expression.MakeMemberAccess(Expression.Convert(target, member.DeclaringType), member);
            return Expression.Lambda<Func<object, object>>(Expression.Convert(access, typeof(object)), target).Compile();
#endif
        }

        internal sealed class ActiveWatch
        {
            public ActiveWatch(string name, WatchAction action, float cooldown, Func<string> check)
            {
                Name = name;
                Action = action;
                Cooldown = cooldown;
                Check = check;
            }

            public string Name { get; }

            public WatchAction Action { get; }

            public float Cooldown { get; }

            public Func<string> Check { get; }
        }

        // Cooldowns are kept per session: unscaled time starts again from zero in each one.
        internal sealed class SessionState
        {
            public readonly List<ActiveWatch> CodeWatches = new();
            public readonly Dictionary<ActiveWatch, double> LastFired = new();
            public string LastPath;
        }
    }
}
