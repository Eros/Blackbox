using UnityEngine;
using UnityEngine.InputSystem;

namespace Nerdova.Blackbox.InputSystem.Tests
{
    public class KeyMover : MonoBehaviour
    {
        public static Keyboard Keyboard;

        public int presses;

        private void Update()
        {
            if (Keyboard.spaceKey.wasPressedThisFrame)
                presses++;
            if (Keyboard.spaceKey.isPressed)
                transform.position += Vector3.up * Time.deltaTime;
        }
    }
}
