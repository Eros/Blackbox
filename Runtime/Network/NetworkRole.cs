namespace Nerdova.Blackbox
{
    /// <summary>What this process is in a network session, reported with <see cref="Blackbox.SetNetworkSession"/>.</summary>
    public enum NetworkRole
    {
        /// <summary>Not in a network session.</summary>
        None,

        /// <summary>A client connected to a host or server.</summary>
        Client,

        /// <summary>A server that is also a player.</summary>
        Host,

        /// <summary>A dedicated server.</summary>
        Server,
    }
}
