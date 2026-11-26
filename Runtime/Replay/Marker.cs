namespace Nerdova.Blackbox.Replay
{
    internal enum MarkerKind : byte
    {
        Log,
        Warning,
        Error,
        Mark,
        SceneLoad,
    }

    internal readonly struct Marker
    {
        public Marker(int frame, MarkerKind kind, string text)
        {
            Frame = frame;
            Kind = kind;
            Text = text;
        }

        public int Frame { get; }

        public MarkerKind Kind { get; }

        public string Text { get; }
    }
}
