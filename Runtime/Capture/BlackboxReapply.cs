using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    // Start runs in script execution order, so the highest order runs after every Start pending on restored objects.
    [AddComponentMenu("")]
    [DefaultExecutionOrder(int.MaxValue)]
    internal sealed class BlackboxReapply : MonoBehaviour
    {
        private Snapshot _snapshot;
        private CoverageReport _report;

        public bool IsDone { get; private set; }

        public static BlackboxReapply Schedule(Snapshot snapshot, CoverageReport report)
        {
            var gameObject = new GameObject("Blackbox Reapply") { hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable };
            var reapply = gameObject.AddComponent<BlackboxReapply>();
            reapply._snapshot = snapshot;
            reapply._report = report;
            return reapply;
        }

        private void Start()
        {
            try
            {
                SnapshotRestore.Apply(_snapshot, _report, false);
            }
            finally
            {
                IsDone = true;
                Destroy(gameObject);
            }
        }
    }
}
