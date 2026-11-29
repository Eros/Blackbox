using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Nerdova.Blackbox.Replay;
using UnityEngine;

namespace Nerdova.Blackbox.Analysis
{
    internal sealed class RecordingComparer
    {
        private const double ContextSeconds = 5.0;

        private static readonly Regex Digits = new(@"\d+");
        private static readonly Regex CloneSuffix = new(@"(\s*\(Clone\))+$|\s+\(\d+\)$");

        private readonly Recording _a;
        private readonly Recording _b;
        private readonly ComparisonOptions _options;
        private readonly RecordingReport _report = new();
        private readonly Dictionary<Snapshot, Dictionary<string, FlatValue>> _flattened = new();
        private double _startA;
        private double _startB;
        private double _from;
        private double _to;
        private bool _sameScenario = true;
        private bool _differentSessions;
        private List<(KeyframeRecord A, KeyframeRecord B, double Time)> _pairs;

        private RecordingComparer(Recording a, Recording b, ComparisonOptions options)
        {
            _a = a;
            _b = b;
            _options = options;
        }

        public static RecordingReport Compare(Recording a, string nameA, Recording b, string nameB, ComparisonOptions options = null)
        {
            options ??= new ComparisonOptions();
            var gameA = options.OnGameTime ? a.OnGameTime() : null;
            var comparer = gameA != null ? new RecordingComparer(gameA, b.OnGameTime(gameA), options) : new RecordingComparer(a, b, options);
            comparer._report.NameA = nameA;
            comparer._report.NameB = nameB;
            comparer.Run();
            return comparer._report;
        }

        private void Run()
        {
            if (_a.Frames.Count == 0 || _b.Frames.Count == 0)
            {
                _report.Alignment = "not compared";
                _report.Notes.Add(_a.Frames.Count == 0 ? "Recording A has no frames." : "Recording B has no frames.");
                return;
            }

            Align();
            _pairs = KeyframePairs();
            _differentSessions = _pairs.Count > 0 && RandomStateDiffers(_pairs[0]);
            var notes = new List<string>();
            AddMetrics(notes);
            CompareMarkers(notes);
            CompareObjects(notes);
            ComparePaths(notes);
            CompareStates(notes);
            CompareCoverage();

            var issues = _report.Issues.OrderBy(issue => issue.Severity).ToList();
            _report.Issues.Clear();
            _report.Issues.AddRange(issues);
            _report.Notes.AddRange(notes);
        }

        private void Align()
        {
            var marker = _options.AlignMarker;
            var markerA = marker == null ? null : FirstMarker(_a, marker);
            var markerB = marker == null ? null : FirstMarker(_b, marker);
            var useMarker = markerA.HasValue && markerB.HasValue;
            _startA = useMarker ? FrameTime(_a, markerA.Value.Frame) : _a.Frames[0].Time;
            _startB = useMarker ? FrameTime(_b, markerB.Value.Frame) : _b.Frames[0].Time;
            _from = Math.Max(_a.Frames[0].Time - _startA, _b.Frames[0].Time - _startB);
            _to = Math.Min(_a.Frames[^1].Time - _startA, _b.Frames[^1].Time - _startB);

            _report.Alignment = (useMarker ? $"at the first \"{marker}\" marker in each" : "from the first frame of each") + (_options.OnGameTime ? ", on game time" : string.Empty);
            if (marker != null && !useMarker)
                _report.Alignment += $" (\"{marker}\" is missing from {(markerA.HasValue ? "B" : markerB.HasValue ? "A" : "both")})";
        }

        private void AddMetrics(List<string> notes)
        {
            var durationA = Duration(_a);
            var durationB = Duration(_b);
            var timesA = _a.Frames.Select(frame => frame.UnscaledDeltaTime * 1000.0).OrderBy(time => time).ToList();
            var timesB = _b.Frames.Select(frame => frame.UnscaledDeltaTime * 1000.0).OrderBy(time => time).ToList();
            var averageA = timesA.Average();
            var averageB = timesB.Average();
            var p95A = Percentile(timesA, 0.95);
            var p95B = Percentile(timesB, 0.95);

            _report.Series.Add(new MetricSeries("Frame time", "ms",
                Thin(_a, _startA, frame => frame.UnscaledDeltaTime * 1000f, true), Thin(_b, _startB, frame => frame.UnscaledDeltaTime * 1000f, true)));
            _report.Series.Add(new MetricSeries("Objects", string.Empty,
                Thin(_a, _startA, frame => frame.PoseCount, false), Thin(_b, _startB, frame => frame.PoseCount, false)));

            var top = Math.Max(Percentile(timesA, 0.99), Percentile(timesB, 0.99));
            var width = (float)Math.Max(0.1, top / 20.0);
            _report.FrameTimeHistogram = (width, Histogram(timesA, width), Histogram(timesB, width));

            Row("Duration", durationA, durationB, "s", "0.0", false);
            Row("Frames", _a.Frames.Count, _b.Frames.Count, string.Empty, "0", false);
            Row("Average frame time", averageA, averageB, "ms", "0.00", Worse(averageA, averageB, 0.2, 1.0));
            Row("95th percentile frame time", p95A, p95B, "ms", "0.00", Worse(p95A, p95B, 0.2, 1.0));
            Row("Worst frame time", timesA[^1], timesB[^1], "ms", "0.0", Worse(timesA[^1], timesB[^1], 0.5, 16.0));
            Row("Average FPS", 1000.0 / averageA, 1000.0 / averageB, string.Empty, "0.0", false);
            Row("Objects tracked", _a.Tracks.Count, _b.Tracks.Count, string.Empty, "0", false);
            Row("Most objects in one frame", _a.Frames.Max(frame => frame.PoseCount), _b.Frames.Max(frame => frame.PoseCount), string.Empty, "0", false);
            var errorsA = Count(_a, MarkerKind.Error);
            var errorsB = Count(_b, MarkerKind.Error);
            var warningsA = Count(_a, MarkerKind.Warning);
            var warningsB = Count(_b, MarkerKind.Warning);
            Row("Errors", errorsA, errorsB, string.Empty, "0", errorsB > errorsA);
            Row("Warnings", warningsA, warningsB, string.Empty, "0", warningsB > warningsA);
            Row("Logs", Count(_a, MarkerKind.Log), Count(_b, MarkerKind.Log), string.Empty, "0", false);
            Row("Keyframes", _a.Keyframes.Count, _b.Keyframes.Count, string.Empty, "0", false);
            Row("Coverage gaps", _a.Coverage.Entries.Count, _b.Coverage.Entries.Count, string.Empty, "0", _b.Coverage.Entries.Count > _a.Coverage.Entries.Count);
            AddRecordedMetrics();

            notes.Add($"A covers {durationA:0.0} s ({_a.Frames.Count:N0} frames) and B {durationB:0.0} s ({_b.Frames.Count:N0} frames); "
                      + (_to >= _from ? $"they overlap for {_to - _from:0.0} s when aligned {_report.Alignment}." : $"they do not overlap when aligned {_report.Alignment}."));
            notes.Add(Worse(averageA, averageB, 0.1, 0.5)
                ? $"B runs slower: average frame time {averageA:0.00} ms in A, {averageB:0.00} ms in B ({Percent(averageA, averageB)})."
                : Worse(averageB, averageA, 0.1, 0.5)
                    ? $"B runs faster: average frame time {averageA:0.00} ms in A, {averageB:0.00} ms in B ({Percent(averageA, averageB)})."
                    : $"Frame times are about the same ({averageA:0.00} ms in A, {averageB:0.00} ms in B).");

            if (Worse(p95A, p95B, 0.2, 1.0) || Worse(timesA[^1], timesB[^1], 0.5, 16.0))
            {
                var spikes = _b.Frames.OrderByDescending(frame => frame.UnscaledDeltaTime).Take(3)
                    .Select(frame => $"{frame.UnscaledDeltaTime * 1000f:0.0} ms {Where(_b, _startB, frame.Number)}");
                _report.Issues.Add(new ReportIssue(IssueSeverity.Medium, "Frame time got worse",
                    $"95th percentile frame time {p95A:0.00} ms in A, {p95B:0.00} ms in B; worst frame {timesA[^1]:0.0} ms in A, {timesB[^1]:0.0} ms in B.",
                    "Slowest frames in B: " + string.Join("; ", spikes) + "."));
            }
        }

        private void CompareMarkers(List<string> notes)
        {
            var groupsA = MarkerGroups(_a);
            var groupsB = MarkerGroups(_b);
            var newProblems = 0;
            foreach (var (key, markers) in groupsB)
            {
                var kind = markers[0].Kind;
                if (kind is not (MarkerKind.Error or MarkerKind.Warning))
                    continue;

                var first = markers[0];
                var label = kind == MarkerKind.Error ? "error" : "warning";
                if (!groupsA.TryGetValue(key, out var inA))
                {
                    newProblems++;
                    _report.Issues.Add(new ReportIssue(kind == MarkerKind.Error ? IssueSeverity.High : IssueSeverity.Medium,
                        $"New {label}: {Shorten(first.Text)}",
                        $"Logged {Times(markers.Count)} in B and never in A. First {Where(_b, _startB, first.Frame)}.",
                        Context(_b, _startB, first)));
                }
                else if (markers.Count >= inA.Count * 2 && markers.Count - inA.Count >= 3)
                {
                    _report.Issues.Add(new ReportIssue(kind == MarkerKind.Error ? IssueSeverity.Medium : IssueSeverity.Low,
                        $"More often in B: {Shorten(first.Text)}",
                        $"Logged {Times(inA.Count)} in A and {Times(markers.Count)} in B. First in B {Where(_b, _startB, first.Frame)}.",
                        Context(_b, _startB, first)));
                }
            }

            var gone = groupsA.Where(pair => pair.Value[0].Kind is MarkerKind.Error or MarkerKind.Warning && !groupsB.ContainsKey(pair.Key)).ToList();
            notes.Add(newProblems > 0 ? $"B logged {newProblems} error or warning messages that A did not." : "B logged no new errors or warnings.");
            if (gone.Count > 0)
                notes.Add($"{gone.Count} error or warning messages from A no longer appear in B, for example \"{Shorten(gone[0].Value[0].Text)}\".");
        }

        private void CompareObjects(List<string> notes)
        {
            var countsA = InOverlap(_a, _startA).GroupBy(track => BaseName(track.Name)).ToDictionary(group => group.Key, group => group.ToList());
            var countsB = InOverlap(_b, _startB).GroupBy(track => BaseName(track.Name)).ToDictionary(group => group.Key, group => group.ToList());
            var changed = new List<string>();
            foreach (var name in countsA.Keys.Union(countsB.Keys).OrderBy(name => name))
            {
                var inA = countsA.TryGetValue(name, out var tracksA) ? tracksA.Count : 0;
                var inB = countsB.TryGetValue(name, out var tracksB) ? tracksB.Count : 0;
                if (inA == inB)
                    continue;
                changed.Add($"{name} {inA} → {inB}");

                if (inB == 0)
                {
                    var first = tracksA.OrderBy(track => track.FirstFrame).First();
                    _report.Issues.Add(new ReportIssue(IssueSeverity.Medium, $"{name} never appears in B",
                        $"A tracked {inA} {name} objects; B tracked none.",
                        $"In A the first one appears {Where(_a, _startA, first.FirstFrame)}{ContextSuffix(_a, _startA, first.FirstFrame)}. Whatever creates it did not run in B."));
                }
                else if (inA == 0)
                {
                    var first = tracksB.OrderBy(track => track.FirstFrame).First();
                    _report.Issues.Add(new ReportIssue(IssueSeverity.Medium, $"{name} only appears in B",
                        $"B tracked {inB} {name} objects; A tracked none.",
                        $"The first one appears {Where(_b, _startB, first.FirstFrame)}{ContextSuffix(_b, _startB, first.FirstFrame)}."));
                }
                else if (Math.Abs(inB - inA) >= Math.Max(3, 0.25 * inA))
                {
                    _report.Issues.Add(new ReportIssue(IssueSeverity.Low, $"{name} count changed",
                        $"A tracked {inA} {name} objects; B tracked {inB}.", null));
                }
            }

            notes.Add(changed.Count == 0
                ? "Both recordings had the same kinds and numbers of objects while they overlap."
                : $"Object counts while the recordings overlap changed: {string.Join(", ", changed.Take(6))}{(changed.Count > 6 ? $" and {changed.Count - 6} more" : string.Empty)}.");
        }

        private void ComparePaths(List<string> notes)
        {
            if (_to < _from)
                return;

            var firstDivergence = new Dictionary<Hash128, (double Time, int Frame, float Distance)>();
            var largest = new Dictionary<Hash128, float>();
            var shared = new HashSet<Hash128>();
            var names = new Dictionary<Hash128, string>();
            var framesB = _b.Frames.Where(frame => frame.Time - _startB >= _from && frame.Time - _startB <= _to).ToList();
            var stride = Math.Max(1, framesB.Count / 1000);
            var posesA = new Dictionary<Hash128, Vector3>();
            for (var i = 0; i < framesB.Count; i += stride)
            {
                var frameB = framesB[i];
                var time = frameB.Time - _startB;
                var frameA = FrameAt(_a, time + _startA);
                posesA.Clear();
                for (var p = frameA.PoseStart; p < frameA.PoseStart + frameA.PoseCount; p++)
                    posesA[_a.Tracks[_a.Poses[p].Track].Key] = _a.Poses[p].Position;

                for (var p = frameB.PoseStart; p < frameB.PoseStart + frameB.PoseCount; p++)
                {
                    var pose = _b.Poses[p];
                    var track = _b.Tracks[pose.Track];
                    if (!posesA.TryGetValue(track.Key, out var positionA))
                        continue;

                    shared.Add(track.Key);
                    names[track.Key] = track.Name;
                    var distance = Vector3.Distance(positionA, pose.Position);
                    largest[track.Key] = Math.Max(distance, largest.TryGetValue(track.Key, out var current) ? current : 0f);
                    if (distance > _options.PositionTolerance && !firstDivergence.ContainsKey(track.Key))
                        firstDivergence[track.Key] = (time, frameB.Number, distance);
                }
            }

            if (shared.Count == 0)
            {
                notes.Add("No object appears in both recordings at the same time, so their paths were not compared.");
                return;
            }

            if (firstDivergence.Count == 0)
            {
                notes.Add($"All {shared.Count} objects found in both recordings follow the same paths.");
                return;
            }

            var ordered = firstDivergence.OrderBy(pair => pair.Value.Time).ToList();
            var (startTime, startFrame, _) = ordered[0].Value;
            _sameScenario = !_differentSessions && firstDivergence.Count <= shared.Count / 2;
            var earliest = ordered.TakeWhile(pair => pair.Value.Time - startTime <= 0.1).Select(pair => names[pair.Key]).Distinct().ToList();
            var worst = largest.Where(pair => firstDivergence.ContainsKey(pair.Key)).OrderByDescending(pair => pair.Value).First();

            notes.Add(_sameScenario
                ? $"{firstDivergence.Count} of {shared.Count} shared objects take different paths, starting at {startTime:0.00} s."
                : $"{firstDivergence.Count} of {shared.Count} shared objects take different paths from {startTime:0.00} s. These look like different play sessions{(_differentSessions ? " (random state differs from the first keyframe)" : string.Empty)}, so object and field differences are likely noise rather than bugs.");

            _report.Issues.Add(new ReportIssue(_sameScenario ? IssueSeverity.Medium : IssueSeverity.Low,
                $"{firstDivergence.Count} objects take different paths",
                $"The first to differ is {names[ordered[0].Key]} at {startTime:0.00} s; the largest gap is {worst.Value:0.00} units on {names[worst.Key]}.",
                $"Divergence starts {Where(_b, _startB, startFrame)} with {string.Join(", ", earliest.Take(5))}{(earliest.Count > 5 ? $" and {earliest.Count - 5} more" : string.Empty)}{ContextSuffix(_b, _startB, startFrame)}."));
        }

        private void CompareStates(List<string> notes)
        {
            var pairs = _pairs;
            if (pairs.Count == 0)
            {
                notes.Add("No keyframes line up between the recordings, so captured fields were not compared.");
                return;
            }

            var firstChange = new Dictionary<string, FieldChange>();
            var nonFinite = new Dictionary<string, (FlatValue Value, double Time, bool InA)>();
            var becameNull = new Dictionary<string, (FlatValue Value, double Time, string Before)>();
            var lastFinite = new Dictionary<string, (string Text, double Time)>();
            var randomDiffers = false;
            foreach (var (keyframeA, keyframeB, time) in pairs)
            {
                var valuesA = Flatten(keyframeA.Snapshot);
                var valuesB = Flatten(keyframeB.Snapshot);
                var objectsA = new HashSet<Hash128>(valuesA.Values.Select(value => value.ObjectKey));
                foreach (var (key, valueB) in valuesB)
                {
                    if (!objectsA.Contains(valueB.ObjectKey))
                        continue;
                    // Branches run on Blackbox's own frame steps, so the step it set is not game state, as in re-simulation.
                    if (_options.OnGameTime && valueB.ObjectName == "Time" && valueB.Field == "captureDeltaTime")
                        continue;

                    var inA = valuesA.TryGetValue(key, out var valueA);
                    if (valueB.IsNotFinite)
                    {
                        if (!nonFinite.ContainsKey(key))
                            nonFinite[key] = (valueB, time, inA && valueA.IsNotFinite);
                    }
                    else if (valueB.Numbers != null)
                    {
                        lastFinite[key] = (valueB.Text, time);
                    }

                    if (valueB.IsNull && inA && !valueA.IsNull && !becameNull.ContainsKey(key))
                        becameNull[key] = (valueB, time, valueA.Text);

                    if (firstChange.ContainsKey(key) || inA && SnapshotDiff.Same(valueA, valueB, _options.ValueTolerance))
                        continue;

                    if (valueB.ObjectName == "Time" && valueB.Component == "Random")
                        randomDiffers = true;
                    firstChange[key] = new FieldChange(valueB.ObjectName, valueB.Component, valueB.Field, inA ? valueA.Text : "(missing)", valueB.Text, time);
                }
            }

            var changes = firstChange.Values.Where(change => !(change.ObjectName == "Time" && change.Component == "Random"))
                .OrderBy(change => change.Time).ThenBy(change => change.ObjectName).ToList();
            _report.Changes.AddRange(changes.Take(_options.MaxChanges));
            _report.MoreChanges = Math.Max(0, changes.Count - _options.MaxChanges);

            if (_differentSessions)
                notes.Add("UnityEngine.Random's state differs from the first matching keyframe, so anything random (spawns, AI choices) went differently. Most other differences probably follow from that.");
            else if (randomDiffers)
                notes.Add($"UnityEngine.Random's state starts out the same but later differs, so something drew a different amount of random numbers in B. That is a likely origin for differences after {firstChange.Values.Where(change => change.ObjectName == "Time" && change.Component == "Random").Min(change => change.Time):0.00} s.");

            if (changes.Count == 0)
            {
                notes.Add($"No captured field differs across {pairs.Count} matching keyframes.");
            }
            else
            {
                var common = changes.GroupBy(change => $"{ComponentType(change.Component)}.{change.Field}")
                    .OrderByDescending(group => group.Count()).Take(3)
                    .Select(group => $"{group.Key} ({Objects(group.Select(change => change.ObjectName).Distinct().Count())})");
                notes.Add($"{changes.Count} captured fields differ across {Objects(changes.Select(change => change.ObjectName).Distinct().Count())} in {pairs.Count} matching keyframes. Most common: {string.Join(", ", common)}.");
                if (_sameScenario)
                {
                    var first = changes[0];
                    _report.Issues.Add(new ReportIssue(IssueSeverity.Medium,
                        $"State first differs at {first.Time:0.00} s",
                        $"{first.ObjectName} {first.Component}.{first.Field} is {first.A} in A and {first.B} in B.",
                        $"The earliest captured difference; later differences may follow from it. Look at {ComponentType(first.Component)} around {first.Time:0.00} s."));
                }
            }

            foreach (var group in nonFinite.GroupBy(pair => $"{ComponentType(pair.Value.Value.Component)}.{pair.Value.Value.Field}"))
            {
                var first = group.OrderBy(pair => pair.Value.Time).First();
                var objects = group.Select(pair => pair.Value.Value.ObjectName).Distinct().ToList();
                var before = lastFinite.TryGetValue(first.Key, out var finite) && finite.Time < first.Value.Time
                    ? $" Its last finite value was {finite.Text} at {finite.Time:0.00} s."
                    : string.Empty;
                var alreadyInA = group.All(pair => pair.Value.InA);
                _report.Issues.Add(new ReportIssue(alreadyInA ? IssueSeverity.Medium : IssueSeverity.High,
                    $"{group.Key} is NaN or infinite{(alreadyInA ? " in both" : " in B")}",
                    $"{first.Value.Value.Text} on {objects.Count} object{(objects.Count == 1 ? string.Empty : "s")} ({string.Join(", ", objects.Take(3))}), first in the keyframe at {first.Value.Time:0.00} s.{before}",
                    $"Whatever writes {group.Key} between the last finite value and {first.Value.Time:0.00} s, usually a division by zero or normalising a zero vector."));
            }

            foreach (var group in becameNull.GroupBy(pair => $"{ComponentType(pair.Value.Value.Component)}.{pair.Value.Value.Field}"))
            {
                var first = group.OrderBy(pair => pair.Value.Time).First();
                _report.Issues.Add(new ReportIssue(IssueSeverity.Medium, $"{group.Key} becomes null in B",
                    $"On {Objects(group.Select(pair => pair.Value.Value.ObjectName).Distinct().Count())}; in A it was {first.Value.Before}. First at {first.Value.Time:0.00} s.",
                    $"Whatever assigns or clears {group.Key} before {first.Value.Time:0.00} s, or the object it pointed to was destroyed."));
            }
        }

        private bool RandomStateDiffers((KeyframeRecord A, KeyframeRecord B, double Time) pair)
        {
            var valuesA = Flatten(pair.A.Snapshot);
            return Flatten(pair.B.Snapshot).Values
                .Where(value => value.ObjectName == "Time" && value.Component == "Random")
                .Any(value => !valuesA.TryGetValue($"{value.ObjectKey}|{value.Component}|{value.Field}", out var inA) || inA.Text != value.Text);
        }

        private void CompareCoverage()
        {
            var known = new HashSet<string>(_a.Coverage.Entries);
            foreach (var entry in _b.Coverage.Entries.Where(entry => !known.Contains(entry)).Take(5))
                _report.Issues.Add(new ReportIssue(IssueSeverity.Low, "New coverage gap", entry, "Blackbox cannot capture this state in B, so restores and re-simulations of B may not match what happened."));
        }

        // Only objects alive during the overlap count, so a longer recording does not look like it spawned more.
        private IEnumerable<Track> InOverlap(Recording recording, double start) =>
            recording.Tracks.Where(track => FrameTime(recording, track.FirstFrame) - start <= _to && FrameTime(recording, track.LastFrame) - start >= _from);

        private List<(KeyframeRecord A, KeyframeRecord B, double Time)> KeyframePairs()
        {
            var timesA = _a.Keyframes.Select(keyframe => (Keyframe: keyframe, Time: FrameTime(_a, keyframe.Frame) - _startA)).ToList();
            var candidates = new List<(KeyframeRecord, KeyframeRecord, double)>();
            if (timesA.Count == 0)
                return candidates;

            var gaps = _b.Keyframes.Zip(_b.Keyframes.Skip(1), (first, second) => FrameTime(_b, second.Frame) - FrameTime(_b, first.Frame)).OrderBy(gap => gap).ToList();
            var tolerance = Math.Max(0.05, (gaps.Count > 0 ? gaps[gaps.Count / 2] : 0.5) * 0.5);
            foreach (var keyframeB in _b.Keyframes)
            {
                var time = FrameTime(_b, keyframeB.Frame) - _startB;
                if (time < _from - tolerance || time > _to + tolerance)
                    continue;
                var nearest = timesA.OrderBy(candidate => Math.Abs(candidate.Time - time)).First();
                if (Math.Abs(nearest.Time - time) <= tolerance)
                    candidates.Add((nearest.Keyframe, keyframeB, time));
            }

            if (candidates.Count <= _options.MaxKeyframePairs)
                return candidates;
            var step = (double)candidates.Count / _options.MaxKeyframePairs;
            return Enumerable.Range(0, _options.MaxKeyframePairs).Select(i => candidates[(int)(i * step)]).ToList();
        }

        private Dictionary<string, FlatValue> Flatten(Snapshot snapshot)
        {
            if (!_flattened.TryGetValue(snapshot, out var values))
                _flattened[snapshot] = values = SnapshotFlattener.Flatten(snapshot);
            return values;
        }

        // Metrics both recordings have, other than frame time and object count, which the rows above already cover. Only
        // Blackbox's own costs count as regressions when they grow; a game's metric, such as a score, may grow on purpose.
        private void AddRecordedMetrics()
        {
            var names = _a.Metrics.Keys.Intersect(_b.Metrics.Keys)
                .Where(name => name != Recorder.FrameTimeMetric && name != Recorder.TrackedObjectsMetric && _a.Metrics[name].Count > 0 && _b.Metrics[name].Count > 0);
            foreach (var name in names.OrderBy(name => name))
            {
                var a = _a.Metrics[name];
                var b = _b.Metrics[name];
                var cost = name is Recorder.RecorderCostMetric or Recorder.GcAllocationMetric;
                var meanA = a.Average(sample => sample.Value);
                var meanB = b.Average(sample => sample.Value);
                Row($"{name}, mean", meanA, meanB, string.Empty, "0.##", cost && Worse(meanA, meanB, 0.2, 0.05));
                Row($"{name}, highest", a.Max(sample => sample.Value), b.Max(sample => sample.Value), string.Empty, "0.##", false);
                _report.Series.Add(new MetricSeries(name, string.Empty, MetricPoints(_a, _startA, a), MetricPoints(_b, _startB, b)));
            }
        }

        // At most 600 points per recording, placed at their frame's time.
        private static List<Vector2> MetricPoints(Recording recording, double start, List<MetricSample> samples)
        {
            var step = Math.Max(1, samples.Count / 600);
            var points = new List<Vector2>();
            for (var i = 0; i < samples.Count; i += step)
                if (recording.Contains(samples[i].Frame))
                    points.Add(new Vector2((float)(recording.Frame(samples[i].Frame).Time - start), samples[i].Value));
            return points;
        }

        private void Row(string name, double a, double b, string unit, string format, bool flagged)
        {
            var suffix = unit.Length > 0 ? " " + unit : string.Empty;
            var change = Math.Abs(b - a) < 1e-9 ? "same" : $"{(b > a ? "+" : "-")}{Math.Abs(b - a).ToString(format, CultureInfo.InvariantCulture)}{suffix}" + (a > 0 ? $" ({Percent(a, b)})" : string.Empty);
            _report.Metrics.Add(new MetricRow(name, a.ToString(format, CultureInfo.InvariantCulture) + suffix, b.ToString(format, CultureInfo.InvariantCulture) + suffix, change, flagged, a, b, unit));
        }

        private static int[] Histogram(List<double> times, float width)
        {
            var counts = new int[20];
            foreach (var time in times)
                counts[Math.Min(counts.Length - 1, (int)(time / width))]++;
            return counts;
        }

        // At most 600 points per recording. Frame time keeps each bucket's highest value, so spikes stay visible.
        private static List<Vector2> Thin(Recording recording, double start, Func<FrameRecord, float> value, bool keepPeaks)
        {
            const int points = 600;
            var frames = recording.Frames;
            var bucket = Math.Max(1, (frames.Count + points - 1) / points);
            var result = new List<Vector2>();
            for (var i = 0; i < frames.Count; i += bucket)
            {
                var end = Math.Min(frames.Count, i + bucket);
                var y = value(frames[end - 1]);
                if (keepPeaks)
                    for (var j = i; j < end; j++)
                        y = Math.Max(y, value(frames[j]));
                result.Add(new Vector2((float)(frames[i].Time - start), y));
            }

            return result;
        }

        // Where a frame sits, plus the event just before it and the Blackbox.Mark section it falls in, as a likely cause.
        private static string Context(Recording recording, double start, Marker marker)
        {
            var suffix = ContextSuffix(recording, start, marker.Frame, marker.Text);
            return suffix.Length > 0 ? "It happens" + suffix + "." : $"Nothing else was logged in the {ContextSeconds:0} s before it.";
        }

        private static string ContextSuffix(Recording recording, double start, int frame, string exclude = null)
        {
            var time = FrameTime(recording, frame);
            Marker? previous = null;
            Marker? section = null;
            foreach (var marker in recording.Markers)
            {
                if (marker.Frame > frame)
                    break;
                if (marker.Kind == MarkerKind.Mark)
                    section = marker;
                if (marker.Text != exclude && time - FrameTime(recording, marker.Frame) <= ContextSeconds)
                    previous = marker;
            }

            var parts = new List<string>();
            if (previous.HasValue)
                parts.Add($" after {KindLabel(previous.Value.Kind)} \"{Shorten(previous.Value.Text)}\" at {FrameTime(recording, previous.Value.Frame) - start:0.00} s");
            if (section.HasValue && (!previous.HasValue || section.Value.Frame != previous.Value.Frame))
                parts.Add($" during \"{Shorten(section.Value.Text)}\" (marked at {FrameTime(recording, section.Value.Frame) - start:0.00} s)");
            return string.Join(",", parts);
        }

        private static string Where(Recording recording, double start, int frame) => $"at {FrameTime(recording, frame) - start:0.00} s (frame {frame})";

        private static double FrameTime(Recording recording, int frame) =>
            recording.Frame(Mathf.Clamp(frame, recording.FirstFrame, recording.LastFrame)).Time;

        // Callers shift times between recordings (t - startB + startA), which can land a rounding error below a frame that
        // has exactly that time, as every frame of two branches on game time does; the tolerance keeps that frame.
        private static FrameRecord FrameAt(Recording recording, double time)
        {
            const double tolerance = 1e-6;
            var frames = recording.Frames;
            var low = 0;
            var high = frames.Count - 1;
            while (low < high)
            {
                var middle = (low + high + 1) / 2;
                if (frames[middle].Time <= time + tolerance)
                    low = middle;
                else
                    high = middle - 1;
            }

            return frames[low];
        }

        private static Marker? FirstMarker(Recording recording, string text)
        {
            foreach (var marker in recording.Markers)
                if ((marker.Text ?? string.Empty).Split('\n')[0].Trim() == text)
                    return marker;
            return null;
        }

        private static Dictionary<string, List<Marker>> MarkerGroups(Recording recording) =>
            recording.Markers.GroupBy(marker => $"{marker.Kind}:{Digits.Replace(marker.Text ?? string.Empty, "#")}")
                .ToDictionary(group => group.Key, group => group.ToList());

        private static double Duration(Recording recording) => recording.Frames[^1].Time - recording.Frames[0].Time + recording.Frames[0].UnscaledDeltaTime;

        private static int Count(Recording recording, MarkerKind kind) => recording.Markers.Count(marker => marker.Kind == kind);

        private static double Percentile(List<double> sorted, double fraction) => sorted[Math.Min(sorted.Count - 1, (int)(fraction * sorted.Count))];

        private static bool Worse(double a, double b, double relative, double absolute) => b - a > absolute && b > a * (1 + relative);

        private static string Percent(double a, double b) => a > 0 ? $"{(b - a) / a * 100:+0;-0}%" : "n/a";

        private static string Objects(int count) => count == 1 ? "1 object" : $"{count} objects";

        private static string Times(int count) => count == 1 ? "once" : $"{count} times";

        private static string BaseName(string name) => CloneSuffix.Replace(name ?? string.Empty, string.Empty);

        private static string ComponentType(string component) => component[(component.LastIndexOf('/') + 1)..].Split('#')[0];

        private static string KindLabel(MarkerKind kind) => kind switch
        {
            MarkerKind.Error => "error",
            MarkerKind.Warning => "warning",
            MarkerKind.Mark => "mark",
            MarkerKind.SceneLoad => "scene load",
            _ => "log",
        };

        private static string Shorten(string text)
        {
            var line = (text ?? string.Empty).Split('\n')[0].Trim();
            return line.Length > 120 ? line[..117] + "..." : line;
        }
    }
}
