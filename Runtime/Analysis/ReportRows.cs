using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Analysis
{
    internal enum IssueSeverity
    {
        High,
        Medium,
        Low,
    }

    internal sealed class MetricRow
    {
        public MetricRow(string name, string a, string b, string change, bool flagged, double valueA, double valueB, string unit)
        {
            Name = name;
            A = a;
            B = b;
            Change = change;
            Flagged = flagged;
            ValueA = valueA;
            ValueB = valueB;
            Unit = unit;
        }

        public string Name { get; }

        public double ValueA { get; }

        public double ValueB { get; }

        public string Unit { get; }

        public string A { get; }

        public string B { get; }

        public string Change { get; }

        public bool Flagged { get; }
    }

    // A metric over aligned time for both recordings, thinned for drawing and export. X is seconds, Y is the value.
    internal sealed class MetricSeries
    {
        public MetricSeries(string name, string unit, List<Vector2> a, List<Vector2> b)
        {
            Name = name;
            Unit = unit;
            A = a;
            B = b;
        }

        public string Name { get; }

        public string Unit { get; }

        public List<Vector2> A { get; }

        public List<Vector2> B { get; }
    }

    internal sealed class ReportIssue
    {
        public ReportIssue(IssueSeverity severity, string title, string detail, string source)
        {
            Severity = severity;
            Title = title;
            Detail = detail;
            Source = source;
        }

        public IssueSeverity Severity { get; }

        public string Title { get; }

        public string Detail { get; }

        // Where the difference probably came from: the frame, object, script or event closest to its start.
        public string Source { get; }
    }

    internal sealed class FieldChange
    {
        public FieldChange(string objectName, string component, string field, string a, string b, double time)
        {
            ObjectName = objectName;
            Component = component;
            Field = field;
            A = a;
            B = b;
            Time = time;
        }

        public string ObjectName { get; }

        public string Component { get; }

        public string Field { get; }

        public string A { get; }

        public string B { get; }

        // Aligned seconds of the first compared keyframe where the values differ.
        public double Time { get; }
    }
}
