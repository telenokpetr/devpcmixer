using System.Net;
using System.Net.Sockets;

namespace DeckPanel.Agent.Server;

internal static class LocalNetwork
{
    /// <summary>IPv4-адреса этого ПК в локальных сетях, без loopback.</summary>
    public static IEnumerable<IPAddress> Addresses()
    {
        try
        {
            return Dns.GetHostAddresses(Dns.GetHostName())
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .OrderBy(a => a.ToString());
        }
        catch { return Array.Empty<IPAddress>(); }
    }
}
