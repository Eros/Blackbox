#if BLACKBOX_BUILD_CAPTURE && DEVELOPMENT_BUILD && !UNITY_EDITOR
using UnityEngine;

namespace Nerdova.Blackbox.Core
{
    // Development builds with the BLACKBOX_BUILD_CAPTURE scripting define record from the first scene, so testers can save
    // bug bundles; other builds compile none of this.
    internal static class BuildCapture
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartRecording() => Recorder.Enabled = true;
    }
}
#endif
