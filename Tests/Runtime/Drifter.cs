using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    // Moves and counts by static amounts, so a test can change them between recording and re-simulating to stand in for a
    // code change.
    public class Drifter : MonoBehaviour
    {
        public static float Speed = 1f;
        public static int TickStep = 1;

        public int ticks;

        private void Update()
        {
            transform.position += Vector3.right * (Speed * Time.deltaTime);
            ticks += TickStep;
        }
    }
}
