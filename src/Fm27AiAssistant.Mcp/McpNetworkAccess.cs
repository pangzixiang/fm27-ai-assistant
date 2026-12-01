using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Fm27AiAssistant.Mcp;

internal sealed class McpNetworkAccess(string localToken, McpLanEndpoint? lan)
{
    private const string ConfirmClaim = "fm27:confirm";
    private readonly byte[] _localDigest = TokenDigest(localToken);

    internal static bool CanConfirm(ClaimsPrincipal? user) => user?.HasClaim(ConfirmClaim, "true") == true;

    internal async Task AuthenticateAsync(HttpContext context, RequestDelegate next)
    {
        var isLan = context.Request.IsHttps && lan is not null && context.Connection.LocalIpAddress?.Equals(lan.Address) == true;
        var expectedHost = isLan ? lan!.Address.ToString() : "127.0.0.1";
        var port = context.Connection.LocalPort;
        if ((!isLan && !IPAddress.Loopback.Equals(context.Connection.LocalIpAddress)) ||
            context.Request.Host.Host != expectedHost || (context.Request.Host.Port ?? (isLan ? 443 : 80)) != port ||
            (context.Request.Headers.TryGetValue("Origin", out var origin) &&
             origin != $"{context.Request.Scheme}://{expectedHost}:{port}"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        if (authorization.Length != 71 || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            Challenge(context);
            return;
        }

        var digest = TokenDigest(authorization[7..]);
        var device = new McpDevice(_localDigest, CanConfirm: true);
        var identity = "loopback";
        if (isLan)
        {
            var address = context.Connection.RemoteIpAddress;
            if (address is null || !lan!.Devices.TryGetValue(address, out var permittedDevice))
            {
                Challenge(context);
                return;
            }
            device = permittedDevice;
            identity = $"lan:{address}";
        }

        if (!CryptographicOperations.FixedTimeEquals(digest, device.TokenDigest))
        {
            Challenge(context);
            return;
        }

        // The SDK binds stateful sessions to this authenticated identity and propagates it to each tool.
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, identity), new Claim(ConfirmClaim, device.CanConfirm ? "true" : "false")],
            "FM27 MCP bearer"));
        await next(context);
    }

    private static void Challenge(HttpContext context)
    {
        context.Response.Headers.WWWAuthenticate = "Bearer";
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    }

    private static byte[] TokenDigest(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}

internal sealed record McpDevice(byte[] TokenDigest, bool CanConfirm);

internal sealed record McpLanEndpoint(IPAddress Address, X509Certificate2 Certificate, Dictionary<IPAddress, McpDevice> Devices)
    : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static McpLanEndpoint? Load(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, "mcp.json");
        if (!File.Exists(path)) return null;
        var settings = JsonSerializer.Deserialize<LanSettings>(File.ReadAllText(path), Json);
        if (settings?.LanEnabled != true) return null;

        var address = PrivateAddress(settings.ListenAddress);
        if (!NetworkInterface.GetAllNetworkInterfaces()
                .Any(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                    adapter.GetIPProperties().UnicastAddresses.Any(unicast => unicast.Address.Equals(address))))
            throw new InvalidDataException("The configured private IPv4 address is no longer assigned to an active interface.");

        if (settings.Clients is not { Length: > 0 } || string.IsNullOrWhiteSpace(settings.CertificateThumbprint))
            throw new InvalidDataException("LAN access requires authorized clients and a certificate thumbprint.");

        var devices = new Dictionary<IPAddress, McpDevice>();
        foreach (var client in settings.Clients)
        {
            if (client?.TokenSha256 is not { Length: 64 } hash || !hash.All(Uri.IsHexDigit) ||
                !devices.TryAdd(PrivateAddress(client.Address), new McpDevice(Convert.FromHexString(hash), client.CanConfirm)))
                throw new InvalidDataException("LAN clients need distinct private IPv4 addresses and a valid token hash.");
        }

        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var matches = store.Certificates.Find(X509FindType.FindByThumbprint, settings.CertificateThumbprint, validOnly: false);
        if (matches.Count == 1)
        {
            var certificate = matches[0];
            if (certificate.HasPrivateKey && certificate.NotBefore <= DateTime.Now && certificate.NotAfter > DateTime.Now &&
                certificate.MatchesHostname(address.ToString(), allowWildcards: false, allowCommonName: false))
                return new McpLanEndpoint(address, certificate, devices);
        }
        foreach (var candidate in matches) candidate.Dispose();
        throw new InvalidDataException("The LAN certificate must be valid for this IP address and have its private key in CurrentUser\\My.");
    }

    private static IPAddress PrivateAddress(string? value)
    {
        if (IPAddress.TryParse(value, out var address) && address.AddressFamily == AddressFamily.InterNetwork &&
            address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _])
            return address;
        throw new InvalidDataException("LAN access requires private IPv4 addresses.");
    }

    public void Dispose() => Certificate.Dispose();

    private sealed record LanSettings(bool LanEnabled, string? ListenAddress, string? CertificateThumbprint, ClientSettings?[]? Clients);
    private sealed record ClientSettings(string? Address, string? TokenSha256, bool CanConfirm);
}
