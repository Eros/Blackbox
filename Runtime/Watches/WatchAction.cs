using System;

namespace Nerdova.Blackbox
{
    [Flags]
    public enum WatchAction
    {
        // Every watch adds a marker to the recording; these add to that.
        MarkOnly = 0,
        Save = 1,
        Pause = 2,
    }
}
