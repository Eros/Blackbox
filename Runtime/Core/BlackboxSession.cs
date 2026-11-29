using Nerdova.Blackbox.Capture;
using Nerdova.Blackbox.Replay;
using UnityEngine;

namespace Nerdova.Blackbox.Core
{
    // Everything that lasts one play session. Starting a session replaces it whole, so every field starts from its
    // initializer whether or not the domain reloads. Settings stay static and last for the domain.
    internal sealed class BlackboxSession
    {
        internal static BlackboxSession Current { get; private set; } = new();

        public readonly Blackbox.SessionState BlackboxState = new();
        public readonly Recorder.SessionState RecorderState = new();
        public readonly Timeline.SessionState TimelineState = new();
        public readonly Branches.SessionState BranchesState = new();
        public readonly RandomGuard.SessionState RandomGuardState = new();
        public readonly ErrorCapture.SessionState ErrorCaptureState = new();
        public readonly BugBundle.SessionState BugBundleState = new();
        public readonly Watches.SessionState WatchesState = new();
        public readonly SnapshotId.SessionState SnapshotIdState = new();
        public readonly SessionObjects Objects = new();

        // SubsystemRegistration runs before scene objects enable, so SnapshotId.Active fills from empty.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void Start()
        {
            Current = new BlackboxSession();
            if (Features.Active)
                InstallHooks();
            Modules.ResetSession();
        }

        internal static void InstallHooks()
        {
            Recorder.Install();
            RandomGuard.Install();
            ErrorCapture.Install();
            BugBundle.Install();
        }

        internal static void RemoveHooks()
        {
            Recorder.Uninstall();
            Features.RemoveSystems(typeof(RandomGuard));
            ErrorCapture.Uninstall();
            BugBundle.Uninstall();
        }
    }
}
