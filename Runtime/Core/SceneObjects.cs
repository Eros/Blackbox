using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nerdova.Blackbox.Core
{
    // The FindObjectsSortMode overloads are deprecated from Unity 6.4, and the ones without it don't exist in 6.3.
    internal static class SceneObjects
    {
        public static T[] FindAll<T>(FindObjectsInactive inactive = FindObjectsInactive.Exclude) where T : Object =>
#if UNITY_6000_4_OR_NEWER
            Object.FindObjectsByType<T>(inactive);
#else
            Object.FindObjectsByType<T>(inactive, FindObjectsSortMode.None);
#endif

        public static Object[] FindAll(Type type, FindObjectsInactive inactive = FindObjectsInactive.Exclude) =>
#if UNITY_6000_4_OR_NEWER
            Object.FindObjectsByType(type, inactive);
#else
            Object.FindObjectsByType(type, inactive, FindObjectsSortMode.None);
#endif
    }
}
