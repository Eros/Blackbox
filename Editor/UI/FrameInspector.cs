using System.Collections.Generic;
using Nerdova.Blackbox.Replay;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Nerdova.Blackbox.Editor.UI
{
    // While the timeline shows a playback frame, the tracked objects are read-only, because the next scrub or
    // re-simulation restores a keyframe over any edit. A re-simulated state can be resumed from, so it stays editable.
    [InitializeOnLoad]
    internal static class FrameInspector
    {
        private static readonly List<GameObject> Locked = new();
        private static int _lockedFrame = -1;

        static FrameInspector()
        {
            UnityEditor.Editor.finishedDefaultHeaderGUI += DrawHeader;
            EditorApplication.update += UpdateLock;
        }

        private static bool ShowingPlayback => Application.isPlaying && Timeline.Active && !Timeline.Resimulating && !Timeline.CanResume;

        private static void UpdateLock()
        {
            var frame = ShowingPlayback ? Timeline.Frame : -1;
            if (frame == _lockedFrame)
                return;

            Unlock();
            _lockedFrame = frame;
            if (frame < 0)
                return;
            foreach (var id in SnapshotId.Active)
            foreach (var node in id.GetComponentsInChildren<Transform>(true))
            {
                var gameObject = node.gameObject;
                if ((gameObject.hideFlags & HideFlags.NotEditable) != 0)
                    continue;
                gameObject.hideFlags |= HideFlags.NotEditable;
                Locked.Add(gameObject);
            }

            InternalEditorUtility.RepaintAllViews();
        }

        private static void Unlock()
        {
            foreach (var gameObject in Locked)
                if (gameObject != null)
                    gameObject.hideFlags &= ~HideFlags.NotEditable;
            Locked.Clear();
        }

        private static void DrawHeader(UnityEditor.Editor editor)
        {
            if (!Application.isPlaying || !Timeline.Active || editor.target is not GameObject target || target.GetComponentInParent<SnapshotId>(true) == null)
                return;

            var frame = Timeline.Frame;
            if (Timeline.Resimulating)
            {
                EditorGUILayout.HelpBox("Blackbox is re-simulating; values change every frame.", MessageType.None);
                return;
            }

            if (Timeline.CanResume)
            {
                EditorGUILayout.HelpBox($"Blackbox: re-simulated state at frame {frame}. Edits apply, and Resume Here continues from them.", MessageType.Info);
                return;
            }

            var keyframe = Timeline.Recording.KeyframeAtOrBefore(frame);
            var source = keyframe == null || keyframe.Frame == frame
                ? "Fields and transform are from this frame."
                : $"Fields are from the keyframe at frame {keyframe.Frame} ({frame - keyframe.Frame} frames earlier); the position is from this frame.";
            EditorGUILayout.HelpBox($"Blackbox playback, frame {frame}. {source} Read-only: the next scrub would undo edits. Re-simulate to a frame to edit it.", MessageType.Info);
        }
    }
}
