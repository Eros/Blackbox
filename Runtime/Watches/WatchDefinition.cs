using System;

namespace Nerdova.Blackbox
{
    /// <summary>A watch over one field of every live component of a type, as edited in the Watches window.</summary>
    [Serializable]
    public sealed class WatchDefinition
    {
        public bool enabled = true;
        public string name = "New watch";
        public string componentType;
        public string field;
        public WatchOperator comparison = WatchOperator.Less;
        public string value = "0";
        public bool save = true;
        public bool pause;
        public float cooldownSeconds = 5f;
    }
}
