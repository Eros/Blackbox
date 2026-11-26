using System.Linq;
using UnityEngine;

namespace Nerdova.Blackbox.Analysis
{
    internal readonly struct FlatValue
    {
        public FlatValue(Hash128 objectKey, string objectName, string component, string field, string text, float[] numbers, bool isNull)
        {
            ObjectKey = objectKey;
            ObjectName = objectName;
            Component = component;
            Field = field;
            Text = text;
            Numbers = numbers;
            IsNull = isNull;
        }

        public Hash128 ObjectKey { get; }

        public string ObjectName { get; }

        // Node path and component, such as "Arm#0/Walker".
        public string Component { get; }

        public string Field { get; }

        public string Text { get; }

        // Set for floating-point values, so they compare within a tolerance and NaN can be spotted.
        public float[] Numbers { get; }

        public bool IsNull { get; }

        public bool IsNotFinite => Numbers != null && Numbers.Any(number => float.IsNaN(number) || float.IsInfinity(number));
    }
}
