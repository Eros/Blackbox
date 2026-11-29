namespace Nerdova.Blackbox.Demo
{
    // Game state that lives outside the scene. Registering it with Blackbox puts it in every capture and brings it back
    // on restore.
    public sealed class ScoreKeeper : ISnapshotable
    {
        public static ScoreKeeper Instance { get; private set; } = new();

        public int Launched;
        public int Delivered;

        public static void Reset()
        {
            Instance = new ScoreKeeper();
            Blackbox.Register("score", Instance);
        }

        public void Capture(SnapshotWriter writer)
        {
            writer.Write(Launched);
            writer.Write(Delivered);
        }

        public void Restore(SnapshotReader reader)
        {
            Launched = reader.ReadInt32();
            Delivered = reader.ReadInt32();
        }
    }
}
