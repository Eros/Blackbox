using UnityEngine;

namespace Nerdova.Blackbox.Core
{
    [AddComponentMenu("")]
    internal sealed class BlackboxRunner : MonoBehaviour
    {
        private static BlackboxRunner _instance;

        public static BlackboxRunner Instance
        {
            get
            {
                if (_instance != null)
                    return _instance;

                var gameObject = new GameObject("Blackbox") { hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable };
                DontDestroyOnLoad(gameObject);
                return _instance = gameObject.AddComponent<BlackboxRunner>();
            }
        }
    }
}
