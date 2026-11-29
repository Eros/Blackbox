using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;
using Nerdova.Blackbox.Replay;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox
{
    /// <summary>Entry point for captures and save states.</summary>
    public static class Blackbox
    {
        // Filter and FileNamePattern are settings: they last as long as the domain, not the play session.

        /// <summary>What captures record. Filtered-out state is left as it is on restore.</summary>
        public static CaptureFilter Filter { get; set; } = new();

        /// <summary>The save state most recently saved in this play session.</summary>
        public static string LastStateName => State.LastStateName;

        /// <summary>Where save states are written: Captures next to Assets in the editor, persistent data in a player.</summary>
        public static string CaptureDirectory => Application.isEditor
            ? Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? string.Empty, "Captures")
            : Path.Combine(Application.persistentDataPath, "Blackbox");

        /// <summary>
        /// How save states and recordings saved without a name are named. Tokens in braces are replaced when the file is
        /// saved: {date}, {time}, {projectName}, {scene}, {version}, and any added with <see cref="SetFileNameToken"/>.
        /// </summary>
        public static string FileNamePattern { get; set; } = FileNames.DefaultPattern;

        /// <summary>
        /// Gzip-compresses save states and recordings written to disk. Compressed and plain files both load either way;
        /// the in-memory buffer is never compressed.
        /// </summary>
        public static bool CompressFiles { get; set; }

        /// <summary>
        /// Blackbox as a whole. Switched off, it removes its per-frame hooks and costs nothing; saving and loading states
        /// still work when called. Always off in release builds: only the editor and development builds can switch it on.
        /// </summary>
        public static bool Active
        {
            get => Features.Active;
            set => Features.SetActive(value);
        }

        /// <summary>Whether a feature runs: switched on, with Blackbox active.</summary>
        public static bool IsEnabled(BlackboxFeature feature) => Features.IsEnabled(feature);

        /// <summary>Switches a feature on or off from the next frame, for example so a test runs with just what it needs.</summary>
        public static void SetEnabled(BlackboxFeature feature, bool enabled) => Features.Set(feature, enabled);

        /// <summary>
        /// Records a value for this frame under a name, such as an enemy count or a score, shown in the Metrics window and
        /// compared between recordings. Reporting a name twice in a frame keeps the last value.
        /// </summary>
        public static void Metric(string name, float value) => Recorder.ReportMetric(name, value);

        /// <summary>Which peers of a networked game capture. A setting: it lasts as long as the domain.</summary>
        public static NetworkCaptureMode NetworkCaptureMode { get; set; }

        /// <summary>This process's role in the current network session, as last reported with <see cref="SetNetworkSession"/>.</summary>
        public static NetworkRole NetworkRole => State.NetworkRole;

        /// <summary>This process's peer id in the current network session, as last reported with <see cref="SetNetworkSession"/>.</summary>
        public static string NetworkPeer => State.NetworkPeer;

        /// <summary>
        /// Tells Blackbox this process's role and peer id when it joins or starts a network session, and
        /// <see cref="NetworkRole.None"/> when it leaves. Works with any networking library. Captures record the role and
        /// peer, <see cref="NetworkCaptureMode"/> decides whether this peer captures at all, and nothing is restored while a
        /// session is live: replays of networked play run offline. <paramref name="localPlayer"/> marks the client the
        /// developer is playing, for <see cref="Nerdova.Blackbox.NetworkCaptureMode.LocalClientOnly"/>.
        /// </summary>
        public static void SetNetworkSession(NetworkRole role, string peer = "", bool localPlayer = true)
        {
            var state = State;
            state.NetworkRole = role;
            state.NetworkPeer = peer ?? string.Empty;
            state.IsLocalPlayer = localPlayer;
        }

        // Whether this peer records and saves under the network capture mode. Outside a network session it always does.
        internal static bool CapturesHere
        {
            get
            {
                var state = State;
                if (state.NetworkRole == NetworkRole.None || NetworkCaptureMode == NetworkCaptureMode.Off || !Features.IsEnabled(BlackboxFeature.NetworkCapture))
                    return true;
                return NetworkCaptureMode switch
                {
                    NetworkCaptureMode.LocalClientOnly => state.IsLocalPlayer && state.NetworkRole is NetworkRole.Client or NetworkRole.Host,
                    NetworkCaptureMode.EveryClient => state.NetworkRole is NetworkRole.Client or NetworkRole.Host,
                    _ => state.NetworkRole is NetworkRole.Host or NetworkRole.Server,
                };
            }
        }

        // Peers the network capture mode leaves out record nothing and save nothing.
        internal static bool RefusesToSave(string what)
        {
            if (CapturesHere)
                return false;
            Debug.LogWarning($"Blackbox did not save {what}: this peer ({NetworkRole}) does not capture under NetworkCaptureMode.{NetworkCaptureMode}.");
            return true;
        }

        internal static void ThrowIfNetworkSessionLive()
        {
            if (State.NetworkRole != NetworkRole.None)
                throw new InvalidOperationException("Blackbox does not restore into a live network session; replays of networked play run offline. "
                                                    + "Leave the session and call Blackbox.SetNetworkSession(NetworkRole.None) first.");
        }

        /// <summary>Switches every feature to match a preset.</summary>
        public static void ApplyPreset(BlackboxPreset preset)
        {
            var flags = Features.Preset(preset);
            for (var i = 0; i < flags.Length; i++)
                Features.Set((BlackboxFeature)i, flags[i]);
        }

        internal static string SessionId => State.SessionId;

        internal static IReadOnlyDictionary<string, ISnapshotable> Systems => State.RegisteredSystems;

        private static SessionState State => BlackboxSession.Current.BlackboxState;

        /// <summary>Captures the current state without saving it to disk.</summary>
        public static Snapshot Capture(string name)
        {
            var snapshot = SnapshotCapture.Capture(name, Filter, out var objectCount);
            var gaps = snapshot.Coverage.Entries.Count;
            var summary = $"Blackbox captured '{name}': {objectCount} objects, {snapshot.SizeInBytes / 1024f:0.0} KB";
            if (gaps == 0)
                Debug.Log(summary + ".");
            else
                Debug.LogWarning($"{summary}, {gaps} coverage gaps:\n{snapshot.Coverage}");
            return snapshot;
        }

        /// <summary>
        /// Captures the current state, keeps it for this session and writes it to <see cref="CaptureDirectory"/>. Without a
        /// name, it is named from <see cref="FileNamePattern"/>. Returns null on a peer that does not capture under
        /// <see cref="NetworkCaptureMode"/>.
        /// </summary>
        public static Snapshot SaveState(string name = null)
        {
            if (RefusesToSave("a state"))
                return null;

            name ??= NextFileName(".snap");
            var snapshot = Capture(name);
            State.SavedStates[name] = snapshot;
            State.LastStateName = name;
            snapshot.Save(StatePath(name));
            return snapshot;
        }

        /// <summary>Restores a save state by name, from this session or from <see cref="CaptureDirectory"/>.</summary>
        public static Coroutine LoadState(string name, bool pause = false) =>
            Restore(State.SavedStates.TryGetValue(name, out var snapshot) ? snapshot : Snapshot.Load(StatePath(name)), pause);

        /// <summary>
        /// Restores a snapshot and hands control back to normal play. Completes immediately when nothing needed loading or
        /// re-creating; otherwise yield on it to wait for missing scenes and the second pass that runs after Start.
        /// </summary>
        public static Coroutine Restore(Snapshot snapshot, bool pause = false) => StartRestore(snapshot, pause, false);

        /// <summary>
        /// Loads a .snap file as a test fixture: loads its scenes, lets their objects run Start, then restores it. Relative
        /// paths are resolved from the project folder in the editor, so "Captures/bug.snap" works in tests.
        /// </summary>
        public static Coroutine Load(string path) => BlackboxRunner.Instance.StartCoroutine(LoadRoutine(Snapshot.Load(ResolvePath(path)), path));

        /// <summary>
        /// Runs frames for a test. Each frame advances game time by <paramref name="deltaTime"/> (default 1/60 s) so the
        /// result does not depend on the machine's frame rate; pass 0 to use real frame times.
        /// </summary>
        public static IEnumerator RunFrames(int frames, float deltaTime = 1f / 60f)
        {
            Branches.StopClock();
            var previous = Time.captureDeltaTime;
            if (deltaTime > 0f)
                Time.captureDeltaTime = deltaTime;
            try
            {
                for (var i = 0; i < frames; i++)
                    yield return null;
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }

        /// <summary>
        /// Re-simulates a .bbrec recording from its first keyframe with its recorded frame times and input, then leaves the
        /// game running from its last frame. Yield on it in a test. Recorded input replays on the devices it came from, so
        /// tests should add the same devices first.
        /// </summary>
        public static Coroutine Replay(string path) => BlackboxRunner.Instance.StartCoroutine(ReplayRoutine(Recording.Load(ResolvePath(path)), path));

        internal static string LoadedFixture => State.LoadedFixture;

        internal static int LoadedOnFrame => State.LoadedOnFrame;

        internal static void ForgetFixture() => State.LoadedFixture = null;

        internal static void NoteFixture(string path)
        {
            State.LoadedFixture = path;
            State.LoadedOnFrame = Time.frameCount;
        }

        internal static string ResolvePath(string path) =>
            Path.IsPathRooted(path) ? path : Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? string.Empty, path);

        /// <summary>Adds a named marker at the current frame of the recording.</summary>
        public static void Mark(string label) => Recorder.AddMarker(MarkerKind.Mark, label);

        /// <summary>
        /// Writes the recorder's buffer (the last <see cref="Recorder.BufferSeconds"/> of play) to a .bbrec file and returns
        /// its path. Without a name, it is named from <see cref="FileNamePattern"/>. Returns null on a peer that does not
        /// capture under <see cref="NetworkCaptureMode"/>.
        /// </summary>
        public static string SaveRecording(string name = null)
        {
            if (RefusesToSave("a recording"))
                return null;

            var path = Path.Combine(CaptureDirectory, (name ?? NextFileName(".bbrec")) + ".bbrec");
            Recorder.Current.Save(path, Recorder.Traces);
            return path;
        }

        /// <summary>
        /// The recorded frame being re-simulated right now, or -1 during normal play. Use it in a conditional breakpoint
        /// to stop on a recorded frame.
        /// </summary>
        public static int ReplayingFrame
        {
            get => State.ReplayingFrame;
            internal set => State.ReplayingFrame = value;
        }

        // A restore from user code jumps state somewhere the recording cannot follow, so the buffer starts again; the
        // timeline restores the live state it left and keeps the buffer.
        internal static Coroutine StartRestore(Snapshot snapshot, bool pause, bool keepRecording)
        {
            if (!Application.isPlaying)
                throw new InvalidOperationException("Blackbox restores save states in Play Mode only.");
            ThrowIfNetworkSessionLive();
            if (!keepRecording)
            {
                Recorder.Clear();
                Branches.Start(string.IsNullOrEmpty(snapshot.Name) ? "state" : snapshot.Name, Recorder.Current);
            }

            return BlackboxRunner.Instance.StartCoroutine(RestoreRoutine(snapshot, pause));
        }

        /// <summary>Instantiates a prefab and records it as the source, so a restore can re-create the instance after it is destroyed.</summary>
        public static GameObject Spawn(GameObject prefab, Transform parent = null) => Track(Object.Instantiate(prefab, parent), prefab);

        /// <inheritdoc cref="Spawn(GameObject, Transform)"/>
        public static GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null) =>
            Track(Object.Instantiate(prefab, position, rotation, parent), prefab);

        /// <summary>Adds or replaces a {token} for <see cref="FileNamePattern"/>. The value is read each time a file is named.</summary>
        public static void SetFileNameToken(string token, Func<string> value) => FileNames.Custom[token] = value;

        public static void RemoveFileNameToken(string token) => FileNames.Custom.Remove(token);

        private static string NextFileName(string extension) => FileNames.Unique(CaptureDirectory, FileNames.Expand(FileNamePattern), extension);

        /// <summary>Includes a system outside the scene, such as a static manager, in every capture under a fixed key.</summary>
        public static void Register(string key, ISnapshotable system) => State.RegisteredSystems[key] = system;

        public static void Unregister(string key) => State.RegisteredSystems.Remove(key);

        // Scene objects run Start on the first frame; loading before that would let Start overwrite the restored state.
        internal static void LoadStateAfterFirstFrame(string name) => BlackboxRunner.Instance.StartCoroutine(LoadAfterFirstFrame(name));

        private static IEnumerator LoadAfterFirstFrame(string name)
        {
            yield return null;
            yield return LoadState(name);
        }

        private static string NewSessionId() => Guid.NewGuid().ToString("N");

        private static string StatePath(string name) => Path.Combine(CaptureDirectory, name + ".snap");

        private static GameObject Track(GameObject instance, GameObject prefab)
        {
            if (!instance.TryGetComponent<SnapshotId>(out var id))
                id = instance.AddComponent<SnapshotId>();
            id.SourcePrefab = prefab;
            _ = id.Key;
            return instance;
        }

        private static IEnumerator RestoreRoutine(Snapshot snapshot, bool pause)
        {
            // Objects in a scene loaded here run Start a frame later, which would overwrite restored state, so Start runs first.
            var missing = SnapshotRestore.MissingScenePaths(snapshot);
            foreach (var path in missing)
                yield return LoadScene(path);
            if (missing.Count > 0)
                yield return null;

            var report = new CoverageReport();
            if (SnapshotRestore.Apply(snapshot, report, true))
            {
                var reapply = BlackboxReapply.Schedule(snapshot, report);
                yield return new WaitUntil(() => reapply.IsDone);
            }

            if (report.Entries.Count == 0)
                Debug.Log($"Blackbox restored '{snapshot.Name}'.");
            else
                Debug.LogWarning($"Blackbox restored '{snapshot.Name}' with {report.Entries.Count} gaps:\n{report}");

            Branches.AfterRestore();
            if (!pause)
                yield break;
            Debug.Break();
            Branches.HoldStepOverPause();
        }

        private static IEnumerator LoadRoutine(Snapshot snapshot, string path)
        {
            yield return Restore(snapshot);
            NoteFixture(path);
            Debug.Log($"Blackbox loaded the fixture {path}");
        }

        private static IEnumerator ReplayRoutine(Recording recording, string path)
        {
            if (recording.Keyframes.Count == 0)
                throw new InvalidOperationException($"{path} has no keyframes to start from.");
            yield return LoadScenesFor(recording.Keyframes[0].Snapshot);
            yield return Timeline.Exit();
            Timeline.Enter(recording);
            yield return Timeline.Resimulate(recording.FirstFrame, recording.LastFrame, ResimulationOptions.ResumeAtEnd);
            NoteFixture(path);
            Debug.Log($"Blackbox replayed {path} ({recording.Frames.Count} frames)");
        }

        // Objects in a scene loaded here run Start a frame later, which would overwrite restored state, so Start runs first.
        internal static IEnumerator LoadScenesFor(Snapshot snapshot)
        {
            var missing = SnapshotRestore.MissingScenePaths(snapshot);
            foreach (var scene in missing)
                yield return LoadScene(scene);
            if (missing.Count > 0)
                yield return null;
        }

        private static AsyncOperation LoadScene(string path)
        {
#if UNITY_EDITOR
            return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Additive));
#else
            return SceneManager.LoadSceneAsync(path, LoadSceneMode.Additive);
#endif
        }

        internal sealed class SessionState
        {
            public readonly Dictionary<string, Snapshot> SavedStates = new();
            public readonly Dictionary<string, ISnapshotable> RegisteredSystems = new();
            public readonly string SessionId = NewSessionId();
            public string LastStateName;
            public int ReplayingFrame = -1;
            public string LoadedFixture;
            public int LoadedOnFrame;
            public NetworkRole NetworkRole;
            public string NetworkPeer = string.Empty;
            public bool IsLocalPlayer = true;
        }
    }
}
