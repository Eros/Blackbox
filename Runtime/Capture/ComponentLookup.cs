using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    // A component is addressed by its exact type and its index among components of that type on the same GameObject.
    internal static class ComponentLookup
    {
        private static readonly List<Component> Buffer = new();

        public static int Occurrence(Component component)
        {
            component.GetComponents(Buffer);
            var type = component.GetType();
            var occurrence = 0;
            foreach (var other in Buffer)
            {
                if (other == component)
                    return occurrence;
                if (other != null && other.GetType() == type)
                    occurrence++;
            }

            return occurrence;
        }

        public static Component Find(GameObject gameObject, Type type, int occurrence)
        {
            gameObject.GetComponents(Buffer);
            foreach (var component in Buffer)
                if (component != null && component.GetType() == type && occurrence-- == 0)
                    return component;
            return null;
        }
    }
}
