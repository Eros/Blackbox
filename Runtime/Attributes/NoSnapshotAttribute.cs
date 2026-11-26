using System;

namespace Nerdova.Blackbox
{
    /// <summary>Leaves a field, property, component or type out of every capture.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class NoSnapshotAttribute : Attribute
    {
    }
}
