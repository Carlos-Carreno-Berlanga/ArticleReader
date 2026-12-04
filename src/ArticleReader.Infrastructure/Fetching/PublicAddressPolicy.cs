using System.Net;
using System.Net.Sockets;

namespace ArticleReader.Infrastructure.Fetching;

internal static class PublicAddressPolicy
{
    public static async Task<IPAddress[]> ResolveAndValidateAsync(string host, CancellationToken cancellationToken)
    {
        var normalizedHost = host.TrimEnd('.');
        if (string.IsNullOrWhiteSpace(normalizedHost)
            || normalizedHost.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || normalizedHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || normalizedHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Local hostnames are not allowed.");

        IPAddress[] addresses;
        if (IPAddress.TryParse(normalizedHost, out var address))
        {
            addresses = [address];
        }
        else
        {
            addresses = await Dns.GetHostAddressesAsync(normalizedHost, cancellationToken);
        }

        if (addresses.Length == 0 || addresses.Any(candidate => !IsPublic(candidate)))
            throw new InvalidOperationException("The URL resolves to a private, local, or reserved IP address.");

        return addresses;
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            return IsPublic(address.MapToIPv4());

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] is >= 0x20 and <= 0x3f
                && !IPAddress.IsLoopback(address)
                && !address.IsIPv6LinkLocal
                && !address.IsIPv6Multicast
                && !(bytes[0] is 0xfc or 0xfd)
                && !(bytes[0] == 0xfe && (bytes[1] & 0xc0) == 0xc0)
                && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8)
                && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x00)
                && !(bytes[0] == 0x20 && bytes[1] == 0x02)
                && !address.Equals(IPAddress.IPv6None)
                && !address.Equals(IPAddress.IPv6Any);
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var octets = address.GetAddressBytes();
        var first = octets[0];
        var second = octets[1];
        var third = octets[2];
        return first is not (0 or 10 or 127 or >= 224)
            && !(first == 169 && second == 254)
            && !(first == 172 && second is >= 16 and <= 31)
            && !(first == 192 && second == 168)
            && !(first == 100 && second is >= 64 and <= 127)
            && !(first == 192 && second == 0 && third == 0)
            && !(first == 192 && second == 0 && third == 2)
            && !(first == 192 && second == 88 && third == 99)
            && !(first == 198 && second is 18 or 19)
            && !(first == 198 && second == 51 && third == 100)
            && !(first == 203 && second == 0 && third == 113);
    }
}
