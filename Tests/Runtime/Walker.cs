using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    public class Walker : MonoBehaviour
    {
        public Vector3 velocity;
        public int hits;
        public List<int> history = new();
        public Dictionary<string, int> tally = new();
        public Walker target;
        public Inventory inventory;

        public int Ticks { get; private set; }

        private void Start() => Ticks = 0;

        private void Update()
        {
            Ticks++;
            transform.position += velocity * Time.deltaTime;
        }
    }

    public class Inventory
    {
        public List<string> items = new();
        public Inventory self;
    }
}
