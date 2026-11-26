#if BLACKBOX_BUILD_CAPTURE && DEVELOPMENT_BUILD && !UNITY_EDITOR
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nerdova.Blackbox.InputSystem
{
    // F8 saves a bug bundle in development builds with build capture on.
    [AddComponentMenu("")]
    internal sealed class BugBundleHotkey : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            var gameObject = new GameObject("Blackbox Bug Bundle Hotkey") { hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable };
            DontDestroyOnLoad(gameObject);
            gameObject.AddComponent<BugBundleHotkey>();
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
                BugBundle.Save();
        }
    }
}
#endif
