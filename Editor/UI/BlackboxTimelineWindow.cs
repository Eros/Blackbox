using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Editor.Settings;
using Nerdova.Blackbox.Replay;
using UnityEditor;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    internal sealed class BlackboxTimelineWindow : EditorWindow
    {
        private const float LabelWidth = 180f;
        private const float RowHeight = 16f;
        private const float RulerHeight = 18f;
        private const float MarkerLaneHeight = 14f;

        private static readonly Color KeyframeColor = new(0.55f, 0.55f, 0.55f);
        private static readonly Color CursorColor = new(1f, 0.35f, 0.2f);
        private static readonly Color BarColor = new(0.3f, 0.5f, 0.8f, 0.7f);

        [SerializeField] private Mode _mode;
        [SerializeField] private float _speed = 1f;
        [SerializeField] private string _search = string.Empty;
        [SerializeField] private ValueGraphLanes _graphs = new();
        [SerializeField] private float _tolerance = Timeline.DefaultTolerance;
        [SerializeField] private bool _ghosts;
        [SerializeField] private int _ghostTrail = 120;

        private readonly List<Track> _visibleTracks = new();
        private Vector2 _scroll;
        private bool _playing;
        private double _lastTick;
        private double _playClock;
        private string _hoveredMarker;
        private bool _dragging;
        private bool _findingDivergence;
        private (int From, int To)? _divergenceRun;
        private Vector2 _divergenceScroll;
        private int _ghostFrame = -1;

        private enum Mode
        {
            Playback,
            Resimulate,
        }

        private static Recording Recording => Timeline.Active ? Timeline.Recording : Recorder.Current;

        private int ShownFrame => Timeline.Active ? Timeline.Frame : Recording.LastFrame;

        // The Recorder feature in this developer's settings; switching it during play takes effect from the next frame.
        internal static bool RecordSetting
        {
            get => BlackboxUserSettings.instance.IsOn(BlackboxFeature.Recorder);
            set => BlackboxUserSettings.instance.Set(BlackboxFeature.Recorder, value);
        }

        [MenuItem("Window/Blackbox/Timeline")]
        [MenuItem("Tools/Blackbox/Timeline", false, 10)]
        internal static void Open() => GetWindow<BlackboxTimelineWindow>("Blackbox Timeline");

        [InitializeOnLoadMethod]
        private static void RecordOnEnteringPlayMode() => EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
                Recorder.Enabled = Blackbox.IsEnabled(BlackboxFeature.Recorder);
        };

        private void OnEnable()
        {
            EditorApplication.update += Tick;
            SceneView.duringSceneGui += DrawGhosts;
            _lastTick = EditorApplication.timeSinceStartup;
        }

        private void OnDisable()
        {
            EditorApplication.update -= Tick;
            SceneView.duringSceneGui -= DrawGhosts;
        }

        private void Tick()
        {
            var now = EditorApplication.timeSinceStartup;
            var elapsed = now - _lastTick;
            _lastTick = now;
            if (!Application.isPlaying)
            {
                _playing = false;
                return;
            }

            if (_playing && Timeline.Active && !Timeline.Resimulating)
                AdvancePlayback(elapsed);
            if (_findingDivergence && !Timeline.Resimulating)
                FinishDivergenceSearch();
            if (_ghosts && ShownFrame != _ghostFrame)
            {
                _ghostFrame = ShownFrame;
                SceneView.RepaintAll();
            }

            Repaint();
        }

        private void DrawGhosts(SceneView view)
        {
            if (!_ghosts || !Application.isPlaying || Event.current.type != EventType.Repaint)
                return;
            var selected = Selection.gameObjects.Select(gameObject => gameObject.GetComponent<SnapshotId>()).Where(id => id != null).ToList();
            GhostOverlay.Draw(Recording, ShownFrame, _ghostTrail, selected);
        }

        private void AdvancePlayback(double elapsed)
        {
            _playClock += elapsed * Math.Abs(_speed);
            var direction = _speed >= 0f ? 1 : -1;
            var frame = Timeline.Frame;
            while (Recording.Contains(frame + direction) && _playClock >= Recording.Frame(frame + direction).UnscaledDeltaTime)
            {
                _playClock -= Recording.Frame(frame + direction).UnscaledDeltaTime;
                frame += direction;
            }

            if (!Recording.Contains(frame + direction))
                _playing = false;
            if (frame != Timeline.Frame)
                Timeline.Show(frame);
        }

        private void OnGUI()
        {
            DrawToolbar();
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to record. Recording starts automatically while Record is on.", MessageType.Info);
                return;
            }

            if (Recording.Frames.Count == 0)
            {
                EditorGUILayout.HelpBox(Recorder.Enabled ? "Recording; the first frames appear here shortly." : "Record is off.", MessageType.Info);
                return;
            }

            DrawTimeline();
            DrawStatus();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var record = GUILayout.Toggle(RecordSetting, "Record", EditorStyles.toolbarButton, GUILayout.Width(52f));
                if (record != RecordSetting)
                    RecordSetting = record;

                _mode = (Mode)EditorGUILayout.EnumPopup(_mode, EditorStyles.toolbarPopup, GUILayout.Width(90f));
                using (new EditorGUI.DisabledScope(!Application.isPlaying || Recording.Frames.Count == 0))
                {
                    if (GUILayout.Button("|<", EditorStyles.toolbarButton, GUILayout.Width(26f)))
                        GoTo(Recording.FirstFrame);
                    if (GUILayout.Button("<", EditorStyles.toolbarButton, GUILayout.Width(22f)))
                        GoTo(ShownFrame - 1);
                    using (new EditorGUI.DisabledScope(_mode != Mode.Playback))
                    {
                        if (GUILayout.Button(_playing ? "Pause" : "Play", EditorStyles.toolbarButton, GUILayout.Width(44f)))
                            TogglePlayback();
                        _speed = EditorGUILayout.FloatField(_speed, EditorStyles.toolbarTextField, GUILayout.Width(36f));
                    }

                    if (GUILayout.Button(">", EditorStyles.toolbarButton, GUILayout.Width(22f)))
                        GoTo(ShownFrame + 1);
                    if (GUILayout.Button(">|", EditorStyles.toolbarButton, GUILayout.Width(26f)))
                        GoTo(Recording.LastFrame);
                    if (GUILayout.Button($"Save Last {Recorder.BufferSeconds:0}s", EditorStyles.toolbarButton))
                        BlackboxMenu.SaveRecording();
                }

                using (new EditorGUI.DisabledScope(!Application.isPlaying))
                {
                    if (GUILayout.Button("Load...", EditorStyles.toolbarButton))
                        LoadRecording();
                }

                var shownKeyframe = Application.isPlaying ? Recording.KeyframeAtOrBefore(ShownFrame) : null;
                using (new EditorGUI.DisabledScope(shownKeyframe == null))
                {
                    if (GUILayout.Button(new GUIContent("JSON", "Export the captured state at the shown frame's keyframe as JSON."), EditorStyles.toolbarButton))
                        BlackboxMenu.WriteJson(shownKeyframe.Snapshot, Path.Combine(Blackbox.CaptureDirectory, FileNames.Expand(Blackbox.FileNamePattern) + $"-frame-{shownKeyframe.Frame}.json"));
                }

                var ghosts = GUILayout.Toggle(_ghosts, new GUIContent("Ghosts", "Draw the selected objects' recorded poses and paths in the Scene view."), EditorStyles.toolbarButton);
                if (_ghosts)
                    _ghostTrail = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent(string.Empty, "Path length in frames, before and after the shown frame."), _ghostTrail, EditorStyles.toolbarTextField, GUILayout.Width(40f)));
                if (ghosts != _ghosts)
                {
                    _ghosts = ghosts;
                    SceneView.RepaintAll();
                }

                if (_mode == Mode.Resimulate)
                {
                    var toleranceTip = "How far a position or captured number may differ from the recording before it counts as drift. Physics bodies drift slightly after a restore, so scenes with physics need about 0.01.";
                    GUILayout.Label(new GUIContent("Tolerance", toleranceTip), EditorStyles.miniLabel);
                    _tolerance = Mathf.Max(0f, EditorGUILayout.FloatField(new GUIContent(string.Empty, toleranceTip), _tolerance, EditorStyles.toolbarTextField, GUILayout.Width(48f)));
                }

                using (new EditorGUI.DisabledScope(!Application.isPlaying || Recording.Frames.Count == 0 || _mode != Mode.Resimulate || Timeline.Resimulating))
                {
                    var tooltip = "Re-simulate from the shown frame's keyframe and stop at the first frame where a path or a captured field differs from the recording by more than the tolerance.";
                    if (GUILayout.Button(new GUIContent("Find Divergence", tooltip), EditorStyles.toolbarButton))
                        FindDivergence();
                }

                if (Timeline.Active)
                {
                    using (new EditorGUI.DisabledScope(!Timeline.CanResume))
                    {
                        if (GUILayout.Button(new GUIContent("Resume Here", "Continue playing from this re-simulated frame; the recorded future is dropped."), EditorStyles.toolbarButton))
                            Resume();
                    }

                    if (GUILayout.Button("Back to Live", EditorStyles.toolbarButton))
                        BackToLive();
                }

                GUILayout.FlexibleSpace();
                _search = EditorGUILayout.TextField(_search, EditorStyles.toolbarSearchField, GUILayout.Width(160f));
            }
        }

        private void DrawTimeline()
        {
            var recording = Recording;
            var ruler = GUILayoutUtility.GetRect(0f, RulerHeight, GUILayout.ExpandWidth(true));
            var markers = GUILayoutUtility.GetRect(0f, MarkerLaneHeight, GUILayout.ExpandWidth(true));
            var lane = new Rect(ruler.x + LabelWidth, ruler.y, ruler.width - LabelWidth - 4f, RulerHeight);

            DrawRuler(recording, ruler, lane);
            DrawMarkers(recording, markers, lane);

            CollectVisibleTracks(recording);
            var tracksArea = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            var content = new Rect(0f, 0f, tracksArea.width - 16f, _visibleTracks.Count * RowHeight);
            _scroll = GUI.BeginScrollView(tracksArea, _scroll, content);
            var first = Mathf.Max(0, (int)(_scroll.y / RowHeight));
            var last = Mathf.Min(_visibleTracks.Count, first + (int)(tracksArea.height / RowHeight) + 2);
            for (var i = first; i < last; i++)
                DrawTrack(recording, _visibleTracks[i], new Rect(0f, i * RowHeight, content.width, RowHeight), lane.width);
            GUI.EndScrollView();

            var bottom = tracksArea.yMax;
            if (_graphs.Height > 0f)
            {
                var graphs = GUILayoutUtility.GetRect(0f, _graphs.Height, GUILayout.ExpandWidth(true));
                _graphs.Draw(recording, graphs, LabelWidth, new Rect(lane.x, graphs.y, lane.width, graphs.height), ShownFrame, frame => FrameToX(recording, frame, lane));
                bottom = graphs.yMax;
            }

            var cursorX = FrameToX(recording, ShownFrame, lane);
            EditorGUI.DrawRect(new Rect(cursorX, ruler.y, 1f, bottom - ruler.y), CursorColor);
            HandleScrub(recording, new Rect(lane.x, ruler.y, lane.width, bottom - ruler.y), lane);
        }

        private static void DrawRuler(Recording recording, Rect ruler, Rect lane)
        {
            EditorGUI.DrawRect(ruler, new Color(0f, 0f, 0f, 0.15f));
            GUI.Label(new Rect(ruler.x + 4f, ruler.y, LabelWidth, ruler.height), $"Frame {recording.FirstFrame}-{recording.LastFrame}", EditorStyles.miniLabel);
            var span = Mathf.Max(1, recording.LastFrame - recording.FirstFrame);
            var step = Mathf.Max(1, Mathf.RoundToInt(span / Mathf.Max(1f, lane.width / 70f) / 10f) * 10);
            for (var frame = recording.FirstFrame - recording.FirstFrame % step + step; frame <= recording.LastFrame; frame += step)
            {
                var x = FrameToX(recording, frame, lane);
                EditorGUI.DrawRect(new Rect(x, ruler.yMax - 5f, 1f, 5f), Color.gray);
                GUI.Label(new Rect(x + 2f, ruler.y, 60f, ruler.height), frame.ToString(), EditorStyles.miniLabel);
            }

            foreach (var keyframe in recording.Keyframes)
                EditorGUI.DrawRect(new Rect(FrameToX(recording, keyframe.Frame, lane), ruler.yMax - 3f, 2f, 3f), KeyframeColor);
        }

        private void DrawMarkers(Recording recording, Rect markers, Rect lane)
        {
            GUI.Label(new Rect(markers.x + 4f, markers.y, LabelWidth, markers.height), $"Markers ({recording.Markers.Count})", EditorStyles.miniLabel);
            _hoveredMarker = null;
            var mouse = Event.current.mousePosition;
            foreach (var marker in recording.Markers)
            {
                var rect = new Rect(FrameToX(recording, marker.Frame, lane) - 1f, markers.y + 2f, 3f, markers.height - 4f);
                EditorGUI.DrawRect(rect, ColorOf(marker.Kind));
                if (new Rect(rect.x - 2f, rect.y, rect.width + 4f, rect.height).Contains(mouse))
                    _hoveredMarker = $"Frame {marker.Frame} {marker.Kind}: {marker.Text.Split('\n')[0]}";
            }
        }

        private void CollectVisibleTracks(Recording recording)
        {
            _visibleTracks.Clear();
            foreach (var track in recording.Tracks)
                if (_search.Length == 0 || track.Name.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0 || track.Scene.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0)
                    _visibleTracks.Add(track);
            _visibleTracks.Sort((a, b) => string.CompareOrdinal(a.Scene + a.Name, b.Scene + b.Name));
        }

        private void DrawTrack(Recording recording, Track track, Rect row, float laneWidth)
        {
            var label = new Rect(row.x + 4f, row.y, LabelWidth - 8f, row.height);
            if (Event.current.type == EventType.ContextClick && label.Contains(Event.current.mousePosition))
            {
                var menu = new GenericMenu();
                _graphs.AddPinMenu(menu, recording, track.Key, ShownFrame);
                menu.ShowAsContext();
                Event.current.Use();
            }

            if (GUI.Button(label, new GUIContent(track.Name, $"{track.Scene}/{track.Name}\nRight-click to graph a captured field."), EditorStyles.miniLabel))
                Selection.activeGameObject = SnapshotId.Active.FirstOrDefault(id => id.Key == track.Key)?.gameObject;

            var lane = new Rect(row.x + LabelWidth, row.y, laneWidth, row.height);
            var start = FrameToX(recording, Mathf.Max(track.FirstFrame, recording.FirstFrame), lane);
            var end = FrameToX(recording, Mathf.Min(track.LastFrame, recording.LastFrame), lane);
            if (end >= start)
                EditorGUI.DrawRect(new Rect(start, row.y + 4f, Mathf.Max(2f, end - start), row.height - 8f), BarColor);
        }

        private void HandleScrub(Recording recording, Rect area, Rect lane)
        {
            var current = Event.current;
            switch (current.type)
            {
                case EventType.MouseDown when area.Contains(current.mousePosition) && current.button == 0:
                    _dragging = true;
                    ScrubTo(recording, current.mousePosition.x, lane, false);
                    current.Use();
                    break;
                case EventType.MouseDrag when _dragging:
                    ScrubTo(recording, current.mousePosition.x, lane, false);
                    current.Use();
                    break;
                case EventType.MouseUp when _dragging:
                    _dragging = false;
                    ScrubTo(recording, current.mousePosition.x, lane, true);
                    current.Use();
                    break;
            }
        }

        // Playback follows the mouse; re-simulation runs real frames, so it starts when the mouse is released.
        private void ScrubTo(Recording recording, float x, Rect lane, bool released)
        {
            var frame = recording.FirstFrame + Mathf.RoundToInt(Mathf.InverseLerp(lane.x, lane.xMax, x) * (recording.LastFrame - recording.FirstFrame));
            if (_mode == Mode.Playback || released)
                GoTo(frame);
        }

        private void DrawStatus()
        {
            var recording = Recording;
            var memory = recording == Recorder.Current ? Recorder.MemoryBytes : recording.MemoryBytes + recording.Traces.Sum(trace => trace.MemoryBytes);
            var state = Timeline.Active ? Timeline.Resimulating ? "Re-simulating" : $"Showing frame {Timeline.Frame}" : Recorder.Enabled ? "Recording" : "Live";
            EditorGUILayout.LabelField(_hoveredMarker ?? state, EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField(
                $"{recording.Frames.Count} frames, {recording.Keyframes.Count} keyframes, {recording.Tracks.Count} tracks, {memory / (1024f * 1024f):0.0} MB  |  " +
                $"recorder {Recorder.LastCostMs:0.00} ms (avg {Recorder.AverageCostMs:0.00}, max {Recorder.MaxCostMs:0.00}), keyframe {Recorder.LastKeyframeMs:0.0} ms, {Recorder.TrackedObjects} objects",
                EditorStyles.miniLabel);
            if (Timeline.Active && _mode == Mode.Resimulate)
            {
                var drift = Timeline.FirstDriftFrame < 0 ? "no drift" : $"first drift at frame {Timeline.FirstDriftFrame}";
                EditorGUILayout.LabelField($"Drift: last {Timeline.LastDrift:0.0000}, max {Timeline.MaxDrift:0.0000}, {drift}", EditorStyles.miniLabel);
            }

            if (recording.Coverage.Entries.Count > 0)
                EditorGUILayout.LabelField($"Keyframe coverage gaps: {recording.Coverage.Entries.Count} (see the Console after a capture)", EditorStyles.miniLabel);

            DrawDivergence();
        }

        private void DrawDivergence()
        {
            if (_divergenceRun is not { } run || !Timeline.Active)
                return;

            EditorGUILayout.Space(4f);
            if (_findingDivergence)
            {
                EditorGUILayout.LabelField($"Looking for divergence from frame {run.From}...", EditorStyles.miniBoldLabel);
                return;
            }

            if (!Timeline.Diverged)
            {
                EditorGUILayout.LabelField($"No divergence from frame {run.From} to {run.To}: every path and captured field matches the recording.", EditorStyles.miniBoldLabel);
                return;
            }

            EditorGUILayout.LabelField($"Diverged at frame {Timeline.Frame}. The objects that left their paths are selected.", EditorStyles.miniBoldLabel);
            _divergenceScroll = EditorGUILayout.BeginScrollView(_divergenceScroll, GUILayout.MaxHeight(140f));
            foreach (var (_, name, distance) in Timeline.DriftedObjects.Take(20))
                EditorGUILayout.LabelField(float.IsInfinity(distance) ? $"{name} is missing" : $"{name} is {distance:0.000} off its recorded path", EditorStyles.miniLabel);
            if (Timeline.FirstStateDifferenceFrame >= 0)
            {
                EditorGUILayout.LabelField($"Captured fields that differ at the keyframe on frame {Timeline.FirstStateDifferenceFrame}:", EditorStyles.miniBoldLabel);
                foreach (var difference in Timeline.StateDifferences.Take(40))
                    EditorGUILayout.LabelField(difference.ToString(), EditorStyles.miniLabel);
            }

            EditorGUILayout.EndScrollView();
        }

        private void FindDivergence()
        {
            var recording = Recording;
            var from = Timeline.Active ? Timeline.Frame : recording.FirstFrame;
            if (!Timeline.Active)
                Timeline.Enter();
            _playing = false;
            _findingDivergence = true;
            _divergenceRun = (from, recording.LastFrame);
            EditorApplication.isPaused = false;
            Timeline.Tolerance = _tolerance;
            Timeline.Resimulate(from, recording.LastFrame,
                ResimulationOptions.PauseAtEnd | ResimulationOptions.StopAtDivergence | ResimulationOptions.CompareKeyframes);
        }

        private void FinishDivergenceSearch()
        {
            _findingDivergence = false;
            if (!Timeline.Diverged)
                return;
            var keys = new HashSet<Hash128>(Timeline.DriftedObjects.Select(drift => drift.Key));
            var drifted = SnapshotId.Active.Where(id => keys.Contains(id.Key)).Select(id => (UnityEngine.Object)id.gameObject).ToArray();
            if (drifted.Length == 0)
                return;
            Selection.objects = drifted;
            EditorGUIUtility.PingObject(drifted[0]);
        }

        private void GoTo(int frame)
        {
            _divergenceRun = null;
            var recording = Recording;
            frame = Mathf.Clamp(frame, recording.FirstFrame, recording.LastFrame);
            if (!Timeline.Active)
                Timeline.Enter();

            if (_mode == Mode.Playback)
            {
                EditorApplication.isPaused = true;
                Timeline.Show(frame);
            }
            else
            {
                EditorApplication.isPaused = false;
                Timeline.Tolerance = _tolerance;
                Timeline.Resimulate(frame, true);
                // A target on the keyframe itself needs no frames; pause before the player loop runs a live one.
                if (!Timeline.Resimulating)
                    EditorApplication.isPaused = true;
            }
        }

        private void TogglePlayback()
        {
            if (!Timeline.Active)
                GoTo(Recording.FirstFrame);
            _playing = !_playing;
            _playClock = 0;
        }

        internal static void OpenRecording(string path)
        {
            var window = GetWindow<BlackboxTimelineWindow>("Blackbox Timeline");
            Timeline.Exit();
            Timeline.Enter(Recording.Load(path));
            window.GoTo(Timeline.Recording.FirstFrame);
        }

        private void LoadRecording()
        {
            var path = EditorUtility.OpenFilePanel("Load Blackbox recording", Blackbox.CaptureDirectory, "bbrec");
            if (string.IsNullOrEmpty(path))
                return;
            Timeline.Exit();
            Timeline.Enter(Recording.Load(path));
            GoTo(Timeline.Recording.FirstFrame);
        }

        private void Resume()
        {
            _playing = false;
            Timeline.ResumeHere();
            EditorApplication.isPaused = false;
        }

        private void BackToLive()
        {
            _playing = false;
            Timeline.Exit();
            EditorApplication.isPaused = false;
        }

        private static float FrameToX(Recording recording, int frame, Rect lane) =>
            lane.x + lane.width * Mathf.InverseLerp(recording.FirstFrame, Mathf.Max(recording.FirstFrame + 1, recording.LastFrame), frame);

        private static Color ColorOf(MarkerKind kind) => kind switch
        {
            MarkerKind.Warning => new Color(1f, 0.8f, 0.2f),
            MarkerKind.Error => new Color(1f, 0.25f, 0.25f),
            MarkerKind.Mark => new Color(0.3f, 0.9f, 1f),
            MarkerKind.SceneLoad => new Color(0.6f, 1f, 0.4f),
            _ => new Color(0.85f, 0.85f, 0.85f, 0.6f),
        };
    }
}
