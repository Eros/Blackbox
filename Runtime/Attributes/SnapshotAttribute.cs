using System;

namespace Nerdova.Blackbox
{
    /// <summary>Captures a property, which is otherwise skipped. The property needs a getter and a setter.</summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SnapshotAttribute : Attribute
    {
    }
}
