namespace Nerdova.Blackbox
{
    /// <summary>
    /// Captures and restores state that automatic field capture cannot reach, such as a System.Random or an external system.
    /// Components implementing it are restored after every built-in serializer; other objects register with <see cref="Blackbox.Register"/>.
    /// </summary>
    public interface ISnapshotable
    {
        void Capture(SnapshotWriter writer);

        void Restore(SnapshotReader reader);
    }
}
