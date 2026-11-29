using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Nerdova.Blackbox
{
    /// <summary>
    /// One file for a bug report: the recorder's buffer with its input, the state when it was saved, recent logs, build and
    /// platform details, a screenshot and an optional note. It opens in the editor from Tools > Blackbox > Open Bug Bundle.
    /// </summary>
    public static class BugBundle
    {
        public const string Extension = ".bbbundle";
        internal const string RecordingEntry = "recording.bbrec";
        internal const string StateEntry = "state.snap";
        internal const string LogEntry = "log.txt";
        internal const string InfoEntry = "info.json";
        internal const string ScreenshotEntry = "screenshot.png";
        internal const string NoteEntry = "note.txt";

        private const int KeptLogs = 500;

        /// <summary>The path of the bundle saved most recently in this session.</summary>
        public static string LastPath => State.LastPath;

        private static SessionState State => BlackboxSession.Current.BugBundleState;

        /// <summary>
        /// Saves a bundle to <see cref="Blackbox.CaptureDirectory"/>, named from <see cref="Blackbox.FileNamePattern"/> unless
        /// a name is given. The screenshot needs the end of the frame, so the file is written then; yield on the result to
        /// wait for it. Batch mode has no screen to capture and saves without one. Saves nothing on a peer that does not
        /// capture under <see cref="Blackbox.NetworkCaptureMode"/>.
        /// </summary>
        public static Coroutine Save(string note = null, string name = null) =>
            BlackboxRunner.Instance.StartCoroutine(SaveRoutine(note, name));

        internal static void Install()
        {
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
        }

        internal static void Uninstall() => Application.logMessageReceived -= OnLog;

        private static IEnumerator SaveRoutine(string note, string name)
        {
            if (Blackbox.RefusesToSave("a bug bundle"))
                yield break;

            Texture2D screenshot = null;
            if (!Application.isBatchMode)
            {
                yield return new WaitForEndOfFrame();
                screenshot = ScreenCapture.CaptureScreenshotAsTexture();
            }

            try
            {
                var fileName = name ?? FileNames.Unique(Blackbox.CaptureDirectory, FileNames.Expand(Blackbox.FileNamePattern), Extension);
                State.LastPath = Write(Path.Combine(Blackbox.CaptureDirectory, fileName + Extension), note, screenshot);
                Debug.Log($"Blackbox saved a bug bundle to {State.LastPath}");
            }
            finally
            {
                if (screenshot != null)
                    UnityEngine.Object.Destroy(screenshot);
            }
        }

        internal static string Write(string path, string note, Texture2D screenshot)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? string.Empty);
            using var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
            if (Recorder.Current.Frames.Count > 0)
            {
                var recording = Path.GetTempFileName();
                Recorder.Current.Save(recording, Recorder.Traces);
                archive.CreateEntryFromFile(recording, RecordingEntry);
                File.Delete(recording);
            }

            if (Application.isPlaying)
                WriteEntry(archive, StateEntry, SnapshotCapture.Capture("bug bundle", Blackbox.Filter, out _).Data);
            WriteEntry(archive, LogEntry, Encoding.UTF8.GetBytes(string.Join("\n", State.Logs)));
            WriteEntry(archive, InfoEntry, Encoding.UTF8.GetBytes(Info()));
            if (screenshot != null)
                WriteEntry(archive, ScreenshotEntry, screenshot.EncodeToPNG());
            if (!string.IsNullOrEmpty(note))
                WriteEntry(archive, NoteEntry, Encoding.UTF8.GetBytes(note));
            return path;
        }

        private static void WriteEntry(ZipArchive archive, string name, byte[] data)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(data, 0, data.Length);
        }

        private static string Info()
        {
            var fields = new List<(string, string)>
            {
                ("product", Application.productName),
                ("version", Application.version),
                ("unityVersion", Application.unityVersion),
                ("platform", Application.platform.ToString()),
                ("developmentBuild", Debug.isDebugBuild ? "true" : "false"),
                ("editor", Application.isEditor ? "true" : "false"),
                ("operatingSystem", SystemInfo.operatingSystem),
                ("deviceModel", SystemInfo.deviceModel),
                ("processor", SystemInfo.processorType),
                ("systemMemoryMB", SystemInfo.systemMemorySize.ToString(CultureInfo.InvariantCulture)),
                ("graphicsDevice", SystemInfo.graphicsDeviceName),
                ("screen", $"{Screen.width}x{Screen.height}"),
                ("scenes", string.Join(", ", Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).name))),
                ("created", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
            };
            return "{\n" + string.Join(",\n", fields.Select(field => $"  \"{field.Item1}\": \"{Escape(field.Item2)}\"")) + "\n}\n";
        }

        private static string Escape(string text) => (text ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            var entry = $"[{DateTime.Now:HH:mm:ss}] {type}: {message}";
            if (type is LogType.Error or LogType.Exception or LogType.Assert && !string.IsNullOrEmpty(stackTrace))
                entry += "\n" + stackTrace.TrimEnd();
            var logs = State.Logs;
            logs.Enqueue(entry);
            while (logs.Count > KeptLogs)
                logs.Dequeue();
        }

        internal sealed class SessionState
        {
            public readonly Queue<string> Logs = new();
            public string LastPath;
        }
    }
}
