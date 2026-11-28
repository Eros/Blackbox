using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.TestTools;

namespace Nerdova.Blackbox.Tests
{
    public class RandomGuardTests
    {
        [UnityTest]
        public IEnumerator DrawsOutsideGameCodeDoNotMoveTheGameState()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var original = loop.subSystemList;
            // Stands in for the Entities package, which draws at every frame boundary before Initialization.
            var outside = new PlayerLoopSystem { type = typeof(RandomGuardTests), updateDelegate = () => Random.Range(0, 10) };
            loop.subSystemList = new[] { outside }.Concat(original).ToArray();
            PlayerLoop.SetPlayerLoop(loop);
            try
            {
                yield return null;
                var before = Random.state;
                for (var i = 0; i < 5; i++)
                    yield return null;
                Assert.AreEqual(before, Random.state, "no game code drew, so the game's random state did not move");
            }
            finally
            {
                loop.subSystemList = original;
                PlayerLoop.SetPlayerLoop(loop);
            }
        }
    }
}
