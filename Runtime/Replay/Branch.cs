namespace Nerdova.Blackbox.Replay
{
    // One run from a restored save state: the recording that started when the state was restored.
    internal sealed class Branch
    {
        public Branch(string parent, int number, Recording recording)
        {
            Parent = parent;
            Number = number;
            Recording = recording;
        }

        public string Parent { get; }

        public int Number { get; }

        public Recording Recording { get; }

        public string Name => $"{Parent} #{Number}";
    }
}
