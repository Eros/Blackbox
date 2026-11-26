namespace Nerdova.Blackbox.Core
{
    // An optional assembly's hook into the core. A module that is also an ICaptureSection or IFrameTrace is captured or
    // recorded as one.
    internal interface IBlackboxModule
    {
        void ResetSession();
    }
}
