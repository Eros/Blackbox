using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Nerdova.Blackbox.Analysis
{
    // Numbers read from flattened values, one sample per keyframe, for value graphs.
    internal static class ValueSeries
    {
        // A sharp change is a step of at least this share of the series' range and this many times its median step, so a
        // steady drain sampled a few times does not count.
        private const float SharpShare = 0.25f;
        private const float SharpFactor = 4f;

        // Floats and vectors give the chosen component; integers and booleans (as 0 or 1) give themselves.
        public static bool TryNumber(FlatValue value, int component, out float number)
        {
            if (value.Numbers != null)
            {
                var inRange = component >= 0 && component < value.Numbers.Length;
                number = inRange ? value.Numbers[component] : float.NaN;
                return inRange;
            }

            if (bool.TryParse(value.Text, out var flag))
            {
                number = flag ? 1f : 0f;
                return true;
            }

            return float.TryParse(value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        public static (float Min, float Max, int SharpChangeFrame) Summarize(IReadOnlyList<(int Frame, float Value)> samples)
        {
            var min = float.PositiveInfinity;
            var max = float.NegativeInfinity;
            foreach (var (_, value) in samples)
            {
                if (float.IsNaN(value))
                    continue;
                if (value < min)
                    min = value;
                if (value > max)
                    max = value;
            }

            var range = max - min;
            if (!(range > 0f) || float.IsInfinity(range))
                return (min, max, -1);

            var steps = new List<(int Frame, float Size)>();
            var previous = float.NaN;
            foreach (var (frame, value) in samples)
            {
                if (float.IsNaN(value) || float.IsInfinity(value))
                    continue;
                if (!float.IsNaN(previous))
                    steps.Add((frame, Math.Abs(value - previous)));
                previous = value;
            }

            var sizes = steps.Select(step => step.Size).OrderBy(size => size).ToList();
            var typical = sizes[(sizes.Count - 1) / 2];
            foreach (var (frame, size) in steps)
                if (size >= range * SharpShare && size >= typical * SharpFactor)
                    return (min, max, frame);
            return (min, max, -1);
        }
    }
}
