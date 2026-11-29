using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;

namespace Nerdova.Blackbox.Core
{
    // Which features run. These are settings: they outlive the play session. Switching Blackbox off as a whole also removes
    // its player-loop systems and log hooks, so it costs nothing per frame.
    internal static class Features
    {
        private static readonly bool[] Flags = Preset(BlackboxPreset.Full);

        // Release builds never install the hooks, so a shipped game pays nothing and keeps its own random sequence.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static readonly bool Available = true;
#else
        private static readonly bool Available = false;
#endif

        public static bool Active { get; private set; } = Available;

        public static bool IsEnabled(BlackboxFeature feature) => Active && Flags[(int)feature];

        public static bool IsSet(BlackboxFeature feature) => Flags[(int)feature];

        public static void Set(BlackboxFeature feature, bool enabled)
        {
            Flags[(int)feature] = enabled;
            if (feature == BlackboxFeature.Recorder && Application.isPlaying)
                Recorder.Enabled = IsEnabled(feature);
        }

        public static void SetActive(bool active)
        {
            if (!Available || Active == active)
                return;
            Active = active;
            if (!Application.isPlaying)
                return;
            if (active)
                BlackboxSession.InstallHooks();
            else
                BlackboxSession.RemoveHooks();
            Recorder.Enabled = IsEnabled(BlackboxFeature.Recorder);
        }

        public static bool[] Preset(BlackboxPreset preset)
        {
            var flags = new bool[Enum.GetValues(typeof(BlackboxFeature)).Length];
            foreach (BlackboxFeature feature in Enum.GetValues(typeof(BlackboxFeature)))
                flags[(int)feature] = preset switch
                {
                    BlackboxPreset.Full => true,
                    BlackboxPreset.Lightweight => feature is not (BlackboxFeature.Keyframes or BlackboxFeature.InputRecording or BlackboxFeature.Metrics),
                    BlackboxPreset.SaveStatesOnly => feature is BlackboxFeature.EntitiesCapture or BlackboxFeature.NetworkCapture,
                    _ => false,
                };
            return flags;
        }

        public static void RemoveSystems(Type type)
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (var i = 0; i < loop.subSystemList.Length; i++)
            {
                if (loop.subSystemList[i].subSystemList == null)
                    continue;
                var systems = new List<PlayerLoopSystem>(loop.subSystemList[i].subSystemList);
                systems.RemoveAll(system => system.type == type);
                loop.subSystemList[i].subSystemList = systems.ToArray();
            }

            PlayerLoop.SetPlayerLoop(loop);
        }
    }
}
