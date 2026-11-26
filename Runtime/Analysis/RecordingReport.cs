using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Nerdova.Blackbox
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

    // What changed between two recordings: metrics side by side, plain-language notes, ranked issues and a field diff.
    internal sealed class RecordingReport
    {
        public string NameA { get; set; }

        public string NameB { get; set; }

        public string Alignment { get; set; }

        public DateTime Created { get; } = DateTime.Now;

        public List<MetricRow> Metrics { get; } = new();

        public List<MetricSeries> Series { get; } = new();

        // Frame-time counts per bin of BinWidth milliseconds, from every frame; the last bin also holds anything longer.
        public (float BinWidth, int[] A, int[] B) FrameTimeHistogram { get; set; }

        public List<string> Notes { get; } = new();

        public List<ReportIssue> Issues { get; } = new();

        public List<FieldChange> Changes { get; } = new();

        // Field changes beyond those listed in Changes.
        public int MoreChanges { get; set; }

        public string IssueCounts
        {
            get
            {
                if (Issues.Count == 0)
                    return "No possible issues";
                var counts = Enum.GetValues(typeof(IssueSeverity)).Cast<IssueSeverity>()
                    .Select(severity => (Severity: severity, Count: Issues.Count(issue => issue.Severity == severity)))
                    .Where(pair => pair.Count > 0)
                    .Select(pair => $"{pair.Count} {SeverityLabel(pair.Severity).ToLowerInvariant()}");
                return $"{Issues.Count} possible issue{(Issues.Count == 1 ? string.Empty : "s")}: {string.Join(", ", counts)}";
            }
        }

        public string ToMarkdown()
        {
            var text = new StringBuilder();
            text.AppendLine($"# Blackbox report: `{Code(NameA)}` vs `{Code(NameB)}`");
            text.AppendLine();
            var icons = string.Join(" · ", Enum.GetValues(typeof(IssueSeverity)).Cast<IssueSeverity>()
                .Select(severity => $"{Icon(severity)} {Issues.Count(issue => issue.Severity == severity)} {SeverityLabel(severity).ToLowerInvariant()}"));
            text.AppendLine($"> **{(Issues.Count == 0 ? "No possible issues" : $"{Issues.Count} possible issue{(Issues.Count == 1 ? string.Empty : "s")}")}** · {icons}  ");
            text.AppendLine($"> Aligned {Escape(Alignment)} · created {Created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
            text.AppendLine();

            text.AppendLine("## Summary");
            text.AppendLine();
            foreach (var note in Notes)
                text.AppendLine($"- {Escape(note)}");
            text.AppendLine();

            text.AppendLine("## Possible issues");
            text.AppendLine();
            if (Issues.Count == 0)
            {
                text.AppendLine("Nothing looks wrong in B compared with A.");
                text.AppendLine();
            }
            else
            {
                text.AppendLine("| | Severity | Issue |");
                text.AppendLine("|---|---|---|");
                foreach (var issue in Issues)
                    text.AppendLine($"| {Icon(issue.Severity)} | {SeverityLabel(issue.Severity)} | {Cell(issue.Title)} |");
                text.AppendLine();

                foreach (var issue in Issues)
                {
                    text.AppendLine($"### {Icon(issue.Severity)} {Escape(issue.Title)}");
                    text.AppendLine();
                    text.AppendLine(Escape(issue.Detail));
                    if (!string.IsNullOrEmpty(issue.Source))
                    {
                        text.AppendLine();
                        text.AppendLine($"> **Likely source:** {Escape(issue.Source)}");
                    }

                    text.AppendLine();
                }
            }

            text.AppendLine("## Metrics");
            text.AppendLine();
            text.AppendLine("| Metric | A | B | Change |");
            text.AppendLine("|---|--:|--:|--:|");
            foreach (var row in Metrics)
            {
                var change = row.Change.StartsWith("+") ? "▲ " + row.Change[1..] : row.Change.StartsWith("-") ? "▼ " + row.Change[1..] : row.Change;
                text.AppendLine($"| {Cell(row.Name)} | {Cell(row.A)} | {Cell(row.B)} | {(row.Flagged ? $"**{Cell(change)}** ⚠️" : Cell(change))} |");
            }

            text.AppendLine();
            text.AppendLine("▲ higher in B, ▼ lower in B, ⚠️ worse beyond the report's thresholds.");
            text.AppendLine();

            text.AppendLine("## State changes");
            text.AppendLine();
            if (Changes.Count == 0)
            {
                text.AppendLine("No captured field differs between matching keyframes.");
                text.AppendLine();
            }
            else
            {
                var objects = Changes.GroupBy(change => change.ObjectName).ToList();
                text.AppendLine($"{Changes.Count + MoreChanges} fields differ across {objects.Count} object{(objects.Count == 1 ? string.Empty : "s")}, each shown at the first matching keyframe where it differs.");
                text.AppendLine();
                foreach (var objectGroup in objects)
                {
                    var count = objectGroup.Count();
                    text.AppendLine($"<details><summary><b>{Escape(objectGroup.Key)}</b> · {count} field{(count == 1 ? string.Empty : "s")} · from {objectGroup.Min(change => change.Time):0.00} s</summary>");
                    text.AppendLine();
                    text.AppendLine("| Field | A | B | First differs |");
                    text.AppendLine("|---|---|---|--:|");
                    foreach (var change in objectGroup)
                        text.AppendLine($"| `{Code(change.Component)}.{Code(change.Field)}` | `{Code(change.A)}` | `{Code(change.B)}` | {change.Time:0.00} s |");
                    text.AppendLine();
                    text.AppendLine("</details>");
                    text.AppendLine();
                }

                if (MoreChanges > 0)
                {
                    text.AppendLine($"_…and {MoreChanges} more changed fields, not listed._");
                    text.AppendLine();
                }
            }

            text.AppendLine("---");
            text.AppendLine();
            text.AppendLine("<sub>Generated by Blackbox</sub>");
            return text.ToString();
        }

        // Long format, one value per row, so spreadsheets and scripts can pivot it however they need.
        public string ToCsv()
        {
            var text = new StringBuilder();
            text.AppendLine("kind,name,unit,recording,seconds,value");
            foreach (var row in Metrics)
            {
                text.AppendLine($"metric,{Csv(row.Name)},{Csv(row.Unit)},A,,{Number(row.ValueA)}");
                text.AppendLine($"metric,{Csv(row.Name)},{Csv(row.Unit)},B,,{Number(row.ValueB)}");
            }

            foreach (var series in Series)
            {
                foreach (var point in series.A)
                    text.AppendLine($"series,{Csv(series.Name)},{Csv(series.Unit)},A,{Number(point.x)},{Number(point.y)}");
                foreach (var point in series.B)
                    text.AppendLine($"series,{Csv(series.Name)},{Csv(series.Unit)},B,{Number(point.x)},{Number(point.y)}");
            }

            return text.ToString();
        }

        public string ToJson()
        {
            var metrics = Metrics.Select(row => $"    {{ \"name\": {Json(row.Name)}, \"unit\": {Json(row.Unit)}, \"a\": {Number(row.ValueA)}, \"b\": {Number(row.ValueB)}, \"flagged\": {(row.Flagged ? "true" : "false")} }}");
            var series = Series.Select(item => $"    {{ \"name\": {Json(item.Name)}, \"unit\": {Json(item.Unit)}, \"a\": {Points(item.A)}, \"b\": {Points(item.B)} }}");
            return "{\n"
                   + $"  \"a\": {Json(NameA)},\n  \"b\": {Json(NameB)},\n  \"aligned\": {Json(Alignment)},\n"
                   + $"  \"metrics\": [\n{string.Join(",\n", metrics)}\n  ],\n"
                   + $"  \"series\": [\n{string.Join(",\n", series)}\n  ]\n"
                   + "}\n";
        }

        private static string Points(List<Vector2> points) => "[" + string.Join(", ", points.Select(point => $"[{Number(point.x)}, {Number(point.y)}]")) + "]";

        private static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

        private static string Csv(string text) => text.Contains(',') || text.Contains('"') ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;

        private static string Json(string text) => "\"" + (text ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

        public static string Icon(IssueSeverity severity) => severity switch
        {
            IssueSeverity.High => "🔴",
            IssueSeverity.Medium => "🟠",
            _ => "🔵",
        };

        public static string SeverityLabel(IssueSeverity severity) => severity switch
        {
            IssueSeverity.High => "High",
            IssueSeverity.Medium => "Medium",
            _ => "Low",
        };

        private static string Escape(string text) => text?.Replace("<", "&lt;").Replace(">", "&gt;") ?? string.Empty;

        private static string Cell(string text) => Escape(text).Replace("|", "\\|").Replace("\n", " ");

        // Inside backticks Markdown escapes nothing, so only characters that would end the span or split the table change.
        private static string Code(string text) => (text ?? string.Empty).Replace("`", "'").Replace("|", "/").Replace("\n", " ");
    }
}
