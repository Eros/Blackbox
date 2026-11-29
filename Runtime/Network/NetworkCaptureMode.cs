namespace Nerdova.Blackbox
{
    /// <summary>Which peers of a networked game record and save captures. Set it with <see cref="Blackbox.NetworkCaptureMode"/>.</summary>
    public enum NetworkCaptureMode
    {
        /// <summary>Blackbox ignores networking and captures on every peer, without recording the role or peer.</summary>
        Off,

        /// <summary>Only the local player's client captures.</summary>
        LocalClientOnly,

        /// <summary>Every client captures on its own, including a host's client.</summary>
        EveryClient,

        /// <summary>Only the host or a dedicated server captures.</summary>
        HostOrServerOnly,
    }
}
