using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Nerdova.Blackbox
{
    internal readonly struct ValueDifference
    {
        public ValueDifference(string objectName, string field, string expected, string actual)
        {
            ObjectName = objectName;
            Field = field;
            Expected = expected;
            Actual = actual;
        }

        public string ObjectName { get; }

        // Component and field, such as "Walker.hits".
        public string Field { get; }

        public string Expected { get; }

        public string Actual { get; }

        public override string ToString() => Field.Length == 0 ? $"{ObjectName}: {Actual}" : $"{ObjectName} {Field}: expected {Expected}, was {Actual}";
    }

    internal static class SnapshotDiff
    {
        // Floating-point values match within a tolerance relative to their size, so tiny physics noise is not a difference.
        public static bool Same(FlatValue a, FlatValue b, float tolerance)
        {
            if (a.Text == b.Text)
                return true;
            if (a.Numbers == null || b.Numbers == null || a.Numbers.Length != b.Numbers.Length)
                return false;
            for (var i = 0; i < a.Numbers.Length; i++)
            {
                if (!(Math.Abs(a.Numbers[i] - b.Numbers[i]) <= tolerance * Math.Max(1f, Math.Abs(a.Numbers[i]))))
                    return false;
            }

            return true;
        }

        // Every value in the expected capture must match; objects only in the actual one are ignored, so test scaffolding
        // and unrelated objects do not fail a comparison.
        public static List<ValueDifference> Differences(Snapshot expected, Snapshot actual, float tolerance)
        {
            var expectedValues = SnapshotFlattener.Flatten(expected);
            var actualValues = SnapshotFlattener.Flatten(actual);
            var liveObjects = new HashSet<Hash128>(actualValues.Values.Select(value => value.ObjectKey));
            var differences = new List<ValueDifference>();
            foreach (var missing in expectedValues.Values.Where(value => !liveObjects.Contains(value.ObjectKey)).Select(value => value.ObjectName).Distinct())
                differences.Add(new ValueDifference(missing, string.Empty, "present", "missing"));

            foreach (var (key, value) in expectedValues)
            {
                if (!liveObjects.Contains(value.ObjectKey))
                    continue;
                if (!actualValues.TryGetValue(key, out var live))
                    differences.Add(new ValueDifference(value.ObjectName, $"{value.Component}.{value.Field}", value.Text, "missing"));
                else if (!Same(value, live, tolerance))
                    differences.Add(new ValueDifference(value.ObjectName, $"{value.Component}.{value.Field}", value.Text, live.Text));
            }

            return differences;
        }
    }
}
