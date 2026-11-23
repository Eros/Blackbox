using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    // A stand-in bug: it fires once after a random number of frames, which only a re-simulation can reproduce exactly.
    public class Countdown : MonoBehaviour
    {
        public static readonly List<int> FiredOnFrames = new();

        private int _remaining;

        private void Start() => _remaining = Random.Range(20, 40);

        private void Update()
        {
            transform.position += Vector3.right * Time.deltaTime;
            if (--_remaining != 0)
                return;
            FiredOnFrames.Add(Blackbox.ReplayingFrame);
            Debug.LogError("Countdown reached zero");
        }
    }
}
