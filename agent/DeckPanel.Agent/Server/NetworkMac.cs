using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace DeckPanel.Agent.Server;

/// <summary>MAC-адрес устройства в локальной сети по его IP-адресу (ARP). Для устройств за маршрутизатором или через интернет MAC недоступен.</summary>
internal static class NetworkMac
{
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destinationIp, uint sourceIp, byte[] macAddress, ref int length);

    /// <summary>MAC в виде шести байт без разделителей или null, если адрес вне локальной сети или не отвечает.</summary>
    public static string? Lookup(IPAddress? remote)
    {
        try
        {
            if (remote is null) return null;
            if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
            if (remote.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(remote) || !IsOnLink(remote)) return null;

            var mac = new byte[6];
            var length = mac.Length;
            if (SendARP(BitConverter.ToUInt32(remote.GetAddressBytes(), 0), 0, mac, ref length) != 0 || length != 6) return null;
            return Convert.ToHexString(mac).ToLowerInvariant();
        }
        catch (Exception) { return null; }
    }

    /// <summary>Адрес в одной подсети с одним из сетевых адаптеров ПК: только тогда ARP вернёт MAC самого устройства, а не маршрутизатора.</summary>
    private static bool IsOnLink(IPAddress remote)
    {
        var target = remote.GetAddressBytes();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var local = unicast.Address.GetAddressBytes();
                var bits = unicast.PrefixLength;
                var same = true;
                for (var i = 0; i < 4 && bits > 0 && same; i++, bits -= 8)
                {
                    var mask = bits >= 8 ? 0xFF : 0xFF << (8 - bits) & 0xFF;
                    same = (local[i] & mask) == (target[i] & mask);
                }
                if (same) return true;
            }
        }
        return false;
    }
}
