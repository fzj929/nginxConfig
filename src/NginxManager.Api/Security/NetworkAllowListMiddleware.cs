using System.Net;
using System.Net.Sockets;

namespace NginxManager.Api.Security;

public sealed class NetworkAllowListMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private readonly string[] _networks = configuration.GetSection("Management:AllowedNetworks").Get<string[]>() ?? ["127.0.0.1/32", "::1/128"];

    public async Task InvokeAsync(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;
        if (remote is null || !_networks.Any(network => Contains(network, remote)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "当前地址不在管理平台允许访问的网段内。" });
            return;
        }
        await next(context);
    }

    private static bool Contains(string cidr, IPAddress address)
    {
        var parts = cidr.Split('/', 2);
        if (!IPAddress.TryParse(parts[0], out var network)) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (network.IsIPv4MappedToIPv6) network = network.MapToIPv4();
        if (network.AddressFamily != address.AddressFamily) return false;
        var bytes = address.GetAddressBytes(); var networkBytes = network.GetAddressBytes();
        var bits = parts.Length == 2 && int.TryParse(parts[1], out var prefix) ? prefix : bytes.Length * 8;
        if (bits < 0 || bits > bytes.Length * 8) return false;
        for (var i = 0; i < bytes.Length; i++)
        {
            var remaining = bits - i * 8;
            if (remaining <= 0) break;
            var mask = remaining >= 8 ? 0xff : 0xff << (8 - remaining) & 0xff;
            if ((bytes[i] & mask) != (networkBytes[i] & mask)) return false;
        }
        return true;
    }
}

