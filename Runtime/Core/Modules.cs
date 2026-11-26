using System.Collections.Generic;
using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Replay;

namespace Nerdova.Blackbox.Core
{
    // Registered modules live for the whole domain; their state is reset at the start of every play session.
    internal static class Modules
    {
        private static readonly List<IBlackboxModule> Registered = new();

        internal static List<IFrameTrace> Traces { get; } = new();

        internal static Dictionary<string, ICaptureSection> Sections { get; } = new();

        // Resets on registering as well, so a module that registers after the session started, or twice, still starts clean.
        // Returns the instance already registered for the module's type, if any.
        internal static T Register<T>(T module) where T : IBlackboxModule
        {
            if (Registered.Find(registered => registered.GetType() == typeof(T)) is T existing)
            {
                existing.ResetSession();
                return existing;
            }

            Registered.Add(module);
            if (module is IFrameTrace trace)
                Traces.Add(trace);
            if (module is ICaptureSection section)
                Sections[section.Key] = section;
            module.ResetSession();
            return module;
        }

        internal static void ResetSession()
        {
            foreach (var module in Registered)
                module.ResetSession();
        }
    }
}
