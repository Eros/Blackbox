namespace Nerdova.Blackbox
{
    /// <summary>Called once a restore has finished, so systems can rebuild caches derived from the restored state.</summary>
    public interface ISnapshotRestoredListener
    {
        void OnSnapshotRestored();
    }
}
