using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace Nerdova.Blackbox.Core
{
    // Engine and editor code also draws from UnityEngine.Random outside game code: the Entities package at every frame
    // boundary, and the editor while paused. The game's state is saved at the end of each frame and put back at the start
    // of the next, so only game code moves it and runs from the same restored state repeat exactly.
    internal static class RandomGuard
    {
        private static SessionState State => BlackboxSession.Current.RandomGuardState;

        internal static void Install()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (var i = 0; i < loop.subSystemList.Length; i++)
            {
                var phase = loop.subSystemList[i].type;
                if (phase != typeof(Initialization) && phase != typeof(PostLateUpdate))
                    continue;
                var systems = new List<PlayerLoopSystem>(loop.subSystemList[i].subSystemList);
                systems.RemoveAll(system => system.type == typeof(RandomGuard));
                if (phase == typeof(Initialization))
                    systems.Insert(0, new PlayerLoopSystem { type = typeof(RandomGuard), updateDelegate = PutBack });
                else
                    systems.Add(new PlayerLoopSystem { type = typeof(RandomGuard), updateDelegate = Save });
                loop.subSystemList[i].subSystemList = systems.ToArray();
            }

            PlayerLoop.SetPlayerLoop(loop);
        }

        // A restore between frames sets the state itself; the next frame must start from it, not from the last save.
        internal static void Set(Random.State state)
        {
            State.Saved = state;
            State.HasSaved = true;
        }

        private static void Save() => Set(Random.state);

        private static void PutBack()
        {
            if (State.HasSaved)
                Random.state = State.Saved;
        }

        internal sealed class SessionState
        {
            public Random.State Saved;
            public bool HasSaved;
        }
    }
}
