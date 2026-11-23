using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    public class Gadget : MonoBehaviour
    {
        public object payload;
        public Action onFired;
        public AnimationCurve curve = new();
        [NoSnapshot] public Dictionary<int, int> cache = new();
    }
}
