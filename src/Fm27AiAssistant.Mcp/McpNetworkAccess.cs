using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;

namespace Fm27AiAssistant.Mcp;

internal sealed class McpNetworkAccess(McpLanEndpoint? lan)
{
    internal async Task AuthorizeAsync(HttpContext context, RequestDelegate next)
    {
        var localAddress = context.Connection.LocalIpAddress;
        var remoteAddress = context.Connection.RemoteIpAddress;
        var isLan = lan?.Address.Equals(localAddress) == true;
        var expectedHost = isLan ? lan!.Address.ToString() : "127.0.0.1";
        var port = context.Connection.LocalPort;
        var originPort = port == 80 ? string.Empty : $":{port}";
        var allowedPeer = remoteAddress is not null && (isLan ? lan!.Contains(remoteAddress) :
            IPAddress.Loopback.Equals(localAddress) && IPAddress.IsLoopback(remoteAddress));
        if (!allowedPeer ||
            context.Request.Host.Host != expectedHost || (context.Request.Host.Port ?? 80) != port ||
            (context.Request.Headers.TryGetValue("Origin", out var origin) && origin != $"http://{expectedHost}{originPort}"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // The SDK binds each session to the peer that opened it.
        var identity = isLan ? $"lan:{remoteAddress}" : "loopback";
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, identity)], "FM27 MCP network"));
        await next(context);
    }
}

internal sealed record McpLanEndpoint(IPAddress Address, uint SubnetMask)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal bool Contains(IPAddress peer) => peer.AddressFamily == AddressFamily.InterNetwork &&
        ((AddressBits(Address) ^ AddressBits(peer)) & SubnetMask) == 0;

    internal static McpLanEndpoint? Load(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, "mcp.json");
        if (!File.Exists(path)) return null;
        var settings = JsonSerializer.Deserialize<LanSettings>(File.ReadAllText(path), Json);
        if (settings?.LanEnabled != true) return null;

        var address = PrivateAddress(settings.ListenAddress);
        var unicast = NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .FirstOrDefault(candidate => candidate.Address.Equals(address));
        if (unicast is null)
            throw new InvalidDataException("The configured private IPv4 address is no longer assigned to an active interface.");

        var mask = AddressBits(unicast.IPv4Mask);
        if (mask == 0) throw new InvalidDataException("The selected interface has no usable IPv4 subnet mask.");
        return new McpLanEndpoint(address, mask);
    }

    private static IPAddress PrivateAddress(string? value)
    {
        if (IPAddress.TryParse(value, out var address) && address.AddressFamily == AddressFamily.InterNetwork &&
            address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _])
            return address;
        throw new InvalidDataException("LAN access requires private IPv4 addresses.");
    }

    private static uint AddressBits(IPAddress address) => BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());

    private sealed record LanSettings(bool LanEnabled, string? ListenAddress);
}
